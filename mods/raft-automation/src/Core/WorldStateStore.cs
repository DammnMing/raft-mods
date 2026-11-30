using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace RaftAutomation.Core
{
    internal enum ChestRole : byte
    {
        None = 0,
        Input = 1,
        Output = 2,
        InputOutput = 3,
    }

    internal enum BindingOpResult
    {
        Bound = 0,
        Unbound = 1,
        MachineFull = 2,
    }

    [Serializable]
    internal sealed class MachineOverrideEntry
    {
        public uint ObjectIndex;
        public bool Enabled;
    }

    [Serializable]
    internal sealed class RecipeBindingEntry
    {
        public uint TableObjectIndex;
        public int RecipeIndex;
    }

    [Serializable]
    internal sealed class ChestRoleEntry
    {
        public uint ChestObjectIndex;
        public int Role;
    }

    [Serializable]
    internal sealed class MachineBindingEntry
    {
        public uint MachineObjectIndex;
        public List<uint> ChestObjectIndices = new List<uint>();
    }

    [Serializable]
    internal sealed class EntityAnchorEntry
    {
        public uint ObjectIndex;
        public int Kind; // 0 = Chest, 1..8 = MachineKind
        public float LocalX;
        public float LocalY;
        public float LocalZ;
    }

    [Serializable]
    internal sealed class WorldStateData
    {
        public int SchemaVersion = 2;
        public List<MachineOverrideEntry> MachineOverrides = new List<MachineOverrideEntry>();
        public List<RecipeBindingEntry> RecipeBindings = new List<RecipeBindingEntry>();
        public List<ChestRoleEntry> ChestRoles = new List<ChestRoleEntry>();
        public List<MachineBindingEntry> MachineBindings = new List<MachineBindingEntry>();
        public List<EntityAnchorEntry> EntityAnchors = new List<EntityAnchorEntry>();
    }

    internal sealed class WorldStateStore
    {
        public const int MaxBoundChestsPerMachine = 2;
        private const float AnchorMatchMaxDistSqr = 0.35f * 0.35f;

        private static WorldStateStore instance;
        private static MachineRegistry boundRegistry;

        private readonly Dictionary<uint, bool> machineOverrides = new Dictionary<uint, bool>();
        private readonly Dictionary<uint, int> recipeBindings = new Dictionary<uint, int>();
        private readonly Dictionary<uint, ChestRole> chestRoles = new Dictionary<uint, ChestRole>();
        private readonly Dictionary<uint, List<uint>> machineBindings = new Dictionary<uint, List<uint>>();
        private readonly Dictionary<uint, EntityAnchorEntry> entityAnchors = new Dictionary<uint, EntityAnchorEntry>();

        private string currentWorldKey = "";
        private bool worldLoadedValid;
        private bool dirty;
        private float nextFlushTime;

        public string LoadedWorldKey { get { return currentWorldKey; } }
        public bool IsWorldStateValid { get { return worldLoadedValid; } }
        public string LastSavedTimeText { get; private set; }
        public int LastRecoveredByAnchorCount { get; private set; }
        public int MachineOverrideCount { get { return machineOverrides.Count; } }
        public int RecipeBindingCount { get { return recipeBindings.Count; } }
        public int ChestRoleCount { get { return chestRoles.Count; } }
        public int MachineBindingCount { get { return machineBindings.Count; } }
        public bool HasBackupFile
        {
            get
            {
                if (string.IsNullOrEmpty(currentWorldKey)) return false;
                return File.Exists(GetWorldPath(currentWorldKey) + ".bak");
            }
        }

        public IReadOnlyDictionary<uint, bool> MachineOverrides { get { return machineOverrides; } }
        public IReadOnlyDictionary<uint, int> RecipeBindings { get { return recipeBindings; } }

        public WorldStateStore()
        {
            instance = this;
            LastSavedTimeText = "尚未保存";
        }

        public static void AttachRegistry(MachineRegistry registry)
        {
            boundRegistry = registry;
        }

        public static void Patch(Harmony harmony)
        {
            if (harmony == null) return;
            MethodInfo saveGame = AccessTools.Method(typeof(SaveAndLoad), "SaveGame", new Type[] { typeof(bool) });
            if (saveGame != null)
            {
                harmony.Patch(saveGame, postfix: new HarmonyMethod(typeof(WorldStateStore), "PostfixSaveGame"));
            }
        }

        private static void PostfixSaveGame()
        {
            if (instance == null || !Raft_Network.IsHost || !instance.worldLoadedValid)
                return;
            if (boundRegistry != null)
                instance.RefreshAnchorsFromScene(boundRegistry);
            instance.FlushNow(true);
        }

        public bool TryGetOverride(uint objectIndex, out bool enabled)
        {
            return machineOverrides.TryGetValue(objectIndex, out enabled);
        }

        public bool TryGetRecipeIndex(uint tableObjectIndex, out int recipeIndex)
        {
            return recipeBindings.TryGetValue(tableObjectIndex, out recipeIndex);
        }

        public ChestRole GetChestRole(uint chestObjectIndex)
        {
            ChestRole role;
            return chestRoles.TryGetValue(chestObjectIndex, out role) ? role : ChestRole.None;
        }

        public void SetChestRole(uint chestObjectIndex, ChestRole role)
        {
            if (chestObjectIndex == 0) return;
            if (role == ChestRole.None)
                chestRoles.Remove(chestObjectIndex);
            else
                chestRoles[chestObjectIndex] = role;
            MarkDirty();
        }

        public void GetBoundChests(uint machineObjectIndex, List<uint> results)
        {
            results.Clear();
            List<uint> list;
            if (machineBindings.TryGetValue(machineObjectIndex, out list) && list != null)
            {
                for (int i = 0; i < list.Count; i++)
                    results.Add(list[i]);
            }
        }

        public int GetBoundChestCount(uint machineObjectIndex)
        {
            List<uint> list;
            return machineBindings.TryGetValue(machineObjectIndex, out list) && list != null ? list.Count : 0;
        }

        public bool IsBound(uint machineObjectIndex, uint chestObjectIndex)
        {
            List<uint> list;
            return machineBindings.TryGetValue(machineObjectIndex, out list) && list != null && list.Contains(chestObjectIndex);
        }

        public void CollectMachinesBoundToChest(uint chestObjectIndex, List<uint> results)
        {
            results.Clear();
            if (chestObjectIndex == 0) return;
            foreach (KeyValuePair<uint, List<uint>> kv in machineBindings)
            {
                if (kv.Value != null && kv.Value.Contains(chestObjectIndex))
                    results.Add(kv.Key);
            }
        }

        public bool HasAnyBoundMachine(uint chestObjectIndex)
        {
            if (chestObjectIndex == 0) return false;
            foreach (KeyValuePair<uint, List<uint>> kv in machineBindings)
            {
                if (kv.Value != null && kv.Value.Contains(chestObjectIndex))
                    return true;
            }
            return false;
        }

        public BindingOpResult ToggleBinding(uint machineObjectIndex, uint chestObjectIndex, out bool autoActivated)
        {
            autoActivated = false;
            if (machineObjectIndex == 0 || chestObjectIndex == 0)
                return BindingOpResult.MachineFull;

            List<uint> list;
            if (!machineBindings.TryGetValue(machineObjectIndex, out list) || list == null)
            {
                list = new List<uint>(MaxBoundChestsPerMachine);
                machineBindings[machineObjectIndex] = list;
            }

            if (list.Remove(chestObjectIndex))
            {
                if (list.Count == 0)
                    machineBindings.Remove(machineObjectIndex);
                MarkDirty();
                return BindingOpResult.Unbound;
            }

            if (list.Count >= MaxBoundChestsPerMachine)
                return BindingOpResult.MachineFull;

            list.Add(chestObjectIndex);
            if (GetChestRole(chestObjectIndex) == ChestRole.None)
            {
                chestRoles[chestObjectIndex] = ChestRole.InputOutput;
                autoActivated = true;
            }
            MarkDirty();
            return BindingOpResult.Bound;
        }

        public void UnbindAllForChest(uint chestObjectIndex)
        {
            if (chestObjectIndex == 0) return;
            List<uint> emptyMachines = null;
            bool changed = false;

            foreach (KeyValuePair<uint, List<uint>> kv in machineBindings)
            {
                if (kv.Value != null && kv.Value.Remove(chestObjectIndex))
                {
                    changed = true;
                    if (kv.Value.Count == 0)
                    {
                        if (emptyMachines == null) emptyMachines = new List<uint>();
                        emptyMachines.Add(kv.Key);
                    }
                }
            }

            if (emptyMachines != null)
            {
                for (int i = 0; i < emptyMachines.Count; i++)
                    machineBindings.Remove(emptyMachines[i]);
            }

            if (changed)
                MarkDirty();
        }

        public void UnbindAllForMachine(uint machineObjectIndex)
        {
            if (machineObjectIndex == 0) return;
            if (machineBindings.Remove(machineObjectIndex))
                MarkDirty();
        }

        public void SetOverride(uint objectIndex, bool enabled, bool isDefaultValue)
        {
            if (objectIndex == 0) return;
            if (isDefaultValue)
                machineOverrides.Remove(objectIndex);
            else
                machineOverrides[objectIndex] = enabled;
            MarkDirty();
        }

        public void SetRecipeBinding(uint tableObjectIndex, int recipeIndex)
        {
            if (tableObjectIndex == 0) return;
            if (recipeIndex < 0)
                recipeBindings.Remove(tableObjectIndex);
            else
                recipeBindings[tableObjectIndex] = recipeIndex;
            MarkDirty();
        }

        public void ApplySnapshot(
            List<MachineOverrideEntry> overrides,
            List<RecipeBindingEntry> bindings,
            List<ChestRoleEntry> roles,
            List<MachineBindingEntry> mBindings,
            bool markDirty,
            List<EntityAnchorEntry> anchors = null)
        {
            machineOverrides.Clear();
            if (overrides != null)
            {
                for (int i = 0; i < overrides.Count; i++)
                {
                    MachineOverrideEntry e = overrides[i];
                    if (e != null && e.ObjectIndex != 0)
                        machineOverrides[e.ObjectIndex] = e.Enabled;
                }
            }

            recipeBindings.Clear();
            if (bindings != null)
            {
                for (int i = 0; i < bindings.Count; i++)
                {
                    RecipeBindingEntry b = bindings[i];
                    if (b != null && b.TableObjectIndex != 0 && b.RecipeIndex >= 0)
                        recipeBindings[b.TableObjectIndex] = b.RecipeIndex;
                }
            }

            chestRoles.Clear();
            if (roles != null)
            {
                for (int i = 0; i < roles.Count; i++)
                {
                    ChestRoleEntry r = roles[i];
                    if (r != null && r.ChestObjectIndex != 0 && r.Role >= (int)ChestRole.Input && r.Role <= (int)ChestRole.InputOutput)
                        chestRoles[r.ChestObjectIndex] = (ChestRole)r.Role;
                }
            }

            machineBindings.Clear();
            if (mBindings != null)
            {
                for (int i = 0; i < mBindings.Count; i++)
                {
                    MachineBindingEntry mb = mBindings[i];
                    if (mb == null || mb.MachineObjectIndex == 0 || mb.ChestObjectIndices == null) continue;
                    List<uint> list = new List<uint>(MaxBoundChestsPerMachine);
                    for (int j = 0; j < mb.ChestObjectIndices.Count && list.Count < MaxBoundChestsPerMachine; j++)
                    {
                        uint cid = mb.ChestObjectIndices[j];
                        if (cid != 0 && !list.Contains(cid))
                            list.Add(cid);
                    }
                    if (list.Count > 0)
                        machineBindings[mb.MachineObjectIndex] = list;
                }
            }

            if (anchors != null)
            {
                entityAnchors.Clear();
                for (int i = 0; i < anchors.Count; i++)
                {
                    EntityAnchorEntry a = anchors[i];
                    if (a != null && a.ObjectIndex != 0)
                        entityAnchors[a.ObjectIndex] = a;
                }
            }

            if (markDirty)
                MarkDirty();
        }

        public void ExportSnapshot(
            List<MachineOverrideEntry> overrides,
            List<RecipeBindingEntry> bindings,
            List<ChestRoleEntry> roles,
            List<MachineBindingEntry> mBindings,
            List<EntityAnchorEntry> anchors = null)
        {
            overrides.Clear();
            foreach (KeyValuePair<uint, bool> kv in machineOverrides)
                overrides.Add(new MachineOverrideEntry { ObjectIndex = kv.Key, Enabled = kv.Value });

            bindings.Clear();
            foreach (KeyValuePair<uint, int> kv in recipeBindings)
                bindings.Add(new RecipeBindingEntry { TableObjectIndex = kv.Key, RecipeIndex = kv.Value });

            roles.Clear();
            foreach (KeyValuePair<uint, ChestRole> kv in chestRoles)
            {
                if (kv.Value != ChestRole.None)
                    roles.Add(new ChestRoleEntry { ChestObjectIndex = kv.Key, Role = (int)kv.Value });
            }

            mBindings.Clear();
            foreach (KeyValuePair<uint, List<uint>> kv in machineBindings)
            {
                if (kv.Value == null || kv.Value.Count == 0) continue;
                MachineBindingEntry entry = new MachineBindingEntry { MachineObjectIndex = kv.Key };
                for (int i = 0; i < kv.Value.Count; i++)
                    entry.ChestObjectIndices.Add(kv.Value[i]);
                mBindings.Add(entry);
            }

            if (anchors != null)
            {
                anchors.Clear();
                foreach (KeyValuePair<uint, EntityAnchorEntry> kv in entityAnchors)
                {
                    if (kv.Value != null && kv.Value.ObjectIndex != 0)
                        anchors.Add(kv.Value);
                }
            }
        }

        public void LoadForCurrentWorld()
        {
            machineOverrides.Clear();
            recipeBindings.Clear();
            chestRoles.Clear();
            machineBindings.Clear();
            entityAnchors.Clear();
            dirty = false;
            LastRecoveredByAnchorCount = 0;
            worldLoadedValid = false;
            currentWorldKey = ResolveWorldKey();

            if (!Raft_Network.IsHost || string.IsNullOrEmpty(currentWorldKey) || currentWorldKey == "default")
                return;

            string path = GetWorldPath(currentWorldKey);
            string bakPath = path + ".bak";

            WorldStateData loaded = TryReadWorldFile(path);
            bool recoveredFromBak = false;
            if (loaded == null && File.Exists(bakPath))
            {
                loaded = TryReadWorldFile(bakPath);
                if (loaded != null)
                {
                    recoveredFromBak = true;
                    Debug.LogWarning("[" + ModMeta.Name + "] 主世界存档缺失或损坏，已自动从 .bak 备份恢复：" + currentWorldKey);
                }
            }

            worldLoadedValid = true;
            if (loaded != null)
            {
                ApplySnapshot(
                    loaded.MachineOverrides,
                    loaded.RecipeBindings,
                    loaded.ChestRoles,
                    loaded.MachineBindings,
                    recoveredFromBak,
                    loaded.EntityAnchors);
                if (File.Exists(path))
                    LastSavedTimeText = File.GetLastWriteTime(path).ToString("HH:mm:ss");
            }
        }

        public void ReconcileWithScene(MachineRegistry registry)
        {
            if (registry == null || !Raft_Network.IsHost || !worldLoadedValid)
                return;

            Raft raft = ComponentManager<Raft>.Value;
            Transform raftTr = raft != null ? raft.transform : null;

            // 1. 建立当前场景中已存在设备与箱子的索引
            Dictionary<uint, MachineEntry> liveMachines = new Dictionary<uint, MachineEntry>(registry.AllMachines.Count);
            foreach (KeyValuePair<uint, MachineEntry> kv in registry.AllMachines)
            {
                if (kv.Key != 0 && kv.Value.Transform != null)
                    liveMachines[kv.Key] = kv.Value;
            }

            Dictionary<uint, Storage_Small> liveChests = new Dictionary<uint, Storage_Small>();
            List<Storage_Small> allStorages = StorageManager.allStorages;
            if (allStorages != null)
            {
                for (int i = 0; i < allStorages.Count; i++)
                {
                    Storage_Small c = allStorages[i];
                    if (c == null || c.ObjectIndex == 0) continue;
                    Inventory inv = c.GetInventoryReference();
                    if (inv == null || inv is Inventory_Trashcan) continue;
                    liveChests[c.ObjectIndex] = c;
                }
            }

            // 2. 收集需要校验/迁移的旧 ID
            HashSet<uint> referencedIds = new HashSet<uint>();
            foreach (uint k in machineOverrides.Keys) referencedIds.Add(k);
            foreach (uint k in recipeBindings.Keys) referencedIds.Add(k);
            foreach (uint k in chestRoles.Keys) referencedIds.Add(k);
            foreach (KeyValuePair<uint, List<uint>> kv in machineBindings)
            {
                referencedIds.Add(kv.Key);
                if (kv.Value != null)
                {
                    for (int i = 0; i < kv.Value.Count; i++)
                        referencedIds.Add(kv.Value[i]);
                }
            }

            HashSet<uint> claimedLiveIds = new HashSet<uint>();
            foreach (uint id in referencedIds)
            {
                if (liveMachines.ContainsKey(id) || liveChests.ContainsKey(id))
                    claimedLiveIds.Add(id);
            }

            Dictionary<uint, uint> remap = null;
            int recovered = 0;

            foreach (uint oldId in referencedIds)
            {
                if (liveMachines.ContainsKey(oldId) || liveChests.ContainsKey(oldId))
                    continue;

                EntityAnchorEntry anchor;
                if (!entityAnchors.TryGetValue(oldId, out anchor) || anchor == null)
                    continue;

                Vector3 targetLocal = new Vector3(anchor.LocalX, anchor.LocalY, anchor.LocalZ);
                uint bestNewId = 0;
                float bestDistSqr = AnchorMatchMaxDistSqr;

                if (anchor.Kind == 0)
                {
                    foreach (KeyValuePair<uint, Storage_Small> kv in liveChests)
                    {
                        if (claimedLiveIds.Contains(kv.Key)) continue;
                        Vector3 lp = ToRaftLocal(raftTr, kv.Value.transform.position);
                        float d2 = (lp - targetLocal).sqrMagnitude;
                        if (d2 <= bestDistSqr)
                        {
                            bestDistSqr = d2;
                            bestNewId = kv.Key;
                        }
                    }
                }
                else
                {
                    foreach (KeyValuePair<uint, MachineEntry> kv in liveMachines)
                    {
                        if (claimedLiveIds.Contains(kv.Key)) continue;
                        if ((int)kv.Value.Kind != anchor.Kind) continue;
                        Vector3 lp = ToRaftLocal(raftTr, kv.Value.Transform.position);
                        float d2 = (lp - targetLocal).sqrMagnitude;
                        if (d2 <= bestDistSqr)
                        {
                            bestDistSqr = d2;
                            bestNewId = kv.Key;
                        }
                    }
                }

                if (bestNewId != 0)
                {
                    if (remap == null) remap = new Dictionary<uint, uint>();
                    remap[oldId] = bestNewId;
                    claimedLiveIds.Add(bestNewId);
                    recovered++;
                }
            }

            if (remap != null && remap.Count > 0)
            {
                ApplyIdRemap(remap);
                LastRecoveredByAnchorCount += recovered;
                MarkDirty();
                Debug.Log("[" + ModMeta.Name + "] 已通过木筏坐标锚点自动找回 " + recovered + " 处重编设备/箱子状态。");
            }

            // 3. 为所有已引用且在场景内的实体刷新最新局部坐标锚点
            RefreshAnchorsInternal(raftTr, liveMachines, liveChests);
        }

        public void RefreshAnchorsFromScene(MachineRegistry registry)
        {
            if (registry == null || !Raft_Network.IsHost || !worldLoadedValid)
                return;

            Raft raft = ComponentManager<Raft>.Value;
            Transform raftTr = raft != null ? raft.transform : null;

            Dictionary<uint, MachineEntry> liveMachines = new Dictionary<uint, MachineEntry>(registry.AllMachines.Count);
            foreach (KeyValuePair<uint, MachineEntry> kv in registry.AllMachines)
            {
                if (kv.Key != 0 && kv.Value.Transform != null)
                    liveMachines[kv.Key] = kv.Value;
            }

            Dictionary<uint, Storage_Small> liveChests = new Dictionary<uint, Storage_Small>();
            List<Storage_Small> allStorages = StorageManager.allStorages;
            if (allStorages != null)
            {
                for (int i = 0; i < allStorages.Count; i++)
                {
                    Storage_Small c = allStorages[i];
                    if (c == null || c.ObjectIndex == 0) continue;
                    Inventory inv = c.GetInventoryReference();
                    if (inv == null || inv is Inventory_Trashcan) continue;
                    liveChests[c.ObjectIndex] = c;
                }
            }

            RefreshAnchorsInternal(raftTr, liveMachines, liveChests);
        }

        private void RefreshAnchorsInternal(
            Transform raftTr,
            Dictionary<uint, MachineEntry> liveMachines,
            Dictionary<uint, Storage_Small> liveChests)
        {
            HashSet<uint> activeIds = new HashSet<uint>();
            foreach (uint k in machineOverrides.Keys) activeIds.Add(k);
            foreach (uint k in recipeBindings.Keys) activeIds.Add(k);
            foreach (uint k in chestRoles.Keys) activeIds.Add(k);
            foreach (KeyValuePair<uint, List<uint>> kv in machineBindings)
            {
                activeIds.Add(kv.Key);
                if (kv.Value != null)
                {
                    for (int i = 0; i < kv.Value.Count; i++)
                        activeIds.Add(kv.Value[i]);
                }
            }

            bool anchorsUpdated = false;
            foreach (uint id in activeIds)
            {
                MachineEntry m;
                if (liveMachines.TryGetValue(id, out m) && m.Transform != null)
                {
                    Vector3 lp = ToRaftLocal(raftTr, m.Transform.position);
                    anchorsUpdated |= UpsertAnchor(id, (int)m.Kind, lp);
                    continue;
                }

                Storage_Small c;
                if (liveChests.TryGetValue(id, out c) && c != null)
                {
                    Vector3 lp = ToRaftLocal(raftTr, c.transform.position);
                    anchorsUpdated |= UpsertAnchor(id, 0, lp);
                }
            }

            if (anchorsUpdated && !dirty)
                MarkDirty();
        }

        private bool UpsertAnchor(uint id, int kind, Vector3 lp)
        {
            EntityAnchorEntry existing;
            if (entityAnchors.TryGetValue(id, out existing) && existing != null)
            {
                if (existing.Kind == kind
                    && Mathf.Abs(existing.LocalX - lp.x) < 0.02f
                    && Mathf.Abs(existing.LocalY - lp.y) < 0.02f
                    && Mathf.Abs(existing.LocalZ - lp.z) < 0.02f)
                    return false;
            }

            entityAnchors[id] = new EntityAnchorEntry
            {
                ObjectIndex = id,
                Kind = kind,
                LocalX = lp.x,
                LocalY = lp.y,
                LocalZ = lp.z,
            };
            return true;
        }

        private void ApplyIdRemap(Dictionary<uint, uint> remap)
        {
            List<MachineOverrideEntry> ov = new List<MachineOverrideEntry>();
            foreach (KeyValuePair<uint, bool> kv in machineOverrides)
            {
                uint id = remap.ContainsKey(kv.Key) ? remap[kv.Key] : kv.Key;
                ov.Add(new MachineOverrideEntry { ObjectIndex = id, Enabled = kv.Value });
            }

            List<RecipeBindingEntry> rb = new List<RecipeBindingEntry>();
            foreach (KeyValuePair<uint, int> kv in recipeBindings)
            {
                uint id = remap.ContainsKey(kv.Key) ? remap[kv.Key] : kv.Key;
                rb.Add(new RecipeBindingEntry { TableObjectIndex = id, RecipeIndex = kv.Value });
            }

            List<ChestRoleEntry> cr = new List<ChestRoleEntry>();
            foreach (KeyValuePair<uint, ChestRole> kv in chestRoles)
            {
                uint id = remap.ContainsKey(kv.Key) ? remap[kv.Key] : kv.Key;
                cr.Add(new ChestRoleEntry { ChestObjectIndex = id, Role = (int)kv.Value });
            }

            List<MachineBindingEntry> mb = new List<MachineBindingEntry>();
            foreach (KeyValuePair<uint, List<uint>> kv in machineBindings)
            {
                uint mid = remap.ContainsKey(kv.Key) ? remap[kv.Key] : kv.Key;
                MachineBindingEntry entry = new MachineBindingEntry { MachineObjectIndex = mid };
                if (kv.Value != null)
                {
                    for (int i = 0; i < kv.Value.Count; i++)
                    {
                        uint cid = remap.ContainsKey(kv.Value[i]) ? remap[kv.Value[i]] : kv.Value[i];
                        if (!entry.ChestObjectIndices.Contains(cid))
                            entry.ChestObjectIndices.Add(cid);
                    }
                }
                mb.Add(entry);
            }

            List<EntityAnchorEntry> anc = new List<EntityAnchorEntry>();
            foreach (KeyValuePair<uint, EntityAnchorEntry> kv in entityAnchors)
            {
                uint id = remap.ContainsKey(kv.Key) ? remap[kv.Key] : kv.Key;
                anc.Add(new EntityAnchorEntry
                {
                    ObjectIndex = id,
                    Kind = kv.Value.Kind,
                    LocalX = kv.Value.LocalX,
                    LocalY = kv.Value.LocalY,
                    LocalZ = kv.Value.LocalZ,
                });
            }

            ApplySnapshot(ov, rb, cr, mb, true, anc);
        }

        private static Vector3 ToRaftLocal(Transform raftTr, Vector3 worldPos)
        {
            return raftTr != null ? raftTr.InverseTransformPoint(worldPos) : worldPos;
        }

        public void Clear()
        {
            if (worldLoadedValid && Raft_Network.IsHost)
            {
                if (boundRegistry != null)
                    RefreshAnchorsFromScene(boundRegistry);
                FlushNow(false);
            }
            machineOverrides.Clear();
            recipeBindings.Clear();
            chestRoles.Clear();
            machineBindings.Clear();
            entityAnchors.Clear();
            currentWorldKey = "";
            worldLoadedValid = false;
            dirty = false;
            LastRecoveredByAnchorCount = 0;
        }

        public void Tick()
        {
            if (dirty && worldLoadedValid && Time.unscaledTime >= nextFlushTime)
                FlushNow(false);
        }

        public void FlushNow(bool forceEvenIfClean = false)
        {
            if (!Raft_Network.IsHost || !worldLoadedValid) return;
            if (!dirty && !forceEvenIfClean) return;

            if (string.IsNullOrEmpty(currentWorldKey) || currentWorldKey == "default")
                return;

            dirty = false;
            try
            {
                string path = GetWorldPath(currentWorldKey);
                string tmpPath = path + ".tmp";
                string bakPath = path + ".bak";
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                WorldStateData data = new WorldStateData();
                ExportSnapshot(data.MachineOverrides, data.RecipeBindings, data.ChestRoles, data.MachineBindings, data.EntityAnchors);
                string json = SerializeWorldJson(data);
                File.WriteAllText(tmpPath, json, new UTF8Encoding(false));

                if (File.Exists(path))
                {
                    FileInfo fi = new FileInfo(path);
                    if (fi.Length > 20)
                        File.Copy(path, bakPath, true);
                    File.Delete(path);
                }

                File.Move(tmpPath, path);
                LastSavedTimeText = DateTime.Now.ToString("HH:mm:ss");
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[" + ModMeta.Name + "] 保存世界状态失败: " + ex.Message);
            }
        }

        public bool CreateManualBackup(out string message)
        {
            if (!Raft_Network.IsHost)
            {
                message = "仅房主/单机可创建本地存档备份";
                return false;
            }
            if (!worldLoadedValid || string.IsNullOrEmpty(currentWorldKey))
            {
                message = "当前世界尚未就绪，暂不可备份";
                return false;
            }

            if (boundRegistry != null)
                RefreshAnchorsFromScene(boundRegistry);
            FlushNow(true);

            try
            {
                string path = GetWorldPath(currentWorldKey);
                if (!File.Exists(path))
                {
                    message = "未找到可备份的世界存档文件";
                    return false;
                }

                File.Copy(path, path + ".bak", true);
                string backupDir = Path.Combine(Path.GetDirectoryName(path), "backups");
                if (!Directory.Exists(backupDir))
                    Directory.CreateDirectory(backupDir);
                string stampPath = Path.Combine(backupDir, currentWorldKey + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json");
                File.Copy(path, stampPath, true);
                message = "已保存并创建备份：" + Path.GetFileName(stampPath);
                return true;
            }
            catch (Exception ex)
            {
                message = "创建备份失败：" + ex.Message;
                return false;
            }
        }

        public bool RestoreFromLatestBackup(MachineRegistry registry, out string message)
        {
            if (!Raft_Network.IsHost)
            {
                message = "仅房主/单机可恢复本地存档备份";
                return false;
            }
            if (!worldLoadedValid || string.IsNullOrEmpty(currentWorldKey))
            {
                message = "当前世界尚未就绪，无法恢复";
                return false;
            }

            string path = GetWorldPath(currentWorldKey);
            string bakPath = path + ".bak";
            string chosenPath = File.Exists(bakPath) ? bakPath : FindLatestManualBackup(path, currentWorldKey);

            if (string.IsNullOrEmpty(chosenPath) || !File.Exists(chosenPath))
            {
                message = "未找到可用的 .bak 或历史备份文件";
                return false;
            }

            WorldStateData data = TryReadWorldFile(chosenPath);
            if (data == null)
            {
                message = "备份文件损坏或为空，无法恢复";
                return false;
            }

            ApplySnapshot(data.MachineOverrides, data.RecipeBindings, data.ChestRoles, data.MachineBindings, true, data.EntityAnchors);
            if (registry != null)
                ReconcileWithScene(registry);
            FlushNow(true);
            message = "已从备份恢复：" + Path.GetFileName(chosenPath);
            return true;
        }

        private static string FindLatestManualBackup(string worldPath, string worldKey)
        {
            try
            {
                string backupDir = Path.Combine(Path.GetDirectoryName(worldPath), "backups");
                if (!Directory.Exists(backupDir)) return null;
                string[] files = Directory.GetFiles(backupDir, worldKey + "-*.json");
                if (files == null || files.Length == 0) return null;
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                return files[files.Length - 1];
            }
            catch
            {
                return null;
            }
        }

        private static WorldStateData TryReadWorldFile(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                FileInfo fi = new FileInfo(path);
                if (fi.Length <= 10) return null;
                string json = File.ReadAllText(path, Encoding.UTF8);
                return ParseWorldJson(json);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[" + ModMeta.Name + "] 读取世界状态文件失败 (" + Path.GetFileName(path) + "): " + ex.Message);
                return null;
            }
        }

        internal static string SerializeWorldJson(WorldStateData data)
        {
            StringBuilder sb = new StringBuilder(1024);
            sb.Append("{\n");
            sb.Append("  \"SchemaVersion\": 2,\n");

            sb.Append("  \"MachineOverrides\": [");
            for (int i = 0; i < data.MachineOverrides.Count; i++)
            {
                MachineOverrideEntry e = data.MachineOverrides[i];
                if (i > 0) sb.Append(",");
                sb.Append("\n    {\"ObjectIndex\": ").Append(e.ObjectIndex)
                  .Append(", \"Enabled\": ").Append(e.Enabled ? "true" : "false").Append("}");
            }
            sb.Append(data.MachineOverrides.Count > 0 ? "\n  ],\n" : "],\n");

            sb.Append("  \"RecipeBindings\": [");
            for (int i = 0; i < data.RecipeBindings.Count; i++)
            {
                RecipeBindingEntry b = data.RecipeBindings[i];
                if (i > 0) sb.Append(",");
                sb.Append("\n    {\"TableObjectIndex\": ").Append(b.TableObjectIndex)
                  .Append(", \"RecipeIndex\": ").Append(b.RecipeIndex).Append("}");
            }
            sb.Append(data.RecipeBindings.Count > 0 ? "\n  ],\n" : "],\n");

            sb.Append("  \"ChestRoles\": [");
            for (int i = 0; i < data.ChestRoles.Count; i++)
            {
                ChestRoleEntry r = data.ChestRoles[i];
                if (i > 0) sb.Append(",");
                sb.Append("\n    {\"ChestObjectIndex\": ").Append(r.ChestObjectIndex)
                  .Append(", \"Role\": ").Append(r.Role).Append("}");
            }
            sb.Append(data.ChestRoles.Count > 0 ? "\n  ],\n" : "],\n");

            sb.Append("  \"MachineBindings\": [");
            for (int i = 0; i < data.MachineBindings.Count; i++)
            {
                MachineBindingEntry mb = data.MachineBindings[i];
                if (i > 0) sb.Append(",");
                sb.Append("\n    {\"MachineObjectIndex\": ").Append(mb.MachineObjectIndex)
                  .Append(", \"ChestObjectIndices\": [");
                if (mb.ChestObjectIndices != null)
                {
                    for (int j = 0; j < mb.ChestObjectIndices.Count; j++)
                    {
                        if (j > 0) sb.Append(", ");
                        sb.Append(mb.ChestObjectIndices[j]);
                    }
                }
                sb.Append("]}");
            }
            sb.Append(data.MachineBindings.Count > 0 ? "\n  ],\n" : "],\n");

            sb.Append("  \"EntityAnchors\": [");
            for (int i = 0; i < data.EntityAnchors.Count; i++)
            {
                EntityAnchorEntry a = data.EntityAnchors[i];
                if (i > 0) sb.Append(",");
                sb.Append("\n    {\"AnchorIndex\": ").Append(a.ObjectIndex)
                  .Append(", \"Kind\": ").Append(a.Kind)
                  .Append(", \"X\": ").Append(a.LocalX.ToString("0.###", CultureInfo.InvariantCulture))
                  .Append(", \"Y\": ").Append(a.LocalY.ToString("0.###", CultureInfo.InvariantCulture))
                  .Append(", \"Z\": ").Append(a.LocalZ.ToString("0.###", CultureInfo.InvariantCulture))
                  .Append("}");
            }
            sb.Append(data.EntityAnchors.Count > 0 ? "\n  ]\n" : "]\n");

            sb.Append("}\n");
            return sb.ToString();
        }

        internal static WorldStateData ParseWorldJson(string json)
        {
            WorldStateData data = new WorldStateData { SchemaVersion = 1 };
            if (string.IsNullOrEmpty(json)) return data;

            string[] lines = json.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.IndexOf("\"SchemaVersion\"", StringComparison.Ordinal) >= 0)
                {
                    int sv;
                    if (TryReadInt(line, "SchemaVersion", out sv))
                        data.SchemaVersion = sv;
                }
                else if (line.IndexOf("\"ObjectIndex\"", StringComparison.Ordinal) >= 0)
                {
                    uint id;
                    bool en;
                    if (TryReadUInt(line, "ObjectIndex", out id) && TryReadBool(line, "Enabled", out en))
                        data.MachineOverrides.Add(new MachineOverrideEntry { ObjectIndex = id, Enabled = en });
                }
                else if (line.IndexOf("\"TableObjectIndex\"", StringComparison.Ordinal) >= 0)
                {
                    uint tid;
                    int ridx;
                    if (TryReadUInt(line, "TableObjectIndex", out tid) && TryReadInt(line, "RecipeIndex", out ridx))
                        data.RecipeBindings.Add(new RecipeBindingEntry { TableObjectIndex = tid, RecipeIndex = ridx });
                }
                else if (line.IndexOf("\"ChestObjectIndex\"", StringComparison.Ordinal) >= 0)
                {
                    uint cid;
                    int role;
                    if (TryReadUInt(line, "ChestObjectIndex", out cid) && TryReadInt(line, "Role", out role))
                        data.ChestRoles.Add(new ChestRoleEntry { ChestObjectIndex = cid, Role = role });
                }
                else if (line.IndexOf("\"MachineObjectIndex\"", StringComparison.Ordinal) >= 0)
                {
                    uint mid;
                    if (TryReadUInt(line, "MachineObjectIndex", out mid))
                    {
                        MachineBindingEntry mb = new MachineBindingEntry { MachineObjectIndex = mid };
                        TryReadUIntArray(line, "ChestObjectIndices", mb.ChestObjectIndices);
                        data.MachineBindings.Add(mb);
                    }
                }
                else if (line.IndexOf("\"AnchorIndex\"", StringComparison.Ordinal) >= 0)
                {
                    uint aid;
                    int kind;
                    float lx, ly, lz;
                    if (TryReadUInt(line, "AnchorIndex", out aid)
                        && TryReadInt(line, "Kind", out kind)
                        && TryReadFloat(line, "X", out lx)
                        && TryReadFloat(line, "Y", out ly)
                        && TryReadFloat(line, "Z", out lz))
                    {
                        data.EntityAnchors.Add(new EntityAnchorEntry
                        {
                            ObjectIndex = aid,
                            Kind = kind,
                            LocalX = lx,
                            LocalY = ly,
                            LocalZ = lz,
                        });
                    }
                }
            }
            return data;
        }

        private static bool TryReadUInt(string line, string key, out uint value)
        {
            value = 0;
            string raw;
            if (!TryExtractTokenAfterKey(line, key, out raw)) return false;
            return uint.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryReadInt(string line, string key, out int value)
        {
            value = 0;
            string raw;
            if (!TryExtractTokenAfterKey(line, key, out raw)) return false;
            return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryReadFloat(string line, string key, out float value)
        {
            value = 0f;
            string raw;
            if (!TryExtractTokenAfterKey(line, key, out raw)) return false;
            return float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryReadBool(string line, string key, out bool value)
        {
            value = false;
            string raw;
            if (!TryExtractTokenAfterKey(line, key, out raw)) return false;
            return bool.TryParse(raw, out value);
        }

        private static bool TryExtractTokenAfterKey(string line, string key, out string token)
        {
            token = null;
            string pattern = "\"" + key + "\"";
            int idx = line.IndexOf(pattern, StringComparison.Ordinal);
            if (idx < 0) return false;
            int colon = line.IndexOf(':', idx + pattern.Length);
            if (colon < 0) return false;
            int pos = colon + 1;
            while (pos < line.Length && (line[pos] == ' ' || line[pos] == '\t')) pos++;
            int end = pos;
            while (end < line.Length && line[end] != ',' && line[end] != '}' && line[end] != ']' && line[end] != ' ')
                end++;
            if (end <= pos) return false;
            token = line.Substring(pos, end - pos).Trim();
            return token.Length > 0;
        }

        private static void TryReadUIntArray(string line, string key, List<uint> target)
        {
            string pattern = "\"" + key + "\"";
            int idx = line.IndexOf(pattern, StringComparison.Ordinal);
            if (idx < 0) return;
            int lb = line.IndexOf('[', idx + pattern.Length);
            int rb = lb >= 0 ? line.IndexOf(']', lb + 1) : -1;
            if (lb < 0 || rb <= lb + 1) return;
            string inner = line.Substring(lb + 1, rb - lb - 1);
            string[] parts = inner.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                uint cid;
                if (uint.TryParse(parts[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out cid) && cid != 0)
                    target.Add(cid);
            }
        }

        private void MarkDirty()
        {
            dirty = true;
            nextFlushTime = Time.unscaledTime + 1.5f;
        }

        private static string ResolveWorldKey()
        {
            string key = "";
            if (SaveAndLoad.WorldGuid != Guid.Empty)
                key = SaveAndLoad.WorldGuid.ToString("N");
            else if (!string.IsNullOrEmpty(SaveAndLoad.CurrentGameFileName))
                key = SaveAndLoad.CurrentGameFileName;
            else
                return "";

            char[] invalid = Path.GetInvalidFileNameChars();
            for (int i = 0; i < invalid.Length; i++)
                key = key.Replace(invalid[i], '_');
            return key;
        }

        private static string GetWorldPath(string worldKey)
        {
            string dir = Path.Combine(Application.dataPath, "..", "mods", "ModData", ModMeta.Slug, "worlds");
            return Path.GetFullPath(Path.Combine(dir, worldKey + ".json"));
        }
    }
}
