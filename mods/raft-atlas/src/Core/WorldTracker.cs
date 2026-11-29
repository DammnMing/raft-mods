using System.Collections.Generic;
using UnityEngine;

namespace RaftAtlas.Core
{
    internal sealed class ActiveIsland
    {
        internal ChunkPointType Type;
        internal Vector3 AbsPos;
        internal float ApproxRadius;
        internal bool Explored;
    }

    internal sealed class RemoteTeammate
    {
        internal string Name;
        internal Vector3 AbsPos;
    }

    // Read-only data source interface reserved for future extensions such as an optional minimap.
    internal interface IMapDataSource
    {
        bool InWorld { get; }
        Vector3 PlayerAbsPos { get; }
        float PlayerYawDeg { get; }
        bool HasRaft { get; }
        Vector3 RaftAbsPos { get; }
        float RaftYawDeg { get; }
        IReadOnlyList<ActiveIsland> ActiveIslands { get; }
        IReadOnlyCollection<StoryIslandRecord> StoryIslands { get; }
        IReadOnlyList<RemoteTeammate> Teammates { get; }
        IReadOnlyList<AtlasMarker> Markers { get; }
        int FogRevision { get; }
        int MarkersRevision { get; }
        bool IsExplored(float absX, float absZ);
    }

    internal sealed class WorldTracker : IMapDataSource
    {
        internal const float RevealRadiusMeters = 220f;
        internal const float StoryUnlockDistanceMeters = 250f;

        private readonly WorldCoords coords;
        private readonly SaveStore store;
        private readonly List<ActiveIsland> activeIslands = new List<ActiveIsland>();
        private readonly List<ActiveIsland> activeIslandPool = new List<ActiveIsland>();
        private readonly List<RemoteTeammate> teammates = new List<RemoteTeammate>();
        private readonly List<RemoteTeammate> teammatePool = new List<RemoteTeammate>();

        private Camera cachedMainCam;
        private float nextSampleTime;
        private float nextIslandScanTime;
        private Vector3 lastSampleAbsPos = new Vector3(float.NaN, 0f, 0f);

        internal WorldTracker(WorldCoords coords, SaveStore store)
        {
            this.coords = coords;
            this.store = store;
        }

        public bool InWorld { get; private set; }
        public Vector3 PlayerAbsPos { get; private set; }
        public float PlayerYawDeg { get; private set; }
        public bool HasRaft { get; private set; }
        public Vector3 RaftAbsPos { get; private set; }
        public float RaftYawDeg { get; private set; }
        public IReadOnlyList<ActiveIsland> ActiveIslands => activeIslands;
        public IReadOnlyCollection<StoryIslandRecord> StoryIslands => store.StoryIslands.Values;
        public IReadOnlyList<RemoteTeammate> Teammates => teammates;
        public IReadOnlyList<AtlasMarker> Markers => store.Markers;
        public int FogRevision => store.FogRevision;
        public int MarkersRevision => store.MarkersRevision;

        public bool IsExplored(float absX, float absZ) => store.IsExplored(absX, absZ);

        internal void OnWorldLoaded()
        {
            InWorld = true;
            coords.Reset();
            coords.Attach();

            string worldId = SaveAndLoad.WorldGuid.ToString();
            if (worldId == "00000000-0000-0000-0000-000000000000" && !string.IsNullOrEmpty(SaveAndLoad.CurrentGameFileName))
                worldId = SaveAndLoad.CurrentGameFileName;
            store.LoadForWorld(worldId);

            nextSampleTime = 0f;
            nextIslandScanTime = 0f;
            lastSampleAbsPos = new Vector3(float.NaN, 0f, 0f);
            UpdateRealtimeTransforms();
            SampleNow();
            ScanChunkPoints();
        }

        internal void OnWorldUnloaded()
        {
            InWorld = false;
            cachedMainCam = null;
            coords.Reset();
            store.UnloadWorld();
            activeIslands.Clear();
            teammates.Clear();
            HasRaft = false;
        }

        internal void Tick()
        {
            if (!InWorld) return;
            coords.Attach();
            UpdateRealtimeTransforms();

            float now = Time.unscaledTime;
            if (now >= nextSampleTime)
            {
                nextSampleTime = now + 0.5f;
                SampleNow();
            }

            if (now >= nextIslandScanTime)
            {
                nextIslandScanTime = now + 1.5f;
                ScanChunkPoints();
            }

            store.TickAutoSave();
        }

        private void UpdateRealtimeTransforms()
        {
            var network = ComponentManager<Raft_Network>.Value;
            var localPlayer = network != null ? network.GetLocalPlayer() : null;
            if (localPlayer != null)
            {
                PlayerAbsPos = coords.ToAbs(localPlayer.transform.position);
                if (cachedMainCam == null || !cachedMainCam.isActiveAndEnabled)
                    cachedMainCam = Camera.main;
                PlayerYawDeg = cachedMainCam != null ? cachedMainCam.transform.eulerAngles.y : localPlayer.transform.eulerAngles.y;
            }

            var raft = ComponentManager<Raft>.Value;
            if (raft != null)
            {
                HasRaft = true;
                RaftAbsPos = coords.ToAbs(raft.transform.position);
                RaftYawDeg = raft.transform.eulerAngles.y;
            }
            else
            {
                HasRaft = false;
            }

            teammates.Clear();
            if (network != null && network.remoteUsers != null)
            {
                int mateIdx = 0;
                foreach (var pair in network.remoteUsers)
                {
                    var peer = pair.Value;
                    if (peer == null || peer == localPlayer) continue;
                    string name = peer.characterSettings != null && !string.IsNullOrEmpty(peer.characterSettings.Name)
                        ? peer.characterSettings.Name
                        : "Teammate";
                    RemoteTeammate tm;
                    if (mateIdx < teammatePool.Count)
                    {
                        tm = teammatePool[mateIdx];
                    }
                    else
                    {
                        tm = new RemoteTeammate();
                        teammatePool.Add(tm);
                    }
                    mateIdx++;
                    tm.Name = name;
                    tm.AbsPos = coords.ToAbs(peer.transform.position);
                    teammates.Add(tm);
                }
            }
        }

        private void SampleNow()
        {
            if (float.IsNaN(lastSampleAbsPos.x) || (PlayerAbsPos - lastSampleAbsPos).sqrMagnitude >= 64f)
            {
                lastSampleAbsPos = PlayerAbsPos;
                store.RevealCircle(PlayerAbsPos, RevealRadiusMeters);
            }

            for (int i = 0; i < teammates.Count; i++)
                store.RevealCircle(teammates[i].AbsPos, RevealRadiusMeters * 0.7f);
        }

        private void ScanChunkPoints()
        {
            activeIslands.Clear();
            var chunkManager = ComponentManager<ChunkManager>.Value;
            if (chunkManager == null || chunkManager.chunkPoints == null) return;

            List<ChunkPointType> unlockedTypes = NoteBook.unlockedChunkPointType;
            int islandIdx = 0;

            foreach (var pair in chunkManager.chunkPoints)
            {
                var type = pair.Key;
                var list = pair.Value;
                if (list == null || type == ChunkPointType.None) continue;

                bool isStory = StoryLandmarks.IsStory(type);
                bool notebookUnlocked = unlockedTypes != null && unlockedTypes.Contains(type);

                for (int i = 0; i < list.Count; i++)
                {
                    var cp = list[i];
                    if (cp == null) continue;
                    Vector3 absPos = coords.ToAbs(cp.worldPosition);

                    if (isStory)
                    {
                        float distSq = (absPos - PlayerAbsPos).sqrMagnitude;
                        bool unlocked = notebookUnlocked || distSq <= StoryUnlockDistanceMeters * StoryUnlockDistanceMeters;
                        store.UpsertStoryIsland(type, absPos, unlocked);
                    }
                    else
                    {
                        float radius = EstimateIslandRadius(type);
                        bool explored = store.IsExplored(absPos.x, absPos.z);
                        ActiveIsland ai;
                        if (islandIdx < activeIslandPool.Count)
                        {
                            ai = activeIslandPool[islandIdx];
                        }
                        else
                        {
                            ai = new ActiveIsland();
                            activeIslandPool.Add(ai);
                        }
                        islandIdx++;
                        ai.Type = type;
                        ai.AbsPos = absPos;
                        ai.ApproxRadius = radius;
                        ai.Explored = explored;
                        activeIslands.Add(ai);
                    }
                }
            }
        }

        private static float EstimateIslandRadius(ChunkPointType type)
        {
            switch (type)
            {
                case ChunkPointType.Landmark_Big:
                    return 95f;
                case ChunkPointType.Landmark_Small:
                    return 48f;
                case ChunkPointType.Landmark_Pilot:
                case ChunkPointType.Landmark_Boat:
                    return 40f;
                default:
                    return 28f;
            }
        }
    }
}
