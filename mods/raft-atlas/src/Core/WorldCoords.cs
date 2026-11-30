using System;
using UnityEngine;

namespace RaftAtlas.Core
{
    // Tracks Raft's WorldShiftManager origin recentering so map coordinates remain continuous.
    internal sealed class WorldCoords
    {
        private WorldShiftManager boundManager;
        private Vector3 accumulatedShift;

        internal Vector3 ShiftOffset => accumulatedShift;
        internal event Action<Vector3> OnShiftChanged;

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

        internal void SetAccumulatedShift(Vector3 shift)
        {
            accumulatedShift = shift;
        }

        private void OnWorldShift(Vector3 delta)
        {
            // Raft subtracts `delta` from all world transforms during origin recentering,
            // so restoring continuous coordinates requires adding `delta` back.
            accumulatedShift += delta;
            OnShiftChanged?.Invoke(delta);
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
