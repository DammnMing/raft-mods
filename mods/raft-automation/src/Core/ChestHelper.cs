using System;
using System.Collections.Generic;
using Steamworks;
using UnityEngine;

namespace RaftAutomation.Core
{
    internal static class ChestHelper
    {
        private const float SettleSeconds = 3.0f;
        private static readonly HashSet<Storage_Small> wasOpenByRemote = new HashSet<Storage_Small>();
        private static readonly Dictionary<Storage_Small, float> closedAt = new Dictionary<Storage_Small, float>();

        public static void TrackRemoteChests()
        {
            List<Storage_Small> all = StorageManager.allStorages;
            if (all == null) return;

            for (int i = 0; i < all.Count; i++)
            {
                Storage_Small chest = all[i];
                if (chest == null) continue;

                if (chest.IsOpen && (chest.currentPlayer == null || !chest.currentPlayer.IsLocalPlayer))
                    wasOpenByRemote.Add(chest);
                else if (!chest.IsOpen && wasOpenByRemote.Remove(chest))
                    closedAt[chest] = Time.unscaledTime;
            }
        }

        public static void ClearTracking()
        {
            wasOpenByRemote.Clear();
            closedAt.Clear();
        }

        private static bool IsSettling(Storage_Small chest)
        {
            float t;
            return closedAt.TryGetValue(chest, out t) && (Time.unscaledTime - t) < SettleSeconds;
        }

        private static readonly List<uint> boundChestIdBuffer = new List<uint>(4);

        public static void GetBoundChestsForMachine(
            uint machineObjectIndex,
            WorldStateStore store,
            List<Storage_Small> inputChests,
            List<Storage_Small> outputChests)
        {
            inputChests.Clear();
            outputChests.Clear();
            if (machineObjectIndex == 0 || store == null) return;

            store.GetBoundChests(machineObjectIndex, boundChestIdBuffer);
            if (boundChestIdBuffer.Count == 0) return;

            List<Storage_Small> all = StorageManager.allStorages;
            if (all == null) return;

            for (int b = 0; b < boundChestIdBuffer.Count; b++)
            {
                uint cid = boundChestIdBuffer[b];
                ChestRole role = store.GetChestRole(cid);
                if (role == ChestRole.None) continue;

                Storage_Small found = null;
                for (int i = 0; i < all.Count; i++)
                {
                    Storage_Small chest = all[i];
                    if (chest == null || chest.ObjectIndex != cid) continue;
                    if (chest.IsOpen || IsSettling(chest)) break;
                    Inventory inv = chest.GetInventoryReference();
                    if (inv == null || inv is Inventory_Trashcan) break;
                    found = chest;
                    break;
                }

                if (found == null) continue;

                if (role == ChestRole.Input || role == ChestRole.InputOutput)
                    inputChests.Add(found);
                if (role == ChestRole.Output || role == ChestRole.InputOutput)
                    outputChests.Add(found);
            }
        }

        public static bool TryAddToOutputChests(List<Storage_Small> outputChests, Item_Base item, int amount)
        {
            if (outputChests == null || outputChests.Count == 0) return false;
            for (int i = 0; i < outputChests.Count; i++)
            {
                if (TryAddItem(outputChests[i], item, amount))
                    return true;
            }
            return false;
        }

        public static void GetCandidateChests(Vector3 origin, float radius, List<Storage_Small> results)
        {
            results.Clear();
            List<Storage_Small> all = StorageManager.allStorages;
            if (all == null) return;

            float maxSqr = radius * radius;
            for (int i = 0; i < all.Count; i++)
            {
                Storage_Small chest = all[i];
                if (chest == null || chest.IsOpen || IsSettling(chest)) continue;
                Inventory inv = chest.GetInventoryReference();
                if (inv == null || inv is Inventory_Trashcan) continue;
                if ((chest.transform.position - origin).sqrMagnitude > maxSqr) continue;
                results.Add(chest);
            }

            results.Sort((a, b) =>
                (a.transform.position - origin).sqrMagnitude.CompareTo((b.transform.position - origin).sqrMagnitude));
        }

        public static int CountItem(Inventory inv, string uniqueName)
        {
            if (inv == null || string.IsNullOrEmpty(uniqueName)) return 0;
            return inv.GetItemCount(uniqueName);
        }

        public static bool CanFit(Inventory inv, Item_Base item, int amount)
        {
            if (inv == null || item == null || amount <= 0) return false;
            int stackSize = (item.settings_Inventory != null && item.settings_Inventory.StackSize > 0)
                ? item.settings_Inventory.StackSize
                : 1;

            int remaining = amount;
            List<Slot> slots = inv.allSlots;
            if (slots == null) return false;

            for (int i = 0; i < slots.Count; i++)
            {
                Slot s = slots[i];
                if (s == null || !s.active || s.locked) continue;

                if (s.IsEmpty || !s.HasValidItemInstance())
                {
                    remaining -= stackSize;
                }
                else if (s.itemInstance.UniqueName == item.UniqueName)
                {
                    int space = stackSize - s.itemInstance.Amount;
                    if (space > 0)
                        remaining -= space;
                }

                if (remaining <= 0)
                    return true;
            }

            return false;
        }

        public static bool TryAddItem(Storage_Small chest, Item_Base item, int amount)
        {
            if (chest == null || item == null || amount <= 0) return false;
            Inventory inv = chest.GetInventoryReference();
            if (!CanFit(inv, item, amount)) return false;

            inv.AddItem(item.UniqueName, amount);
            PushChest(chest);
            return true;
        }

        public static bool TryAddToTargets(List<Storage_Small> chests, bool allowFallback, Item_Base item, int amount)
        {
            if (chests == null || chests.Count == 0) return false;
            int limit = allowFallback ? chests.Count : 1;
            for (int i = 0; i < limit; i++)
            {
                if (TryAddItem(chests[i], item, amount))
                    return true;
            }
            return false;
        }

        public static bool TryTakeItem(Storage_Small chest, Item_Base item, int amount, int reserveCount)
        {
            if (chest == null || item == null || amount <= 0) return false;
            Inventory inv = chest.GetInventoryReference();
            if (inv == null) return false;

            int have = CountItem(inv, item.UniqueName);
            if (have - amount < reserveCount)
                return false;

            inv.RemoveItem(item.UniqueName, amount);
            PushChest(chest);
            return true;
        }

        public static int TryTakeFromChests(List<Storage_Small> chests, Item_Base item, int maxAmount, int reserveCount)
        {
            if (chests == null || item == null || maxAmount <= 0) return 0;
            int takenTotal = 0;

            for (int i = 0; i < chests.Count && takenTotal < maxAmount; i++)
            {
                Storage_Small chest = chests[i];
                if (chest == null) continue;
                Inventory inv = chest.GetInventoryReference();
                if (inv == null) continue;

                int have = CountItem(inv, item.UniqueName);
                int available = have - reserveCount;
                if (available <= 0) continue;

                int take = Math.Min(available, maxAmount - takenTotal);
                inv.RemoveItem(item.UniqueName, take);
                PushChest(chest);
                takenTotal += take;
            }

            return takenTotal;
        }

        public static Item_Base FindFirstMatchingItemInSlotOrder(
            Storage_Small chest,
            int reserveCount,
            Func<Item_Base, bool> predicate,
            Dictionary<string, int> plannedWithdrawals)
        {
            if (chest == null || predicate == null) return null;
            Inventory inv = chest.GetInventoryReference();
            if (inv == null || inv.allSlots == null) return null;

            List<Slot> slots = inv.allSlots;
            for (int i = 0; i < slots.Count; i++)
            {
                Slot slot = slots[i];
                if (slot == null || !slot.active || slot.locked || slot.IsEmpty || !slot.HasValidItemInstance())
                    continue;

                Item_Base item = slot.GetItemBase();
                if (item == null) continue;
                if (!predicate(item)) continue;

                int planned = 0;
                if (plannedWithdrawals != null)
                    plannedWithdrawals.TryGetValue(item.UniqueName, out planned);

                int have = CountItem(inv, item.UniqueName);
                if (have - planned - 1 >= reserveCount)
                    return item;
            }

            return null;
        }

        public static void PushChest(Storage_Small chest)
        {
            if (chest == null) return;
            Network_Player player = ComponentManager<Network_Player>.Value;
            if (player == null) return;

            Message_Storage_Close message = new Message_Storage_Close(Messages.StorageManager_Close, player.StorageManager, chest);
            if (Raft_Network.IsHost)
                player.Network.RPC(message, Target.Other, EP2PSend.k_EP2PSendReliable, NetworkChannel.Channel_Game);
            else
                player.SendP2P(message, EP2PSend.k_EP2PSendReliable, NetworkChannel.Channel_Game);
        }
    }
}
