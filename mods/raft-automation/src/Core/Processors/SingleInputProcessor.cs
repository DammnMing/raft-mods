using System.Collections.Generic;
using Steamworks;
using UnityEngine;

namespace RaftAutomation.Core.Processors
{
    internal static class SingleInputProcessor
    {
        public static void Process(
            Block_CookingStand stand,
            CookingStand standNet,
            AutomationConfig config,
            List<Storage_Small> inputChests,
            List<Storage_Small> outputChests)
        {
            if (stand == null || standNet == null)
                return;

            bool hasInput = inputChests != null && inputChests.Count > 0;
            bool hasOutput = outputChests != null && outputChests.Count > 0;
            if (!hasInput && !hasOutput)
                return;

            Raft_Network network = standNet.network;
            Network_Player hostPlayer = network != null ? network.GetLocalPlayer() : null;
            Network_UserId hostId = hostPlayer != null ? hostPlayer.steamID : default(Network_UserId);

            // 1. 优先回收已完成的成品到绑定输出箱
            CookingSlot[] slots = stand.cookingSlots;
            if (hasOutput && slots != null)
            {
                for (int i = 0; i < slots.Length; i++)
                {
                    CookingSlot slot = slots[i];
                    if (slot == null || !slot.complete || slot.CurrentItem == null)
                        continue;

                    ItemInstance_Cookable cookable = slot.CurrentItem.settings_cookable;
                    if (cookable == null || cookable.CookingResult == null || cookable.CookingResult.item == null)
                        continue;

                    Item_Base resultItem = cookable.CookingResult.item;
                    int resultAmount = cookable.CookingResult.amount > 0 ? cookable.CookingResult.amount : 1;

                    if (!ChestHelper.TryAddToOutputChests(outputChests, resultItem, resultAmount))
                        continue;

                    slot.ResetSlot();
                    if (network != null)
                    {
                        Message_CookingStand_Collect msg = new Message_CookingStand_Collect(
                            Messages.CookingStand_CollectItem,
                            network.NetworkIDManager,
                            hostId,
                            stand,
                            slot);
                        network.RPC(msg, Target.Other, EP2PSend.k_EP2PSendReliable, NetworkChannel.Channel_Game);
                    }
                }
            }

            if (!hasInput)
                return;

            // 2. 按绑定输入箱格子顺序自动放入原料
            int insertGuard = 0;
            while (stand.GetEmptyCookingSlot() != null && insertGuard < 16)
            {
                insertGuard++;
                Storage_Small sourceChest = null;
                Item_Base rawItem = null;

                for (int c = 0; c < inputChests.Count; c++)
                {
                    Storage_Small cand = inputChests[c];
                    Item_Base found = ChestHelper.FindFirstMatchingItemInSlotOrder(
                        cand,
                        config.ReserveCount,
                        item =>
                        {
                            CookingSlot[] matched = stand.GetCookingSlotsForItem(item);
                            return matched != null && matched.Length > 0;
                        },
                        null);

                    if (found != null)
                    {
                        sourceChest = cand;
                        rawItem = found;
                        break;
                    }
                }

                if (sourceChest == null || rawItem == null)
                    break;

                CookingSlot[] targetSlots = stand.GetCookingSlotsForItem(rawItem);
                if (targetSlots == null || targetSlots.Length == 0 || targetSlots[0] == null)
                    break;

                if (!ChestHelper.TryTakeItem(sourceChest, rawItem, 1, config.ReserveCount))
                    break;

                targetSlots[0].StartCooking(rawItem, targetSlots);
                if (network != null)
                {
                    Message_CookingStand_Insert msg = new Message_CookingStand_Insert(
                        Messages.CookingStand_InsertItem,
                        network.NetworkIDManager,
                        hostId,
                        stand,
                        rawItem,
                        targetSlots);
                    network.RPC(msg, Target.Other, EP2PSend.k_EP2PSendReliable, NetworkChannel.Channel_Game);
                }
            }

            // 3. 按需从绑定输入箱补充木板燃料（仅非电动设备，电池忽略）
            if (stand.fuel != null && stand.fuel.fuelItem != null && stand.RawItemIsOnSlot())
            {
                int needed = ComputeFuelToAdd(stand.fuel, config.GetFuelMode());
                if (needed > 0)
                {
                    int taken = ChestHelper.TryTakeFromChests(inputChests, stand.fuel.fuelItem, needed, config.ReserveCount);
                    if (taken > 0)
                    {
                        stand.fuel.AddFuel(taken);
                        if (network != null)
                        {
                            Message_CookingStand_IncrementFuel msg = new Message_CookingStand_IncrementFuel(
                                Messages.CookingStand_IncrementFuel,
                                network.NetworkIDManager,
                                hostId,
                                stand,
                                taken);
                            network.RPC(msg, Target.Other, EP2PSend.k_EP2PSendReliable, NetworkChannel.Channel_Game);
                        }
                    }
                }
            }
        }

        public static int ComputeFuelToAdd(Fuel fuel, FuelRefillMode mode)
        {
            if (fuel == null || fuel.HasMaxFuel())
                return 0;

            int count = fuel.GetFuelCount();
            int max = fuel.MaxFuel;
            if (mode == FuelRefillMode.AddOneBelowThree)
                return count < 3 ? 1 : 0;

            // 默认：剩 <= 1 时一次补满，避免无谓消耗与频繁轮询
            return count <= 1 ? (max - count) : 0;
        }
    }
}
