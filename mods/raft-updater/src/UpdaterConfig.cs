using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace RaftUpdater
{
    internal sealed class UpdaterConfig
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        public string FilePath { get; private set; }

        public bool AutoCheckOnStart = true;
        public bool AutoDownload = true;
        public bool AutoEnableOnInstall = true;
        public KeyCode ToggleKey = KeyCode.F8;
        public int CheckDelaySeconds = 4;
        public bool IncludePrereleases = false;
        public int RequestTimeoutSeconds = 30;
        public List<string> Repos = new List<string> { "DammnMing/raft-mods" };
        public string MirrorPrefix = "";
        public bool ApplyMirrorToApi = false;
        public bool NotifyInGame = true;

        public static UpdaterConfig LoadOrCreate(string path)
        {
            var cfg = new UpdaterConfig();
            cfg.FilePath = path;

            if (!File.Exists(path))
            {
                cfg.Save();
                return cfg;
            }

            try
            {
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string raw = lines[i].Trim();
                    if (raw.Length == 0 || raw.StartsWith("#") || raw.StartsWith(";"))
                        continue;

                    int eq = raw.IndexOf('=');
                    if (eq <= 0)
                        continue;

                    string key = raw.Substring(0, eq).Trim();
                    string val = raw.Substring(eq + 1).Trim();
                    cfg.ApplyKeyValue(key, val);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[" + ModMeta.Name + "] 读取配置文件失败，将使用默认值: " + e.Message);
            }

            return cfg;
        }

        public void Save()
        {
            if (string.IsNullOrEmpty(FilePath))
                return;

            try
            {
                string dir = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                var sb = new StringBuilder();
                sb.AppendLine("# Raft Updater 配置文件（UTF-8 无 BOM）");
                sb.AppendLine("# 启动游戏后自动拉取仓库模组列表并检查更新");
                sb.AppendLine("AutoCheckOnStart = " + (AutoCheckOnStart ? "true" : "false"));
                sb.AppendLine("# 启动检测到已安装模组有新版时自动静默下载并原地覆盖");
                sb.AppendLine("AutoDownload = " + (AutoDownload ? "true" : "false"));
                sb.AppendLine("# 从商店新安装模组时，自动加入 RML 启动自动加载清单");
                sb.AppendLine("AutoEnableOnInstall = " + (AutoEnableOnInstall ? "true" : "false"));
                sb.AppendLine("# 游戏内打开/关闭仓库模组商店面板的快捷键（Unity KeyCode 名称）");
                sb.AppendLine("ToggleKey = " + ToggleKey.ToString());
                sb.AppendLine("# 启动后延迟检查的秒数");
                sb.AppendLine("CheckDelaySeconds = " + CheckDelaySeconds);
                sb.AppendLine("# 是否包含 Pre-release 预发布版本");
                sb.AppendLine("IncludePrereleases = " + (IncludePrereleases ? "true" : "false"));
                sb.AppendLine("# 单次网络请求超时秒数");
                sb.AppendLine("RequestTimeoutSeconds = " + RequestTimeoutSeconds);
                sb.AppendLine("# GitHub 仓库列表（owner/repo，多个用英文逗号分隔）");
                sb.AppendLine("Repos = " + string.Join(", ", Repos.ToArray()));
                sb.AppendLine("# 可选下载加速镜像前缀（例如 https://ghfast.top/ ，留空表示直连 GitHub）");
                sb.AppendLine("MirrorPrefix = " + (MirrorPrefix ?? ""));
                sb.AppendLine("# 是否也对 api.github.com 请求拼接镜像前缀（通常保持 false）");
                sb.AppendLine("ApplyMirrorToApi = " + (ApplyMirrorToApi ? "true" : "false"));
                sb.AppendLine("# 是否在游戏内右上角弹出更新通知");
                sb.AppendLine("NotifyInGame = " + (NotifyInGame ? "true" : "false"));

                File.WriteAllText(FilePath, sb.ToString(), Utf8NoBom);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[" + ModMeta.Name + "] 保存配置文件失败: " + e.Message);
            }
        }

        private void ApplyKeyValue(string key, string val)
        {
            if (string.Equals(key, "AutoCheckOnStart", StringComparison.OrdinalIgnoreCase))
            {
                AutoCheckOnStart = ParseBool(val, AutoCheckOnStart);
            }
            else if (string.Equals(key, "AutoDownload", StringComparison.OrdinalIgnoreCase))
            {
                AutoDownload = ParseBool(val, AutoDownload);
            }
            else if (string.Equals(key, "AutoEnableOnInstall", StringComparison.OrdinalIgnoreCase))
            {
                AutoEnableOnInstall = ParseBool(val, AutoEnableOnInstall);
            }
            else if (string.Equals(key, "ToggleKey", StringComparison.OrdinalIgnoreCase))
            {
                KeyCode parsed;
                if (Enum.TryParse<KeyCode>(val, true, out parsed))
                    ToggleKey = parsed;
            }
            else if (string.Equals(key, "CheckDelaySeconds", StringComparison.OrdinalIgnoreCase))
            {
                int v;
                if (int.TryParse(val, out v) && v >= 0 && v <= 120)
                    CheckDelaySeconds = v;
            }
            else if (string.Equals(key, "IncludePrereleases", StringComparison.OrdinalIgnoreCase))
            {
                IncludePrereleases = ParseBool(val, IncludePrereleases);
            }
            else if (string.Equals(key, "RequestTimeoutSeconds", StringComparison.OrdinalIgnoreCase))
            {
                int v;
                if (int.TryParse(val, out v) && v >= 5 && v <= 300)
                    RequestTimeoutSeconds = v;
            }
            else if (string.Equals(key, "Repos", StringComparison.OrdinalIgnoreCase))
            {
                var list = new List<string>();
                string[] parts = val.Split(',');
                for (int i = 0; i < parts.Length; i++)
                {
                    string r = parts[i].Trim();
                    if (r.Length > 0 && r.Contains("/"))
                        list.Add(r);
                }
                if (list.Count > 0)
                    Repos = list;
            }
            else if (string.Equals(key, "MirrorPrefix", StringComparison.OrdinalIgnoreCase))
            {
                MirrorPrefix = NormalizeMirrorPrefix(val);
            }
            else if (string.Equals(key, "ApplyMirrorToApi", StringComparison.OrdinalIgnoreCase))
            {
                ApplyMirrorToApi = ParseBool(val, ApplyMirrorToApi);
            }
            else if (string.Equals(key, "NotifyInGame", StringComparison.OrdinalIgnoreCase))
            {
                NotifyInGame = ParseBool(val, NotifyInGame);
            }
        }

        private static bool ParseBool(string val, bool fallback)
        {
            if (string.Equals(val, "true", StringComparison.OrdinalIgnoreCase) || val == "1")
                return true;
            if (string.Equals(val, "false", StringComparison.OrdinalIgnoreCase) || val == "0")
                return false;
            return fallback;
        }

        public static string NormalizeMirrorPrefix(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return "";
            string trimmed = raw.Trim();
            if (!trimmed.EndsWith("/"))
                trimmed += "/";
            return trimmed;
        }
    }
}
