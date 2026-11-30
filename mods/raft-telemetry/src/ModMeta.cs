using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace RaftTelemetry
{
    public static class ModMeta
    {
        public const string Name = "Raft Telemetry";
        public const string DisplayNameZh = "木筏性能监测";
        public const string Slug = "raft-telemetry";
        public const string Version = "0.1.3";
    }

    internal sealed class TelemetryConfig
    {
        public int Port = 17890;
        public float SampleIntervalSec = 1.0f;
        public bool EnableHttp = true;
        public bool EnableFileLog = true;
        public int MaxSessions = 10;
        public int MaxFileSizeMb = 20;

        public static TelemetryConfig LoadOrCreate(string path)
        {
            var cfg = new TelemetryConfig();
            try
            {
                if (!File.Exists(path))
                {
                    cfg.Save(path);
                    return cfg;
                }

                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string val = line.Substring(eq + 1).Trim();
                    switch (key)
                    {
                        case "port":
                            int p;
                            if (int.TryParse(val, out p) && p >= 1024 && p <= 65535) cfg.Port = p;
                            break;
                        case "sample_interval_sec":
                            float s;
                            if (float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out s) && s >= 0.25f && s <= 10f)
                                cfg.SampleIntervalSec = s;
                            break;
                        case "enable_http":
                            bool h;
                            if (bool.TryParse(val, out h)) cfg.EnableHttp = h;
                            break;
                        case "enable_file_log":
                            bool f;
                            if (bool.TryParse(val, out f)) cfg.EnableFileLog = f;
                            break;
                        case "max_sessions":
                            int m;
                            if (int.TryParse(val, out m) && m >= 1 && m <= 100) cfg.MaxSessions = m;
                            break;
                        case "max_file_mb":
                            int mb;
                            if (int.TryParse(val, out mb) && mb >= 1 && mb <= 500) cfg.MaxFileSizeMb = mb;
                            break;
                    }
                }
            }
            catch
            {
                // Fall back to defaults on malformed config.
            }
            return cfg;
        }

        public void Save(string path)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            var sb = new StringBuilder();
            sb.AppendLine("# Raft Telemetry 配置文件（修改后重载模组生效）");
            sb.AppendLine("# 仅监听 127.0.0.1 本机只读端口，不对外暴露");
            sb.AppendLine("port=" + Port);
            sb.AppendLine("sample_interval_sec=" + SampleIntervalSec.ToString("0.##", CultureInfo.InvariantCulture));
            sb.AppendLine("enable_http=" + (EnableHttp ? "true" : "false"));
            sb.AppendLine("enable_file_log=" + (EnableFileLog ? "true" : "false"));
            sb.AppendLine("max_sessions=" + MaxSessions);
            sb.AppendLine("max_file_mb=" + MaxFileSizeMb);
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }
    }

    internal static class JsonUtil
    {
        public static void AppendEscaped(StringBuilder sb, string value)
        {
            sb.Append('"');
            if (!string.IsNullOrEmpty(value))
            {
                for (int i = 0; i < value.Length; i++)
                {
                    char c = value[i];
                    switch (c)
                    {
                        case '"': sb.Append("\\\""); break;
                        case '\\': sb.Append("\\\\"); break;
                        case '\b': sb.Append("\\b"); break;
                        case '\f': sb.Append("\\f"); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\t': sb.Append("\\t"); break;
                        default:
                            if (c < 0x20)
                                sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                            else
                                sb.Append(c);
                            break;
                    }
                }
            }
            sb.Append('"');
        }

        public static string Num(double value, string format = "0.##")
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return "0";
            return value.ToString(format, CultureInfo.InvariantCulture);
        }
    }
}
