using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using RaftQoL.Core;
using RaftQoL.Ui;
using UnityEngine;

namespace RaftQoL.Features.Storage
{
    // INV-2: one key moves items from the player's inventory into every nearby chest that already holds that item.
    // Host only for now, like CraftFromChests: the host changes closed chests and pushes the vanilla close snapshot.
    public sealed class QuickDeposit : Feature
    {
        public override string Id => "QuickDeposit";
        public override string Module => "Storage";
        public override string Name => "Quick deposit";
        public override string Description => "A key moves your items into nearby chests that already hold the same item.";
        public override Authority Authority => Authority.Local;
        public override bool InVanillaPlus => true;

        private ConfigEntry<KeyboardShortcut> key;
        private ConfigEntry<float> radius;
        private ConfigEntry<bool> includeHotbar;
        private ConfigEntry<bool> showToast;

        protected override void BindSettings()
        {
            key = Bind("Key", new KeyboardShortcut(KeyCode.G), "Deposits into nearby chests.");
            radius = Bind("Range", 20f, "Chests within this distance (metres) are used.", new AcceptableValueRange<float>(5f, 100f));
            includeHotbar = Bind("Include hotbar", false, "Also deposit items from the hotbar.");
            showToast = Bind("Show summary", true, "Show how many items went into how many chests.");
        }

        public override void Update()
        {
            NearbyChests.Track();
            if (!Game.Pressed(key)) return;
            Deposit();
        }

        public override void OnWorldUnloaded() => NearbyChests.Forget();

        internal void Deposit()
        {
            // Deposited hotbar stacks must not be refilled from the backpack (SmartInventory).
            Items.SmartInventory.Suppressed++;
            try { DepositNow(); }
            finally { Items.SmartInventory.Suppressed--; }
        }

        private void DepositNow()
        {
            var inventory = Game.LocalPlayer.Inventory;
            // Everything after the hotbar (the first hotslotCount slots, as in Hotbar.ContainsSlot), plus the hotbar if
            // asked. Equipment is not in allSlots.
            var sources = inventory.allSlots.Skip(includeHotbar.Value ? 0 : inventory.hotslotCount).ToList();
            int moved = 0, chests = 0;
            foreach (var chest in NearbyChests.Around(radius.Value))
            {
                var chestInventory = chest.GetInventoryReference();
                var held = new HashSet<int>(chestInventory.allSlots.Where(s => !s.IsEmpty && Movable(s)).Select(s => s.itemInstance.UniqueIndex));
                if (held.Count == 0) continue;
                int before = moved;
                foreach (var slot in sources)
                {
                    if (slot.IsEmpty || !Movable(slot) || !held.Contains(slot.itemInstance.UniqueIndex)) continue;
                    var item = slot.itemInstance;
                    if (item.BaseItemMaxUses <= 1)
                    {
                        int amount = item.Amount;
                        int left = chestInventory.AddItem(item.UniqueName, amount);
                        if (amount - left <= 0) continue;
                        slot.RemoveItem(amount - left);
                        moved += amount - left;
                    }
                    else
                    {
                        var copy = item.Clone();
                        int beforeAmt = copy.Amount;
                        chestInventory.AddItem(copy, false);
                        int movedHere = beforeAmt - copy.Amount;
                        if (movedHere <= 0) continue;
                        if (copy.Amount <= 0) slot.SetItem((ItemInstance)null);
                        else
                        {
                            item.Amount = copy.Amount;
                            slot.RefreshComponents();
                        }
                        moved += movedHere;
                    }
                }
                if (moved == before) continue;
                chests++;
                NearbyChests.Push(chest);
            }
            NearbyChests.InvalidateCache();
            if (moved > 0) inventory.hotbar.ReselectCurrentSlot();
            if (showToast.Value)
                Toast.Show(moved > 0
                    ? Locale.F("toast.deposit.done", "Deposited {0} items into {1} {2}", moved, chests, chests == 1 ? "chest" : "chests")
                    : Locale.T("toast.deposit.none", "Nothing to deposit nearby"));
        }

        // Plain stackable resources and durable foods (watermelon, pineapple, cooked dishes), preserving uses;
        // tools, weapons, wearable equipment, water bottles/cups and batteries stay protected.
        private static bool Movable(Slot slot)
        {
            if (slot == null || slot.IsEmpty || slot.slotType == SlotType.Equipment) return false;
            var item = slot.itemInstance;
            if (item == null || item.baseItem == null) return false;
            if (item.settings_Inventory.Stackable && item.BaseItemMaxUses <= 1) return true;
            return IsDepositableFood(item);
        }

        private static bool IsDepositableFood(ItemInstance item)
        {
            if (item.BaseItemMaxUses <= 1) return false;
            if (item.settings_equipment != null && item.settings_equipment.EquipType != EquipSlotType.None) return false;
            string uname = item.UniqueName;
            if (!string.IsNullOrEmpty(uname) &&
                (uname.IndexOf("Battery", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 uname.IndexOf("Bottle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 uname.IndexOf("Canteen", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 uname.IndexOf("Cup", StringComparison.OrdinalIgnoreCase) >= 0))
                return false;

            var eat = item.settings_consumeable;
            return eat != null && eat.FoodType == FoodType.Food;
        }
    }
}
