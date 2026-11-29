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

            foreach (KeyValuePair<uint, MachineEntry> kv in registry.AllMachines)
            {
                MachineEntry entry = kv.Value;
                if (entry.Component == null || entry.Transform == null)
                    continue;

                if (!MachineRegistry.IsMachineEnabled(entry.Kind, entry.ObjectIndex, store))
                    continue;

                if (entry.Kind == MachineKind.CookingPot || entry.Kind == MachineKind.Juicer)
                {
                    CookingTable table = entry.Component as CookingTable;
                    if (table == null) continue;
                    int recipeIdx;
                    if (!store.TryGetRecipeIndex(entry.ObjectIndex, out recipeIdx) || recipeIdx < 0)
                        continue;
                    SO_CookingTable_Recipe recipe = table.GetRecipeFromIndex(recipeIdx);
                    if (recipe == null) continue;

                    ChestHelper.GetCandidateChests(entry.Transform.position, radius, chestBuffer);
                    if (chestBuffer.Count > 0)
                    {
                        try { RecipeTableProcessor.Process(table, recipe, config, chestBuffer); }
                        catch (Exception ex) { LogThrottled("RecipeTable", ex); }
                    }
                }
                else if (entry.Kind == MachineKind.BiofuelExtractor)
                {
                    Placeable_BiofuelExtractor bio = entry.Component as Placeable_BiofuelExtractor;
                    if (bio == null) continue;
                    ChestHelper.GetCandidateChests(entry.Transform.position, radius, chestBuffer);
                    if (chestBuffer.Count > 0)
                    {
                        try { ExtractorProcessor.ProcessBiofuel(bio, config, chestBuffer); }
                        catch (Exception ex) { LogThrottled("Biofuel", ex); }
                    }
                }
                else if (entry.Kind == MachineKind.Recycler)
                {
                    Placeable_RecyclerExtractor rec = entry.Component as Placeable_RecyclerExtractor;
                    if (rec == null) continue;
                    ChestHelper.GetCandidateChests(entry.Transform.position, radius, chestBuffer);
                    if (chestBuffer.Count > 0)
                    {
                        try { ExtractorProcessor.ProcessRecycler(rec, config, chestBuffer); }
                        catch (Exception ex) { LogThrottled("Recycler", ex); }
                    }
                }
                else
                {
                    Block_CookingStand stand = entry.Component as Block_CookingStand;
                    if (stand == null || entry.StandNetwork == null) continue;
                    ChestHelper.GetCandidateChests(entry.Transform.position, radius, chestBuffer);
                    if (chestBuffer.Count > 0)
                    {
                        try { SingleInputProcessor.Process(stand, entry.StandNetwork, config, chestBuffer); }
                        catch (Exception ex) { LogThrottled("SingleInput", ex); }
                    }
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
