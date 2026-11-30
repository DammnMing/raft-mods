using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using UnityEngine;

namespace RaftAtlas.Core
{
    public enum MarkerIconType
    {
        Flag = 0,
        Chest = 1,
        Danger = 2,
        Camp = 3,
    }

    public enum MarkerAnchorKind
    {
        Sea = 0,
        StoryIsland = 1,
        RegularIsland = 2,
        Raft = 3,
    }

    [Serializable]
    public sealed class AtlasMarker
    {
        public string Id;
        public string Name;
        public MarkerIconType Icon;
        public float X;
        public float Y;
        public float Z;
        public bool Shared;
        public bool Tracked = true;
        public string Author = "";
        public long UpdatedAtUtc;

        // Landmark / raft anchoring metadata
        public MarkerAnchorKind AnchorKind = MarkerAnchorKind.Sea;
        public int AnchorStoryType;
        public float AnchorOffsetX;
        public float AnchorOffsetZ;

        // Runtime-only binding to a loaded regular island ChunkPoint instance
        [NonSerialized] public int RuntimeIslandKey;

        public Vector3 GetAbsPos() => new Vector3(X, Y, Z);

        public void SetAbsPos(Vector3 value)
        {
            X = value.x;
            Y = value.y;
            Z = value.z;
        }
    }

    [Serializable]
    public sealed class StoryIslandRecord
    {
        public int ChunkType;
        public float X;
        public float Z;
        public bool Unlocked;

        public ChunkPointType GetChunkType() => (ChunkPointType)ChunkType;

        public Vector3 GetAbsPos() => new Vector3(X, 0f, Z);
    }

    [Serializable]
    internal sealed class WorldSaveData
    {
        public int SchemaVersion = 2;
        public float ShiftX = 0f;
        public float ShiftZ = 0f;
        public List<long> ExploredCells = new List<long>();
        public List<StoryIslandRecord> StoryIslands = new List<StoryIslandRecord>();
        public List<AtlasMarker> Markers = new List<AtlasMarker>();
    }

    internal sealed class SaveStore
    {
        internal const float FogCellSize = 40f;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private readonly string worldsDir;
        private readonly object ioLock = new object();
        private readonly List<long> pruneScratch = new List<long>();
        private volatile bool asyncSaveInFlight;
        private string currentWorldId;
        private bool dirty;
        private float nextAutoSaveTime;

        internal readonly HashSet<long> ExploredCells = new HashSet<long>();
        internal readonly Dictionary<ChunkPointType, StoryIslandRecord> StoryIslands = new Dictionary<ChunkPointType, StoryIslandRecord>();
        internal readonly List<AtlasMarker> Markers = new List<AtlasMarker>();

        internal int FogRevision { get; private set; }
        internal int MarkersRevision { get; private set; }
        internal int LoadedSchemaVersion { get; private set; }
        internal Vector3 SavedShift { get; private set; }

        internal SaveStore(string dataDir)
        {
            worldsDir = Path.Combine(dataDir, "worlds");
        }

        internal static long PackCell(int cx, int cz)
        {
            return ((long)cx << 32) | (uint)cz;
        }

        internal static void UnpackCell(long key, out int cx, out int cz)
        {
            cx = (int)(key >> 32);
            cz = (int)(key & 0xFFFFFFFFL);
        }

        internal static int WorldToCell(float coord)
        {
            return Mathf.FloorToInt(coord / FogCellSize);
        }

        internal void SetShift(Vector3 shift)
        {
            if ((SavedShift - shift).sqrMagnitude > 0.01f)
            {
                SavedShift = shift;
                dirty = true;
            }
        }

        internal void LoadForWorld(string worldId)
        {
            if (string.IsNullOrEmpty(worldId)) worldId = "default";
            if (currentWorldId == worldId) return;

            FlushIfDirty();
            ClearMemory();
            currentWorldId = worldId;
            LoadedSchemaVersion = 2;

            try
            {
                string path = WorldFilePath(worldId);
                if (!File.Exists(path)) return;
                string json = File.ReadAllText(path, Utf8NoBom);
                var data = JsonUtility.FromJson<WorldSaveData>(json);
                if (data == null) return;

                LoadedSchemaVersion = data.SchemaVersion;
                if (data.SchemaVersion >= 2)
                {
                    SavedShift = new Vector3(data.ShiftX, 0f, data.ShiftZ);
                    if (data.ExploredCells != null)
                    {
                        for (int i = 0; i < data.ExploredCells.Count; i++)
                            ExploredCells.Add(data.ExploredCells[i]);
                    }
                }
                else
                {
                    // Legacy v1 saves had inverted WorldShift sign; discard corrupted fog and reset shift.
                    SavedShift = Vector3.zero;
                    dirty = true;
                }

                if (data.StoryIslands != null)
                {
                    for (int i = 0; i < data.StoryIslands.Count; i++)
                    {
                        var rec = data.StoryIslands[i];
                        if (rec != null && StoryLandmarks.IsStory(rec.GetChunkType()))
                            StoryIslands[rec.GetChunkType()] = rec;
                    }
                }

                if (data.Markers != null)
                {
                    for (int i = 0; i < data.Markers.Count; i++)
                    {
                        var m = data.Markers[i];
                        if (m != null && !string.IsNullOrEmpty(m.Id))
                            Markers.Add(m);
                    }
                }

                FogRevision++;
                MarkersRevision++;
            }
            catch (Exception e)
            {
                Debug.LogError($"[RaftAtlas] Failed to load world save {worldId}: {e}");
            }
        }

        internal void UnloadWorld()
        {
            FlushIfDirty();
            ClearMemory();
            currentWorldId = null;
        }

        internal bool RevealCircle(Vector3 absPos, float radius)
        {
            int minX = WorldToCell(absPos.x - radius);
            int maxX = WorldToCell(absPos.x + radius);
            int minZ = WorldToCell(absPos.z - radius);
            int maxZ = WorldToCell(absPos.z + radius);
            float rSq = radius * radius;
            bool changed = false;

            for (int cx = minX; cx <= maxX; cx++)
            {
                float wx = (cx + 0.5f) * FogCellSize;
                float dx = wx - absPos.x;
                for (int cz = minZ; cz <= maxZ; cz++)
                {
                    float wz = (cz + 0.5f) * FogCellSize;
                    float dz = wz - absPos.z;
                    if (dx * dx + dz * dz > rSq) continue;
                    if (ExploredCells.Add(PackCell(cx, cz)))
                        changed = true;
                }
            }

            if (changed)
            {
                FogRevision++;
                dirty = true;
            }
            return changed;
        }

        internal bool PruneExploredOutside(Vector3 centerAbs, float maxRadiusMeters)
        {
            if (ExploredCells.Count == 0) return false;
            float maxSq = maxRadiusMeters * maxRadiusMeters;
            pruneScratch.Clear();

            foreach (long key in ExploredCells)
            {
                UnpackCell(key, out int cx, out int cz);
                float wx = (cx + 0.5f) * FogCellSize;
                float wz = (cz + 0.5f) * FogCellSize;
                float dx = wx - centerAbs.x;
                float dz = wz - centerAbs.z;
                if (dx * dx + dz * dz > maxSq)
                    pruneScratch.Add(key);
            }

            if (pruneScratch.Count == 0) return false;

            for (int i = 0; i < pruneScratch.Count; i++)
                ExploredCells.Remove(pruneScratch[i]);
            pruneScratch.Clear();

            FogRevision++;
            dirty = true;
            return true;
        }

        internal bool IsExplored(float absX, float absZ)
        {
            return ExploredCells.Contains(PackCell(WorldToCell(absX), WorldToCell(absZ)));
        }

        internal bool IsExploredCell(int cx, int cz)
        {
            return ExploredCells.Contains(PackCell(cx, cz));
        }

        internal void UpsertStoryIsland(ChunkPointType type, Vector3 absPos, bool unlocked)
        {
            if (!StoryLandmarks.IsStory(type)) return;
            if (!StoryIslands.TryGetValue(type, out var rec))
            {
                rec = new StoryIslandRecord
                {
                    ChunkType = (int)type,
                    X = absPos.x,
                    Z = absPos.z,
                    Unlocked = unlocked,
                };
                StoryIslands[type] = rec;
                dirty = true;
                return;
            }

            bool moved = (rec.GetAbsPos() - new Vector3(absPos.x, 0f, absPos.z)).sqrMagnitude > 25f;
            if (moved)
            {
                rec.X = absPos.x;
                rec.Z = absPos.z;
                dirty = true;
            }
            if (unlocked && !rec.Unlocked)
            {
                rec.Unlocked = true;
                dirty = true;
            }
        }

        internal void UpsertMarker(AtlasMarker marker)
        {
            if (marker == null || string.IsNullOrEmpty(marker.Id)) return;
            for (int i = 0; i < Markers.Count; i++)
            {
                if (Markers[i].Id == marker.Id)
                {
                    if (marker.UpdatedAtUtc >= Markers[i].UpdatedAtUtc)
                    {
                        Markers[i] = marker;
                        MarkersRevision++;
                        dirty = true;
                    }
                    return;
                }
            }
            Markers.Add(marker);
            MarkersRevision++;
            dirty = true;
        }

        internal bool RemoveMarker(string id)
        {
            for (int i = 0; i < Markers.Count; i++)
            {
                if (Markers[i].Id == id)
                {
                    Markers.RemoveAt(i);
                    MarkersRevision++;
                    dirty = true;
                    return true;
                }
            }
            return false;
        }

        internal AtlasMarker FindMarker(string id)
        {
            for (int i = 0; i < Markers.Count; i++)
                if (Markers[i].Id == id) return Markers[i];
            return null;
        }

        internal void MarkDirty()
        {
            dirty = true;
        }

        internal void TickAutoSave()
        {
            if (!dirty || string.IsNullOrEmpty(currentWorldId)) return;
            if (Time.unscaledTime < nextAutoSaveTime) return;
            nextAutoSaveTime = Time.unscaledTime + 30f;
            FlushAsync();
        }

        internal void FlushAsync()
        {
            if (!dirty || asyncSaveInFlight || string.IsNullOrEmpty(currentWorldId)) return;
            dirty = false;
            asyncSaveInFlight = true;

            string worldId = currentWorldId;
            Vector3 shiftCopy = SavedShift;
            long[] cellsCopy = new long[ExploredCells.Count];
            ExploredCells.CopyTo(cellsCopy);

            var storiesCopy = new StoryIslandRecord[StoryIslands.Count];
            int si = 0;
            foreach (var rec in StoryIslands.Values)
            {
                storiesCopy[si++] = new StoryIslandRecord
                {
                    ChunkType = rec.ChunkType,
                    X = rec.X,
                    Z = rec.Z,
                    Unlocked = rec.Unlocked,
                };
            }

            var markersCopy = new AtlasMarker[Markers.Count];
            for (int i = 0; i < Markers.Count; i++)
            {
                var m = Markers[i];
                markersCopy[i] = new AtlasMarker
                {
                    Id = m.Id,
                    Name = m.Name,
                    Icon = m.Icon,
                    X = m.X,
                    Y = m.Y,
                    Z = m.Z,
                    Shared = m.Shared,
                    Tracked = m.Tracked,
                    Author = m.Author,
                    UpdatedAtUtc = m.UpdatedAtUtc,
                    AnchorKind = m.AnchorKind,
                    AnchorStoryType = m.AnchorStoryType,
                    AnchorOffsetX = m.AnchorOffsetX,
                    AnchorOffsetZ = m.AnchorOffsetZ,
                };
            }

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    WriteSnapshotToDisk(worldId, shiftCopy, cellsCopy, storiesCopy, markersCopy);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[RaftAtlas] Failed to save world data asynchronously: {e}");
                }
                finally
                {
                    asyncSaveInFlight = false;
                }
            });
        }

        internal void FlushIfDirty()
        {
            if (!dirty || string.IsNullOrEmpty(currentWorldId)) return;
            dirty = false;
            try
            {
                long[] cellsCopy = new long[ExploredCells.Count];
                ExploredCells.CopyTo(cellsCopy);

                var storiesCopy = new StoryIslandRecord[StoryIslands.Count];
                int si = 0;
                foreach (var rec in StoryIslands.Values)
                    storiesCopy[si++] = rec;

                var markersCopy = Markers.ToArray();
                WriteSnapshotToDisk(currentWorldId, SavedShift, cellsCopy, storiesCopy, markersCopy);
            }
            catch (Exception e)
            {
                Debug.LogError($"[RaftAtlas] Failed to save world data: {e}");
            }
        }

        private void WriteSnapshotToDisk(string worldId, Vector3 shift, long[] cells, StoryIslandRecord[] stories, AtlasMarker[] markers)
        {
            string json = BuildSaveJson(shift, cells, stories, markers);
            string path = WorldFilePath(worldId);
            string tmp = path + ".tmp";
            lock (ioLock)
            {
                Directory.CreateDirectory(worldsDir);
                File.WriteAllText(tmp, json, Utf8NoBom);
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
        }

        private static string BuildSaveJson(Vector3 shift, long[] cells, StoryIslandRecord[] stories, AtlasMarker[] markers)
        {
            var sb = new StringBuilder(1024 + cells.Length * 14 + markers.Length * 160);
            sb.Append("{\"SchemaVersion\":2,\"ShiftX\":").Append(shift.x.ToString("R", CultureInfo.InvariantCulture));
            sb.Append(",\"ShiftZ\":").Append(shift.z.ToString("R", CultureInfo.InvariantCulture));
            sb.Append(",\"ExploredCells\":[");
            for (int i = 0; i < cells.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(cells[i].ToString(CultureInfo.InvariantCulture));
            }
            sb.Append("],\"StoryIslands\":[");
            for (int i = 0; i < stories.Length; i++)
            {
                var r = stories[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"ChunkType\":").Append(r.ChunkType.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"X\":").Append(r.X.ToString("R", CultureInfo.InvariantCulture));
                sb.Append(",\"Z\":").Append(r.Z.ToString("R", CultureInfo.InvariantCulture));
                sb.Append(",\"Unlocked\":").Append(r.Unlocked ? "true}" : "false}");
            }
            sb.Append("],\"Markers\":[");
            for (int i = 0; i < markers.Length; i++)
            {
                var m = markers[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"Id\":\"");
                AppendEscapedJson(sb, m.Id);
                sb.Append("\",\"Name\":\"");
                AppendEscapedJson(sb, m.Name);
                sb.Append("\",\"Icon\":").Append(((int)m.Icon).ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"X\":").Append(m.X.ToString("R", CultureInfo.InvariantCulture));
                sb.Append(",\"Y\":").Append(m.Y.ToString("R", CultureInfo.InvariantCulture));
                sb.Append(",\"Z\":").Append(m.Z.ToString("R", CultureInfo.InvariantCulture));
                sb.Append(",\"Shared\":").Append(m.Shared ? "true" : "false");
                sb.Append(",\"Tracked\":").Append(m.Tracked ? "true" : "false");
                sb.Append(",\"Author\":\"");
                AppendEscapedJson(sb, m.Author);
                sb.Append("\",\"UpdatedAtUtc\":").Append(m.UpdatedAtUtc.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"AnchorKind\":").Append(((int)m.AnchorKind).ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"AnchorStoryType\":").Append(m.AnchorStoryType.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"AnchorOffsetX\":").Append(m.AnchorOffsetX.ToString("R", CultureInfo.InvariantCulture));
                sb.Append(",\"AnchorOffsetZ\":").Append(m.AnchorOffsetZ.ToString("R", CultureInfo.InvariantCulture));
                sb.Append('}');
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static void AppendEscapedJson(StringBuilder sb, string s)
        {
            if (string.IsNullOrEmpty(s)) return;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ')
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            sb.Append(c);
                        break;
                }
            }
        }

        private void ClearMemory()
        {
            ExploredCells.Clear();
            StoryIslands.Clear();
            Markers.Clear();
            SavedShift = Vector3.zero;
            dirty = false;
            FogRevision++;
            MarkersRevision++;
        }

        private string WorldFilePath(string worldId)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
                worldId = worldId.Replace(c, '_');
            return Path.Combine(worldsDir, worldId + ".json");
        }
    }
}
