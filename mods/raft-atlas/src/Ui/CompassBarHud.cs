using System.Collections.Generic;
using RaftAtlas.Assets;
using RaftAtlas.Core;
using UnityEngine;
using UnityEngine.UI;

namespace RaftAtlas.Ui
{
    // Top PUBG/Palworld-style rolling compass bar + 3D world-space waypoint & teammate badges.
    internal sealed class CompassBarHud
    {
        private const float BarWidth = 580f;
        private const float BarHeight = 82f;
        private const float StripSpanWidth = 450f;
        private const float FovDegrees = 144f; // Visible horizontal span on the bar

        private sealed class CompassBlip
        {
            internal RectTransform Root;
            internal Image Icon;
            internal Text Label;
            internal float LastX = float.NaN;
            internal float LastAlpha = float.NaN;
            internal Color LastTint;
            internal int LastDist = int.MinValue;
            internal string LastBaseLabel;
        }

        private sealed class WorldBadge
        {
            internal RectTransform Root;
            internal Image Icon;
            internal Text Label;
            internal float LastX = float.NaN;
            internal float LastY = float.NaN;
            internal int LastDist = int.MinValue;
            internal string LastBaseName;
            internal Color LastTint;
            internal bool LastActive;
        }

        private readonly WorldCoords coords;
        private readonly IMapDataSource data;

        private Camera cachedMainCam;
        private GameObject canvasGo;
        private RectTransform barRoot;
        private RectTransform stripRect;
        private readonly List<RectTransform> cardinalTicks = new List<RectTransform>();
        private readonly List<Text> cardinalTexts = new List<Text>();
        private readonly List<Color> cardinalBaseColors = new List<Color>();
        private readonly List<float> cardinalAngles = new List<float>();
        private readonly List<float> cardinalLastX = new List<float>();
        private readonly List<float> cardinalLastAlpha = new List<float>();

        private readonly List<CompassBlip> blipPool = new List<CompassBlip>();
        private readonly List<WorldBadge> badgePool = new List<WorldBadge>();
        private bool built;

        internal CompassBarHud(WorldCoords coords, IMapDataSource data)
        {
            this.coords = coords;
            this.data = data;
        }

        internal void Tick(bool mapOpen)
        {
            if (!data.InWorld)
            {
                if (canvasGo != null && canvasGo.activeSelf) canvasGo.SetActive(false);
                return;
            }

            if (!built) BuildUi();
            if (canvasGo == null) return;
            if (!canvasGo.activeSelf) canvasGo.SetActive(true);

            UpdateCompassStrip();
            Update3DBadges(mapOpen);
        }

        internal void Dispose()
        {
            if (canvasGo != null) Object.Destroy(canvasGo);
            canvasGo = null;
            cachedMainCam = null;
            barRoot = null;
            stripRect = null;
            cardinalTicks.Clear();
            cardinalTexts.Clear();
            cardinalBaseColors.Clear();
            cardinalAngles.Clear();
            cardinalLastX.Clear();
            cardinalLastAlpha.Clear();
            blipPool.Clear();
            badgePool.Clear();
            built = false;
        }

        private void BuildUi()
        {
            built = true;
            canvasGo = new GameObject("RaftAtlas_HudCanvas");
            Object.DontDestroyOnLoad(canvasGo);
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 25;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            // Top bar container (hand-drawn parchment ribbon with soft translucency)
            barRoot = UiHelpers.CreateRect(
                "CompassBar",
                canvasGo.transform,
                new Vector2(0.5f, 1f),
                new Vector2(0.5f, 1f),
                new Vector2(0.5f, 1f),
                new Vector2(0f, -6f),
                new Vector2(BarWidth, BarHeight));
            var ribbonImg = UiHelpers.AddImage(barRoot.gameObject, new Color(1f, 1f, 1f, 0.78f), EmbeddedTextures.GetSprite("compass_ribbon"));
            ribbonImg.preserveAspect = false;

            // Clipped strip inside the parchment scroll body
            var maskRt = UiHelpers.CreateRect(
                "StripMask",
                barRoot,
                Vector2.zero,
                Vector2.one,
                new Vector2(0.5f, 0.5f),
                new Vector2(0f, -1f),
                new Vector2(-128f, -20f));
            maskRt.gameObject.AddComponent<RectMask2D>();
            stripRect = maskRt;

            string[] dirs = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
            Color inkDark = new Color(0.28f, 0.18f, 0.11f, 0.90f);
            Color inkMuted = new Color(0.42f, 0.31f, 0.21f, 0.78f);
            Color inkNorth = new Color(0.68f, 0.19f, 0.14f, 0.92f);
            for (int i = 0; i < dirs.Length; i++)
            {
                float angle = i * 45f;
                bool major = (i % 2 == 0);
                var tickRt = UiHelpers.CreateRect(
                    "Dir_" + dirs[i],
                    stripRect,
                    new Vector2(0.5f, 0.5f),
                    new Vector2(0.5f, 0.5f),
                    new Vector2(0.5f, 0.5f),
                    Vector2.zero,
                    new Vector2(36f, 26f));
                Color baseCol = dirs[i] == "N" ? inkNorth : (major ? inkDark : inkMuted);
                var txt = UiHelpers.AddText(
                    "Txt",
                    tickRt,
                    dirs[i],
                    major ? 15 : 11,
                    TextAnchor.MiddleCenter,
                    baseCol,
                    new Vector2(0f, -3f),
                    new Vector2(36f, 22f),
                    outline: false);
                txt.fontStyle = major ? FontStyle.Bold : FontStyle.Normal;
                cardinalTicks.Add(tickRt);
                cardinalTexts.Add(txt);
                cardinalBaseColors.Add(baseCol);
                cardinalAngles.Add(angle);
                cardinalLastX.Add(float.NaN);
                cardinalLastAlpha.Add(float.NaN);
            }
        }

        private void UpdateCompassStrip()
        {
            float yaw = data.PlayerYawDeg;
            float pxPerDeg = StripSpanWidth / FovDegrees;

            for (int i = 0; i < cardinalTicks.Count; i++)
            {
                float diff = Mathf.DeltaAngle(yaw, cardinalAngles[i]);
                var rt = cardinalTicks[i];
                bool vis = Mathf.Abs(diff) <= FovDegrees * 0.52f;
                if (rt.gameObject.activeSelf != vis) rt.gameObject.SetActive(vis);
                if (vis)
                {
                    float x = diff * pxPerDeg;
                    if (float.IsNaN(cardinalLastX[i]) || Mathf.Abs(cardinalLastX[i] - x) > 0.25f)
                    {
                        cardinalLastX[i] = x;
                        var pos = rt.anchoredPosition;
                        pos.x = x;
                        rt.anchoredPosition = pos;
                    }

                    float norm = Mathf.Abs(diff) / (FovDegrees * 0.52f);
                    float edgeAlpha = Mathf.Clamp01(1f - norm * norm);
                    if (float.IsNaN(cardinalLastAlpha[i]) || Mathf.Abs(cardinalLastAlpha[i] - edgeAlpha) > 0.008f)
                    {
                        cardinalLastAlpha[i] = edgeAlpha;
                        Color c = cardinalBaseColors[i];
                        c.a *= edgeAlpha;
                        cardinalTexts[i].color = c;
                    }
                }
            }

            int blipIdx = 0;

            if (data.HasRaft)
            {
                float dist = HorizontalDist(data.RaftAbsPos, data.PlayerAbsPos);
                if (dist > 35f)
                {
                    PlaceBlip(ref blipIdx, "raft", data.RaftAbsPos, Color.white, null, Mathf.RoundToInt(dist), yaw, pxPerDeg);
                }
            }

            var mates = data.Teammates;
            for (int i = 0; i < mates.Count; i++)
            {
                PlaceBlip(ref blipIdx, "player", mates[i].AbsPos, new Color(0.45f, 0.92f, 1f, 1f), mates[i].Name, int.MinValue, yaw, pxPerDeg);
            }

            var markers = data.Markers;
            for (int i = 0; i < markers.Count; i++)
            {
                var m = markers[i];
                if (!m.Tracked) continue;
                PlaceBlip(ref blipIdx, MarkerKey(m.Icon), m.GetAbsPos(), Color.white, m.Name, int.MinValue, yaw, pxPerDeg);
            }

            for (int i = blipIdx; i < blipPool.Count; i++)
            {
                if (blipPool[i].Root.gameObject.activeSelf)
                    blipPool[i].Root.gameObject.SetActive(false);
            }
        }

        private void PlaceBlip(ref int idx, string spriteKey, Vector3 targetAbsPos, Color tint, string baseLabel, int distMeters, float yaw, float pxPerDeg)
        {
            Vector3 delta = targetAbsPos - data.PlayerAbsPos;
            delta.y = 0f;
            if (delta.sqrMagnitude < 4f) return;

            float targetAngle = Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg;
            float diff = Mathf.DeltaAngle(yaw, targetAngle);
            float maxAngle = FovDegrees * 0.46f;
            float clamped = Mathf.Clamp(diff, -maxAngle, maxAngle);
            float x = clamped * pxPerDeg;
            float norm = Mathf.Abs(clamped) / maxAngle;
            float edgeAlpha = Mathf.Clamp01(1.05f - norm * 0.45f);

            var blip = GetBlip(idx++);
            if (!blip.Root.gameObject.activeSelf) blip.Root.gameObject.SetActive(true);

            var sp = EmbeddedTextures.GetSprite(spriteKey);
            if (blip.Icon.sprite != sp) blip.Icon.sprite = sp;

            if (float.IsNaN(blip.LastAlpha) || Mathf.Abs(blip.LastAlpha - edgeAlpha) > 0.008f || blip.LastTint != tint)
            {
                blip.LastAlpha = edgeAlpha;
                blip.LastTint = tint;
                Color iconCol = tint;
                iconCol.a *= edgeAlpha;
                blip.Icon.color = iconCol;
                blip.Label.color = new Color(0.24f, 0.15f, 0.08f, 0.92f * edgeAlpha);
            }

            if (float.IsNaN(blip.LastX) || Mathf.Abs(blip.LastX - x) > 0.5f)
            {
                blip.LastX = x;
                blip.Root.anchoredPosition = new Vector2(x, 6f);
            }

            if (blip.LastDist != distMeters || !string.Equals(blip.LastBaseLabel, baseLabel, System.StringComparison.Ordinal))
            {
                blip.LastDist = distMeters;
                blip.LastBaseLabel = baseLabel;
                blip.Label.text = distMeters != int.MinValue
                    ? (string.IsNullOrEmpty(baseLabel) ? $"{distMeters}m" : $"{baseLabel} {distMeters}m")
                    : (baseLabel ?? "");
            }
        }

        private void Update3DBadges(bool mapOpen)
        {
            if (cachedMainCam == null || !cachedMainCam.isActiveAndEnabled)
                cachedMainCam = Camera.main;
            var cam = cachedMainCam;
            if (mapOpen || cam == null)
            {
                for (int i = 0; i < badgePool.Count; i++)
                {
                    if (badgePool[i].LastActive)
                    {
                        badgePool[i].LastActive = false;
                        badgePool[i].Root.gameObject.SetActive(false);
                    }
                }
                return;
            }

            int idx = 0;
            var mates = data.Teammates;
            for (int i = 0; i < mates.Count; i++)
            {
                float dist = HorizontalDist(mates[i].AbsPos, data.PlayerAbsPos);
                if (dist < 10f) continue;
                PlaceWorldBadge(ref idx, cam, "player", mates[i].AbsPos + Vector3.up * 2.2f,
                    mates[i].Name, Mathf.RoundToInt(dist), new Color(0.5f, 0.94f, 1f, 1f), clampToEdge: true);
            }

            var markers = data.Markers;
            for (int i = 0; i < markers.Count; i++)
            {
                var m = markers[i];
                if (!m.Tracked) continue;
                float dist = HorizontalDist(m.GetAbsPos(), data.PlayerAbsPos);
                string title = string.IsNullOrEmpty(m.Name) ? "Marker" : m.Name;
                PlaceWorldBadge(ref idx, cam, MarkerKey(m.Icon), m.GetAbsPos() + Vector3.up * 3f,
                    title, Mathf.RoundToInt(dist), Color.white, clampToEdge: false);
            }

            for (int i = idx; i < badgePool.Count; i++)
            {
                if (badgePool[i].LastActive)
                {
                    badgePool[i].LastActive = false;
                    badgePool[i].Root.gameObject.SetActive(false);
                }
            }
        }

        private void PlaceWorldBadge(ref int idx, Camera cam, string spriteKey, Vector3 absWorldPos, string baseName, int distMeters, Color tint, bool clampToEdge)
        {
            Vector3 unityPos = coords.ToUnity(absWorldPos);
            Vector3 vp = cam.WorldToViewportPoint(unityPos);
            bool behind = vp.z < 0f;
            if (behind)
            {
                if (!clampToEdge) return;
                vp.x = 1f - vp.x;
                vp.y = 0.08f;
            }

            if (!clampToEdge && (vp.x < 0.02f || vp.x > 0.98f || vp.y < 0.02f || vp.y > 0.95f))
                return;

            float sx = (Mathf.Clamp(vp.x, 0.04f, 0.96f) - 0.5f) * 1920f;
            float sy = (Mathf.Clamp(vp.y, 0.06f, 0.90f) - 0.5f) * 1080f;

            var badge = GetBadge(idx++);
            if (!badge.LastActive)
            {
                badge.LastActive = true;
                badge.Root.gameObject.SetActive(true);
            }

            var sp = EmbeddedTextures.GetSprite(spriteKey);
            if (badge.Icon.sprite != sp) badge.Icon.sprite = sp;
            if (badge.LastTint != tint)
            {
                badge.LastTint = tint;
                badge.Icon.color = tint;
            }

            if (float.IsNaN(badge.LastX) || Mathf.Abs(badge.LastX - sx) > 0.8f || Mathf.Abs(badge.LastY - sy) > 0.8f)
            {
                badge.LastX = sx;
                badge.LastY = sy;
                badge.Root.anchoredPosition = new Vector2(sx, sy);
            }

            if (badge.LastDist != distMeters || !string.Equals(badge.LastBaseName, baseName, System.StringComparison.Ordinal))
            {
                badge.LastDist = distMeters;
                badge.LastBaseName = baseName;
                badge.Label.text = $"{baseName}  {distMeters}m";
            }
        }

        private CompassBlip GetBlip(int index)
        {
            while (blipPool.Count <= index)
            {
                var rt = UiHelpers.CreateRect("Blip_" + blipPool.Count, stripRect,
                    new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(48f, 26f));
                var iconRt = UiHelpers.CreateRect("Icon", rt, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 3f), new Vector2(16f, 16f));
                var icon = UiHelpers.AddImage(iconRt.gameObject, Color.white, null);
                var lbl = UiHelpers.AddText("Text", rt, "", 10, TextAnchor.MiddleCenter, new Color(0.24f, 0.15f, 0.08f, 0.92f), new Vector2(0f, -9f), new Vector2(72f, 14f), outline: false);
                blipPool.Add(new CompassBlip { Root = rt, Icon = icon, Label = lbl });
            }
            return blipPool[index];
        }

        private WorldBadge GetBadge(int index)
        {
            while (badgePool.Count <= index)
            {
                var rt = UiHelpers.CreateRect("Badge_" + badgePool.Count, canvasGo.transform,
                    new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(140f, 44f));
                rt.SetAsFirstSibling();
                var iconRt = UiHelpers.CreateRect("Icon", rt, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 10f), new Vector2(24f, 24f));
                var icon = UiHelpers.AddImage(iconRt.gameObject, Color.white, null);
                var lbl = UiHelpers.AddText("Text", rt, "", 13, TextAnchor.MiddleCenter, Color.white, new Vector2(0f, -10f), new Vector2(180f, 20f));
                badgePool.Add(new WorldBadge { Root = rt, Icon = icon, Label = lbl });
            }
            return badgePool[index];
        }

        internal static string MarkerKey(MarkerIconType icon)
        {
            switch (icon)
            {
                case MarkerIconType.Chest: return "chest";
                case MarkerIconType.Danger: return "danger";
                case MarkerIconType.Camp: return "camp";
                default: return "flag";
            }
        }

        private static float HorizontalDist(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }
    }
}
