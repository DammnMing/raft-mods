using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RaftAutomation.Core
{
    internal enum MachineKind
    {
        None = 0,
        Smelter = 1,
        ElectricSmelter = 2,
        Grill = 3,
        ElectricGrill = 4,
        CookingPot = 5,
        Juicer = 6,
        BiofuelExtractor = 7,
        Recycler = 8,
    }

    internal struct MachineEntry
    {
        public uint ObjectIndex;
        public MachineKind Kind;
        public MonoBehaviour Component;
        public CookingStand StandNetwork;
        public Transform Transform;
    }

    internal sealed class ChestAssociationSummary
    {
        public readonly Dictionary<string, int> PrimaryCounts = new Dictionary<string, int>();
        public readonly Dictionary<string, int> SupplyCounts = new Dictionary<string, int>();

        public bool HasAny { get { return PrimaryCounts.Count > 0 || SupplyCounts.Count > 0; } }

        public void Clear()
        {
            PrimaryCounts.Clear();
            SupplyCounts.Clear();
        }
    }

    internal sealed class MachineRegistry
    {
        private readonly List<Block_CookingStand> cookingStands = new List<Block_CookingStand>();
        private readonly List<CookingTable> cookingTables = new List<CookingTable>();
        private readonly List<Placeable_BiofuelExtractor> biofuelExtractors = new List<Placeable_BiofuelExtractor>();
        private readonly List<Placeable_RecyclerExtractor> recyclers = new List<Placeable_RecyclerExtractor>();
        private readonly List<CookingTable_Recipe_UI> recipeUis = new List<CookingTable_Recipe_UI>();

        private readonly Dictionary<uint, MachineEntry> byIndex = new Dictionary<uint, MachineEntry>();
        private float nextRefreshTime;

        public IReadOnlyList<Block_CookingStand> CookingStands { get { return cookingStands; } }
        public IReadOnlyList<CookingTable> CookingTables { get { return cookingTables; } }
        public IReadOnlyList<Placeable_BiofuelExtractor> BiofuelExtractors { get { return biofuelExtractors; } }
        public IReadOnlyList<Placeable_RecyclerExtractor> Recyclers { get { return recyclers; } }
        public IReadOnlyList<CookingTable_Recipe_UI> RecipeUis { get { return recipeUis; } }

        public void Invalidate()
        {
            nextRefreshTime = 0f;
        }

        public void Clear()
        {
            cookingStands.Clear();
            cookingTables.Clear();
            biofuelExtractors.Clear();
            recyclers.Clear();
            recipeUis.Clear();
            byIndex.Clear();
            nextRefreshTime = 0f;
        }

        public void RefreshIfDue(bool force)
        {
            if (!force && Time.unscaledTime < nextRefreshTime)
                return;
            nextRefreshTime = Time.unscaledTime + 3.0f;

            cookingStands.Clear();
            cookingTables.Clear();
            biofuelExtractors.Clear();
            recyclers.Clear();
            recipeUis.Clear();
            byIndex.Clear();

            Block_CookingStand[] stands = Object.FindObjectsOfType<Block_CookingStand>();
            for (int i = 0; i < stands.Length; i++)
            {
                Block_CookingStand s = stands[i];
                if (s == null || !s.hasBeenPlaced) continue;
                if (s is Block_CookingStand_Purifier) continue;
                CookingStand net = s.GetComponentInParent<CookingStand>();
                if (net == null || net.ObjectIndex == 0) continue;

                cookingStands.Add(s);
                MachineKind kind = ClassifyStand(s);
                byIndex[net.ObjectIndex] = new MachineEntry
                {
                    ObjectIndex = net.ObjectIndex,
                    Kind = kind,
                    Component = s,
                    StandNetwork = net,
                    Transform = s.transform,
                };
            }

            CookingTable[] tables = Object.FindObjectsOfType<CookingTable>();
            for (int i = 0; i < tables.Length; i++)
            {
                CookingTable t = tables[i];
                if (t == null || !t.hasBeenPlaced || t.ObjectIndex == 0) continue;
                cookingTables.Add(t);
                MachineKind kind = (t is CookingTable_Juicer) ? MachineKind.Juicer : MachineKind.CookingPot;
                byIndex[t.ObjectIndex] = new MachineEntry
                {
                    ObjectIndex = t.ObjectIndex,
                    Kind = kind,
                    Component = t,
                    Transform = t.transform,
                };
            }

            Placeable_BiofuelExtractor[] bios = Object.FindObjectsOfType<Placeable_BiofuelExtractor>();
            for (int i = 0; i < bios.Length; i++)
            {
                Placeable_BiofuelExtractor b = bios[i];
                if (b == null || !b.hasBeenPlaced || b.ObjectIndex == 0) continue;
                biofuelExtractors.Add(b);
                byIndex[b.ObjectIndex] = new MachineEntry
                {
                    ObjectIndex = b.ObjectIndex,
                    Kind = MachineKind.BiofuelExtractor,
                    Component = b,
                    Transform = b.transform,
                };
            }

            Placeable_RecyclerExtractor[] recs = Object.FindObjectsOfType<Placeable_RecyclerExtractor>();
            for (int i = 0; i < recs.Length; i++)
            {
                Placeable_RecyclerExtractor r = recs[i];
                if (r == null || !r.hasBeenPlaced || r.ObjectIndex == 0) continue;
                recyclers.Add(r);
                byIndex[r.ObjectIndex] = new MachineEntry
                {
                    ObjectIndex = r.ObjectIndex,
                    Kind = MachineKind.Recycler,
                    Component = r,
                    Transform = r.transform,
                };
            }

            CookingTable_Recipe_UI[] uis = Object.FindObjectsOfType<CookingTable_Recipe_UI>();
            for (int i = 0; i < uis.Length; i++)
            {
                if (uis[i] != null && uis[i].Recipe != null)
                    recipeUis.Add(uis[i]);
            }
        }

        public bool TryGetMachine(uint objectIndex, out MachineEntry entry)
        {
            return byIndex.TryGetValue(objectIndex, out entry);
        }

        public static MachineKind ClassifyStand(Block_CookingStand stand)
        {
            if (stand is Block_CookingStand_Electric)
                return MachineKind.ElectricGrill;
            if (stand is Block_CookingStand_Smelter)
            {
                string n = stand.name;
                if (!string.IsNullOrEmpty(n) && n.IndexOf("Electric", StringComparison.OrdinalIgnoreCase) >= 0)
                    return MachineKind.ElectricSmelter;
                return MachineKind.Smelter;
            }
            return MachineKind.Grill;
        }

        public static bool GetDefaultEnabled(MachineKind kind)
        {
            switch (kind)
            {
                case MachineKind.Smelter:
                case MachineKind.ElectricSmelter:
                case MachineKind.Grill:
                case MachineKind.ElectricGrill:
                case MachineKind.BiofuelExtractor:
                    return true;
                default:
                    return false;
            }
        }

        public static string GetDisplayName(MachineKind kind)
        {
            switch (kind)
            {
                case MachineKind.Smelter: return "熔炉";
                case MachineKind.ElectricSmelter: return "电动熔炉";
                case MachineKind.Grill: return "烤炉";
                case MachineKind.ElectricGrill: return "电动烤炉";
                case MachineKind.CookingPot: return "烹饪锅";
                case MachineKind.Juicer: return "榨汁机";
                case MachineKind.BiofuelExtractor: return "生物燃料精炼机";
                case MachineKind.Recycler: return "回收机";
                default: return "机器";
            }
        }

        public static bool IsMachineEnabled(MachineKind kind, uint objectIndex, WorldStateStore store)
        {
            if (kind == MachineKind.CookingPot || kind == MachineKind.Juicer)
            {
                int r;
                if (!store.TryGetRecipeIndex(objectIndex, out r) || r < 0)
                    return false;
                bool ov;
                if (store.TryGetOverride(objectIndex, out ov))
                    return ov;
                return true;
            }

            bool enabled;
            if (store.TryGetOverride(objectIndex, out enabled))
                return enabled;
            return GetDefaultEnabled(kind);
        }

        public CookingTable FindNearestTableForRecipe(CookingTable_Recipe_UI ui, float maxDist)
        {
            if (ui == null || ui.Recipe == null) return null;
            RefreshIfDue(false);

            CookingTable parentTable = ui.GetComponentInParent<CookingTable>();
            if (parentTable != null && parentTable.cookingType == ui.Recipe.recipeType)
                return parentTable;

            Vector3 pos = ui.transform.position;
            float bestSqr = maxDist * maxDist;
            CookingTable best = null;
            for (int i = 0; i < cookingTables.Count; i++)
            {
                CookingTable t = cookingTables[i];
                if (t == null || t.cookingType != ui.Recipe.recipeType) continue;
                float sqr = (t.transform.position - pos).sqrMagnitude;
                if (sqr <= bestSqr)
                {
                    bestSqr = sqr;
                    best = t;
                }
            }
            return best;
        }

        public void CollectChestAssociations(Storage_Small chest, AutomationConfig config, WorldStateStore store, ChestAssociationSummary summary)
        {
            summary.Clear();
            if (chest == null || !config.Enabled) return;
            RefreshIfDue(false);

            List<Storage_Small> candidates = new List<Storage_Small>();
            float radius = config.SearchRadius;

            foreach (KeyValuePair<uint, MachineEntry> kv in byIndex)
            {
                MachineEntry m = kv.Value;
                if (m.Transform == null) continue;
                if (!IsMachineEnabled(m.Kind, m.ObjectIndex, store)) continue;

                ChestHelper.GetCandidateChests(m.Transform.position, radius, candidates);
                if (candidates.Count == 0) continue;

                bool isPrimary = false;
                if (candidates[0] == chest)
                {
                    isPrimary = true;
                }
                else if (config.AllowPrimaryChestFallback)
                {
                    for (int i = 1; i < candidates.Count; i++)
                    {
                        if (candidates[i] == chest) { isPrimary = true; break; }
                    }
                }

                string label = GetDisplayName(m.Kind);
                if (isPrimary)
                {
                    int c;
                    summary.PrimaryCounts.TryGetValue(label, out c);
                    summary.PrimaryCounts[label] = c + 1;
                }
                else if (HasSecondarySupply(m.Kind))
                {
                    for (int i = 1; i < candidates.Count; i++)
                    {
                        if (candidates[i] == chest)
                        {
                            int c;
                            summary.SupplyCounts.TryGetValue(label, out c);
                            summary.SupplyCounts[label] = c + 1;
                            break;
                        }
                    }
                }
            }
        }

        private static bool HasSecondarySupply(MachineKind kind)
        {
            return kind == MachineKind.Smelter
                || kind == MachineKind.Grill
                || kind == MachineKind.CookingPot
                || kind == MachineKind.Juicer;
        }
    }
}
