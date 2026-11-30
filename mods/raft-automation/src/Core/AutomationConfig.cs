using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace RaftAutomation.Core
{
    internal enum FuelRefillMode
    {
        RefillFullWhenLow = 0, // 剩余 <= 1 时一次补满
        AddOneBelowThree = 1,  // 低于 3 时补 1 根
    }

    [Serializable]
    internal sealed class AutomationConfig
    {
        public bool Enabled = true;
        public float SearchRadius = 4.0f;
        public float MaxBindDistance = 12.0f;
        public int ReserveCount = 1;
        public float PollInterval = 1.5f;
        public int FuelMode = (int)FuelRefillMode.RefillFullWhenLow;
        public bool AllowPrimaryChestFallback = false;
        public bool PlaySound = true;
        public bool ShowChestBadge = true;
        public bool ShowMachineBadges = true;
        public bool ToggleWithShiftRightClick = true; // 仅保留字段兼容旧 config.json
        public int AlternateToggleKey = (int)KeyCode.None;
        public int MachineToggleKey = (int)KeyCode.V;
        public bool AlwaysShowLinksOnHover = false;
        public int SettingsKey = (int)KeyCode.F7;

        public FuelRefillMode GetFuelMode()
        {
            return FuelMode == (int)FuelRefillMode.AddOneBelowThree
                ? FuelRefillMode.AddOneBelowThree
                : FuelRefillMode.RefillFullWhenLow;
        }

        public KeyCode GetMachineToggleKey()
        {
            return Enum.IsDefined(typeof(KeyCode), MachineToggleKey) && MachineToggleKey != (int)KeyCode.None
                ? (KeyCode)MachineToggleKey
                : KeyCode.V;
        }

        public KeyCode GetSettingsKey()
        {
            return Enum.IsDefined(typeof(KeyCode), SettingsKey) && SettingsKey != (int)KeyCode.None
                ? (KeyCode)SettingsKey
                : KeyCode.F7;
        }

        public void Clamp()
        {
            if (SearchRadius < 1.5f) SearchRadius = 1.5f;
            if (SearchRadius > 12.0f) SearchRadius = 12.0f;
            if (MaxBindDistance < 4.0f) MaxBindDistance = 4.0f;
            if (MaxBindDistance > 30.0f) MaxBindDistance = 30.0f;
            if (ReserveCount < 0) ReserveCount = 0;
            if (ReserveCount > 10) ReserveCount = 10;
            if (PollInterval < 0.5f) PollInterval = 0.5f;
            if (PollInterval > 10.0f) PollInterval = 10.0f;
            if (FuelMode != (int)FuelRefillMode.AddOneBelowThree)
                FuelMode = (int)FuelRefillMode.RefillFullWhenLow;
            if (!Enum.IsDefined(typeof(KeyCode), MachineToggleKey) || MachineToggleKey == (int)KeyCode.None)
                MachineToggleKey = (int)KeyCode.V;
        }

        private static string GetConfigPath()
        {
            string dir = Path.Combine(Application.dataPath, "..", "mods", "ModData", ModMeta.Slug);
            return Path.GetFullPath(Path.Combine(dir, "config.json"));
        }

        public static AutomationConfig Load()
        {
            string path = GetConfigPath();
            try
            {
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path, Encoding.UTF8);
                    AutomationConfig loaded = JsonUtility.FromJson<AutomationConfig>(json);
                    if (loaded != null)
                    {
                        loaded.Clamp();
                        return loaded;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[" + ModMeta.Name + "] 读取配置失败，将使用默认配置: " + ex.Message);
            }

            AutomationConfig fresh = new AutomationConfig();
            fresh.Save();
            return fresh;
        }

        public void Save()
        {
            Clamp();
            string path = GetConfigPath();
            string tmpPath = path + ".tmp";
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                string json = JsonUtility.ToJson(this, true);
                File.WriteAllText(tmpPath, json, new UTF8Encoding(false));
                if (File.Exists(path))
                    File.Delete(path);
                File.Move(tmpPath, path);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[" + ModMeta.Name + "] 保存配置失败: " + ex.Message);
            }
        }
    }
}
