using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace RaftTelemetry
{
    // Background JSONL writer with bounded queue, per-file size rotation, and session count retention.
    internal sealed class TelemetryWriter
    {
        private const int MaxQueueSize = 4096;

        private readonly ConcurrentQueue<string> queue = new ConcurrentQueue<string>();
        private readonly AutoResetEvent signal = new AutoResetEvent(false);
        private readonly string sessionsDir;
        private readonly string sessionPrefix;
        private readonly int maxSessions;
        private readonly long maxFileBytes;

        private Thread worker;
        private volatile bool running;
        private volatile string currentPath;
        private int partIndex;
        private int queuedCount;

        public string SessionFilePath => currentPath;

        public TelemetryWriter(string directory, int maxSessionsToKeep, int maxFileSizeMb)
        {
            sessionsDir = directory;
            maxSessions = maxSessionsToKeep < 1 ? 10 : maxSessionsToKeep;
            maxFileBytes = (maxFileSizeMb < 1 ? 20L : maxFileSizeMb) * 1024L * 1024L;

            if (!Directory.Exists(sessionsDir))
                Directory.CreateDirectory(sessionsDir);

            CleanupOldSessions(sessionsDir, maxSessions - 1);
            sessionPrefix = "session-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            currentPath = BuildPartPath(0);
        }

        public void Start()
        {
            if (running) return;
            running = true;
            worker = new Thread(RunLoop)
            {
                IsBackground = true,
                Name = "RaftTelemetry-Writer",
            };
            worker.Start();
        }

        public void EnqueueLine(string jsonLine)
        {
            if (!running || string.IsNullOrEmpty(jsonLine)) return;
            if (Interlocked.Increment(ref queuedCount) > MaxQueueSize)
            {
                Interlocked.Decrement(ref queuedCount);
                return;
            }
            queue.Enqueue(jsonLine);
            signal.Set();
        }

        public void Stop()
        {
            if (!running) return;
            running = false;
            signal.Set();
            if (worker != null && worker.IsAlive)
            {
                try { worker.Join(1500); }
                catch { }
            }
            signal.Close();
        }

        private string BuildPartPath(int part)
        {
            string name = part == 0
                ? sessionPrefix + ".jsonl"
                : sessionPrefix + "-p" + part + ".jsonl";
            return Path.Combine(sessionsDir, name);
        }

        private void RunLoop()
        {
            FileStream stream = null;
            StreamWriter writer = null;
            try
            {
                OpenWriter(out stream, out writer);
                while (running || !queue.IsEmpty)
                {
                    bool wrote = false;
                    string line;
                    while (queue.TryDequeue(out line))
                    {
                        Interlocked.Decrement(ref queuedCount);
                        writer.WriteLine(line);
                        wrote = true;

                        if (stream.Length >= maxFileBytes)
                        {
                            writer.Flush();
                            writer.Dispose();
                            stream.Dispose();
                            partIndex++;
                            CleanupOldSessions(sessionsDir, maxSessions - 1);
                            currentPath = BuildPartPath(partIndex);
                            OpenWriter(out stream, out writer);
                            wrote = false;
                        }
                    }
                    if (wrote) writer.Flush();
                    if (running) signal.WaitOne(500);
                }
                if (writer != null) writer.Flush();
            }
            catch
            {
                // Never crash the game if disk I/O fails.
            }
            finally
            {
                if (writer != null) { try { writer.Dispose(); } catch { } }
                if (stream != null) { try { stream.Dispose(); } catch { } }
            }
        }

        private void OpenWriter(out FileStream stream, out StreamWriter writer)
        {
            stream = new FileStream(currentPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
            writer = new StreamWriter(stream, new UTF8Encoding(false));
        }

        private static void CleanupOldSessions(string dir, int keepCount)
        {
            try
            {
                if (keepCount < 0) keepCount = 0;
                var files = new DirectoryInfo(dir)
                    .GetFiles("session-*.jsonl")
                    .OrderByDescending(f => f.LastWriteTimeUtc)
                    .ToList();
                for (int i = keepCount; i < files.Count; i++)
                {
                    try { files[i].Delete(); }
                    catch { }
                }
            }
            catch
            {
            }
        }
    }
}
