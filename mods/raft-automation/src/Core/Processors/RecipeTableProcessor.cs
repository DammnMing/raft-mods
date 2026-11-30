using System.Collections.Generic;
using Steamworks;
using UnityEngine;

namespace RaftAutomation.Core.Processors
{
    internal static class RecipeTableProcessor
    {
        private static readonly Dictionary<string, int> plannedWithdrawals = new Dictionary<string, int>();
        private static readonly List<Item_Base> pendingIngredients = new List<Item_Base>();
        private static readonly List<Storage_Small> pendingSources = new List<Storage_Small>();
        private static readonly List<Item_Base> currentInPot = new List<Item_Base>();

        public static void Process(
            CookingTable table,
            SO_CookingTable_Recipe boundRecipe,
            AutomationConfig config,
            List<Storage_Small> inputChests,
            List<Storage_Small> outputChests)
        {
            if (table == null)
                return;

            bool hasInput = inputChests != null && inputChests.Count > 0;
            bool hasOutput = outputChests != null && outputChests.Count > 0;
            if (!hasInput && !hasOutput)
                return;

            Raft_Network network = table.network;
            uint netIndex = table.ObjectIndex;
            Network_Player hostPlayer = network != null ? network.GetLocalPlayer() : null;
            Network_UserId hostId = hostPlayer != null ? hostPlayer.steamID : default(Network_UserId);

            // 1. 若有做好的成品，从绑定输入箱（或绑定的输出箱）拿空碗/空杯盛出并放回绑定输出箱
            int collectGuard = 0;
            while (hasOutput && table.Portions > 0 && table.CurrentRecipe != null && table.CurrentRecipe.Result != null && collectGuard < 16)
            {
                collectGuard++;
                Item_Base resultItem = table.CurrentRecipe.Result;
                Item_Base vessel = table.pickupFoodItem;

                Storage_Small destChest = FindChestThatFits(outputChests, resultItem, 1);
                if (destChest == null)
                    break;

                if (vessel != null)
                {
                    int takenVessel = hasInput
                        ? ChestHelper.TryTakeFromChests(inputChests, vessel, 1, config.ReserveCount)
                        : 0;
                    if (takenVessel <= 0)
                        takenVessel = ChestHelper.TryTakeFromChests(outputChests, vessel, 1, config.ReserveCount);
                    if (takenVessel <= 0)
                        break;
                }

                ChestHelper.TryAddItem(destChest, resultItem, 1);
                if (table.finishedPortions > 0)
                    table.finishedPortions--;
                if (table.finishedPortions == 0)
                {
                    table.CurrentRecipe = null;
                    if (table.finishedModel != null) table.finishedModel.SetActive(false);
                    if (table.gooModel != null) table.gooModel.SetActive(false);
                }

                if (network != null && netIndex != 0)
                {
                    Message_NetworkBehaviour_ID_SteamID msg = new Message_NetworkBehaviour_ID_SteamID(
                        Messages.CookingPot_PickupFood,
                        network.NetworkIDManager,
                        netIndex,
                        hostId);
                    network.RPC(msg, Target.Other, EP2PSend.k_EP2PSendReliable, NetworkChannel.Channel_Game);
                }
            }

            if (!hasInput)
                return;

            // 2. 烹饪锅若正在烹饪，按需补木板（榨汁机电池忽略）
            CookingTable_Pot pot = table as CookingTable_Pot;
            if (table.IsCooking())
            {
                if (pot != null && pot.Fuel != null)
                    TryRefillPotFuel(pot, config, inputChests);
                return;
            }

            // 未绑定配方纸时只负责自动盛出与补柴，不自动投料
            if (boundRecipe == null)
                return;

            // 还有成品没收完时不下新料
            if (table.Portions > 0)
                return;

            // 3. 若空锅/未满锅，先校验是否能一次性凑齐绑定配方所需全部剩余材料
            if (!TryPlanRemainingIngredients(table, boundRecipe, config, inputChests))
                return;

            // 4. 全部凑齐后依次扣除并投入槽位
            CookingTable_Slot[] tableSlots = table.Slots;
            if (tableSlots == null) return;

            int planIdx = 0;
            for (int i = 0; i < tableSlots.Length && planIdx < pendingIngredients.Count; i++)
            {
                CookingTable_Slot slot = tableSlots[i];
                if (slot == null || slot.HasItem) continue;

                Item_Base itemToInsert = pendingIngredients[planIdx];
                Storage_Small srcChest = pendingSources[planIdx];
                planIdx++;

                if (!ChestHelper.TryTakeItem(srcChest, itemToInsert, 1, config.ReserveCount))
                    return;

                ItemInstance inst = new ItemInstance(itemToInsert, 1, itemToInsert.MaxUses, string.Empty);
                slot.InsertItem(null, inst);

                if (network != null && netIndex != 0)
                {
                    Message_CookingPot_Slot msg = new Message_CookingPot_Slot(
                        Messages.CookingPot_Insert,
                        network.NetworkIDManager,
                        netIndex,
                        hostId,
                        slot.Index,
                        inst);
                    network.RPC(msg, Target.Other, EP2PSend.k_EP2PSendReliable, NetworkChannel.Channel_Game);
                }
            }

            // 5. 若为烹饪锅，开火前先按需添木板燃料
            if (pot != null && pot.Fuel != null)
                TryRefillPotFuel(pot, config, inputChests);

            // 6. 自动点火启动烹饪
            if (table.CanStartCooking())
            {
                if (table.StartCooking(boundRecipe) && network != null && netIndex != 0)
                {
                    Message_CookingPot_Recipe msg = new Message_CookingPot_Recipe(
                        Messages.CookingPot_Start,
                        network.NetworkIDManager,
                        netIndex,
                        (int)boundRecipe.RecipeIndex);
                    network.RPC(msg, Target.Other, EP2PSend.k_EP2PSendReliable, NetworkChannel.Channel_Game);
                }
            }
        }

        private static bool TryPlanRemainingIngredients(
            CookingTable table,
            SO_CookingTable_Recipe recipe,
            AutomationConfig config,
            List<Storage_Small> chests)
        {
            plannedWithdrawals.Clear();
            pendingIngredients.Clear();
            pendingSources.Clear();
            currentInPot.Clear();

            CookingTable_Slot[] tableSlots = table.Slots;
            if (tableSlots == null || recipe.recipeCost == null)
                return false;

            int emptySlotCount = 0;
            for (int i = 0; i < tableSlots.Length; i++)
            {
                CookingTable_Slot s = tableSlots[i];
                if (s == null) continue;
                if (s.HasItem && s.currentItem != null && s.currentItem.baseItem != null)
                    currentInPot.Add(s.currentItem.baseItem);
                else if (!s.HasItem)
                    emptySlotCount++;
            }

            for (int c = 0; c < recipe.recipeCost.Length; c++)
            {
                CostMultiple cost = recipe.recipeCost[c];
                if (cost == null || cost.items == null || cost.amount <= 0)
                    continue;

                int needed = cost.amount;
                for (int k = currentInPot.Count - 1; k >= 0 && needed > 0; k--)
                {
                    if (cost.ContainsItem(currentInPot[k]))
                    {
                        currentInPot.RemoveAt(k);
                        needed--;
                    }
                }

                for (int n = 0; n < needed; n++)
                {
                    if (pendingIngredients.Count >= emptySlotCount)
                        return false;

                    Storage_Small chosenChest = null;
                    Item_Base chosenItem = null;

                    for (int ci = 0; ci < chests.Count; ci++)
                    {
                        Storage_Small cand = chests[ci];
                        Item_Base found = ChestHelper.FindFirstMatchingItemInSlotOrder(
                            cand,
                            config.ReserveCount,
                            item => cost.ContainsItem(item),
                            plannedWithdrawals);

                        if (found != null)
                        {
                            chosenChest = cand;
                            chosenItem = found;
                            break;
                        }
                    }

                    if (chosenChest == null || chosenItem == null)
                        return false;

                    int prev;
                    plannedWithdrawals.TryGetValue(chosenItem.UniqueName, out prev);
                    plannedWithdrawals[chosenItem.UniqueName] = prev + 1;
                    pendingIngredients.Add(chosenItem);
                    pendingSources.Add(chosenChest);
                }
            }

            return true;
        }

        private static void TryRefillPotFuel(CookingTable_Pot pot, AutomationConfig config, List<Storage_Small> chests)
        {
            Fuel fuel = pot.Fuel;
            if (fuel == null || fuel.fuelItem == null) return;

            int needed = SingleInputProcessor.ComputeFuelToAdd(fuel, config.GetFuelMode());
            if (needed <= 0) return;

            int taken = ChestHelper.TryTakeFromChests(chests, fuel.fuelItem, needed, config.ReserveCount);
            if (taken <= 0) return;

            fuel.AddFuel(taken);

            if (pot.network != null && pot.ObjectIndex != 0)
            {
                Network_Player hostPlayer = pot.network.GetLocalPlayer();
                Network_UserId hostId = hostPlayer != null ? hostPlayer.steamID : default(Network_UserId);
                Message_Fuel msg = new Message_Fuel(
                    Messages.Fuel_Increment,
                    pot.network.NetworkIDManager,
                    pot.ObjectIndex,
                    hostId,
                    taken);
                pot.network.RPC(msg, Target.Other, EP2PSend.k_EP2PSendReliable, NetworkChannel.Channel_Game);
            }
        }

        private static Storage_Small FindChestThatFits(
            List<Storage_Small> chests,
            Item_Base item,
            int amount)
        {
            for (int i = 0; i < chests.Count; i++)
            {
                Storage_Small c = chests[i];
                if (c != null && ChestHelper.CanFit(c.GetInventoryReference(), item, amount))
                    return c;
            }
            return null;
        }
    }
}
