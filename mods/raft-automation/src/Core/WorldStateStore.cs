using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace RaftAutomation.Core
{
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
    internal sealed class WorldStateData
    {
        public List<MachineOverrideEntry> MachineOverrides = new List<MachineOverrideEntry>();
        public List<RecipeBindingEntry> RecipeBindings = new List<RecipeBindingEntry>();
    }

    internal sealed class WorldStateStore
    {
        private readonly Dictionary<uint, bool> machineOverrides = new Dictionary<uint, bool>();
        private readonly Dictionary<uint, int> recipeBindings = new Dictionary<uint, int>();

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

        public void ApplySnapshot(List<MachineOverrideEntry> overrides, List<RecipeBindingEntry> bindings, bool markDirty)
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

            if (markDirty)
                MarkDirty();
        }

        public void ExportSnapshot(List<MachineOverrideEntry> overrides, List<RecipeBindingEntry> bindings)
        {
            overrides.Clear();
            foreach (KeyValuePair<uint, bool> kv in machineOverrides)
                overrides.Add(new MachineOverrideEntry { ObjectIndex = kv.Key, Enabled = kv.Value });

            bindings.Clear();
            foreach (KeyValuePair<uint, int> kv in recipeBindings)
                bindings.Add(new RecipeBindingEntry { TableObjectIndex = kv.Key, RecipeIndex = kv.Value });
        }

        public void LoadForCurrentWorld()
        {
            machineOverrides.Clear();
            recipeBindings.Clear();
            dirty = false;
            currentWorldKey = ResolveWorldKey();
            if (string.IsNullOrEmpty(currentWorldKey) || !Raft_Network.IsHost)
                return;

            string path = GetWorldPath(currentWorldKey);
            try
            {
                if (!File.Exists(path)) return;
                string json = File.ReadAllText(path, Encoding.UTF8);
                WorldStateData data = JsonUtility.FromJson<WorldStateData>(json);
                if (data != null)
                    ApplySnapshot(data.MachineOverrides, data.RecipeBindings, false);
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
                ExportSnapshot(data.MachineOverrides, data.RecipeBindings);
                string json = JsonUtility.ToJson(data, true);
                File.WriteAllText(path, json, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[" + ModMeta.Name + "] 保存世界状态失败: " + ex.Message);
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
