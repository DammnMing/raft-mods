using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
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
        private static MachineRegistry instance;

        private readonly List<Block_CookingStand> cookingStands = new List<Block_CookingStand>();
        private readonly List<CookingTable> cookingTables = new List<CookingTable>();
        private readonly List<Placeable_BiofuelExtractor> biofuelExtractors = new List<Placeable_BiofuelExtractor>();
        private readonly List<Placeable_RecyclerExtractor> recyclers = new List<Placeable_RecyclerExtractor>();
        private readonly List<CookingTable_Recipe_UI> recipeUis = new List<CookingTable_Recipe_UI>();

        private readonly Dictionary<uint, MachineEntry> byIndex = new Dictionary<uint, MachineEntry>();
        private readonly List<uint> staleKeys = new List<uint>();
        private bool initialScanned;

        public IReadOnlyList<Block_CookingStand> CookingStands { get { return cookingStands; } }
        public IReadOnlyList<CookingTable> CookingTables { get { return cookingTables; } }
        public IReadOnlyList<Placeable_BiofuelExtractor> BiofuelExtractors { get { return biofuelExtractors; } }
        public IReadOnlyList<Placeable_RecyclerExtractor> Recyclers { get { return recyclers; } }
        public IReadOnlyList<CookingTable_Recipe_UI> RecipeUis { get { return recipeUis; } }
        public IReadOnlyDictionary<uint, MachineEntry> AllMachines { get { return byIndex; } }

        public MachineRegistry()
        {
            instance = this;
        }

        public static void Patch(Harmony harmony)
        {
            if (harmony == null) return;

            TryPostfix(harmony, typeof(CookingStand), "Start", "PostfixCookingStand");
            TryPostfix(harmony, typeof(CookingStand), "OnDestroy", "PostfixCookingStandDestroy");
            TryPostfix(harmony, typeof(Block_CookingStand), "OnFinishedPlacement", "PostfixBlockStand");

            TryPostfix(harmony, typeof(CookingTable), "OnBlockPlaced", "PostfixCookingTable");
            TryPostfix(harmony, typeof(CookingTable), "Awake", "PostfixCookingTable");
            TryPostfix(harmony, typeof(CookingTable), "OnDestroy", "PostfixCookingTableDestroy");

            TryPostfix(harmony, typeof(Placeable_Extractor), "OnBlockPlaced", "PostfixExtractor");
            TryPostfix(harmony, typeof(Placeable_Extractor), "OnDestroy", "PostfixExtractorDestroy");

            TryPostfix(harmony, typeof(CookingTable_Recipe_UI), "Start", "PostfixRecipeUi");
            TryPostfix(harmony, typeof(CookingTable_Recipe_UI), "ShowRecipe", "PostfixRecipeUi");
        }

        private static void TryPostfix(Harmony harmony, Type t, string methodName, string postfixName)
        {
            MethodInfo m = AccessTools.Method(t, methodName);
            if (m != null)
                harmony.Patch(m, postfix: new HarmonyMethod(typeof(MachineRegistry), postfixName));
        }

        private static void PostfixCookingStand(CookingStand __instance)
        {
            if (instance != null && __instance != null && __instance.blockCookingStand != null)
                instance.RegisterStand(__instance.blockCookingStand, __instance);
        }

        private static void PostfixBlockStand(Block_CookingStand __instance)
        {
            if (instance != null && __instance != null)
                instance.RegisterStand(__instance, __instance.GetComponentInParent<CookingStand>());
        }

        private static void PostfixCookingStandDestroy(CookingStand __instance)
        {
            if (instance != null && __instance != null && __instance.ObjectIndex != 0)
                instance.byIndex.Remove(__instance.ObjectIndex);
        }

        private static void PostfixCookingTable(CookingTable __instance)
        {
            if (instance != null && __instance != null)
                instance.RegisterTable(__instance);
        }

        private static void PostfixCookingTableDestroy(CookingTable __instance)
        {
            if (instance != null && __instance != null && __instance.ObjectIndex != 0)
                instance.byIndex.Remove(__instance.ObjectIndex);
        }

        private static void PostfixExtractor(Placeable_Extractor __instance)
        {
            if (instance != null && __instance != null)
                instance.RegisterExtractor(__instance);
        }

        private static void PostfixExtractorDestroy(Placeable_Extractor __instance)
        {
            if (instance != null && __instance != null && __instance.ObjectIndex != 0)
                instance.byIndex.Remove(__instance.ObjectIndex);
        }

        private static void PostfixRecipeUi(CookingTable_Recipe_UI __instance)
        {
            if (instance != null && __instance != null)
                instance.RegisterRecipeUi(__instance);
        }

        public void Invalidate()
        {
            initialScanned = false;
        }

        public void Dispose()
        {
            Clear();
            if (instance == this) instance = null;
        }

        public void Clear()
        {
            cookingStands.Clear();
            cookingTables.Clear();
            biofuelExtractors.Clear();
            recyclers.Clear();
            recipeUis.Clear();
            byIndex.Clear();
            initialScanned = false;
        }

        public void ScanInitialWorld()
        {
            cookingStands.Clear();
            cookingTables.Clear();
            biofuelExtractors.Clear();
            recyclers.Clear();
            recipeUis.Clear();
            byIndex.Clear();
            initialScanned = true;

            Block_CookingStand[] stands = Object.FindObjectsOfType<Block_CookingStand>();
            for (int i = 0; i < stands.Length; i++)
            {
                if (stands[i] != null)
                    RegisterStand(stands[i], stands[i].GetComponentInParent<CookingStand>());
            }

            CookingTable[] tables = Object.FindObjectsOfType<CookingTable>();
            for (int i = 0; i < tables.Length; i++)
                RegisterTable(tables[i]);

            Placeable_BiofuelExtractor[] bios = Object.FindObjectsOfType<Placeable_BiofuelExtractor>();
            for (int i = 0; i < bios.Length; i++)
                RegisterExtractor(bios[i]);

            Placeable_RecyclerExtractor[] recs = Object.FindObjectsOfType<Placeable_RecyclerExtractor>();
            for (int i = 0; i < recs.Length; i++)
                RegisterExtractor(recs[i]);

            CookingTable_Recipe_UI[] uis = Object.FindObjectsOfType<CookingTable_Recipe_UI>();
            for (int i = 0; i < uis.Length; i++)
                RegisterRecipeUi(uis[i]);
        }

        public void RefreshIfDue(bool force)
        {
            if (force || !initialScanned)
            {
                ScanInitialWorld();
                return;
            }
            PruneNulls();
        }

        private void PruneNulls()
        {
            PruneList(cookingStands);
            PruneList(cookingTables);
            PruneList(biofuelExtractors);
            PruneList(recyclers);
            PruneList(recipeUis);

            staleKeys.Clear();
            foreach (KeyValuePair<uint, MachineEntry> kv in byIndex)
            {
                if (kv.Value.Component == null)
                    staleKeys.Add(kv.Key);
            }
            for (int i = 0; i < staleKeys.Count; i++)
                byIndex.Remove(staleKeys[i]);
        }

        private static void PruneList<T>(List<T> list) where T : Object
        {
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i] == null)
                    list.RemoveAt(i);
            }
        }

        private void RegisterStand(Block_CookingStand s, CookingStand net)
        {
            if (s == null || !s.hasBeenPlaced) return;
            if (s is Block_CookingStand_Purifier) return;
            if (net == null || net.ObjectIndex == 0) return;

            if (!cookingStands.Contains(s))
                cookingStands.Add(s);

            byIndex[net.ObjectIndex] = new MachineEntry
            {
                ObjectIndex = net.ObjectIndex,
                Kind = ClassifyStand(s),
                Component = s,
                StandNetwork = net,
                Transform = s.transform,
            };
        }

        private void RegisterTable(CookingTable t)
        {
            if (t == null || !t.hasBeenPlaced || t.ObjectIndex == 0) return;
            if (!cookingTables.Contains(t))
                cookingTables.Add(t);

            byIndex[t.ObjectIndex] = new MachineEntry
            {
                ObjectIndex = t.ObjectIndex,
                Kind = (t is CookingTable_Juicer) ? MachineKind.Juicer : MachineKind.CookingPot,
                Component = t,
                Transform = t.transform,
            };
        }

        private void RegisterExtractor(Placeable_Extractor e)
        {
            if (e == null || !e.hasBeenPlaced || e.ObjectIndex == 0) return;

            Placeable_BiofuelExtractor bio = e as Placeable_BiofuelExtractor;
            if (bio != null)
            {
                if (!biofuelExtractors.Contains(bio))
                    biofuelExtractors.Add(bio);

                byIndex[bio.ObjectIndex] = new MachineEntry
                {
                    ObjectIndex = bio.ObjectIndex,
                    Kind = MachineKind.BiofuelExtractor,
                    Component = bio,
                    Transform = bio.transform,
                };
                return;
            }

            Placeable_RecyclerExtractor rec = e as Placeable_RecyclerExtractor;
            if (rec != null)
            {
                if (!recyclers.Contains(rec))
                    recyclers.Add(rec);

                byIndex[rec.ObjectIndex] = new MachineEntry
                {
                    ObjectIndex = rec.ObjectIndex,
                    Kind = MachineKind.Recycler,
                    Component = rec,
                    Transform = rec.transform,
                };
            }
        }

        private void RegisterRecipeUi(CookingTable_Recipe_UI ui)
        {
            if (ui == null || ui.Recipe == null) return;
            if (!recipeUis.Contains(ui))
                recipeUis.Add(ui);
        }

        public bool TryGetMachine(uint objectIndex, out MachineEntry entry)
        {
            return byIndex.TryGetValue(objectIndex, out entry);
        }

        public static MachineKind ClassifyStand(Block_CookingStand stand)
        {
            if (stand == null) return MachineKind.Grill;
            string n = stand.name;
            bool hasSmelterName = !string.IsNullOrEmpty(n) && n.IndexOf("Smelter", StringComparison.OrdinalIgnoreCase) >= 0;
            bool hasElectricName = !string.IsNullOrEmpty(n) && n.IndexOf("Electric", StringComparison.OrdinalIgnoreCase) >= 0;

            if (stand is Block_CookingStand_Smelter || hasSmelterName)
                return hasElectricName ? MachineKind.ElectricSmelter : MachineKind.Smelter;

            if (stand is Block_CookingStand_Electric || hasElectricName)
                return MachineKind.ElectricGrill;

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
