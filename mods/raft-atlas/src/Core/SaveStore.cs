using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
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
        public int SchemaVersion = 1;
        public List<long> ExploredCells = new List<long>();
        public List<StoryIslandRecord> StoryIslands = new List<StoryIslandRecord>();
        public List<AtlasMarker> Markers = new List<AtlasMarker>();
    }

    internal sealed class SaveStore
    {
        internal const float FogCellSize = 40f;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private readonly string worldsDir;
        private string currentWorldId;
        private bool dirty;
        private float nextAutoSaveTime;

        internal readonly HashSet<long> ExploredCells = new HashSet<long>();
        internal readonly Dictionary<ChunkPointType, StoryIslandRecord> StoryIslands = new Dictionary<ChunkPointType, StoryIslandRecord>();
        internal readonly List<AtlasMarker> Markers = new List<AtlasMarker>();

        internal int FogRevision { get; private set; }
        internal int MarkersRevision { get; private set; }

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

        internal void LoadForWorld(string worldId)
        {
            if (string.IsNullOrEmpty(worldId)) worldId = "default";
            if (currentWorldId == worldId) return;

            FlushIfDirty();
            ClearMemory();
            currentWorldId = worldId;

            try
            {
                string path = WorldFilePath(worldId);
                if (!File.Exists(path)) return;
                string json = File.ReadAllText(path, Utf8NoBom);
                var data = JsonUtility.FromJson<WorldSaveData>(json);
                if (data == null) return;

                if (data.ExploredCells != null)
                {
                    for (int i = 0; i < data.ExploredCells.Count; i++)
                        ExploredCells.Add(data.ExploredCells[i]);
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

        internal bool IsExplored(float absX, float absZ)
        {
            return ExploredCells.Contains(PackCell(WorldToCell(absX), WorldToCell(absZ)));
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

        internal void TickAutoSave()
        {
            if (!dirty || string.IsNullOrEmpty(currentWorldId)) return;
            if (Time.unscaledTime < nextAutoSaveTime) return;
            nextAutoSaveTime = Time.unscaledTime + 15f;
            FlushIfDirty();
        }

        internal void FlushIfDirty()
        {
            if (!dirty || string.IsNullOrEmpty(currentWorldId)) return;
            dirty = false;
            try
            {
                Directory.CreateDirectory(worldsDir);
                var data = new WorldSaveData();
                foreach (var cell in ExploredCells) data.ExploredCells.Add(cell);
                foreach (var rec in StoryIslands.Values) data.StoryIslands.Add(rec);
                data.Markers.AddRange(Markers);

                string path = WorldFilePath(currentWorldId);
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, JsonUtility.ToJson(data), Utf8NoBom);
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch (Exception e)
            {
                Debug.LogError($"[RaftAtlas] Failed to save world data: {e}");
            }
        }

        private void ClearMemory()
        {
            ExploredCells.Clear();
            StoryIslands.Clear();
            Markers.Clear();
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
