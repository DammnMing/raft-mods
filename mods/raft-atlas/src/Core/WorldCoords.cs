using UnityEngine;

namespace RaftAtlas.Core
{
    // Tracks Raft's WorldShiftManager origin recentering so map coordinates remain continuous.
    internal sealed class WorldCoords
    {
        private WorldShiftManager boundManager;
        private Vector3 accumulatedShift;

        internal Vector3 ShiftOffset => accumulatedShift;

        internal void Attach()
        {
            var manager = ComponentManager<WorldShiftManager>.Value;
            if (manager == null || manager == boundManager) return;
            Detach();
            boundManager = manager;
            WorldShiftManager.OnWorldShift += OnWorldShift;
        }

        internal void Detach()
        {
            if (boundManager != null)
            {
                WorldShiftManager.OnWorldShift -= OnWorldShift;
                boundManager = null;
            }
        }

        internal void Reset()
        {
            Detach();
            accumulatedShift = Vector3.zero;
        }

        private void OnWorldShift(Vector3 delta)
        {
            accumulatedShift -= delta;
        }

        internal Vector3 ToAbs(Vector3 unityPos)
        {
            return unityPos + accumulatedShift;
        }

        internal Vector3 ToUnity(Vector3 absPos)
        {
            return absPos - accumulatedShift;
        }
    }
}
