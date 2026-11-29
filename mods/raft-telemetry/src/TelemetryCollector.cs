using System;
using System.Collections.Generic;
using System.Text;
using HMLLibrary;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RaftTelemetry
{
    internal sealed class MetricSample
    {
        public string TimestampUtc;
        public float UptimeSec;
        public float FpsAvg;
        public float FpsMin;
        public float Fps1PctLow;
        public float FrameMsAvg;
        public float FrameMsMax;
        public float ManagedMemoryMb;
        public int GcGen0Delta;
        public int GcGen1Delta;
        public int GcGen2Delta;
        public string Scene;
        public bool InWorld;
        public bool IsHost;
        public bool Focused;
        public int PlayerCount;
        public int RaftBlocks;
        public int LoadedModCount;
    }

    internal sealed class LogEntry
    {
        public long Seq;
        public string TimestampUtc;
        public string Level;
        public string Message;
        public string StackTrace;
    }

    internal sealed class ModSnapshot
    {
        public string Name;
        public string Slug;
        public string Version;
        public string Author;
        public string State;
    }

    // Runs on Unity main thread with zero per-frame heap allocations; aggregates metrics once per sample interval.
    internal sealed class TelemetryCollector : MonoBehaviour
    {
        private const int MaxFrameSamples = 512;
        private const int MetricRingCapacity = 300;
        private const int LogRingCapacity = 500;

        private readonly object stateLock = new object();
        private readonly float[] frameTimes = new float[MaxFrameSamples];
        private readonly float[] sortBuffer = new float[MaxFrameSamples];
        private readonly MetricSample[] metricRing = new MetricSample[MetricRingCapacity];
        private readonly LogEntry[] logRing = new LogEntry[LogRingCapacity];
        private readonly List<ModSnapshot> modsSnapshot = new List<ModSnapshot>();

        private TelemetryConfig config;
        private TelemetryWriter writer;
        private float startedAt;
        private float windowElapsed;
        private int frameCount;
        private int lastGen0;
        private int lastGen1;
        private int lastGen2;

        private int metricHead;
        private int metricCount;
        private MetricSample latestMetric;

        private int logHead;
        private int logCount;
        private long logSeq;
        private long errorCount;
        private long warningCount;

        private bool subscribedLog;

        internal void Initialize(TelemetryConfig cfg, TelemetryWriter logWriter)
        {
            config = cfg;
            writer = logWriter;
            startedAt = Time.realtimeSinceStartup;
            lastGen0 = GC.CollectionCount(0);
            lastGen1 = GC.CollectionCount(1);
            lastGen2 = GC.CollectionCount(2);

            if (!subscribedLog)
            {
                Application.logMessageReceivedThreaded += OnUnityLog;
                subscribedLog = true;
            }

            RefreshModsSnapshot();
        }

        internal void Shutdown()
        {
            if (subscribedLog)
            {
                Application.logMessageReceivedThreaded -= OnUnityLog;
                subscribedLog = false;
            }
        }

        private void OnDestroy()
        {
            Shutdown();
        }

        private void Update()
        {
            if (config == null) return;

            float dt = Time.unscaledDeltaTime;
            if (dt > 0f && dt < 10f)
            {
                if (frameCount < MaxFrameSamples)
                    frameTimes[frameCount] = dt;
                frameCount++;
                windowElapsed += dt;
            }

            if (windowElapsed >= config.SampleIntervalSec)
            {
                AggregateWindow();
                windowElapsed = 0f;
                frameCount = 0;
            }
        }

        private void AggregateWindow()
        {
            int n = frameCount > MaxFrameSamples ? MaxFrameSamples : frameCount;
            if (n <= 0 || windowElapsed <= 0f) return;

            float sumDt = 0f;
            float maxDt = 0f;
            for (int i = 0; i < n; i++)
            {
                float d = frameTimes[i];
                sumDt += d;
                if (d > maxDt) maxDt = d;
                sortBuffer[i] = d;
            }

            Array.Sort(sortBuffer, 0, n);
            int p99Index = (int)Math.Ceiling(n * 0.99) - 1;
            if (p99Index < 0) p99Index = 0;
            if (p99Index >= n) p99Index = n - 1;
            float p99Dt = sortBuffer[p99Index];

            float avgDt = sumDt / n;
            float avgFps = avgDt > 0f ? 1f / avgDt : 0f;
            float minFps = maxDt > 0f ? 1f / maxDt : 0f;
            float low1PctFps = p99Dt > 0f ? 1f / p99Dt : 0f;

            int gen0 = GC.CollectionCount(0);
            int gen1 = GC.CollectionCount(1);
            int gen2 = GC.CollectionCount(2);

            bool inWorld = false;
            bool isHost = false;
            int playerCount = 0;
            int raftBlocks = 0;
            string sceneName = "";

            try
            {
                sceneName = SceneManager.GetActiveScene().name ?? "";
                Network_Player local = ComponentManager<Network_Player>.Value;
                inWorld = LoadSceneManager.IsGameSceneLoaded && local != null;
                if (inWorld)
                {
                    isHost = Raft_Network.IsHost;
                    Raft_Network net = local.Network ?? ComponentManager<Raft_Network>.Value;
                    if (net != null)
                        playerCount = net.PlayerCount;
                    RaftBounds bounds = ComponentManager<RaftBounds>.Value;
                    if (bounds != null && bounds.walkableBlocks != null)
                        raftBlocks = bounds.walkableBlocks.Count;
                }
            }
            catch
            {
                // Ignore transient scene load states.
            }

            int loadedMods = RefreshModsSnapshot();

            var sample = new MetricSample
            {
                TimestampUtc = DateTime.UtcNow.ToString("O"),
                UptimeSec = Time.realtimeSinceStartup - startedAt,
                FpsAvg = avgFps,
                FpsMin = minFps,
                Fps1PctLow = low1PctFps,
                FrameMsAvg = avgDt * 1000f,
                FrameMsMax = maxDt * 1000f,
                ManagedMemoryMb = GC.GetTotalMemory(false) / (1024f * 1024f),
                GcGen0Delta = gen0 - lastGen0,
                GcGen1Delta = gen1 - lastGen1,
                GcGen2Delta = gen2 - lastGen2,
                Scene = sceneName,
                InWorld = inWorld,
                IsHost = isHost,
                Focused = Application.isFocused,
                PlayerCount = playerCount,
                RaftBlocks = raftBlocks,
                LoadedModCount = loadedMods,
            };

            lastGen0 = gen0;
            lastGen1 = gen1;
            lastGen2 = gen2;

            lock (stateLock)
            {
                metricRing[metricHead] = sample;
                metricHead = (metricHead + 1) % MetricRingCapacity;
                if (metricCount < MetricRingCapacity) metricCount++;
                latestMetric = sample;
            }

            if (writer != null)
                writer.EnqueueLine(SerializeMetricRecord(sample));
        }

        private int RefreshModsSnapshot()
        {
            int loaded = 0;
            try
            {
                List<ModData> list = ModManagerPage.modList;
                if (list == null) return 0;

                var next = new List<ModSnapshot>(list.Count);
                for (int i = 0; i < list.Count; i++)
                {
                    ModData m = list[i];
                    if (m == null) continue;
                    string state = m.modinfo != null ? m.modinfo.modState.ToString() : "Unknown";
                    if (string.Equals(state, "running", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(state, "loaded", StringComparison.OrdinalIgnoreCase))
                        loaded++;
                    next.Add(new ModSnapshot
                    {
                        Name = m.jsonmodinfo != null ? (m.jsonmodinfo.name ?? "") : "",
                        Slug = m.jsonmodinfo != null ? (m.jsonmodinfo.slug ?? "") : "",
                        Version = m.jsonmodinfo != null ? (m.jsonmodinfo.version ?? "") : "",
                        Author = m.jsonmodinfo != null ? (m.jsonmodinfo.author ?? "") : "",
                        State = state,
                    });
                }

                lock (stateLock)
                {
                    modsSnapshot.Clear();
                    modsSnapshot.AddRange(next);
                }
            }
            catch
            {
                // Ignore if ModManagerPage is not initialized yet.
            }
            return loaded;
        }

        private void OnUnityLog(string condition, string stackTrace, LogType type)
        {
            string level;
            switch (type)
            {
                case LogType.Error:
                case LogType.Assert:
                    level = "error";
                    break;
                case LogType.Exception:
                    level = "exception";
                    break;
                case LogType.Warning:
                    level = "warning";
                    break;
                default:
                    level = "info";
                    break;
            }

            var entry = new LogEntry
            {
                TimestampUtc = DateTime.UtcNow.ToString("O"),
                Level = level,
                Message = condition ?? "",
                StackTrace = (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                    ? Truncate(stackTrace, 800)
                    : "",
            };

            lock (stateLock)
            {
                logSeq++;
                entry.Seq = logSeq;
                if (level == "error" || level == "exception") errorCount++;
                else if (level == "warning") warningCount++;

                logRing[logHead] = entry;
                logHead = (logHead + 1) % LogRingCapacity;
                if (logCount < LogRingCapacity) logCount++;
            }

            if (writer != null)
                writer.EnqueueLine(SerializeLogRecord(entry));
        }

        private static string Truncate(string text, int maxLen)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= maxLen) return text ?? "";
            return text.Substring(0, maxLen) + "...";
        }

        internal string BuildStatusJson(string sessionFile)
        {
            MetricSample latest;
            long errs;
            long warns;
            long totalLogs;
            lock (stateLock)
            {
                latest = latestMetric;
                errs = errorCount;
                warns = warningCount;
                totalLogs = logSeq;
            }

            var sb = new StringBuilder(512);
            sb.Append('{');
            sb.Append("\"mod\":"); JsonUtil.AppendEscaped(sb, ModMeta.Name);
            sb.Append(",\"version\":"); JsonUtil.AppendEscaped(sb, ModMeta.Version);
            sb.Append(",\"sessionFile\":"); JsonUtil.AppendEscaped(sb, sessionFile ?? "");
            sb.Append(",\"logTotal\":").Append(totalLogs);
            sb.Append(",\"warnings\":").Append(warns);
            sb.Append(",\"errors\":").Append(errs);
            sb.Append(",\"latest\":");
            if (latest == null) sb.Append("null");
            else AppendMetricObject(sb, latest);
            sb.Append('}');
            return sb.ToString();
        }

        internal string BuildMetricsJson(int limit)
        {
            if (limit <= 0 || limit > MetricRingCapacity) limit = MetricRingCapacity;
            var list = new List<MetricSample>(limit);
            lock (stateLock)
            {
                int take = metricCount < limit ? metricCount : limit;
                int start = (metricHead - take + MetricRingCapacity) % MetricRingCapacity;
                for (int i = 0; i < take; i++)
                    list.Add(metricRing[(start + i) % MetricRingCapacity]);
            }

            var sb = new StringBuilder(list.Count * 180 + 32);
            sb.Append("{\"count\":").Append(list.Count).Append(",\"samples\":[");
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0) sb.Append(',');
                AppendMetricObject(sb, list[i]);
            }
            sb.Append("]}");
            return sb.ToString();
        }

        internal string BuildModsJson()
        {
            List<ModSnapshot> copy;
            lock (stateLock)
            {
                copy = new List<ModSnapshot>(modsSnapshot);
            }

            var sb = new StringBuilder(copy.Count * 120 + 32);
            sb.Append("{\"count\":").Append(copy.Count).Append(",\"mods\":[");
            for (int i = 0; i < copy.Count; i++)
            {
                if (i > 0) sb.Append(',');
                ModSnapshot m = copy[i];
                sb.Append("{\"name\":"); JsonUtil.AppendEscaped(sb, m.Name);
                sb.Append(",\"slug\":"); JsonUtil.AppendEscaped(sb, m.Slug);
                sb.Append(",\"version\":"); JsonUtil.AppendEscaped(sb, m.Version);
                sb.Append(",\"author\":"); JsonUtil.AppendEscaped(sb, m.Author);
                sb.Append(",\"state\":"); JsonUtil.AppendEscaped(sb, m.State);
                sb.Append('}');
            }
            sb.Append("]}");
            return sb.ToString();
        }

        internal string BuildLogsJson(string levelFilter, string queryFilter, int limit)
        {
            if (limit <= 0 || limit > LogRingCapacity) limit = 200;
            var matched = new List<LogEntry>(limit);
            lock (stateLock)
            {
                int start = (logHead - logCount + LogRingCapacity) % LogRingCapacity;
                for (int i = 0; i < logCount; i++)
                {
                    LogEntry e = logRing[(start + i) % LogRingCapacity];
                    if (e == null) continue;
                    if (!string.IsNullOrEmpty(levelFilter))
                    {
                        if (string.Equals(levelFilter, "error", StringComparison.OrdinalIgnoreCase))
                        {
                            if (e.Level != "error" && e.Level != "exception") continue;
                        }
                        else if (!string.Equals(e.Level, levelFilter, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                    }
                    if (!string.IsNullOrEmpty(queryFilter) &&
                        e.Message.IndexOf(queryFilter, StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        continue;
                    }
                    matched.Add(e);
                }
            }

            int skip = matched.Count > limit ? matched.Count - limit : 0;
            int outCount = matched.Count - skip;
            var sb = new StringBuilder(outCount * 160 + 32);
            sb.Append("{\"count\":").Append(outCount).Append(",\"logs\":[");
            for (int i = skip; i < matched.Count; i++)
            {
                if (i > skip) sb.Append(',');
                AppendLogObject(sb, matched[i]);
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static string SerializeMetricRecord(MetricSample m)
        {
            var sb = new StringBuilder(220);
            sb.Append("{\"type\":\"metric\",\"data\":");
            AppendMetricObject(sb, m);
            sb.Append('}');
            return sb.ToString();
        }

        private static string SerializeLogRecord(LogEntry e)
        {
            var sb = new StringBuilder(220);
            sb.Append("{\"type\":\"log\",\"data\":");
            AppendLogObject(sb, e);
            sb.Append('}');
            return sb.ToString();
        }

        private static void AppendMetricObject(StringBuilder sb, MetricSample m)
        {
            sb.Append('{');
            sb.Append("\"ts\":"); JsonUtil.AppendEscaped(sb, m.TimestampUtc);
            sb.Append(",\"uptime\":").Append(JsonUtil.Num(m.UptimeSec, "0.0"));
            sb.Append(",\"fpsAvg\":").Append(JsonUtil.Num(m.FpsAvg, "0.0"));
            sb.Append(",\"fpsMin\":").Append(JsonUtil.Num(m.FpsMin, "0.0"));
            sb.Append(",\"fps1PctLow\":").Append(JsonUtil.Num(m.Fps1PctLow, "0.0"));
            sb.Append(",\"frameMsAvg\":").Append(JsonUtil.Num(m.FrameMsAvg, "0.00"));
            sb.Append(",\"frameMsMax\":").Append(JsonUtil.Num(m.FrameMsMax, "0.00"));
            sb.Append(",\"memMb\":").Append(JsonUtil.Num(m.ManagedMemoryMb, "0.0"));
            sb.Append(",\"gc0\":").Append(m.GcGen0Delta);
            sb.Append(",\"gc1\":").Append(m.GcGen1Delta);
            sb.Append(",\"gc2\":").Append(m.GcGen2Delta);
            sb.Append(",\"scene\":"); JsonUtil.AppendEscaped(sb, m.Scene);
            sb.Append(",\"inWorld\":").Append(m.InWorld ? "true" : "false");
            sb.Append(",\"isHost\":").Append(m.IsHost ? "true" : "false");
            sb.Append(",\"focused\":").Append(m.Focused ? "true" : "false");
            sb.Append(",\"players\":").Append(m.PlayerCount);
            sb.Append(",\"raftBlocks\":").Append(m.RaftBlocks);
            sb.Append(",\"loadedMods\":").Append(m.LoadedModCount);
            sb.Append('}');
        }

        private static void AppendLogObject(StringBuilder sb, LogEntry e)
        {
            sb.Append('{');
            sb.Append("\"seq\":").Append(e.Seq);
            sb.Append(",\"ts\":"); JsonUtil.AppendEscaped(sb, e.TimestampUtc);
            sb.Append(",\"level\":"); JsonUtil.AppendEscaped(sb, e.Level);
            sb.Append(",\"message\":"); JsonUtil.AppendEscaped(sb, e.Message);
            if (!string.IsNullOrEmpty(e.StackTrace))
            {
                sb.Append(",\"stack\":"); JsonUtil.AppendEscaped(sb, e.StackTrace);
            }
            sb.Append('}');
        }
    }
}
