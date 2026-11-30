using System.Collections.Generic;
using Steamworks;
using UnityEngine;

namespace RaftAutomation.Core.Processors
{
    internal static class ExtractorProcessor
    {
        private static Dictionary<string, int> fuelValueByItemName;

        private static void EnsureFuelValueCache()
        {
            if (fuelValueByItemName != null) return;
            fuelValueByItemName = new Dictionary<string, int>();

            SO_FuelValue[] all = Resources.FindObjectsOfTypeAll<SO_FuelValue>();
            if (all == null) return;

            for (int i = 0; i < all.Length; i++)
            {
                SO_FuelValue fv = all[i];
                if (fv == null || fv.itemType == null || fv.fuelValueOfType <= 0)
                    continue;

                if (!fuelValueByItemName.ContainsKey(fv.itemType.UniqueName))
                    fuelValueByItemName[fv.itemType.UniqueName] = fv.fuelValueOfType;
            }
        }

        public static void ClearCache()
        {
            fuelValueByItemName = null;
        }

        public static void ProcessBiofuel(
            Placeable_BiofuelExtractor bio,
            AutomationConfig config,
            List<Storage_Small> inputChests,
            List<Storage_Small> outputChests)
        {
            if (bio == null) return;

            if (outputChests != null && outputChests.Count > 0)
                TryHarvest(bio, outputChests);
            if (inputChests != null && inputChests.Count > 0)
            {
                TryFeedTank(bio.honeyTank, config, inputChests);
                TryFeedTank(bio.processingTank, config, inputChests);
            }
        }

        public static void ProcessRecycler(
            Placeable_RecyclerExtractor recycler,
            AutomationConfig config,
            List<Storage_Small> inputChests,
            List<Storage_Small> outputChests)
        {
            if (recycler == null) return;

            if (outputChests != null && outputChests.Count > 0)
                TryHarvest(recycler, outputChests);
            if (inputChests != null && inputChests.Count > 0)
                TryFeedTank(recycler.processingTank, config, inputChests);
        }

        private static void TryHarvest(
            Placeable_Extractor extractor,
            List<Storage_Small> outputChests)
        {
            if (!extractor.CanHarvestOutputtedFuel() || extractor.itemTypeOnHarvest == null)
                return;

            int harvestAmt = extractor.HarvestAmount();
            if (harvestAmt <= 0) return;

            if (!ChestHelper.TryAddToOutputChests(outputChests, extractor.itemTypeOnHarvest, harvestAmt))
                return;

            Network_Player hostPlayer = extractor.network != null ? extractor.network.GetLocalPlayer() : null;
            if (extractor.outputTank != null)
            {
                extractor.outputTank.SetTankAmount(0f);
                extractor.outputTank.SendTankSetValueMessage(hostPlayer);
            }
            if (extractor.fillContainer_processedResourceTank != null)
                extractor.fillContainer_processedResourceTank.SetNormalizedValue(0f, false);
        }

        private static void TryFeedTank(
            Tank tank,
            AutomationConfig config,
            List<Storage_Small> inputChests)
        {
            if (tank == null || tank.IsFull || inputChests == null || inputChests.Count == 0) return;
            EnsureFuelValueCache();

            List<Item_Base> acceptable = tank.acceptableTypes;
            if (acceptable == null || acceptable.Count == 0)
                return;

            int guard = 0;

            while (!tank.IsFull && guard < 16)
            {
                guard++;
                Storage_Small sourceChest = null;
                Item_Base chosenItem = null;
                int fuelValue = 0;

                for (int c = 0; c < inputChests.Count; c++)
                {
                    Storage_Small cand = inputChests[c];
                    Item_Base found = ChestHelper.FindFirstMatchingItemInSlotOrder(
                        cand,
                        config.ReserveCount,
                        item => IsAcceptableForTank(item, acceptable, tank.defaultFuelToAdd, out fuelValue),
                        null);

                    if (found != null)
                    {
                        sourceChest = cand;
                        chosenItem = found;
                        IsAcceptableForTank(found, acceptable, tank.defaultFuelToAdd, out fuelValue);
                        break;
                    }
                }

                if (sourceChest == null || chosenItem == null || fuelValue <= 0)
                    break;

                if (!ChestHelper.TryTakeItem(sourceChest, chosenItem, 1, config.ReserveCount))
                    break;

                tank.SetTankAmount(tank.CurrentTankAmount + fuelValue);
                Raft_Network net = ComponentManager<Raft_Network>.Value;
                Network_Player hostPlayer = net != null ? net.GetLocalPlayer() : null;
                tank.SendTankSetValueMessage(hostPlayer);
            }
        }

        private static bool IsAcceptableForTank(
            Item_Base item,
            List<Item_Base> acceptable,
            Item_Base defaultFuelItem,
            out int value)
        {
            value = 0;
            if (item == null) return false;

            bool inList = false;
            for (int i = 0; i < acceptable.Count; i++)
            {
                Item_Base a = acceptable[i];
                if (a != null && a.UniqueIndex == item.UniqueIndex)
                {
                    inList = true;
                    break;
                }
            }
            if (!inList && defaultFuelItem != null && defaultFuelItem.UniqueIndex == item.UniqueIndex)
                inList = true;

            if (!inList) return false;

            if (fuelValueByItemName != null && fuelValueByItemName.TryGetValue(item.UniqueName, out value))
                return value > 0;

            value = 1;
            return true;
        }
    }
}
