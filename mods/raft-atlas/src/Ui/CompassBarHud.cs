using System.Collections.Generic;
using RaftAtlas.Assets;
using RaftAtlas.Core;
using UnityEngine;
using UnityEngine.UI;

namespace RaftAtlas.Ui
{
    // Minimalist top rolling compass strip (cardinals + ticks only) & front-FOV 3D world badges on separate bottom-sorted canvases.
    internal sealed class CompassBarHud
    {
        private const float BarWidth = 360f;
        private const float BarHeight = 52f;
        private const float StripSpanWidth = 280f;
        private const float FovDegrees = 112f; // 11.25 deg/tick -> ~5 ticks on each side of heading
        private const int TotalTicks = 32;
        private const float DegPerTick = 360f / TotalTicks;

        private sealed class CompassTickNode
        {
            internal RectTransform Root;
            internal Image Line;
            internal Text Label;
            internal float Angle;
            internal float LineBaseAlpha;
            internal float TextBaseAlpha;
            internal float LastX = float.NaN;
            internal float LastAlpha = float.NaN;
            internal bool Active;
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
        private GameObject compassCanvasGo;
        private GameObject badgeCanvasGo;
        private RectTransform barRoot;
        private Texture2D bgTexture;
        private Sprite bgSprite;

        private readonly List<CompassTickNode> ticks = new List<CompassTickNode>(TotalTicks);
        private readonly List<WorldBadge> badgePool = new List<WorldBadge>();
        private float lastStripYaw = float.NaN;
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
                if (compassCanvasGo != null && compassCanvasGo.activeSelf) compassCanvasGo.SetActive(false);
                if (badgeCanvasGo != null && badgeCanvasGo.activeSelf) badgeCanvasGo.SetActive(false);
                return;
            }

            if (!built) BuildUi();
            if (compassCanvasGo == null || badgeCanvasGo == null) return;
            if (!compassCanvasGo.activeSelf) compassCanvasGo.SetActive(true);
            if (!badgeCanvasGo.activeSelf) badgeCanvasGo.SetActive(true);

            UpdateCompassStrip();
            Update3DBadges(mapOpen);
        }

        internal void Dispose()
        {
            if (compassCanvasGo != null) Object.Destroy(compassCanvasGo);
            if (badgeCanvasGo != null) Object.Destroy(badgeCanvasGo);
            if (bgSprite != null) Object.Destroy(bgSprite);
            if (bgTexture != null) Object.Destroy(bgTexture);
            compassCanvasGo = null;
            badgeCanvasGo = null;
            bgSprite = null;
            bgTexture = null;
            cachedMainCam = null;
            barRoot = null;
            ticks.Clear();
            badgePool.Clear();
            lastStripYaw = float.NaN;
            built = false;
        }

        private void BuildUi()
        {
            built = true;

            compassCanvasGo = CreateOverlayCanvas("RaftAtlas_CompassCanvas", -10);
            badgeCanvasGo = CreateOverlayCanvas("RaftAtlas_BadgeCanvas", -10);

            // Top parchment gradient strip (anchored flush to top, fading downward)
            barRoot = UiHelpers.CreateRect(
                "CompassBar",
                compassCanvasGo.transform,
                new Vector2(0.5f, 1f),
                new Vector2(0.5f, 1f),
                new Vector2(0.5f, 1f),
                Vector2.zero,
                new Vector2(BarWidth, BarHeight));
            bgSprite = BuildParchmentFadeSprite();
            var bgImg = UiHelpers.AddImage(barRoot.gameObject, Color.white, bgSprite);
            bgImg.preserveAspect = false;

            string[] dirs = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
            for (int i = 0; i < TotalTicks; i++)
            {
                float angle = i * DegPerTick;
                bool isDir = (i % 4) == 0;
                bool isMajor = (i % 8) == 0;

                var tickRt = UiHelpers.CreateRect(
                    "Tick_" + i,
                    barRoot,
                    new Vector2(0.5f, 1f),
                    new Vector2(0.5f, 1f),
                    new Vector2(0.5f, 1f),
                    new Vector2(0f, -6f),
                    new Vector2(36f, 34f));

                float lineW = isMajor ? 2f : (isDir ? 1.5f : 1f);
                float lineH = isMajor ? 7f : (isDir ? 5f : 4f);
                float lineAlpha = isMajor ? 0.75f : (isDir ? 0.65f : 0.55f);

                var lineRt = UiHelpers.CreateRect(
                    "Line",
                    tickRt,
                    new Vector2(0.5f, 1f),
                    new Vector2(0.5f, 1f),
                    new Vector2(0.5f, 1f),
                    Vector2.zero,
                    new Vector2(lineW, lineH));
                var lineImg = UiHelpers.AddImage(lineRt.gameObject, new Color(1f, 1f, 1f, lineAlpha), UiHelpers.WhiteSprite);

                Text lbl = null;
                float textAlpha = 0f;
                if (isDir)
                {
                    string dirText = dirs[i / 4];
                    int fontSize = dirText == "N" ? 15 : (isMajor ? 14 : 11);
                    textAlpha = isMajor ? 0.75f : 0.65f;
                    lbl = UiHelpers.AddText(
                        "Txt",
                        tickRt,
                        dirText,
                        fontSize,
                        TextAnchor.UpperCenter,
                        new Color(1f, 1f, 1f, textAlpha),
                        new Vector2(0f, -8f),
                        new Vector2(36f, 22f),
                        outline: false);
                    lbl.fontStyle = isMajor ? FontStyle.Bold : FontStyle.Normal;
                    var shadow = lbl.gameObject.AddComponent<Shadow>();
                    shadow.effectColor = new Color(0f, 0f, 0f, 0.35f);
                    shadow.effectDistance = new Vector2(1f, -1f);
                }

                ticks.Add(new CompassTickNode
                {
                    Root = tickRt,
                    Line = lineImg,
                    Label = lbl,
                    Angle = angle,
                    LineBaseAlpha = lineAlpha,
                    TextBaseAlpha = textAlpha,
                    Active = true,
                });
            }
        }

        private static GameObject CreateOverlayCanvas(string name, int sortingOrder)
        {
            var go = new GameObject(name);
            Object.DontDestroyOnLoad(go);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            return go;
        }

        private Sprite BuildParchmentFadeSprite()
        {
            const int w = 256;
            const int h = 64;
            bgTexture = new Texture2D(w, h, TextureFormat.RGBA32, false);
            bgTexture.filterMode = FilterMode.Bilinear;
            bgTexture.wrapMode = TextureWrapMode.Clamp;

            var pixels = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                float v = (y + 0.5f) / h; // 0 = bottom, 1 = top
                float vAlpha = Mathf.Pow(v, 1.55f) * 0.48f;
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w;
                    float edge = Mathf.Min(u, 1f - u) / 0.16f;
                    float hAlpha = edge >= 1f ? 1f : (edge * edge * (3f - 2f * edge));

                    // Subtle deterministic paper grain
                    int n = (x * 73856093) ^ (y * 19349663);
                    float grain = (((n & 255) / 255f) - 0.5f) * 0.06f;

                    byte r = (byte)Mathf.Clamp(Mathf.RoundToInt((0.96f + grain) * 255f), 0, 255);
                    byte g = (byte)Mathf.Clamp(Mathf.RoundToInt((0.90f + grain) * 255f), 0, 255);
                    byte b = (byte)Mathf.Clamp(Mathf.RoundToInt((0.74f + grain) * 255f), 0, 255);
                    byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(vAlpha * hAlpha * 255f), 0, 255);
                    pixels[row + x] = new Color32(r, g, b, a);
                }
            }

            bgTexture.SetPixels32(pixels);
            bgTexture.Apply(false, true);
            return Sprite.Create(bgTexture, new Rect(0f, 0f, w, h), new Vector2(0.5f, 0.5f), 100f);
        }

        private void UpdateCompassStrip()
        {
            float yaw = data.PlayerYawDeg;
            if (!float.IsNaN(lastStripYaw) && Mathf.Abs(Mathf.DeltaAngle(lastStripYaw, yaw)) < 0.08f)
                return;
            lastStripYaw = yaw;

            float halfFov = FovDegrees * 0.5f;
            float pxPerDeg = StripSpanWidth / FovDegrees;

            for (int i = 0; i < ticks.Count; i++)
            {
                var tick = ticks[i];
                float diff = Mathf.DeltaAngle(yaw, tick.Angle);
                bool vis = Mathf.Abs(diff) <= halfFov;
                if (tick.Active != vis)
                {
                    tick.Active = vis;
                    tick.Root.gameObject.SetActive(vis);
                }
                if (!vis) continue;

                float x = diff * pxPerDeg;
                if (float.IsNaN(tick.LastX) || Mathf.Abs(tick.LastX - x) > 0.25f)
                {
                    tick.LastX = x;
                    var pos = tick.Root.anchoredPosition;
                    pos.x = x;
                    tick.Root.anchoredPosition = pos;
                }

                float norm = Mathf.Abs(diff) / halfFov;
                float edgeAlpha = Mathf.Clamp01(1f - norm * norm);
                if (float.IsNaN(tick.LastAlpha) || Mathf.Abs(tick.LastAlpha - edgeAlpha) > 0.008f)
                {
                    tick.LastAlpha = edgeAlpha;
                    tick.Line.color = new Color(1f, 1f, 1f, tick.LineBaseAlpha * edgeAlpha);
                    if (tick.Label != null)
                        tick.Label.color = new Color(1f, 1f, 1f, tick.TextBaseAlpha * edgeAlpha);
                }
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
                    mates[i].Name, Mathf.RoundToInt(dist), new Color(0.5f, 0.94f, 1f, 1f));
            }

            var markers = data.Markers;
            for (int i = 0; i < markers.Count; i++)
            {
                var m = markers[i];
                if (!m.Tracked) continue;
                Vector3 resolved = data.ResolveMarkerAbsPos(m, out bool anchorValid);
                if (!anchorValid) continue;
                float dist = HorizontalDist(resolved, data.PlayerAbsPos);
                string title = string.IsNullOrEmpty(m.Name) ? "Marker" : m.Name;
                PlaceWorldBadge(ref idx, cam, MarkerKey(m.Icon), resolved + Vector3.up * 3f,
                    title, Mathf.RoundToInt(dist), Color.white);
            }

            if (data.TryResolveTrackedEntity(out Vector3 trackedPos, out string trackedLabel, out string trackedSprite, out Color trackedTint))
            {
                float dist = HorizontalDist(trackedPos, data.PlayerAbsPos);
                PlaceWorldBadge(ref idx, cam, trackedSprite, trackedPos,
                    trackedLabel, Mathf.RoundToInt(dist), trackedTint);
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

        private void PlaceWorldBadge(ref int idx, Camera cam, string spriteKey, Vector3 absWorldPos, string baseName, int distMeters, Color tint)
        {
            Vector3 unityPos = coords.ToUnity(absWorldPos);
            Vector3 vp = cam.WorldToViewportPoint(unityPos);
            if (vp.z <= 0f || vp.x < 0.04f || vp.x > 0.96f || vp.y < 0.04f || vp.y > 0.94f)
                return;

            float sx = (vp.x - 0.5f) * 1920f;
            float sy = (vp.y - 0.5f) * 1080f;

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

        private WorldBadge GetBadge(int index)
        {
            while (badgePool.Count <= index)
            {
                var rt = UiHelpers.CreateRect("Badge_" + badgePool.Count, badgeCanvasGo.transform,
                    new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(140f, 44f));
                var iconRt = UiHelpers.CreateRect("Icon", rt, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 10f), new Vector2(24f, 24f));
                var icon = UiHelpers.AddImage(iconRt.gameObject, Color.white, null);
                var lbl = UiHelpers.AddText("Text", rt, "", 13, TextAnchor.MiddleCenter, Color.white, new Vector2(0f, -10f), new Vector2(180f, 20f), outline: false);
                var shadow = lbl.gameObject.AddComponent<Shadow>();
                shadow.effectColor = new Color(0f, 0f, 0f, 0.75f);
                shadow.effectDistance = new Vector2(1f, -1f);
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
