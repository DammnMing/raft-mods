using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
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
    internal sealed class WorldStateData
    {
        public List<MachineOverrideEntry> MachineOverrides = new List<MachineOverrideEntry>();
        public List<RecipeBindingEntry> RecipeBindings = new List<RecipeBindingEntry>();
        public List<ChestRoleEntry> ChestRoles = new List<ChestRoleEntry>();
        public List<MachineBindingEntry> MachineBindings = new List<MachineBindingEntry>();
    }

    internal sealed class WorldStateStore
    {
        public const int MaxBoundChestsPerMachine = 2;

        private readonly Dictionary<uint, bool> machineOverrides = new Dictionary<uint, bool>();
        private readonly Dictionary<uint, int> recipeBindings = new Dictionary<uint, int>();
        private readonly Dictionary<uint, ChestRole> chestRoles = new Dictionary<uint, ChestRole>();
        private readonly Dictionary<uint, List<uint>> machineBindings = new Dictionary<uint, List<uint>>();

        private string currentWorldKey = "";
        private bool dirty;
        private float nextFlushTime;

        public IReadOnlyDictionary<uint, bool> MachineOverrides { get { return machineOverrides; } }
        public IReadOnlyDictionary<uint, int> RecipeBindings { get { return recipeBindings; } }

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
            bool markDirty)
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

            if (markDirty)
                MarkDirty();
        }

        public void ExportSnapshot(
            List<MachineOverrideEntry> overrides,
            List<RecipeBindingEntry> bindings,
            List<ChestRoleEntry> roles,
            List<MachineBindingEntry> mBindings)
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
        }

        public void LoadForCurrentWorld()
        {
            machineOverrides.Clear();
            recipeBindings.Clear();
            chestRoles.Clear();
            machineBindings.Clear();
            dirty = false;
            currentWorldKey = ResolveWorldKey();
            if (string.IsNullOrEmpty(currentWorldKey) || !Raft_Network.IsHost)
                return;

            string path = GetWorldPath(currentWorldKey);
            try
            {
                if (!File.Exists(path)) return;
                string json = File.ReadAllText(path, Encoding.UTF8);
                WorldStateData data = ParseWorldJson(json);
                if (data != null)
                    ApplySnapshot(data.MachineOverrides, data.RecipeBindings, data.ChestRoles, data.MachineBindings, false);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[" + ModMeta.Name + "] 读取世界状态失败: " + ex.Message);
            }
        }

        public void Clear()
        {
            FlushNow();
            machineOverrides.Clear();
            recipeBindings.Clear();
            chestRoles.Clear();
            machineBindings.Clear();
            currentWorldKey = "";
            dirty = false;
        }

        public void Tick()
        {
            if (dirty && Time.unscaledTime >= nextFlushTime)
                FlushNow();
        }

        public void FlushNow()
        {
            if (!dirty || !Raft_Network.IsHost) return;
            if (string.IsNullOrEmpty(currentWorldKey))
                currentWorldKey = ResolveWorldKey();
            if (string.IsNullOrEmpty(currentWorldKey)) return;

            dirty = false;
            try
            {
                string path = GetWorldPath(currentWorldKey);
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                WorldStateData data = new WorldStateData();
                ExportSnapshot(data.MachineOverrides, data.RecipeBindings, data.ChestRoles, data.MachineBindings);
                string json = SerializeWorldJson(data);
                File.WriteAllText(path, json, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[" + ModMeta.Name + "] 保存世界状态失败: " + ex.Message);
            }
        }

        private static string SerializeWorldJson(WorldStateData data)
        {
            StringBuilder sb = new StringBuilder(512);
            sb.Append("{\n");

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
            sb.Append(data.MachineBindings.Count > 0 ? "\n  ]\n" : "]\n");

            sb.Append("}\n");
            return sb.ToString();
        }

        private static WorldStateData ParseWorldJson(string json)
        {
            WorldStateData data = new WorldStateData();
            if (string.IsNullOrEmpty(json)) return data;

            string[] lines = json.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.IndexOf("\"ObjectIndex\"", StringComparison.Ordinal) >= 0)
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
            }
            return data;
        }

        private static bool TryReadUInt(string line, string key, out uint value)
        {
            value = 0;
            string raw;
            if (!TryExtractTokenAfterKey(line, key, out raw)) return false;
            return uint.TryParse(raw, out value);
        }

        private static bool TryReadInt(string line, string key, out int value)
        {
            value = 0;
            string raw;
            if (!TryExtractTokenAfterKey(line, key, out raw)) return false;
            return int.TryParse(raw, out value);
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
                if (uint.TryParse(parts[i].Trim(), out cid) && cid != 0)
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
                key = "default";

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
