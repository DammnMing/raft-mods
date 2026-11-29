using System;
using System.Collections.Generic;
using RaftAutomation.Core.Processors;
using UnityEngine;

namespace RaftAutomation.Core
{
    internal sealed class AutomationRunner
    {
        private readonly AutomationConfig config;
        private readonly WorldStateStore store;
        private readonly MachineRegistry registry;
        private readonly List<Storage_Small> chestBuffer = new List<Storage_Small>();

        private float nextRunTime;
        private float nextErrorLogTime;

        public AutomationRunner(AutomationConfig config, WorldStateStore store, MachineRegistry registry)
        {
            this.config = config;
            this.store = store;
            this.registry = registry;
        }

        public void ResetTimer()
        {
            nextRunTime = 0f;
        }

        public void Tick()
        {
            ChestHelper.TrackRemoteChests();

            if (!config.Enabled || !Raft_Network.IsHost || !ModMeta.IsInWorld())
                return;

            if (Time.unscaledTime < nextRunTime)
                return;

            nextRunTime = Time.unscaledTime + config.PollInterval;
            registry.RefreshIfDue(false);

            float radius = config.SearchRadius;

            // 1. 熔炉与烤炉（已排除净水器）
            IReadOnlyList<Block_CookingStand> stands = registry.CookingStands;
            for (int i = 0; i < stands.Count; i++)
            {
                Block_CookingStand stand = stands[i];
                if (stand == null) continue;
                CookingStand net = stand.GetComponentInParent<CookingStand>();
                if (net == null || net.ObjectIndex == 0) continue;

                MachineKind kind = MachineRegistry.ClassifyStand(stand);
                if (!MachineRegistry.IsMachineEnabled(kind, net.ObjectIndex, store))
                    continue;

                ChestHelper.GetCandidateChests(stand.transform.position, radius, chestBuffer);
                if (chestBuffer.Count > 0)
                {
                    try { SingleInputProcessor.Process(stand, net, config, chestBuffer); }
                    catch (Exception ex) { LogThrottled("SingleInput", ex); }
                }
            }

            // 2. 烹饪锅与榨汁机（必须已绑定配方且处于开启状态）
            IReadOnlyList<CookingTable> tables = registry.CookingTables;
            for (int i = 0; i < tables.Count; i++)
            {
                CookingTable table = tables[i];
                if (table == null || table.ObjectIndex == 0) continue;

                MachineKind kind = (table is CookingTable_Juicer) ? MachineKind.Juicer : MachineKind.CookingPot;
                if (!MachineRegistry.IsMachineEnabled(kind, table.ObjectIndex, store))
                    continue;

                int recipeIdx;
                if (!store.TryGetRecipeIndex(table.ObjectIndex, out recipeIdx) || recipeIdx < 0)
                    continue;

                SO_CookingTable_Recipe recipe = table.GetRecipeFromIndex(recipeIdx);
                if (recipe == null) continue;

                ChestHelper.GetCandidateChests(table.transform.position, radius, chestBuffer);
                if (chestBuffer.Count > 0)
                {
                    try { RecipeTableProcessor.Process(table, recipe, config, chestBuffer); }
                    catch (Exception ex) { LogThrottled("RecipeTable", ex); }
                }
            }

            // 3. 生物燃料精炼机
            IReadOnlyList<Placeable_BiofuelExtractor> bios = registry.BiofuelExtractors;
            for (int i = 0; i < bios.Count; i++)
            {
                Placeable_BiofuelExtractor bio = bios[i];
                if (bio == null || bio.ObjectIndex == 0) continue;
                if (!MachineRegistry.IsMachineEnabled(MachineKind.BiofuelExtractor, bio.ObjectIndex, store))
                    continue;

                ChestHelper.GetCandidateChests(bio.transform.position, radius, chestBuffer);
                if (chestBuffer.Count > 0)
                {
                    try { ExtractorProcessor.ProcessBiofuel(bio, config, chestBuffer); }
                    catch (Exception ex) { LogThrottled("Biofuel", ex); }
                }
            }

            // 4. 回收机（默认关闭，手动开启后运行）
            IReadOnlyList<Placeable_RecyclerExtractor> recyclers = registry.Recyclers;
            for (int i = 0; i < recyclers.Count; i++)
            {
                Placeable_RecyclerExtractor rec = recyclers[i];
                if (rec == null || rec.ObjectIndex == 0) continue;
                if (!MachineRegistry.IsMachineEnabled(MachineKind.Recycler, rec.ObjectIndex, store))
                    continue;

                ChestHelper.GetCandidateChests(rec.transform.position, radius, chestBuffer);
                if (chestBuffer.Count > 0)
                {
                    try { ExtractorProcessor.ProcessRecycler(rec, config, chestBuffer); }
                    catch (Exception ex) { LogThrottled("Recycler", ex); }
                }
            }
        }

        private void LogThrottled(string tag, Exception ex)
        {
            if (Time.unscaledTime < nextErrorLogTime) return;
            nextErrorLogTime = Time.unscaledTime + 10.0f;
            Debug.LogWarning("[" + ModMeta.Name + "] " + tag + " 处理异常: " + ex.Message);
        }
    }
}
