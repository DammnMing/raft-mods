using System.Collections.Generic;
using RaftAutomation.Core;
using UnityEngine;

namespace RaftAutomation.Ui
{
    internal sealed class LinkLineRenderer
    {
        private const int CurveSegments = 14;
        private const int MaxActiveLines = 48;

        private readonly List<LineRenderer> pool = new List<LineRenderer>(16);
        private Material lineMaterial;
        private int activeCount;

        // 3D 定位光柱
        private GameObject beaconRoot;
        private LineRenderer beaconPillar;
        private LineRenderer beaconGuide;
        private Vector3 beaconTargetPos;
        private float beaconExpireTime;

        private void EnsureMaterial()
        {
            if (lineMaterial != null) return;
            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null) shader = Shader.Find("Unlit/Color");
            lineMaterial = new Material(shader);
            lineMaterial.hideFlags = HideFlags.HideAndDontSave;
        }

        public void BeginFrame()
        {
            activeCount = 0;
        }

        public void DrawArc(Vector3 start, Vector3 end, Color color, float width, bool pulse)
        {
            if (activeCount >= MaxActiveLines) return;
            EnsureMaterial();

            LineRenderer lr = AcquireLine(activeCount++);
            float dist = Vector3.Distance(start, end);
            float arch = Mathf.Clamp(dist * 0.22f + 0.35f, 0.45f, 1.85f);
            Vector3 mid = (start + end) * 0.5f + new Vector3(0f, arch, 0f);

            Color c = color;
            if (pulse)
            {
                float p = 0.72f + 0.28f * Mathf.Sin(Time.unscaledTime * 6.5f);
                c.a = color.a * p;
            }

            lr.startWidth = width;
            lr.endWidth = width * 0.85f;
            lr.startColor = c;
            lr.endColor = new Color(c.r, c.g, c.b, c.a * 0.9f);
            lr.positionCount = CurveSegments;

            for (int i = 0; i < CurveSegments; i++)
            {
                float t = i / (float)(CurveSegments - 1);
                float u = 1f - t;
                Vector3 pos = (u * u) * start + (2f * u * t) * mid + (t * t) * end;
                lr.SetPosition(i, pos);
            }
        }

        public void EndFrame(Vector3 camPos, Vector3 camForward)
        {
            for (int i = activeCount; i < pool.Count; i++)
            {
                LineRenderer lr = pool[i];
                if (lr != null && lr.gameObject.activeSelf)
                    lr.gameObject.SetActive(false);
            }

            UpdateBeacon(camPos, camForward);
        }

        public void ShowBeacon(Vector3 targetPos, float durationSeconds = 4.5f)
        {
            EnsureBeacon();
            beaconTargetPos = targetPos;
            beaconExpireTime = Time.unscaledTime + durationSeconds;
            if (beaconRoot != null && !beaconRoot.activeSelf)
                beaconRoot.SetActive(true);
        }

        public void HideAll()
        {
            activeCount = 0;
            for (int i = 0; i < pool.Count; i++)
            {
                if (pool[i] != null && pool[i].gameObject.activeSelf)
                    pool[i].gameObject.SetActive(false);
            }
            beaconExpireTime = 0f;
            if (beaconRoot != null && beaconRoot.activeSelf)
                beaconRoot.SetActive(false);
        }

        private void UpdateBeacon(Vector3 camPos, Vector3 camForward)
        {
            if (beaconRoot == null || !beaconRoot.activeSelf) return;

            float remaining = beaconExpireTime - Time.unscaledTime;
            if (remaining <= 0f)
            {
                beaconRoot.SetActive(false);
                return;
            }

            float alpha = Mathf.Clamp01(remaining / 1.0f) * (0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * 7f));
            Color gold = new Color(1.0f, 0.82f, 0.28f, alpha);
            Color tip = new Color(1.0f, 0.94f, 0.65f, alpha * 0.15f);

            if (beaconPillar != null)
            {
                beaconPillar.startColor = gold;
                beaconPillar.endColor = tip;
                beaconPillar.SetPosition(0, beaconTargetPos + new Vector3(0f, 0.2f, 0f));
                beaconPillar.SetPosition(1, beaconTargetPos + new Vector3(0f, 5.0f, 0f));
            }

            if (beaconGuide != null)
            {
                Vector3 guideStart = camPos + camForward * 1.2f + new Vector3(0f, -0.35f, 0f);
                beaconGuide.startColor = new Color(1.0f, 0.84f, 0.32f, alpha * 0.85f);
                beaconGuide.endColor = gold;
                beaconGuide.SetPosition(0, guideStart);
                beaconGuide.SetPosition(1, beaconTargetPos + new Vector3(0f, 0.85f, 0f));
            }
        }

        private LineRenderer AcquireLine(int idx)
        {
            while (pool.Count <= idx)
            {
                GameObject go = new GameObject("RaftAutomation_LinkArc_" + pool.Count);
                Object.DontDestroyOnLoad(go);
                LineRenderer lr = go.AddComponent<LineRenderer>();
                lr.useWorldSpace = true;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.receiveShadows = false;
                lr.numCapVertices = 3;
                lr.numCornerVertices = 2;
                lr.sharedMaterial = lineMaterial;
                pool.Add(lr);
            }

            LineRenderer target = pool[idx];
            if (!target.gameObject.activeSelf)
                target.gameObject.SetActive(true);
            return target;
        }

        private void EnsureBeacon()
        {
            if (beaconRoot != null) return;
            EnsureMaterial();

            beaconRoot = new GameObject("RaftAutomation_LocateBeacon");
            Object.DontDestroyOnLoad(beaconRoot);

            GameObject pGo = new GameObject("Pillar");
            pGo.transform.SetParent(beaconRoot.transform, false);
            beaconPillar = pGo.AddComponent<LineRenderer>();
            beaconPillar.useWorldSpace = true;
            beaconPillar.positionCount = 2;
            beaconPillar.startWidth = 0.22f;
            beaconPillar.endWidth = 0.05f;
            beaconPillar.sharedMaterial = lineMaterial;
            beaconPillar.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            GameObject gGo = new GameObject("Guide");
            gGo.transform.SetParent(beaconRoot.transform, false);
            beaconGuide = gGo.AddComponent<LineRenderer>();
            beaconGuide.useWorldSpace = true;
            beaconGuide.positionCount = 2;
            beaconGuide.startWidth = 0.045f;
            beaconGuide.endWidth = 0.045f;
            beaconGuide.sharedMaterial = lineMaterial;
            beaconGuide.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            beaconRoot.SetActive(false);
        }

        public static Color GetRoleLineColor(ChestRole role)
        {
            switch (role)
            {
                case ChestRole.Input: return AutomationTheme.LineInputColor;
                case ChestRole.Output: return AutomationTheme.LineOutputColor;
                case ChestRole.InputOutput: return AutomationTheme.LineBothColor;
                default: return new Color(0.65f, 0.62f, 0.56f, 0.72f);
            }
        }

        public void Dispose()
        {
            for (int i = 0; i < pool.Count; i++)
            {
                if (pool[i] != null)
                    Object.Destroy(pool[i].gameObject);
            }
            pool.Clear();

            if (beaconRoot != null)
            {
                Object.Destroy(beaconRoot);
                beaconRoot = null;
            }
            beaconPillar = null;
            beaconGuide = null;

            if (lineMaterial != null)
            {
                Object.Destroy(lineMaterial);
                lineMaterial = null;
            }
        }
    }
}
