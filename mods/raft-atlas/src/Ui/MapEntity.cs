using RaftAtlas.Core;
using UnityEngine;

namespace RaftAtlas.Ui
{
    internal enum MapEntityKind
    {
        Raft = 0,
        Player = 1,
        Teammate = 2,
        RegularIsland = 3,
        StoryIsland = 4,
        Marker = 5,
    }

    internal sealed class MapEntity
    {
        internal string Key;
        internal MapEntityKind Kind;
        internal string Title;
        internal string Subtitle;
        internal string SpriteKey;
        internal Vector3 AbsPos;
        internal Vector2 LocalPos;
        internal float BaseSizePx;
        internal float HitRadiusPx;
        internal float RotationDeg;
        internal Color IconTint = Color.white;
        internal Color LabelColor = Color.white;
        internal bool IsEdgePinned;
        internal float EdgeAngleDeg;
        internal bool IsTracked;

        internal StoryIslandRecord BoundStory;
        internal ActiveIsland BoundIsland;
        internal AtlasMarker BoundMarker;
        internal RemoteTeammate BoundTeammate;
    }
}
