using System;
using System.Collections.Generic;
using UnityEngine;

namespace RaftAutomation.Core
{
    internal enum MachineStatusLevel
    {
        Ok = 0,
        Warn = 1,
        Error = 2,
        Off = 3,
    }

    internal struct MachineDiagnostic
    {
        public MachineStatusLevel Level;
        public string ShortStatus;
        public string Detail;
        public int BoundCount;
        public int InputChestCount;
        public int OutputChestCount;
        public string RecipeName;
        public bool IsEnabled;
    }

    internal static class MachineDiagnostics
    {
        private static readonly List<uint> boundIdScratch = new List<uint>(4);
        private static readonly List<Storage_Small> allBoundChestsScratch = new List<Storage_Small>(4);
        private static readonly List<Storage_Small> inputChestsScratch = new List<Storage_Small>(4);
        private static readonly List<Storage_Small> outputChestsScratch = new List<Storage_Small>(4);

        public static void Evaluate(
            MachineEntry entry,
            AutomationConfig config,
            WorldStateStore store,
            out MachineDiagnostic result)
        {
            result = new MachineDiagnostic();
            if (entry.Component == null || entry.ObjectIndex == 0 || config == null || store == null)
            {
                result.Level = MachineStatusLevel.Error;
                result.ShortStatus = "设备无效";
                result.Detail = "无法读取设备实例";
                return;
            }

            if (!config.Enabled)
            {
                result.Level = MachineStatusLevel.Off;
                result.ShortStatus = "总开关已关";
                result.Detail = "按 F7 在设置中开启木筏自动化";
                return;
            }

            bool isTable = (entry.Kind == MachineKind.CookingPot || entry.Kind == MachineKind.Juicer);
            bool manuallyOff;
            if (isTable)
            {
                bool ov;
                manuallyOff = store.TryGetOverride(entry.ObjectIndex, out ov) && !ov;
                result.IsEnabled = !manuallyOff;
            }
            else
            {
                result.IsEnabled = MachineRegistry.IsMachineEnabled(entry.Kind, entry.ObjectIndex, store);
                manuallyOff = !result.IsEnabled;
            }

            if (manuallyOff)
            {
                result.Level = MachineStatusLevel.Off;
                result.ShortStatus = "已关闭";
                result.Detail = "自动化已手动关闭（瞄准按热键开启）";
                return;
            }

            store.GetBoundChests(entry.ObjectIndex, boundIdScratch);
            result.BoundCount = boundIdScratch.Count;
            if (boundIdScratch.Count == 0)
            {
                result.Level = MachineStatusLevel.Error;
                result.ShortStatus = "未绑箱";
                result.Detail = "打开箱子点击右侧 🔗 按钮连线绑定";
                return;
            }

            ResolveBoundChestsIgnoreOpenState(boundIdScratch, store, allBoundChestsScratch, inputChestsScratch, outputChestsScratch);
            result.InputChestCount = inputChestsScratch.Count;
            result.OutputChestCount = outputChestsScratch.Count;

            if (inputChestsScratch.Count == 0 && outputChestsScratch.Count == 0)
            {
                result.Level = MachineStatusLevel.Warn;
                result.ShortStatus = "箱已停用";
                result.Detail = "已绑箱子均为「普通(停用)」，开箱切换为输入/输出";
                return;
            }

            if (isTable)
            {
                EvaluateCookingTable(entry, config, store, ref result);
                return;
            }

            if (entry.Kind == MachineKind.BiofuelExtractor || entry.Kind == MachineKind.Recycler)
            {
                EvaluateExtractor(entry, config, ref result);
                return;
            }

            EvaluateCookingStand(entry, config, ref result);
        }

        private static void EvaluateCookingStand(
            MachineEntry entry,
            AutomationConfig config,
            ref MachineDiagnostic result)
        {
            Block_CookingStand stand = entry.Component as Block_CookingStand;
            if (stand == null)
            {
                result.Level = MachineStatusLevel.Error;
                result.ShortStatus = "设备异常";
                result.Detail = "未找到烤炉/熔炉组件";
                return;
            }

            CookingSlot[] slots = stand.cookingSlots;
            bool hasComplete = false;
            bool hasCooking = false;
            bool hasEmpty = false;
            bool outputFull = false;

            if (slots != null)
            {
                for (int i = 0; i < slots.Length; i++)
                {
                    CookingSlot s = slots[i];
                    if (s == null) continue;
                    if (s.complete && s.CurrentItem != null)
                    {
                        hasComplete = true;
                        ItemInstance_Cookable cookable = s.CurrentItem.settings_cookable;
                        if (cookable != null && cookable.CookingResult != null && cookable.CookingResult.item != null
                            && outputChestsScratch.Count > 0)
                        {
                            int amt = cookable.CookingResult.amount > 0 ? cookable.CookingResult.amount : 1;
                            if (!AnyChestFits(outputChestsScratch, cookable.CookingResult.item, amt))
                                outputFull = true;
                        }
                    }
                    else if (s.CurrentItem != null)
                    {
                        hasCooking = true;
                    }
                    else
                    {
                        hasEmpty = true;
                    }
                }
            }

            if (hasComplete && outputChestsScratch.Count == 0)
            {
                result.Level = MachineStatusLevel.Warn;
                result.ShortStatus = "缺输出箱";
                result.Detail = "成品已做好，需绑定「输出」或「输入输出」箱回收";
                return;
            }

            if (hasComplete && outputFull)
            {
                result.Level = MachineStatusLevel.Warn;
                result.ShortStatus = "输出箱满";
                result.Detail = "绑定的输出箱没有空位存放成品";
                return;
            }

            bool needsFuel = stand.fuel != null && stand.fuel.fuelItem != null && stand.fuel.GetFuelCount() <= 0;
            bool hasFuelInChests = !needsFuel || (inputChestsScratch.Count > 0 && AnyChestHasItem(inputChestsScratch, stand.fuel.fuelItem, config.ReserveCount));

            if (hasCooking && needsFuel && !hasFuelInChests)
            {
                result.Level = MachineStatusLevel.Warn;
                result.ShortStatus = "缺木板";
                result.Detail = "机器内有原料，但绑定输入箱缺少木板燃料";
                return;
            }

            if (hasCooking)
            {
                result.Level = MachineStatusLevel.Ok;
                result.ShortStatus = "运行中";
                result.Detail = BuildChestLinkSummary(inputChestsScratch.Count, outputChestsScratch.Count, "正在自动烧制并监控回收");
                return;
            }

            if (inputChestsScratch.Count == 0)
            {
                result.Level = MachineStatusLevel.Warn;
                result.ShortStatus = "缺输入箱";
                result.Detail = "仅绑定了输出箱（只收不投），若需自动投料请设为双向";
                return;
            }

            if (hasEmpty && HasAnyCookableInput(stand, inputChestsScratch, config.ReserveCount))
            {
                if (needsFuel && !hasFuelInChests)
                {
                    result.Level = MachineStatusLevel.Warn;
                    result.ShortStatus = "缺木板";
                    result.Detail = "输入箱有原料，但缺少木板燃料";
                    return;
                }
                result.Level = MachineStatusLevel.Ok;
                result.ShortStatus = "就绪中";
                result.Detail = BuildChestLinkSummary(inputChestsScratch.Count, outputChestsScratch.Count, "即将自动投料");
                return;
            }

            result.Level = MachineStatusLevel.Ok;
            result.ShortStatus = "待机中";
            result.Detail = BuildChestLinkSummary(inputChestsScratch.Count, outputChestsScratch.Count, "输入箱暂无可投入原料（含保留数）");
        }

        private static void EvaluateCookingTable(
            MachineEntry entry,
            AutomationConfig config,
            WorldStateStore store,
            ref MachineDiagnostic result)
        {
            CookingTable table = entry.Component as CookingTable;
            if (table == null)
            {
                result.Level = MachineStatusLevel.Error;
                result.ShortStatus = "设备异常";
                result.Detail = "未找到烹饪锅/榨汁机组件";
                return;
            }

            int recipeIdx;
            SO_CookingTable_Recipe boundRecipe = null;
            if (store.TryGetRecipeIndex(entry.ObjectIndex, out recipeIdx) && recipeIdx >= 0)
                boundRecipe = table.GetRecipeFromIndex(recipeIdx);

            if (boundRecipe != null && boundRecipe.Result != null && boundRecipe.Result.settings_Inventory != null)
                result.RecipeName = boundRecipe.Result.settings_Inventory.DisplayName;

            if (table.Portions > 0 && table.CurrentRecipe != null && table.CurrentRecipe.Result != null)
            {
                if (outputChestsScratch.Count == 0)
                {
                    result.Level = MachineStatusLevel.Warn;
                    result.ShortStatus = "缺输出箱";
                    result.Detail = "成品已煮好，需绑定「输出/输入输出」箱盛出";
                    return;
                }

                if (!AnyChestFits(outputChestsScratch, table.CurrentRecipe.Result, 1))
                {
                    result.Level = MachineStatusLevel.Warn;
                    result.ShortStatus = "输出箱满";
                    result.Detail = "输出箱已满，无法盛出成品";
                    return;
                }

                if (table.pickupFoodItem != null)
                {
                    bool hasVessel = AnyChestHasItem(inputChestsScratch, table.pickupFoodItem, config.ReserveCount)
                        || AnyChestHasItem(outputChestsScratch, table.pickupFoodItem, config.ReserveCount);
                    if (!hasVessel)
                    {
                        string vName = table.pickupFoodItem.settings_Inventory != null
                            ? table.pickupFoodItem.settings_Inventory.DisplayName
                            : "空碗/玻璃杯";
                        result.Level = MachineStatusLevel.Warn;
                        result.ShortStatus = "缺容器";
                        result.Detail = "成品已熟，绑定箱内缺少「" + vName + "」";
                        return;
                    }
                }
            }

            if (table.IsCooking())
            {
                CookingTable_Pot pot = table as CookingTable_Pot;
                if (pot != null && pot.Fuel != null && pot.Fuel.fuelItem != null && pot.Fuel.GetFuelCount() <= 0)
                {
                    if (!AnyChestHasItem(inputChestsScratch, pot.Fuel.fuelItem, config.ReserveCount))
                    {
                        result.Level = MachineStatusLevel.Warn;
                        result.ShortStatus = "缺木板";
                        result.Detail = "正在烹饪但缺少木板燃料";
                        return;
                    }
                }

                result.Level = MachineStatusLevel.Ok;
                result.ShortStatus = "烹饪中";
                result.Detail = !string.IsNullOrEmpty(result.RecipeName)
                    ? ("自动制作：" + result.RecipeName)
                    : BuildChestLinkSummary(inputChestsScratch.Count, outputChestsScratch.Count, "烹饪中，熟后自动盛出");
                return;
            }

            if (boundRecipe == null)
            {
                result.Level = MachineStatusLevel.Ok;
                result.ShortStatus = "自动盛出";
                result.Detail = "未绑配方纸（瞄准配方纸按热键全自动），熟后自动盛出";
                return;
            }

            if (inputChestsScratch.Count == 0)
            {
                result.Level = MachineStatusLevel.Warn;
                result.ShortStatus = "缺输入箱";
                result.Detail = "已绑配方「" + result.RecipeName + "」，但缺少输入箱供料";
                return;
            }

            if (HasRecipeIngredients(table, boundRecipe, inputChestsScratch, config.ReserveCount))
            {
                result.Level = MachineStatusLevel.Ok;
                result.ShortStatus = "就绪中";
                result.Detail = "配方「" + result.RecipeName + "」材料充足，即将自动下锅";
            }
            else
            {
                result.Level = MachineStatusLevel.Warn;
                result.ShortStatus = "缺配方料";
                result.Detail = "配方「" + result.RecipeName + "」输入箱材料不足（含保留数）";
            }
        }

        private static void EvaluateExtractor(
            MachineEntry entry,
            AutomationConfig config,
            ref MachineDiagnostic result)
        {
            Placeable_Extractor ext = entry.Component as Placeable_Extractor;
            if (ext == null)
            {
                result.Level = MachineStatusLevel.Error;
                result.ShortStatus = "设备异常";
                result.Detail = "未找到精炼/回收机组件";
                return;
            }

            if (ext.CanHarvestOutputtedFuel() && ext.itemTypeOnHarvest != null)
            {
                if (outputChestsScratch.Count == 0)
                {
                    result.Level = MachineStatusLevel.Warn;
                    result.ShortStatus = "缺输出箱";
                    result.Detail = "已有成品可收获，请绑定输出箱";
                    return;
                }
                int amt = ext.HarvestAmount();
                if (amt > 0 && !AnyChestFits(outputChestsScratch, ext.itemTypeOnHarvest, amt))
                {
                    result.Level = MachineStatusLevel.Warn;
                    result.ShortStatus = "输出箱满";
                    result.Detail = "绑定的输出箱没有空位存放成品";
                    return;
                }
            }

            bool processing = ext.processingTank != null && ext.processingTank.CurrentTankAmount > 0.001f;
            if (processing)
            {
                result.Level = MachineStatusLevel.Ok;
                result.ShortStatus = "运行中";
                result.Detail = BuildChestLinkSummary(inputChestsScratch.Count, outputChestsScratch.Count, "正在加工并自动补充/收获");
                return;
            }

            if (inputChestsScratch.Count == 0)
            {
                result.Level = MachineStatusLevel.Warn;
                result.ShortStatus = "缺输入箱";
                result.Detail = "未绑定输入箱，无法自动补充原料";
                return;
            }

            result.Level = MachineStatusLevel.Ok;
            result.ShortStatus = "待机中";
            result.Detail = BuildChestLinkSummary(inputChestsScratch.Count, outputChestsScratch.Count, "自动监测原料与成品中");
        }

        public static void EvaluateChest(
            Storage_Small chest,
            WorldStateStore store,
            MachineRegistry registry,
            out ChestRole role,
            out int boundMachineCount,
            List<string> summaryParts)
        {
            role = ChestRole.None;
            boundMachineCount = 0;
            if (summaryParts != null) summaryParts.Clear();
            if (chest == null || chest.ObjectIndex == 0 || store == null) return;

            role = store.GetChestRole(chest.ObjectIndex);
            store.CollectMachinesBoundToChest(chest.ObjectIndex, boundIdScratch);
            boundMachineCount = boundIdScratch.Count;

            if (summaryParts == null || registry == null || boundIdScratch.Count == 0)
                return;

            Dictionary<string, int> counts = new Dictionary<string, int>();
            for (int i = 0; i < boundIdScratch.Count; i++)
            {
                MachineEntry m;
                if (!registry.TryGetMachine(boundIdScratch[i], out m)) continue;
                string name = MachineRegistry.GetDisplayName(m.Kind);
                int cur;
                counts.TryGetValue(name, out cur);
                counts[name] = cur + 1;
            }

            foreach (KeyValuePair<string, int> kv in counts)
                summaryParts.Add(kv.Key + " ×" + kv.Value);
        }

        private static void ResolveBoundChestsIgnoreOpenState(
            List<uint> ids,
            WorldStateStore store,
            List<Storage_Small> allOut,
            List<Storage_Small> inputOut,
            List<Storage_Small> outputOut)
        {
            allOut.Clear();
            inputOut.Clear();
            outputOut.Clear();
            List<Storage_Small> all = StorageManager.allStorages;
            if (all == null) return;

            for (int i = 0; i < ids.Count; i++)
            {
                uint cid = ids[i];
                ChestRole role = store.GetChestRole(cid);
                Storage_Small found = null;
                for (int j = 0; j < all.Count; j++)
                {
                    Storage_Small c = all[j];
                    if (c != null && c.ObjectIndex == cid)
                    {
                        found = c;
                        break;
                    }
                }
                if (found == null) continue;
                allOut.Add(found);
                if (role == ChestRole.Input || role == ChestRole.InputOutput)
                    inputOut.Add(found);
                if (role == ChestRole.Output || role == ChestRole.InputOutput)
                    outputOut.Add(found);
            }
        }

        private static bool AnyChestFits(List<Storage_Small> chests, Item_Base item, int amount)
        {
            for (int i = 0; i < chests.Count; i++)
            {
                if (chests[i] != null && ChestHelper.CanFit(chests[i].GetInventoryReference(), item, amount))
                    return true;
            }
            return false;
        }

        private static bool AnyChestHasItem(List<Storage_Small> chests, Item_Base item, int reserve)
        {
            if (item == null) return false;
            for (int i = 0; i < chests.Count; i++)
            {
                Storage_Small c = chests[i];
                if (c == null) continue;
                Inventory inv = c.GetInventoryReference();
                if (inv != null && ChestHelper.CountItem(inv, item.UniqueName) - 1 >= reserve)
                    return true;
            }
            return false;
        }

        private static bool HasAnyCookableInput(Block_CookingStand stand, List<Storage_Small> chests, int reserve)
        {
            for (int i = 0; i < chests.Count; i++)
            {
                Item_Base found = ChestHelper.FindFirstMatchingItemInSlotOrder(
                    chests[i],
                    reserve,
                    item =>
                    {
                        CookingSlot[] matched = stand.GetCookingSlotsForItem(item);
                        return matched != null && matched.Length > 0;
                    },
                    null);
                if (found != null)
                    return true;
            }
            return false;
        }

        private static bool HasRecipeIngredients(CookingTable table, SO_CookingTable_Recipe recipe, List<Storage_Small> chests, int reserve)
        {
            if (recipe == null || recipe.recipeCost == null) return false;
            for (int c = 0; c < recipe.recipeCost.Length; c++)
            {
                CostMultiple cost = recipe.recipeCost[c];
                if (cost == null || cost.amount <= 0) continue;
                bool anyMatch = false;
                for (int ci = 0; ci < chests.Count; ci++)
                {
                    Item_Base found = ChestHelper.FindFirstMatchingItemInSlotOrder(
                        chests[ci],
                        reserve,
                        item => cost.ContainsItem(item),
                        null);
                    if (found != null)
                    {
                        anyMatch = true;
                        break;
                    }
                }
                if (!anyMatch) return false;
            }
            return true;
        }

        private static string BuildChestLinkSummary(int inCount, int outCount, string suffix)
        {
            return "入×" + inCount + " · 出×" + outCount + " | " + suffix;
        }
    }
}
