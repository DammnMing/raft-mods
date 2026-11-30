using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace RaftAtlas.Core
{
    internal enum MapTrackKind
    {
        None = 0,
        StoryIsland = 1,
        RegularIsland = 2,
        Raft = 3,
        Teammate = 4,
    }

    internal sealed class ActiveIsland
    {
        internal int InstanceKey;
        internal ChunkPointType Type;
        internal string SpriteKey;
        internal Vector3 AbsPos;
        internal float ApproxRadius;
        internal bool Explored;
    }

    internal sealed class RemoteTeammate
    {
        internal string Name;
        internal Vector3 AbsPos;
    }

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
        IReadOnlyList<Vector3> WakeTrail { get; }
        int FogRevision { get; }
        int MarkersRevision { get; }
        bool IsExplored(float absX, float absZ);
        Vector3 ResolveMarkerAbsPos(AtlasMarker marker, out bool anchorValid);

        MapTrackKind TrackKind { get; }
        bool IsEntityTracked(MapTrackKind kind, int idOrType, string nameKey);
        void SetTrackedEntity(MapTrackKind kind, int idOrType, string nameKey, string displayName, string spriteKey);
        void ClearTrackedEntity();
        bool TryResolveTrackedEntity(out Vector3 absPos, out string label, out string spriteKey, out Color tint);
    }

    internal sealed class WorldTracker : IMapDataSource
    {
        internal const float ActiveSeaRadiusMeters = 2200f;
        internal const float PruneRadiusMeters = 2450f;
        internal const float RevealRadiusMeters = 260f;
        internal const float StoryUnlockDistanceMeters = 260f;
        internal const float WakeMaxLengthMeters = 600f;
        internal const float WakeStepMeters = 18f;

        private readonly WorldCoords coords;
        private readonly SaveStore store;
        private readonly List<ActiveIsland> activeIslands = new List<ActiveIsland>();
        private readonly List<ActiveIsland> activeIslandPool = new List<ActiveIsland>();
        private readonly List<RemoteTeammate> teammates = new List<RemoteTeammate>();
        private readonly List<RemoteTeammate> teammatePool = new List<RemoteTeammate>();
        private readonly List<Vector3> wakeTrail = new List<Vector3>(48);

        private Camera cachedMainCam;
        private float nextSampleTime;
        private float nextIslandScanTime;
        private float nextPruneTime;
        private float worldLoadedAtTime;
        private Vector3 lastSampleAbsPos = new Vector3(float.NaN, 0f, 0f);
        private bool shiftSubscribed;

        // Universal non-marker 3D tracking target
        private MapTrackKind trackKind;
        private int trackIdOrType;
        private string trackNameKey = "";
        private string trackDisplayName = "";
        private string trackSpriteKey = "track_target";

        internal event Action<string> OnAutoRemovedSharedMarker;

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
        public IReadOnlyList<Vector3> WakeTrail => wakeTrail;
        public int FogRevision => store.FogRevision;
        public int MarkersRevision => store.MarkersRevision;
        public MapTrackKind TrackKind => trackKind;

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

            if (store.LoadedSchemaVersion >= 2)
                coords.SetAccumulatedShift(store.SavedShift);

            if (!shiftSubscribed)
            {
                coords.OnShiftChanged += HandleCoordsShiftChanged;
                shiftSubscribed = true;
            }

            worldLoadedAtTime = Time.unscaledTime;
            nextSampleTime = 0f;
            nextIslandScanTime = 0f;
            nextPruneTime = Time.unscaledTime + 4.0f;
            lastSampleAbsPos = new Vector3(float.NaN, 0f, 0f);
            wakeTrail.Clear();
            ClearTrackedEntity();

            UpdateRealtimeTransforms();
            SampleNow();
            ScanChunkPoints();
        }

        internal void OnWorldUnloaded()
        {
            InWorld = false;
            cachedMainCam = null;
            if (shiftSubscribed)
            {
                coords.OnShiftChanged -= HandleCoordsShiftChanged;
                shiftSubscribed = false;
            }
            coords.Reset();
            store.UnloadWorld();
            activeIslands.Clear();
            teammates.Clear();
            wakeTrail.Clear();
            HasRaft = false;
            ClearTrackedEntity();
        }

        private void HandleCoordsShiftChanged(Vector3 _)
        {
            store.SetShift(coords.ShiftOffset);
        }

        internal void Tick()
        {
            if (!InWorld) return;
            coords.Attach();
            UpdateRealtimeTransforms();
            UpdateWakeTrail();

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

            if (now >= nextPruneTime && (now - worldLoadedAtTime) > 3.5f)
            {
                nextPruneTime = now + 3.0f;
                PruneExpiredState();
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

        private void UpdateWakeTrail()
        {
            if (!HasRaft) return;
            Vector3 p = new Vector3(RaftAbsPos.x, 0f, RaftAbsPos.z);
            if (wakeTrail.Count == 0)
            {
                wakeTrail.Add(p);
                return;
            }

            Vector3 last = wakeTrail[wakeTrail.Count - 1];
            float distSq = (p - last).sqrMagnitude;
            if (distSq > 400f * 400f)
            {
                wakeTrail.Clear();
                wakeTrail.Add(p);
                return;
            }

            if (distSq >= WakeStepMeters * WakeStepMeters)
            {
                wakeTrail.Add(p);
                float total = 0f;
                for (int i = wakeTrail.Count - 1; i > 0; i--)
                {
                    total += Vector3.Distance(wakeTrail[i], wakeTrail[i - 1]);
                    if (total > WakeMaxLengthMeters)
                    {
                        wakeTrail.RemoveRange(0, i);
                        break;
                    }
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
                        ai.InstanceKey = RuntimeHelpers.GetHashCode(cp);
                        ai.Type = type;
                        ai.SpriteKey = StoryLandmarks.RegularIslandSpriteKey(type);
                        ai.AbsPos = absPos;
                        ai.ApproxRadius = radius;
                        ai.Explored = explored;
                        activeIslands.Add(ai);
                    }
                }
            }
        }

        public Vector3 ResolveMarkerAbsPos(AtlasMarker m, out bool anchorValid)
        {
            anchorValid = true;
            if (m == null)
            {
                anchorValid = false;
                return Vector3.zero;
            }

            switch (m.AnchorKind)
            {
                case MarkerAnchorKind.StoryIsland:
                {
                    var type = (ChunkPointType)m.AnchorStoryType;
                    if (store.StoryIslands.TryGetValue(type, out var rec))
                    {
                        Vector3 p = new Vector3(rec.X + m.AnchorOffsetX, m.Y, rec.Z + m.AnchorOffsetZ);
                        m.X = p.x;
                        m.Z = p.z;
                        return p;
                    }
                    return m.GetAbsPos();
                }

                case MarkerAnchorKind.Raft:
                {
                    if (HasRaft)
                    {
                        Vector3 p = new Vector3(RaftAbsPos.x + m.AnchorOffsetX, m.Y, RaftAbsPos.z + m.AnchorOffsetZ);
                        m.X = p.x;
                        m.Z = p.z;
                        return p;
                    }
                    return m.GetAbsPos();
                }

                case MarkerAnchorKind.RegularIsland:
                {
                    ActiveIsland matched = null;
                    if (m.RuntimeIslandKey != 0)
                    {
                        for (int i = 0; i < activeIslands.Count; i++)
                        {
                            if (activeIslands[i].InstanceKey == m.RuntimeIslandKey)
                            {
                                matched = activeIslands[i];
                                break;
                            }
                        }
                    }
                    if (matched == null)
                    {
                        // Re-bind after world reload by matching nearest active island of same type
                        float bestSq = 220f * 220f;
                        for (int i = 0; i < activeIslands.Count; i++)
                        {
                            var isl = activeIslands[i];
                            if ((int)isl.Type != m.AnchorStoryType) continue;
                            float dx = (isl.AbsPos.x + m.AnchorOffsetX) - m.X;
                            float dz = (isl.AbsPos.z + m.AnchorOffsetZ) - m.Z;
                            float sq = dx * dx + dz * dz;
                            if (sq <= bestSq)
                            {
                                bestSq = sq;
                                matched = isl;
                            }
                        }
                        if (matched != null)
                            m.RuntimeIslandKey = matched.InstanceKey;
                    }

                    if (matched != null)
                    {
                        Vector3 p = new Vector3(matched.AbsPos.x + m.AnchorOffsetX, m.Y, matched.AbsPos.z + m.AnchorOffsetZ);
                        m.X = p.x;
                        m.Z = p.z;
                        return p;
                    }

                    anchorValid = false;
                    return m.GetAbsPos();
                }

                default:
                    return m.GetAbsPos();
            }
        }

        private void PruneExpiredState()
        {
            Vector3 center = HasRaft ? RaftAbsPos : PlayerAbsPos;
            store.PruneExploredOutside(center, PruneRadiusMeters);

            float pruneSq = PruneRadiusMeters * PruneRadiusMeters;
            var markers = store.Markers;
            for (int i = markers.Count - 1; i >= 0; i--)
            {
                var m = markers[i];
                if (m.AnchorKind == MarkerAnchorKind.StoryIsland || m.AnchorKind == MarkerAnchorKind.Raft)
                    continue;

                Vector3 pos = ResolveMarkerAbsPos(m, out bool anchorValid);
                bool expired = false;
                if (m.AnchorKind == MarkerAnchorKind.RegularIsland && !anchorValid)
                {
                    expired = true;
                }
                else if (m.AnchorKind == MarkerAnchorKind.Sea)
                {
                    float dx = pos.x - center.x;
                    float dz = pos.z - center.z;
                    if (dx * dx + dz * dz > pruneSq)
                        expired = true;
                }

                if (expired)
                {
                    string id = m.Id;
                    bool wasShared = m.Shared;
                    if (store.RemoveMarker(id) && wasShared)
                        OnAutoRemovedSharedMarker?.Invoke(id);
                }
            }

            if (trackKind == MapTrackKind.RegularIsland)
            {
                bool found = false;
                for (int i = 0; i < activeIslands.Count; i++)
                {
                    if (activeIslands[i].InstanceKey == trackIdOrType) { found = true; break; }
                }
                if (!found) ClearTrackedEntity();
            }
        }

        public bool IsEntityTracked(MapTrackKind kind, int idOrType, string nameKey)
        {
            if (trackKind != kind || kind == MapTrackKind.None) return false;
            if (kind == MapTrackKind.Teammate) return string.Equals(trackNameKey, nameKey, StringComparison.Ordinal);
            if (kind == MapTrackKind.Raft) return true;
            return trackIdOrType == idOrType;
        }

        public void SetTrackedEntity(MapTrackKind kind, int idOrType, string nameKey, string displayName, string spriteKey)
        {
            trackKind = kind;
            trackIdOrType = idOrType;
            trackNameKey = nameKey ?? "";
            trackDisplayName = displayName ?? "";
            trackSpriteKey = string.IsNullOrEmpty(spriteKey) ? "track_target" : spriteKey;
        }

        public void ClearTrackedEntity()
        {
            trackKind = MapTrackKind.None;
            trackIdOrType = 0;
            trackNameKey = "";
            trackDisplayName = "";
            trackSpriteKey = "track_target";
        }

        public bool TryResolveTrackedEntity(out Vector3 absPos, out string label, out string spriteKey, out Color tint)
        {
            absPos = Vector3.zero;
            label = trackDisplayName;
            spriteKey = trackSpriteKey;
            tint = new Color(1f, 0.88f, 0.45f, 1f);

            switch (trackKind)
            {
                case MapTrackKind.StoryIsland:
                    if (store.StoryIslands.TryGetValue((ChunkPointType)trackIdOrType, out var rec))
                    {
                        absPos = rec.GetAbsPos() + Vector3.up * 5f;
                        return true;
                    }
                    return false;

                case MapTrackKind.RegularIsland:
                    for (int i = 0; i < activeIslands.Count; i++)
                    {
                        if (activeIslands[i].InstanceKey == trackIdOrType)
                        {
                            absPos = activeIslands[i].AbsPos + Vector3.up * 4f;
                            return true;
                        }
                    }
                    ClearTrackedEntity();
                    return false;

                case MapTrackKind.Raft:
                    if (!HasRaft) return false;
                    absPos = RaftAbsPos + Vector3.up * 3f;
                    tint = new Color(0.98f, 0.90f, 0.65f, 1f);
                    return true;

                case MapTrackKind.Teammate:
                    for (int i = 0; i < teammates.Count; i++)
                    {
                        if (string.Equals(teammates[i].Name, trackNameKey, StringComparison.Ordinal))
                        {
                            absPos = teammates[i].AbsPos + Vector3.up * 2.2f;
                            tint = new Color(0.55f, 0.95f, 1f, 1f);
                            return true;
                        }
                    }
                    return false;

                default:
                    return false;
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
