using System;
using System.Collections.Generic;
using RaftAtlas.Assets;
using RaftAtlas.Core;
using RaftAtlas.Net;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace RaftAtlas.Ui
{
    internal sealed class AtlasMapOverlay
    {
        private const float BaseMetersPerPixel = 4.2f;
        private const float OceanTileMeters = 720f;
        private const float ParchmentTileMeters = 1400f;
        private const int FogTexWidth = 256;
        private const int FogTexHeight = 144;
        private const float SnapRadiusPx = 42f;

        // Don't Starve dark ink & aged parchment palette
        private static readonly Color InkDark = new Color(0.12f, 0.08f, 0.05f, 1f);
        private static readonly Color InkMuted = new Color(0.28f, 0.20f, 0.13f, 0.95f);
        private static readonly Color InkCrimson = new Color(0.46f, 0.12f, 0.09f, 1f);
        private static readonly Color CreamText = new Color(0.96f, 0.91f, 0.78f, 1f);
        private static readonly Color GoldLabel = new Color(1.00f, 0.87f, 0.50f, 1f);
        private static readonly Color CyanLabel = new Color(0.68f, 0.95f, 1.00f, 1f);
        private static readonly Color HintTextColor = new Color(0.82f, 0.75f, 0.61f, 0.78f);

        private sealed class NodeVisual
        {
            internal RectTransform Root;
            internal RectTransform HoverRingRt;
            internal RectTransform TrackRingRt;
            internal Image Icon;
            internal Text Label;
            internal bool Active;
            internal float CurrentScale = 1f;
            internal Sprite LastSprite;
            internal string LastText;
            internal Color LastLabelColor;
            internal Color LastIconTint;
            internal float LastSize = -1f;
            internal Vector2 LastPos = new Vector2(float.NaN, 0f);
            internal MapEntity Entity;
        }

        internal static bool InputLocked { get; private set; }
        private static float suppressMenuUntilTime;

        internal static bool ShouldSuppressGameMenu()
        {
            return InputLocked || Time.unscaledTime < suppressMenuUntilTime;
        }

        private readonly SaveStore store;
        private readonly IMapDataSource data;
        private readonly MarkerSync sync;

        private GameObject canvasGo;
        private RectTransform viewportRect;
        private RawImage oceanRawImage;
        private RawImage fogRawImage;
        private Texture2D fogTexture;
        private Color32[] fogPixels;
        private Color32[] parchmentPixels;
        private int parchmentTexW;
        private int parchmentTexH;

        private RectTransform radarRingRt;
        private RectTransform wakeLayer;
        private RectTransform iconsLayer;
        private RectTransform snapPreviewRt;
        private RectTransform closeBtnRect;
        private RectTransform recenterBtnRect;
        private RectTransform scaleBarLineRt;
        private Text scaleBarText;

        // Floating hover tooltip
        private RectTransform tooltipCard;
        private Text tooltipTitle;
        private Text tooltipSub;

        // Bottom-left selected entity detail & action card
        private RectTransform detailCard;
        private Text detailTitle;
        private Text detailMeta;
        private Text detailBody;
        private RectTransform detailCloseBtnRt;
        private RectTransform detailTrackBtnRt;
        private Text detailTrackBtnTxt;
        private RectTransform detailCenterBtnRt;
        private RectTransform detailPinBtnRt;
        private RectTransform detailEditBtnRt;
        private RectTransform detailDelBtnRt;
        private string selectedEntityKey;
        private MapEntity selectedEntitySnapshot;

        // Right-click / anchor marker editor popup
        private RectTransform editorCard;
        private RectTransform editorInputRect;
        private InputField editorNameInput;
        private Text editorAnchorBtnText;
        private Text editorSharedBtnText;
        private Text editorTrackedBtnText;
        private RectTransform editorAnchorBtnRect;
        private RectTransform editorSharedBtnRect;
        private RectTransform editorTrackedBtnRect;
        private RectTransform editorSaveBtnRect;
        private RectTransform editorDeleteBtnRect;
        private RectTransform editorCancelBtnRect;
        private GameObject editorDeleteBtnGo;
        private readonly Image[] iconChoiceBgs = new Image[4];
        private readonly RectTransform[] iconChoiceRects = new RectTransform[4];

        private string editingMarkerId;
        private Vector3 editingAbsPos;
        private MarkerIconType editingIcon = MarkerIconType.Flag;
        private bool editingShared = true;
        private bool editingTracked = true;
        private MarkerAnchorKind editingAnchorKind = MarkerAnchorKind.Sea;
        private int editingAnchorStoryType;
        private float editingAnchorOffX;
        private float editingAnchorOffZ;
        private int editingRuntimeIslandKey;
        private string editingAnchorDisplayName = "";
        private MarkerAnchorKind editingCandKind;
        private int editingCandStoryType;
        private Vector3 editingCandAbsPos;
        private int editingCandIslandKey;
        private string editingCandName = "";

        private readonly List<MapEntity> frameEntities = new List<MapEntity>(64);
        private readonly List<NodeVisual> nodePool = new List<NodeVisual>(64);
        private readonly List<Image> wakePool = new List<Image>(64);

        private Vector2 viewCenterAbs;
        private float zoom = 1.0f;
        private float targetZoom = 1.0f;
        private Vector2 zoomMouseLocal;
        private bool hasZoomAnchor;

        private bool panning;
        private bool draggingMarker;
        private AtlasMarker draggedMarker;
        private string hoveredEntityKey;
        private Vector2 lastMousePos;
        private Vector2 mouseDownPos;

        private int lastFogRev = -1;
        private Vector2 lastFogCenter = new Vector2(float.NaN, 0f);
        private Vector2 lastFogRaft = new Vector2(float.NaN, 0f);
        private float lastFogZoom = -1f;
        private float nextFogDragTime;
        private bool fogDeferredWhileDragging;
        private float lastScaleMeters = -1f;
        private bool cachedIsZh;

        private CursorLockMode prevLockMode;
        private bool prevCursorVisible;
        private bool prevMovementFree = true;
        private bool built;

        internal bool IsOpen { get; private set; }
        internal bool IsTyping => IsOpen && editorCard != null && editorCard.gameObject.activeSelf && editorNameInput != null && editorNameInput.isFocused;

        internal AtlasMapOverlay(SaveStore store, IMapDataSource data, MarkerSync sync)
        {
            this.store = store;
            this.data = data;
            this.sync = sync;
        }

        internal void Toggle()
        {
            if (IsOpen) Close();
            else Open();
        }

        internal void Open()
        {
            if (!data.InWorld || IsOpen) return;
            if (!built) BuildUi();
            IsOpen = true;
            InputLocked = true;

            prevLockMode = Helper.lockMode;
            prevCursorVisible = Helper.CursorVisible;
            ApplyPlayerLockState(true);
            Helper.SetCursorVisibleAndLockState(true, CursorLockMode.None);

            CenterOnRaftOrPlayer();
            targetZoom = zoom;
            hasZoomAnchor = false;
            draggingMarker = false;
            draggedMarker = null;
            panning = false;
            ClearSelection();
            CloseEditorCard();
            if (tooltipCard != null) tooltipCard.gameObject.SetActive(false);
            if (canvasGo != null) canvasGo.SetActive(true);
            fogDeferredWhileDragging = false;
            ForceFogRedraw();
        }

        internal void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            InputLocked = false;
            panning = false;
            draggingMarker = false;
            draggedMarker = null;
            CloseEditorCard();
            ClearSelection();
            if (tooltipCard != null) tooltipCard.gameObject.SetActive(false);
            if (canvasGo != null) canvasGo.SetActive(false);

            ApplyPlayerLockState(false);
            Helper.SetCursorVisibleAndLockState(prevCursorVisible, prevLockMode);
        }

        internal void Tick()
        {
            if (!IsOpen) return;
            if (!data.InWorld)
            {
                Close();
                return;
            }

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                suppressMenuUntilTime = Time.unscaledTime + 0.18f;
                if (editorCard != null && editorCard.gameObject.activeSelf)
                    CloseEditorCard();
                else if (detailCard != null && detailCard.gameObject.activeSelf)
                    ClearSelection();
                else
                    Close();
                return;
            }

            if (!IsTyping && Input.GetKeyDown(KeyCode.Tab))
            {
                suppressMenuUntilTime = Time.unscaledTime + 0.18f;
                Close();
                return;
            }

            if (!IsTyping && Input.GetKeyDown(KeyCode.Space))
            {
                CenterOnRaftOrPlayer();
                ForceFogRedraw();
            }

            Helper.SetCursorVisibleAndLockState(true, CursorLockMode.None);

            UpdateSmoothZoom();
            BuildFrameEntities();

            if (!HandleOverlayPointerClicks())
                HandleViewportInput();

            UpdateOceanUv();
            RefreshFogIfNeeded();
            UpdateRadarRingAndWake();
            RefreshNodeVisuals();
            UpdateHoverTooltip();
            RefreshDetailCardIfOpen();
            UpdateScaleBar();
        }

        internal void Dispose()
        {
            if (IsOpen) Close();
            InputLocked = false;
            if (fogTexture != null) Object.Destroy(fogTexture);
            fogTexture = null;
            if (canvasGo != null) Object.Destroy(canvasGo);
            canvasGo = null;
            nodePool.Clear();
            wakePool.Clear();
            frameEntities.Clear();
            parchmentPixels = null;
            built = false;
        }

        private Vector2 GetViewportSize()
        {
            if (viewportRect != null)
            {
                var r = viewportRect.rect;
                if (r.width > 10f && r.height > 10f)
                    return new Vector2(r.width, r.height);
            }
            return new Vector2(1920f, 1080f);
        }

        private void CenterOnRaftOrPlayer()
        {
            Vector3 p = data.HasRaft ? data.RaftAbsPos : data.PlayerAbsPos;
            viewCenterAbs = new Vector2(p.x, p.z);
        }

        private void ForceFogRedraw()
        {
            lastFogRev = -1;
        }

        private void ClearSelection()
        {
            selectedEntityKey = null;
            selectedEntitySnapshot = null;
            if (detailCard != null) detailCard.gameObject.SetActive(false);
        }

        private void UpdateSmoothZoom()
        {
            if (Mathf.Abs(targetZoom - zoom) < 0.0008f)
            {
                zoom = targetZoom;
                hasZoomAnchor = false;
                return;
            }

            Vector3 anchorWorld = Vector3.zero;
            if (hasZoomAnchor)
                anchorWorld = LocalToWorld(zoomMouseLocal);

            float t = Mathf.Clamp01(Time.unscaledDeltaTime * 16f);
            zoom = Mathf.Lerp(zoom, targetZoom, t);

            if (hasZoomAnchor)
            {
                float mppAfter = CurrentMetersPerPixel();
                viewCenterAbs.x = anchorWorld.x - zoomMouseLocal.x * mppAfter;
                viewCenterAbs.y = anchorWorld.z - zoomMouseLocal.y * mppAfter;
            }
        }

        private void BuildUi()
        {
            built = true;
            bool zh = UiHelpers.IsChineseLocale();
            cachedIsZh = zh;

            var oceanTex = EmbeddedTextures.GetTexture("ds_ocean_tex", TextureWrapMode.Repeat);
            var parchmentTex = EmbeddedTextures.GetTexture("ds_dark_parchment", TextureWrapMode.Repeat, readable: true);
            if (parchmentTex != null)
            {
                parchmentTexW = parchmentTex.width;
                parchmentTexH = parchmentTex.height;
                parchmentPixels = parchmentTex.GetPixels32();
            }

            canvasGo = new GameObject("RaftAtlas_MapCanvas");
            Object.DontDestroyOnLoad(canvasGo);
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            // Full-screen viewport
            viewportRect = UiHelpers.CreateRect("Viewport", canvasGo.transform, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            UiHelpers.AddImage(viewportRect.gameObject, new Color(0.08f, 0.06f, 0.05f, 1f), UiHelpers.WhiteSprite, raycast: true);

            var oceanRt = UiHelpers.CreateRect("OceanLayer", viewportRect, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            oceanRawImage = oceanRt.gameObject.AddComponent<RawImage>();
            oceanRawImage.texture = oceanTex;
            oceanRawImage.color = Color.white;
            oceanRawImage.raycastTarget = false;

            fogTexture = new Texture2D(FogTexWidth, FogTexHeight, TextureFormat.RGBA32, false);
            fogTexture.filterMode = FilterMode.Bilinear;
            fogTexture.wrapMode = TextureWrapMode.Clamp;
            fogPixels = new Color32[FogTexWidth * FogTexHeight];
            var fogRt = UiHelpers.CreateRect("FogAndVoidLayer", viewportRect, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            fogRawImage = fogRt.gameObject.AddComponent<RawImage>();
            fogRawImage.texture = fogTexture;
            fogRawImage.raycastTarget = false;

            // 2200m hand-drawn nautical radar ring
            radarRingRt = UiHelpers.CreateRect("RadarRing", viewportRect, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(880f, 880f));
            UiHelpers.AddImage(radarRingRt.gameObject, Color.white, EmbeddedTextures.GetSprite("ds_radar_ring"), raycast: false);

            // Dashed raft wake layer
            wakeLayer = UiHelpers.CreateRect("WakeLayer", viewportRect, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

            // Interactive entities layer
            iconsLayer = UiHelpers.CreateRect("IconsLayer", viewportRect, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

            // Snap preview halo shown while dragging a marker near a landmark
            snapPreviewRt = UiHelpers.CreateRect("SnapPreview", iconsLayer, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(96f, 96f));
            UiHelpers.AddImage(snapPreviewRt.gameObject, new Color(0.45f, 0.96f, 0.62f, 0.92f), EmbeddedTextures.GetSprite("ds_ring_hover"), raycast: false);
            snapPreviewRt.gameObject.SetActive(false);

            // Full-screen soft vignette
            var vigRt = UiHelpers.CreateRect("Vignette", viewportRect, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            UiHelpers.AddImage(vigRt.gameObject, Color.white, EmbeddedTextures.GetSprite("ds_vignette"), raycast: false);

            BuildCornerChrome(zh);
            BuildTooltipCard();
            BuildDetailCard(zh);
            BuildEditorCard(zh);

            canvasGo.SetActive(false);
        }

        private void BuildCornerChrome(bool zh)
        {
            // Top-left subtle title
            var titleRt = UiHelpers.CreateRect("Title", viewportRect, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(36f, -26f), new Vector2(380f, 34f));
            var titleTxt = titleRt.gameObject.AddComponent<Text>();
            titleTxt.font = UiHelpers.DefaultFont;
            titleTxt.text = zh ? "航海图志 · 探索海域" : "Raft Atlas · Sea Chart";
            titleTxt.fontSize = 22;
            titleTxt.fontStyle = FontStyle.Bold;
            titleTxt.alignment = TextAnchor.MiddleLeft;
            titleTxt.color = new Color(0.92f, 0.85f, 0.70f, 0.88f);
            titleTxt.raycastTarget = false;
            var titleShadow = titleRt.gameObject.AddComponent<Shadow>();
            titleShadow.effectColor = new Color(0f, 0f, 0f, 0.8f);
            titleShadow.effectDistance = new Vector2(1.5f, -1.5f);

            // Top-right close button
            closeBtnRect = UiHelpers.CreateRect("CloseBtn", viewportRect, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-28f, -24f), new Vector2(48f, 48f));
            UiHelpers.AddImage(closeBtnRect.gameObject, new Color(0.54f, 0.14f, 0.12f, 0.94f), UiHelpers.WhiteSprite, raycast: true);
            AddBorder(closeBtnRect, new Color(0.88f, 0.78f, 0.58f, 0.9f), 2f);
            var closeTxt = UiHelpers.AddText("X", closeBtnRect, "X", 22, TextAnchor.MiddleCenter, CreamText, Vector2.zero, new Vector2(48f, 48f), outline: true);
            closeTxt.fontStyle = FontStyle.Bold;

            // Bottom-right compass rose
            var roseRt = UiHelpers.CreateRect("CompassRose", viewportRect, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-36f, 64f), new Vector2(88f, 88f));
            UiHelpers.AddImage(roseRt.gameObject, Color.white, EmbeddedTextures.GetSprite("compass_rose"), raycast: false);

            // Bottom-right recenter anchor button
            recenterBtnRect = UiHelpers.CreateRect("RecenterBtn", viewportRect, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-142f, 82f), new Vector2(48f, 48f));
            UiHelpers.AddImage(recenterBtnRect.gameObject, new Color(0.14f, 0.10f, 0.08f, 0.75f), UiHelpers.WhiteSprite, raycast: true);
            AddBorder(recenterBtnRect, new Color(0.76f, 0.65f, 0.45f, 0.75f), 1.5f);
            var ancIconRt = UiHelpers.CreateRect("Icon", recenterBtnRect, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-10f, -10f));
            UiHelpers.AddImage(ancIconRt.gameObject, Color.white, EmbeddedTextures.GetSprite("icon_center"), raycast: false);

            // Dynamic scale bar
            var scaleRoot = UiHelpers.CreateRect("ScaleBar", viewportRect, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-214f, 92f), new Vector2(160f, 34f));
            scaleBarLineRt = UiHelpers.CreateRect("Line", scaleRoot, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), Vector2.zero, new Vector2(100f, 3f));
            UiHelpers.AddImage(scaleBarLineRt.gameObject, CreamText, UiHelpers.WhiteSprite, raycast: false);
            var tickL = UiHelpers.CreateRect("TickL", scaleBarLineRt, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(2f, 12f));
            UiHelpers.AddImage(tickL.gameObject, CreamText, UiHelpers.WhiteSprite, raycast: false);
            var tickR = UiHelpers.CreateRect("TickR", scaleBarLineRt, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(2f, 12f));
            UiHelpers.AddImage(tickR.gameObject, CreamText, UiHelpers.WhiteSprite, raycast: false);
            var sTxtRt = UiHelpers.CreateRect("Text", scaleRoot, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(0f, 10f), new Vector2(120f, 20f));
            scaleBarText = sTxtRt.gameObject.AddComponent<Text>();
            scaleBarText.font = UiHelpers.DefaultFont;
            scaleBarText.fontSize = 14;
            scaleBarText.alignment = TextAnchor.LowerRight;
            scaleBarText.color = CreamText;
            scaleBarText.raycastTarget = false;

            // Subtle shortcut legend
            var hintRt = UiHelpers.CreateRect("HintLegend", viewportRect, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-36f, 22f), new Vector2(720f, 24f));
            var hintTxt = hintRt.gameObject.AddComponent<Text>();
            hintTxt.font = UiHelpers.DefaultFont;
            hintTxt.text = zh
                ? "滚轮以指针缩放 · 左键选中/拖标 · 右键插旗 · Space 回中 · M/Tab/Esc 关闭"
                : "Scroll: Zoom at cursor · LClick: Select/Drag · RClick: Pin · Space: Center · M/Tab/Esc: Close";
            hintTxt.fontSize = 13;
            hintTxt.alignment = TextAnchor.MiddleRight;
            hintTxt.color = HintTextColor;
            hintTxt.raycastTarget = false;
        }

        private void BuildTooltipCard()
        {
            tooltipCard = UiHelpers.CreateRect("TooltipCard", viewportRect, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 1f), Vector2.zero, new Vector2(264f, 76f));
            var bg = tooltipCard.gameObject.AddComponent<Image>();
            bg.sprite = EmbeddedTextures.GetSlicedSprite("ds_card_bg", new Vector4(36f, 36f, 36f, 36f));
            bg.type = Image.Type.Sliced;
            bg.raycastTarget = false;

            tooltipTitle = UiHelpers.AddText("Title", tooltipCard, "", 16, TextAnchor.MiddleLeft, InkDark, new Vector2(2f, 13f), new Vector2(224f, 24f), outline: false);
            tooltipTitle.fontStyle = FontStyle.Bold;
            tooltipSub = UiHelpers.AddText("Sub", tooltipCard, "", 13, TextAnchor.MiddleLeft, InkMuted, new Vector2(2f, -13f), new Vector2(224f, 22f), outline: false);
            tooltipCard.gameObject.SetActive(false);
        }

        private void BuildDetailCard(bool zh)
        {
            detailCard = UiHelpers.CreateRect("DetailCard", viewportRect, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(36f, 36f), new Vector2(416f, 212f));
            var bg = detailCard.gameObject.AddComponent<Image>();
            bg.sprite = EmbeddedTextures.GetSlicedSprite("ds_card_bg", new Vector4(36f, 36f, 36f, 36f));
            bg.type = Image.Type.Sliced;
            bg.raycastTarget = true;

            detailTitle = UiHelpers.AddText("Title", detailCard, "", 20, TextAnchor.MiddleLeft, InkCrimson, new Vector2(-18f, 68f), new Vector2(320f, 28f), outline: false);
            detailTitle.fontStyle = FontStyle.Bold;
            detailMeta = UiHelpers.AddText("Meta", detailCard, "", 13, TextAnchor.MiddleLeft, InkMuted, new Vector2(0f, 40f), new Vector2(356f, 22f), outline: false);
            detailBody = UiHelpers.AddText("Body", detailCard, "", 14, TextAnchor.UpperLeft, InkDark, new Vector2(0f, -8f), new Vector2(356f, 68f), outline: false);
            detailBody.horizontalOverflow = HorizontalWrapMode.Wrap;
            detailBody.verticalOverflow = VerticalWrapMode.Truncate;

            var closeBtn = UiHelpers.AddButton("CloseDetail", detailCard, "X", 13, new Color(0.32f, 0.22f, 0.14f, 1f), new Vector2(166f, 70f), new Vector2(28f, 26f), null);
            closeBtn.GetComponentInChildren<Text>().color = CreamText;
            detailCloseBtnRt = closeBtn.GetComponent<RectTransform>();

            var trackBtn = UiHelpers.AddButton("TrackBtn", detailCard, "", 13, new Color(0.64f, 0.43f, 0.15f, 1f), new Vector2(-124f, -66f), new Vector2(104f, 32f), null);
            detailTrackBtnTxt = trackBtn.GetComponentInChildren<Text>();
            detailTrackBtnTxt.color = CreamText;
            detailTrackBtnRt = trackBtn.GetComponent<RectTransform>();

            var centerBtn = UiHelpers.AddButton("CenterBtn", detailCard, zh ? "视角居中" : "Focus", 13, new Color(0.28f, 0.21f, 0.14f, 1f), new Vector2(-10f, -66f), new Vector2(96f, 32f), null);
            centerBtn.GetComponentInChildren<Text>().color = CreamText;
            detailCenterBtnRt = centerBtn.GetComponent<RectTransform>();

            var pinBtn = UiHelpers.AddButton("PinBtn", detailCard, zh ? "锚定插旗" : "Pin Here", 13, new Color(0.22f, 0.45f, 0.25f, 1f), new Vector2(104f, -66f), new Vector2(104f, 32f), null);
            pinBtn.GetComponentInChildren<Text>().color = CreamText;
            detailPinBtnRt = pinBtn.GetComponent<RectTransform>();

            var editBtn = UiHelpers.AddButton("EditBtn", detailCard, zh ? "编辑" : "Edit", 13, new Color(0.22f, 0.45f, 0.25f, 1f), new Vector2(78f, -66f), new Vector2(68f, 32f), null);
            editBtn.GetComponentInChildren<Text>().color = CreamText;
            detailEditBtnRt = editBtn.GetComponent<RectTransform>();

            var delBtn = UiHelpers.AddButton("DelBtn", detailCard, zh ? "删除" : "Delete", 13, new Color(0.58f, 0.17f, 0.14f, 1f), new Vector2(152f, -66f), new Vector2(64f, 32f), null);
            delBtn.GetComponentInChildren<Text>().color = CreamText;
            detailDelBtnRt = delBtn.GetComponent<RectTransform>();

            detailCard.gameObject.SetActive(false);
        }

        private void BuildEditorCard(bool zh)
        {
            editorCard = UiHelpers.CreateRect("MarkerEditor", viewportRect, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(368f, 316f));
            var bg = editorCard.gameObject.AddComponent<Image>();
            bg.sprite = EmbeddedTextures.GetSlicedSprite("ds_card_bg", new Vector4(36f, 36f, 36f, 36f));
            bg.type = Image.Type.Sliced;
            bg.raycastTarget = true;

            var title = UiHelpers.AddText("Title", editorCard, zh ? "海图标记" : "Sea Chart Pin", 19, TextAnchor.MiddleCenter, InkDark, new Vector2(0f, 118f), new Vector2(280f, 28f), outline: false);
            title.fontStyle = FontStyle.Bold;

            var inputRt = UiHelpers.CreateRect("NameInput", editorCard, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 76f), new Vector2(292f, 34f));
            editorInputRect = inputRt;
            UiHelpers.AddImage(inputRt.gameObject, new Color(0.98f, 0.95f, 0.88f, 1f), UiHelpers.WhiteSprite, raycast: true);
            AddBorder(inputRt, new Color(0.32f, 0.22f, 0.13f, 0.9f), 2f);
            var inputText = UiHelpers.AddText("Text", inputRt, "", 15, TextAnchor.MiddleLeft, InkDark, Vector2.zero, new Vector2(272f, 28f), outline: false);
            inputText.supportRichText = false;
            var phText = UiHelpers.AddText("Placeholder", inputRt, zh ? "输入标记名称..." : "Pin name...", 14, TextAnchor.MiddleLeft, new Color(0.45f, 0.36f, 0.25f, 0.75f), Vector2.zero, new Vector2(272f, 28f), outline: false);
            editorNameInput = inputRt.gameObject.AddComponent<InputField>();
            editorNameInput.textComponent = inputText;
            editorNameInput.placeholder = phText;
            editorNameInput.characterLimit = 24;

            string[] iconKeys = { "flag", "chest", "danger", "camp" };
            for (int i = 0; i < 4; i++)
            {
                var btnRt = UiHelpers.CreateRect("Icon_" + i, editorCard, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-102f + i * 68f, 22f), new Vector2(52f, 52f));
                var icoBg = UiHelpers.AddImage(btnRt.gameObject, new Color(0.80f, 0.72f, 0.57f, 0.85f), UiHelpers.WhiteSprite, raycast: true);
                var icoRt = UiHelpers.CreateRect("Img", btnRt, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(40f, 40f));
                UiHelpers.AddImage(icoRt.gameObject, Color.white, EmbeddedTextures.GetSprite(iconKeys[i]));
                iconChoiceBgs[i] = icoBg;
                iconChoiceRects[i] = btnRt;
            }

            var anchorBtn = UiHelpers.AddButton("AnchorBtn", editorCard, "", 13, new Color(0.27f, 0.21f, 0.14f, 1f), new Vector2(0f, -26f), new Vector2(292f, 30f), null);
            editorAnchorBtnText = anchorBtn.GetComponentInChildren<Text>();
            editorAnchorBtnText.color = CreamText;
            editorAnchorBtnRect = anchorBtn.GetComponent<RectTransform>();

            var sharedBtn = UiHelpers.AddButton("SharedBtn", editorCard, "", 13, new Color(0.32f, 0.22f, 0.13f, 1f), new Vector2(-74f, -64f), new Vector2(140f, 30f), null);
            editorSharedBtnText = sharedBtn.GetComponentInChildren<Text>();
            editorSharedBtnText.color = CreamText;
            editorSharedBtnRect = sharedBtn.GetComponent<RectTransform>();

            var trackedBtn = UiHelpers.AddButton("TrackedBtn", editorCard, "", 13, new Color(0.32f, 0.22f, 0.13f, 1f), new Vector2(74f, -64f), new Vector2(140f, 30f), null);
            editorTrackedBtnText = trackedBtn.GetComponentInChildren<Text>();
            editorTrackedBtnText.color = CreamText;
            editorTrackedBtnRect = trackedBtn.GetComponent<RectTransform>();

            var saveBtn = UiHelpers.AddButton("SaveBtn", editorCard, zh ? "保存" : "Save", 14, new Color(0.22f, 0.46f, 0.25f, 1f), new Vector2(-92f, -110f), new Vector2(84f, 32f), null);
            saveBtn.GetComponentInChildren<Text>().color = CreamText;
            editorSaveBtnRect = saveBtn.GetComponent<RectTransform>();

            var delBtn = UiHelpers.AddButton("DelBtn", editorCard, zh ? "删除" : "Delete", 14, new Color(0.58f, 0.18f, 0.15f, 1f), new Vector2(0f, -110f), new Vector2(84f, 32f), null);
            delBtn.GetComponentInChildren<Text>().color = CreamText;
            editorDeleteBtnGo = delBtn.gameObject;
            editorDeleteBtnRect = delBtn.GetComponent<RectTransform>();

            var cancelBtn = UiHelpers.AddButton("CancelBtn", editorCard, zh ? "取消" : "Cancel", 14, new Color(0.40f, 0.32f, 0.24f, 1f), new Vector2(92f, -110f), new Vector2(84f, 32f), null);
            cancelBtn.GetComponentInChildren<Text>().color = CreamText;
            editorCancelBtnRect = cancelBtn.GetComponent<RectTransform>();

            editorCard.gameObject.SetActive(false);
        }

        private static void AddBorder(RectTransform target, Color borderColor, float thickness)
        {
            var top = UiHelpers.CreateRect("B_Top", target, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0f, thickness));
            UiHelpers.AddImage(top.gameObject, borderColor, UiHelpers.WhiteSprite);
            var bot = UiHelpers.CreateRect("B_Bot", target, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), Vector2.zero, new Vector2(0f, thickness));
            UiHelpers.AddImage(bot.gameObject, borderColor, UiHelpers.WhiteSprite);
            var left = UiHelpers.CreateRect("B_Left", target, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(thickness, 0f));
            UiHelpers.AddImage(left.gameObject, borderColor, UiHelpers.WhiteSprite);
            var right = UiHelpers.CreateRect("B_Right", target, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(1f, 0.5f), Vector2.zero, new Vector2(thickness, 0f));
            UiHelpers.AddImage(right.gameObject, borderColor, UiHelpers.WhiteSprite);
        }

        private void CloseEditorCard()
        {
            if (editorNameInput != null)
                editorNameInput.DeactivateInputField();
            if (EventSystem.current != null && editorNameInput != null
                && EventSystem.current.currentSelectedGameObject == editorNameInput.gameObject)
            {
                EventSystem.current.SetSelectedGameObject(null);
            }
            if (editorCard != null)
                editorCard.gameObject.SetActive(false);
        }

        private void SelectEditorIcon(MarkerIconType icon)
        {
            editingIcon = icon;
            for (int i = 0; i < iconChoiceBgs.Length; i++)
            {
                if (iconChoiceBgs[i] == null) continue;
                iconChoiceBgs[i].color = i == (int)icon
                    ? new Color(0.84f, 0.64f, 0.25f, 1f)
                    : new Color(0.80f, 0.72f, 0.57f, 0.85f);
            }
        }

        private void RefreshEditorToggleTexts()
        {
            bool zh = cachedIsZh;
            if (editorAnchorBtnText != null)
            {
                if (editingAnchorKind == MarkerAnchorKind.Sea)
                    editorAnchorBtnText.text = zh ? "锚定: 公海自由坐标 (点此切换)" : "Anchor: Open Sea (Click to snap)";
                else
                    editorAnchorBtnText.text = zh ? $"已锚定: {editingAnchorDisplayName}" : $"Anchored: {editingAnchorDisplayName}";
            }
            if (editorSharedBtnText != null)
                editorSharedBtnText.text = zh ? (editingShared ? "共享: 全队" : "共享: 仅自己") : (editingShared ? "Share: Team" : "Share: Private");
            if (editorTrackedBtnText != null)
                editorTrackedBtnText.text = zh ? (editingTracked ? "3D追踪: 显示" : "3D追踪: 隐藏") : (editingTracked ? "3D Pin: On" : "3D Pin: Off");
        }

        private bool TryFindSnapCandidate(Vector2 localPos, out MarkerAnchorKind kind, out int storyType, out Vector3 anchorAbsPos, out int islandKey, out string name)
        {
            bool zh = cachedIsZh;
            kind = MarkerAnchorKind.Sea;
            storyType = 0;
            anchorAbsPos = Vector3.zero;
            islandKey = 0;
            name = "";

            float bestSq = SnapRadiusPx * SnapRadiusPx;

            foreach (var rec in data.StoryIslands)
            {
                Vector3 ap = rec.GetAbsPos();
                Vector2 lp = WorldToLocal(ap);
                float sq = (lp - localPos).sqrMagnitude;
                if (sq <= bestSq)
                {
                    bestSq = sq;
                    kind = MarkerAnchorKind.StoryIsland;
                    storyType = rec.ChunkType;
                    anchorAbsPos = ap;
                    islandKey = 0;
                    StoryLandmarks.TryGet(rec.GetChunkType(), out var info);
                    name = rec.Unlocked && info != null ? (zh ? info.NameZh : info.NameEn) : (zh ? "未知剧情岛" : "Unknown Landmark");
                }
            }

            var islands = data.ActiveIslands;
            for (int i = 0; i < islands.Count; i++)
            {
                var isl = islands[i];
                if (!isl.Explored) continue;
                Vector2 lp = WorldToLocal(isl.AbsPos);
                float sq = (lp - localPos).sqrMagnitude;
                if (sq <= bestSq)
                {
                    bestSq = sq;
                    kind = MarkerAnchorKind.RegularIsland;
                    storyType = (int)isl.Type;
                    anchorAbsPos = isl.AbsPos;
                    islandKey = isl.InstanceKey;
                    name = StoryLandmarks.RegularIslandName(isl.Type, zh);
                }
            }

            if (data.HasRaft)
            {
                Vector2 rlp = WorldToLocal(data.RaftAbsPos);
                float sq = (rlp - localPos).sqrMagnitude;
                if (sq <= bestSq)
                {
                    kind = MarkerAnchorKind.Raft;
                    storyType = 0;
                    anchorAbsPos = data.RaftAbsPos;
                    islandKey = 0;
                    name = zh ? "木筏" : "Raft";
                }
            }

            return kind != MarkerAnchorKind.Sea;
        }

        private string ResolveAnchorName(AtlasMarker m)
        {
            bool zh = cachedIsZh;
            switch (m.AnchorKind)
            {
                case MarkerAnchorKind.StoryIsland:
                    if (StoryLandmarks.TryGet((ChunkPointType)m.AnchorStoryType, out var info))
                        return zh ? info.NameZh : info.NameEn;
                    return zh ? "剧情岛" : "Story Island";
                case MarkerAnchorKind.RegularIsland:
                    return StoryLandmarks.RegularIslandName((ChunkPointType)m.AnchorStoryType, zh);
                case MarkerAnchorKind.Raft:
                    return zh ? "木筏" : "Raft";
                default:
                    return zh ? "公海坐标" : "Open Sea";
            }
        }

        private void OpenMarkerEditor(AtlasMarker existing, Vector3 worldAbsPos, MapEntity forcedAnchor = null)
        {
            bool zh = cachedIsZh;
            Vector2 localPos = WorldToLocal(worldAbsPos);
            bool hasCand = TryFindSnapCandidate(localPos, out editingCandKind, out editingCandStoryType, out editingCandAbsPos, out editingCandIslandKey, out editingCandName);

            if (forcedAnchor != null)
            {
                if (forcedAnchor.Kind == MapEntityKind.StoryIsland && forcedAnchor.BoundStory != null)
                {
                    hasCand = true;
                    editingCandKind = MarkerAnchorKind.StoryIsland;
                    editingCandStoryType = forcedAnchor.BoundStory.ChunkType;
                    editingCandAbsPos = forcedAnchor.BoundStory.GetAbsPos();
                    editingCandIslandKey = 0;
                    editingCandName = forcedAnchor.Title;
                }
                else if (forcedAnchor.Kind == MapEntityKind.RegularIsland && forcedAnchor.BoundIsland != null)
                {
                    hasCand = true;
                    editingCandKind = MarkerAnchorKind.RegularIsland;
                    editingCandStoryType = (int)forcedAnchor.BoundIsland.Type;
                    editingCandAbsPos = forcedAnchor.BoundIsland.AbsPos;
                    editingCandIslandKey = forcedAnchor.BoundIsland.InstanceKey;
                    editingCandName = forcedAnchor.Title;
                }
                else if (forcedAnchor.Kind == MapEntityKind.Raft && data.HasRaft)
                {
                    hasCand = true;
                    editingCandKind = MarkerAnchorKind.Raft;
                    editingCandStoryType = 0;
                    editingCandAbsPos = data.RaftAbsPos;
                    editingCandIslandKey = 0;
                    editingCandName = forcedAnchor.Title;
                }
            }

            if (existing != null)
            {
                editingMarkerId = existing.Id;
                editingAbsPos = data.ResolveMarkerAbsPos(existing, out _);
                editingIcon = existing.Icon;
                editingShared = existing.Shared;
                editingTracked = existing.Tracked;
                editingAnchorKind = existing.AnchorKind;
                editingAnchorStoryType = existing.AnchorStoryType;
                editingAnchorOffX = existing.AnchorOffsetX;
                editingAnchorOffZ = existing.AnchorOffsetZ;
                editingRuntimeIslandKey = existing.RuntimeIslandKey;
                editingAnchorDisplayName = ResolveAnchorName(existing);
                editorNameInput.text = existing.Name ?? "";
                editorDeleteBtnGo.SetActive(true);
            }
            else
            {
                editingMarkerId = null;
                editingAbsPos = worldAbsPos;
                editingIcon = MarkerIconType.Flag;
                editingShared = true;
                editingTracked = true;
                if (hasCand)
                {
                    editingAnchorKind = editingCandKind;
                    editingAnchorStoryType = editingCandStoryType;
                    editingAnchorOffX = worldAbsPos.x - editingCandAbsPos.x;
                    editingAnchorOffZ = worldAbsPos.z - editingCandAbsPos.z;
                    editingRuntimeIslandKey = editingCandIslandKey;
                    editingAnchorDisplayName = editingCandName;
                    editorNameInput.text = editingCandName;
                }
                else
                {
                    editingAnchorKind = MarkerAnchorKind.Sea;
                    editingAnchorStoryType = 0;
                    editingAnchorOffX = 0f;
                    editingAnchorOffZ = 0f;
                    editingRuntimeIslandKey = 0;
                    editingAnchorDisplayName = "";
                    editorNameInput.text = zh ? "新标记" : "Waypoint";
                }
                editorDeleteBtnGo.SetActive(false);
            }

            SelectEditorIcon(editingIcon);
            RefreshEditorToggleTexts();
            editorCard.gameObject.SetActive(true);
            editorNameInput.ActivateInputField();
        }

        private void ToggleEditorAnchor()
        {
            if (editingAnchorKind != MarkerAnchorKind.Sea)
            {
                editingAnchorKind = MarkerAnchorKind.Sea;
                editingAnchorStoryType = 0;
                editingAnchorOffX = 0f;
                editingAnchorOffZ = 0f;
                editingRuntimeIslandKey = 0;
                editingAnchorDisplayName = "";
            }
            else
            {
                Vector2 localPos = WorldToLocal(editingAbsPos);
                if (TryFindSnapCandidate(localPos, out editingCandKind, out editingCandStoryType, out editingCandAbsPos, out editingCandIslandKey, out editingCandName))
                {
                    editingAnchorKind = editingCandKind;
                    editingAnchorStoryType = editingCandStoryType;
                    editingAnchorOffX = editingAbsPos.x - editingCandAbsPos.x;
                    editingAnchorOffZ = editingAbsPos.z - editingCandAbsPos.z;
                    editingRuntimeIslandKey = editingCandIslandKey;
                    editingAnchorDisplayName = editingCandName;
                }
            }
            RefreshEditorToggleTexts();
        }

        private void SaveEditedMarker()
        {
            string name = (editorNameInput.text ?? "").Trim();
            if (string.IsNullOrEmpty(name))
                name = cachedIsZh ? "标记" : "Waypoint";

            bool wasShared = false;
            AtlasMarker existing = !string.IsNullOrEmpty(editingMarkerId) ? store.FindMarker(editingMarkerId) : null;
            if (existing != null) wasShared = existing.Shared;

            var marker = new AtlasMarker
            {
                Id = existing != null ? existing.Id : Guid.NewGuid().ToString("N"),
                Name = name,
                Icon = editingIcon,
                Shared = editingShared,
                Tracked = editingTracked,
                Author = existing != null ? existing.Author : "",
                UpdatedAtUtc = DateTime.UtcNow.Ticks,
                AnchorKind = editingAnchorKind,
                AnchorStoryType = editingAnchorStoryType,
                AnchorOffsetX = editingAnchorOffX,
                AnchorOffsetZ = editingAnchorOffZ,
                RuntimeIslandKey = editingRuntimeIslandKey,
            };
            marker.SetAbsPos(editingAbsPos);

            store.UpsertMarker(marker);
            if (marker.Shared)
                sync.BroadcastUpsert(marker);
            else if (wasShared)
                sync.BroadcastRemove(marker.Id);

            selectedEntityKey = "m:" + marker.Id;
            CloseEditorCard();
        }

        private void DeleteMarkerById(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            var existing = store.FindMarker(id);
            bool wasShared = existing != null && existing.Shared;
            if (store.RemoveMarker(id) && wasShared)
                sync.BroadcastRemove(id);
            if (selectedEntityKey == "m:" + id)
                ClearSelection();
        }

        private bool HandleOverlayPointerClicks()
        {
            if (editorCard != null && editorCard.gameObject.activeSelf)
            {
                if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
                {
                    SaveEditedMarker();
                    return true;
                }
                if (Input.GetMouseButtonDown(0))
                {
                    Vector2 mp = Input.mousePosition;
                    if (editorSaveBtnRect != null && RectTransformUtility.RectangleContainsScreenPoint(editorSaveBtnRect, mp))
                    { SaveEditedMarker(); return true; }
                    if (editorDeleteBtnGo != null && editorDeleteBtnGo.activeSelf && editorDeleteBtnRect != null
                        && RectTransformUtility.RectangleContainsScreenPoint(editorDeleteBtnRect, mp))
                    { DeleteMarkerById(editingMarkerId); CloseEditorCard(); return true; }
                    if (editorCancelBtnRect != null && RectTransformUtility.RectangleContainsScreenPoint(editorCancelBtnRect, mp))
                    { CloseEditorCard(); return true; }
                    if (editorAnchorBtnRect != null && RectTransformUtility.RectangleContainsScreenPoint(editorAnchorBtnRect, mp))
                    { ToggleEditorAnchor(); return true; }
                    if (editorSharedBtnRect != null && RectTransformUtility.RectangleContainsScreenPoint(editorSharedBtnRect, mp))
                    { editingShared = !editingShared; RefreshEditorToggleTexts(); return true; }
                    if (editorTrackedBtnRect != null && RectTransformUtility.RectangleContainsScreenPoint(editorTrackedBtnRect, mp))
                    { editingTracked = !editingTracked; RefreshEditorToggleTexts(); return true; }
                    for (int i = 0; i < iconChoiceRects.Length; i++)
                    {
                        if (iconChoiceRects[i] != null && RectTransformUtility.RectangleContainsScreenPoint(iconChoiceRects[i], mp))
                        { SelectEditorIcon((MarkerIconType)i); return true; }
                    }
                    if (editorInputRect != null && RectTransformUtility.RectangleContainsScreenPoint(editorInputRect, mp))
                    { editorNameInput.ActivateInputField(); return true; }
                    if (RectTransformUtility.RectangleContainsScreenPoint(editorCard, mp))
                        return true;
                }
            }

            if (detailCard != null && detailCard.gameObject.activeSelf && Input.GetMouseButtonDown(0))
            {
                Vector2 mp = Input.mousePosition;
                if (detailCloseBtnRt != null && RectTransformUtility.RectangleContainsScreenPoint(detailCloseBtnRt, mp))
                { ClearSelection(); return true; }
                if (detailTrackBtnRt != null && detailTrackBtnRt.gameObject.activeSelf && RectTransformUtility.RectangleContainsScreenPoint(detailTrackBtnRt, mp))
                { ToggleTrackSelectedEntity(); return true; }
                if (detailCenterBtnRt != null && detailCenterBtnRt.gameObject.activeSelf && RectTransformUtility.RectangleContainsScreenPoint(detailCenterBtnRt, mp))
                {
                    if (selectedEntitySnapshot != null)
                        viewCenterAbs = new Vector2(selectedEntitySnapshot.AbsPos.x, selectedEntitySnapshot.AbsPos.z);
                    ForceFogRedraw();
                    return true;
                }
                if (detailPinBtnRt != null && detailPinBtnRt.gameObject.activeSelf && RectTransformUtility.RectangleContainsScreenPoint(detailPinBtnRt, mp))
                {
                    if (selectedEntitySnapshot != null)
                        OpenMarkerEditor(null, selectedEntitySnapshot.AbsPos, selectedEntitySnapshot);
                    return true;
                }
                if (detailEditBtnRt != null && detailEditBtnRt.gameObject.activeSelf && RectTransformUtility.RectangleContainsScreenPoint(detailEditBtnRt, mp))
                {
                    if (selectedEntitySnapshot?.BoundMarker != null)
                        OpenMarkerEditor(selectedEntitySnapshot.BoundMarker, selectedEntitySnapshot.AbsPos);
                    return true;
                }
                if (detailDelBtnRt != null && detailDelBtnRt.gameObject.activeSelf && RectTransformUtility.RectangleContainsScreenPoint(detailDelBtnRt, mp))
                {
                    if (selectedEntitySnapshot?.BoundMarker != null)
                        DeleteMarkerById(selectedEntitySnapshot.BoundMarker.Id);
                    return true;
                }
                if (RectTransformUtility.RectangleContainsScreenPoint(detailCard, mp))
                    return true;
            }

            if (closeBtnRect != null && Input.GetMouseButtonDown(0)
                && RectTransformUtility.RectangleContainsScreenPoint(closeBtnRect, Input.mousePosition))
            { Close(); return true; }

            if (recenterBtnRect != null && Input.GetMouseButtonDown(0)
                && RectTransformUtility.RectangleContainsScreenPoint(recenterBtnRect, Input.mousePosition))
            { CenterOnRaftOrPlayer(); ForceFogRedraw(); return true; }

            return false;
        }

        private void ToggleTrackSelectedEntity()
        {
            var e = selectedEntitySnapshot;
            if (e == null) return;

            if (e.Kind == MapEntityKind.Marker && e.BoundMarker != null)
            {
                e.BoundMarker.Tracked = !e.BoundMarker.Tracked;
                e.BoundMarker.UpdatedAtUtc = DateTime.UtcNow.Ticks;
                store.UpsertMarker(e.BoundMarker);
                if (e.BoundMarker.Shared) sync.BroadcastUpsert(e.BoundMarker);
                return;
            }

            if (e.IsTracked)
            {
                data.ClearTrackedEntity();
                return;
            }

            switch (e.Kind)
            {
                case MapEntityKind.StoryIsland:
                    if (e.BoundStory != null)
                        data.SetTrackedEntity(MapTrackKind.StoryIsland, e.BoundStory.ChunkType, "", e.Title, e.SpriteKey);
                    break;
                case MapEntityKind.RegularIsland:
                    if (e.BoundIsland != null)
                        data.SetTrackedEntity(MapTrackKind.RegularIsland, e.BoundIsland.InstanceKey, "", e.Title, e.SpriteKey);
                    break;
                case MapEntityKind.Raft:
                    data.SetTrackedEntity(MapTrackKind.Raft, 0, "", e.Title, "raft");
                    break;
                case MapEntityKind.Teammate:
                    if (e.BoundTeammate != null)
                        data.SetTrackedEntity(MapTrackKind.Teammate, 0, e.BoundTeammate.Name, e.BoundTeammate.Name, "player");
                    break;
            }
        }

        private MapEntity HitTestEntities(Vector2 localMouse, MapEntity exclude = null)
        {
            for (int i = frameEntities.Count - 1; i >= 0; i--)
            {
                var e = frameEntities[i];
                if (e == exclude) continue;
                float r = e.HitRadiusPx;
                if ((e.LocalPos - localMouse).sqrMagnitude <= r * r)
                    return e;
            }
            return null;
        }

        private void HandleViewportInput()
        {
            Vector2 localMouse;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(viewportRect, Input.mousePosition, null, out localMouse);
            Vector2 vpSize = GetViewportSize();
            bool insideViewport = Mathf.Abs(localMouse.x) <= vpSize.x * 0.5f && Mathf.Abs(localMouse.y) <= vpSize.y * 0.5f;

            bool blockedByPopup = (editorCard != null && editorCard.gameObject.activeSelf && RectTransformUtility.RectangleContainsScreenPoint(editorCard, Input.mousePosition))
                || (detailCard != null && detailCard.gameObject.activeSelf && RectTransformUtility.RectangleContainsScreenPoint(detailCard, Input.mousePosition));

            MapEntity hovered = (!blockedByPopup && insideViewport) ? HitTestEntities(localMouse) : null;
            hoveredEntityKey = hovered != null ? hovered.Key : null;

            if (insideViewport && !blockedByPopup)
            {
                float scroll = Input.mouseScrollDelta.y;
                if (Mathf.Abs(scroll) > 0.01f)
                {
                    float factor = scroll > 0f ? 1.16f : 0.86f;
                    targetZoom = Mathf.Clamp(targetZoom * factor, 0.30f, 4.5f);
                    zoomMouseLocal = localMouse;
                    hasZoomAnchor = true;
                }

                if (Input.GetMouseButtonDown(0))
                {
                    mouseDownPos = Input.mousePosition;
                    lastMousePos = mouseDownPos;
                    if (hovered != null && hovered.Kind == MapEntityKind.Marker && hovered.BoundMarker != null)
                    {
                        draggedMarker = hovered.BoundMarker;
                        draggingMarker = false;
                        panning = false;
                    }
                    else
                    {
                        draggedMarker = null;
                        draggingMarker = false;
                        panning = true;
                    }
                }

                if (Input.GetMouseButtonDown(1))
                {
                    if (hovered != null && hovered.Kind == MapEntityKind.Marker && hovered.BoundMarker != null)
                    {
                        OpenMarkerEditor(hovered.BoundMarker, hovered.AbsPos);
                    }
                    else
                    {
                        Vector3 worldAbs = LocalToWorld(localMouse);
                        MapEntity forced = (hovered != null && (hovered.Kind == MapEntityKind.StoryIsland || hovered.Kind == MapEntityKind.RegularIsland || hovered.Kind == MapEntityKind.Raft))
                            ? hovered : null;
                        OpenMarkerEditor(null, forced != null ? forced.AbsPos : worldAbs, forced);
                    }
                }
            }

            if (draggedMarker != null)
            {
                if (Input.GetMouseButton(0))
                {
                    Vector2 curScreen = Input.mousePosition;
                    if (!draggingMarker && (curScreen - mouseDownPos).sqrMagnitude > 36f)
                        draggingMarker = true;

                    if (draggingMarker)
                    {
                        Vector3 dragWorld = LocalToWorld(localMouse);
                        draggedMarker.AnchorKind = MarkerAnchorKind.Sea;
                        draggedMarker.AnchorStoryType = 0;
                        draggedMarker.AnchorOffsetX = 0f;
                        draggedMarker.AnchorOffsetZ = 0f;
                        draggedMarker.RuntimeIslandKey = 0;
                        draggedMarker.SetAbsPos(dragWorld);

                        if (TryFindSnapCandidate(localMouse, out _, out _, out var snapAbs, out _, out _))
                        {
                            snapPreviewRt.anchoredPosition = WorldToLocal(snapAbs);
                            snapPreviewRt.gameObject.SetActive(true);
                        }
                        else
                        {
                            snapPreviewRt.gameObject.SetActive(false);
                        }
                    }
                }
                else
                {
                    snapPreviewRt.gameObject.SetActive(false);
                    if (draggingMarker)
                    {
                        Vector3 dropWorld = LocalToWorld(localMouse);
                        if (TryFindSnapCandidate(localMouse, out var cKind, out int cStory, out var cAbs, out int cIslKey, out _))
                        {
                            draggedMarker.AnchorKind = cKind;
                            draggedMarker.AnchorStoryType = cStory;
                            draggedMarker.AnchorOffsetX = dropWorld.x - cAbs.x;
                            draggedMarker.AnchorOffsetZ = dropWorld.z - cAbs.z;
                            draggedMarker.RuntimeIslandKey = cIslKey;
                        }
                        draggedMarker.SetAbsPos(dropWorld);
                        draggedMarker.UpdatedAtUtc = DateTime.UtcNow.Ticks;
                        store.UpsertMarker(draggedMarker);
                        if (draggedMarker.Shared) sync.BroadcastUpsert(draggedMarker);
                    }
                    else
                    {
                        selectedEntityKey = "m:" + draggedMarker.Id;
                    }
                    draggedMarker = null;
                    draggingMarker = false;
                }
                return;
            }

            if (panning)
            {
                if (Input.GetMouseButton(0))
                {
                    Vector2 cur = Input.mousePosition;
                    Vector2 deltaPx = cur - lastMousePos;
                    lastMousePos = cur;
                    float mpp = CurrentMetersPerPixel();
                    viewCenterAbs.x -= deltaPx.x * mpp;
                    viewCenterAbs.y -= deltaPx.y * mpp;
                }
                else
                {
                    panning = false;
                    Vector2 upPos = Input.mousePosition;
                    if ((upPos - mouseDownPos).sqrMagnitude <= 36f && insideViewport && !blockedByPopup)
                    {
                        var clicked = HitTestEntities(localMouse);
                        if (clicked != null)
                            selectedEntityKey = clicked.Key;
                        else
                            ClearSelection();
                    }
                }
            }
        }

        private float CurrentMetersPerPixel()
        {
            return BaseMetersPerPixel / Mathf.Max(0.1f, zoom);
        }

        private Vector2 WorldToLocal(Vector3 absPos)
        {
            float mpp = CurrentMetersPerPixel();
            return new Vector2((absPos.x - viewCenterAbs.x) / mpp, (absPos.z - viewCenterAbs.y) / mpp);
        }

        private Vector3 LocalToWorld(Vector2 localPos)
        {
            float mpp = CurrentMetersPerPixel();
            return new Vector3(viewCenterAbs.x + localPos.x * mpp, 0f, viewCenterAbs.y + localPos.y * mpp);
        }

        private void UpdateOceanUv()
        {
            if (oceanRawImage == null || oceanRawImage.texture == null) return;
            Vector2 vp = GetViewportSize();
            float mpp = CurrentMetersPerPixel();
            float spanW = (vp.x * mpp) / OceanTileMeters;
            float spanH = (vp.y * mpp) / OceanTileMeters;
            float u = viewCenterAbs.x / OceanTileMeters - spanW * 0.5f;
            float v = viewCenterAbs.y / OceanTileMeters - spanH * 0.5f;
            oceanRawImage.uvRect = new Rect(u, v, spanW, spanH);
        }

        private void RefreshFogIfNeeded()
        {
            if (fogTexture == null) return;
            Vector3 raftPos = data.HasRaft ? data.RaftAbsPos : data.PlayerAbsPos;
            Vector2 raft2 = new Vector2(raftPos.x, raftPos.z);

            bool revChanged = lastFogRev != data.FogRevision;
            bool zoomChanged = Mathf.Abs(lastFogZoom - zoom) >= 0.001f;
            bool centerChanged = float.IsNaN(lastFogCenter.x) || (lastFogCenter - viewCenterAbs).sqrMagnitude >= 1f;
            bool raftMoved = float.IsNaN(lastFogRaft.x) || (lastFogRaft - raft2).sqrMagnitude >= 25f;

            if (!revChanged && !zoomChanged && !centerChanged && !raftMoved && !fogDeferredWhileDragging)
                return;

            if ((panning || draggingMarker) && !revChanged && !zoomChanged && Time.unscaledTime < nextFogDragTime)
            {
                fogDeferredWhileDragging = true;
                return;
            }

            fogDeferredWhileDragging = false;
            if (panning || draggingMarker)
                nextFogDragTime = Time.unscaledTime + 0.04f;

            lastFogRev = data.FogRevision;
            lastFogZoom = zoom;
            lastFogCenter = viewCenterAbs;
            lastFogRaft = raft2;

            Vector2 vp = GetViewportSize();
            float mpp = CurrentMetersPerPixel();
            float worldW = vp.x * mpp;
            float worldH = vp.y * mpp;
            float startX = viewCenterAbs.x - worldW * 0.5f;
            float startZ = viewCenterAbs.y - worldH * 0.5f;
            float stepX = worldW / FogTexWidth;
            float stepZ = worldH / FogTexHeight;

            var fallbackDark = new Color32(26, 21, 17, 250);
            var clear = new Color32(0, 0, 0, 0);
            bool hasParchment = parchmentPixels != null && parchmentTexW > 0 && parchmentTexH > 0;
            const float cellSize = SaveStore.FogCellSize;
            const float featherM = 28f;
            float maxRem = cellSize - featherM;
            const float seaR = WorldTracker.ActiveSeaRadiusMeters;
            const float innerFadeR = seaR - 110f;
            const float innerFadeRSq = innerFadeR * innerFadeR;
            const float outerRSq = seaR * seaR;

            for (int py = 0; py < FogTexHeight; py++)
            {
                float wz = startZ + (py + 0.5f) * stepZ;
                float dzRaft = wz - raft2.y;
                float dzRaftSq = dzRaft * dzRaft;
                int cz = Mathf.FloorToInt(wz / cellSize);
                float remZ = wz - cz * cellSize;
                bool checkNegZ = remZ < featherM;
                bool checkPosZ = remZ > maxRem;

                int rowOffset = py * FogTexWidth;
                int pRow = 0;
                if (hasParchment)
                {
                    float v = Repeat01(wz / ParchmentTileMeters);
                    int iy = Mathf.Clamp((int)(v * parchmentTexH), 0, parchmentTexH - 1);
                    pRow = iy * parchmentTexW;
                }

                for (int px = 0; px < FogTexWidth; px++)
                {
                    float wx = startX + (px + 0.5f) * stepX;
                    float dxRaft = wx - raft2.x;
                    float distSq = dxRaft * dxRaft + dzRaftSq;

                    byte alpha;
                    if (distSq >= outerRSq)
                    {
                        alpha = 252;
                    }
                    else
                    {
                        int cx = Mathf.FloorToInt(wx / cellSize);
                        float remX = wx - cx * cellSize;

                        bool centerExplored = store.IsExploredCell(cx, cz);
                        int fogCount = centerExplored ? 0 : 2;
                        if (!(checkPosZ ? store.IsExploredCell(cx, cz + 1) : centerExplored)) fogCount++;
                        if (!(checkNegZ ? store.IsExploredCell(cx, cz - 1) : centerExplored)) fogCount++;
                        if (!(remX > maxRem ? store.IsExploredCell(cx + 1, cz) : centerExplored)) fogCount++;
                        if (!(remX < featherM ? store.IsExploredCell(cx - 1, cz) : centerExplored)) fogCount++;

                        int baseAlpha = (fogCount * 246) / 6;
                        if (distSq > innerFadeRSq)
                        {
                            float d = Mathf.Sqrt(distSq);
                            float t = Mathf.Clamp01((d - innerFadeR) / (seaR - innerFadeR));
                            int rimAlpha = Mathf.RoundToInt(t * 252f);
                            if (rimAlpha > baseAlpha) baseAlpha = rimAlpha;
                        }
                        alpha = (byte)baseAlpha;
                    }

                    if (alpha == 0)
                    {
                        fogPixels[rowOffset + px] = clear;
                    }
                    else if (hasParchment)
                    {
                        float u = Repeat01(wx / ParchmentTileMeters);
                        int ix = Mathf.Clamp((int)(u * parchmentTexW), 0, parchmentTexW - 1);
                        Color32 c = parchmentPixels[pRow + ix];
                        c.a = alpha;
                        fogPixels[rowOffset + px] = c;
                    }
                    else
                    {
                        var fc = fallbackDark;
                        fc.a = alpha;
                        fogPixels[rowOffset + px] = fc;
                    }
                }
            }

            fogTexture.SetPixels32(fogPixels);
            fogTexture.Apply(false);
        }

        private static float Repeat01(float val)
        {
            float r = val - Mathf.Floor(val);
            return r < 0f ? r + 1f : r;
        }

        private void UpdateRadarRingAndWake()
        {
            Vector3 centerPos = data.HasRaft ? data.RaftAbsPos : data.PlayerAbsPos;
            if (radarRingRt != null)
            {
                radarRingRt.anchoredPosition = WorldToLocal(centerPos);
                float diamPx = ((WorldTracker.ActiveSeaRadiusMeters * 2f) / CurrentMetersPerPixel()) * 1.068f;
                radarRingRt.sizeDelta = new Vector2(diamPx, diamPx);
            }

            var trail = data.WakeTrail;
            int segIdx = 0;
            if (trail != null && trail.Count >= 2)
            {
                for (int i = 0; i < trail.Count - 1; i++)
                {
                    Vector2 a = WorldToLocal(trail[i]);
                    Vector2 b = WorldToLocal(trail[i + 1]);
                    Vector2 diff = b - a;
                    float len = diff.magnitude;
                    if (len < 6f) continue;

                    float alpha = Mathf.Lerp(0.18f, 0.72f, (float)(i + 1) / trail.Count);
                    int dashes = Mathf.Clamp(Mathf.FloorToInt(len / 18f), 1, 6);
                    float angle = Mathf.Atan2(diff.y, diff.x) * Mathf.Rad2Deg;

                    for (int d = 0; d < dashes; d++)
                    {
                        float t0 = (d + 0.15f) / dashes;
                        float t1 = (d + 0.65f) / dashes;
                        Vector2 p0 = Vector2.Lerp(a, b, t0);
                        Vector2 p1 = Vector2.Lerp(a, b, t1);
                        var seg = AcquireWakeSeg(segIdx++);
                        seg.rectTransform.anchoredPosition = (p0 + p1) * 0.5f;
                        seg.rectTransform.sizeDelta = new Vector2((p1 - p0).magnitude, 2.5f);
                        seg.rectTransform.localEulerAngles = new Vector3(0f, 0f, angle);
                        seg.color = new Color(0.92f, 0.85f, 0.68f, alpha);
                    }
                }
            }

            for (int i = segIdx; i < wakePool.Count; i++)
            {
                if (wakePool[i].gameObject.activeSelf)
                    wakePool[i].gameObject.SetActive(false);
            }
        }

        private Image AcquireWakeSeg(int idx)
        {
            while (wakePool.Count <= idx)
            {
                var rt = UiHelpers.CreateRect("Wake_" + wakePool.Count, wakeLayer, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(10f, 2.5f));
                var img = UiHelpers.AddImage(rt.gameObject, CreamText, UiHelpers.WhiteSprite, raycast: false);
                wakePool.Add(img);
            }
            var seg = wakePool[idx];
            if (!seg.gameObject.activeSelf) seg.gameObject.SetActive(true);
            return seg;
        }

        private void BuildFrameEntities()
        {
            frameEntities.Clear();
            bool zh = cachedIsZh;
            float iconScale = Mathf.Clamp(0.72f + zoom * 0.36f, 0.72f, 1.75f);
            float mpp = CurrentMetersPerPixel();
            Vector3 seaCenter = data.HasRaft ? data.RaftAbsPos : data.PlayerAbsPos;
            Vector2 vp = GetViewportSize();

            // 1. Regular active islands
            var islands = data.ActiveIslands;
            for (int i = 0; i < islands.Count; i++)
            {
                var isl = islands[i];
                if (!isl.Explored) continue;
                Vector2 lp = WorldToLocal(isl.AbsPos);
                if (!IsInViewport(lp, vp, 120f)) continue;
                float sizePx = Mathf.Clamp((isl.ApproxRadius * 2f) / mpp, 46f * iconScale, 108f * iconScale);
                string title = StoryLandmarks.RegularIslandName(isl.Type, zh);
                frameEntities.Add(new MapEntity
                {
                    Key = "r:" + isl.InstanceKey,
                    Kind = MapEntityKind.RegularIsland,
                    Title = title,
                    Subtitle = zh ? "探索岛屿" : "Explored Island",
                    SpriteKey = isl.SpriteKey ?? "island_small",
                    AbsPos = isl.AbsPos,
                    LocalPos = lp,
                    BaseSizePx = sizePx,
                    HitRadiusPx = sizePx * 0.5f,
                    LabelColor = CreamText,
                    IsTracked = data.IsEntityTracked(MapTrackKind.RegularIsland, isl.InstanceKey, ""),
                    BoundIsland = isl,
                });
            }

            // 2. Story islands (clamp out-of-range landmarks to the 2200m radar ring edge!)
            float storySize = 68f * iconScale;
            foreach (var rec in data.StoryIslands)
            {
                Vector3 abs = rec.GetAbsPos();
                Vector2 relFromSea = new Vector2(abs.x - seaCenter.x, abs.z - seaCenter.z);
                float distM = relFromSea.magnitude;
                bool edgePinned = distM > WorldTracker.ActiveSeaRadiusMeters;
                Vector3 drawAbs = abs;
                float edgeDeg = 0f;
                if (edgePinned && distM > 0.01f)
                {
                    Vector2 dir = relFromSea / distM;
                    drawAbs = new Vector3(seaCenter.x + dir.x * WorldTracker.ActiveSeaRadiusMeters, 0f, seaCenter.z + dir.y * WorldTracker.ActiveSeaRadiusMeters);
                    edgeDeg = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
                }

                Vector2 lp = WorldToLocal(drawAbs);
                if (!IsInViewport(lp, vp, 120f)) continue;

                StoryLandmarks.TryGet(rec.GetChunkType(), out var info);
                string unlockedKey = (info != null && !string.IsNullOrEmpty(info.SpriteKey)) ? info.SpriteKey : "story_unlocked";
                string baseName = rec.Unlocked && info != null ? (zh ? info.NameZh : info.NameEn) : "???";
                string displayLabel = edgePinned ? $"{baseName} ({FormatDistShort(distM)})" : baseName;
                float sz = edgePinned ? storySize * 0.85f : storySize;

                frameEntities.Add(new MapEntity
                {
                    Key = "s:" + rec.ChunkType,
                    Kind = MapEntityKind.StoryIsland,
                    Title = baseName,
                    Subtitle = rec.Unlocked ? (zh ? "主线剧情岛" : "Story Landmark") : (zh ? "未解锁剧情海域" : "Undiscovered Story"),
                    SpriteKey = rec.Unlocked ? unlockedKey : "story_locked",
                    AbsPos = abs,
                    LocalPos = lp,
                    BaseSizePx = sz,
                    HitRadiusPx = sz * 0.52f,
                    LabelColor = GoldLabel,
                    IsEdgePinned = edgePinned,
                    EdgeAngleDeg = edgeDeg,
                    IsTracked = data.IsEntityTracked(MapTrackKind.StoryIsland, rec.ChunkType, ""),
                    BoundStory = rec,
                });
                // Store formatted display title on label via Subtitle or Title override in RefreshNodeVisuals
                if (edgePinned)
                    frameEntities[frameEntities.Count - 1].Subtitle = displayLabel;
            }

            // 3. Teammates
            float mateSize = 42f * iconScale;
            var mates = data.Teammates;
            for (int i = 0; i < mates.Count; i++)
            {
                var tm = mates[i];
                Vector2 lp = WorldToLocal(tm.AbsPos);
                if (!IsInViewport(lp, vp, 90f)) continue;
                frameEntities.Add(new MapEntity
                {
                    Key = "t:" + tm.Name,
                    Kind = MapEntityKind.Teammate,
                    Title = tm.Name,
                    Subtitle = zh ? "同行队友" : "Teammate",
                    SpriteKey = "player",
                    AbsPos = tm.AbsPos,
                    LocalPos = lp,
                    BaseSizePx = mateSize,
                    HitRadiusPx = mateSize * 0.55f,
                    IconTint = CyanLabel,
                    LabelColor = CyanLabel,
                    IsTracked = data.IsEntityTracked(MapTrackKind.Teammate, 0, tm.Name),
                    BoundTeammate = tm,
                });
            }

            // 4. Custom markers
            float markerSize = 44f * iconScale;
            var markers = data.Markers;
            for (int i = 0; i < markers.Count; i++)
            {
                var m = markers[i];
                Vector3 abs = data.ResolveMarkerAbsPos(m, out bool anchorValid);
                if (!anchorValid) continue;
                Vector2 lp = WorldToLocal(abs);
                if (!IsInViewport(lp, vp, 90f)) continue;

                string anchorSub = m.AnchorKind == MarkerAnchorKind.Sea
                    ? (zh ? "公海标记" : "Open Sea Pin")
                    : (zh ? $"已锚定: {ResolveAnchorName(m)}" : $"Anchored: {ResolveAnchorName(m)}");
                frameEntities.Add(new MapEntity
                {
                    Key = "m:" + m.Id,
                    Kind = MapEntityKind.Marker,
                    Title = string.IsNullOrEmpty(m.Name) ? (zh ? "标记" : "Pin") : m.Name,
                    Subtitle = anchorSub,
                    SpriteKey = CompassBarHud.MarkerKey(m.Icon),
                    AbsPos = abs,
                    LocalPos = lp,
                    BaseSizePx = markerSize,
                    HitRadiusPx = markerSize * 0.55f,
                    LabelColor = CreamText,
                    IsTracked = m.Tracked,
                    BoundMarker = m,
                });
            }

            // 5. Raft & Player always on top
            if (data.HasRaft)
            {
                Vector2 rlp = WorldToLocal(data.RaftAbsPos);
                float raftSize = 56f * iconScale;
                if (IsInViewport(rlp, vp, 100f))
                {
                    frameEntities.Add(new MapEntity
                    {
                        Key = "raft",
                        Kind = MapEntityKind.Raft,
                        Title = zh ? "木筏" : "Raft",
                        Subtitle = zh ? "移动基地" : "Home Raft",
                        SpriteKey = "raft",
                        AbsPos = data.RaftAbsPos,
                        LocalPos = rlp,
                        BaseSizePx = raftSize,
                        HitRadiusPx = raftSize * 0.55f,
                        LabelColor = CreamText,
                        IsTracked = data.IsEntityTracked(MapTrackKind.Raft, 0, ""),
                    });
                }
            }

            float playerSize = 44f * iconScale;
            Vector2 plp = WorldToLocal(data.PlayerAbsPos);
            if (IsInViewport(plp, vp, 100f))
            {
                frameEntities.Add(new MapEntity
                {
                    Key = "player",
                    Kind = MapEntityKind.Player,
                    Title = zh ? "我" : "You",
                    Subtitle = zh ? "当前位置" : "Your Position",
                    SpriteKey = "player",
                    AbsPos = data.PlayerAbsPos,
                    LocalPos = plp,
                    BaseSizePx = playerSize,
                    HitRadiusPx = playerSize * 0.5f,
                    RotationDeg = -data.PlayerYawDeg,
                    LabelColor = GoldLabel,
                });
            }
        }

        private void RefreshNodeVisuals()
        {
            int idx = 0;
            float dt = Time.unscaledDeltaTime * 14f;

            for (int i = 0; i < frameEntities.Count; i++)
            {
                var e = frameEntities[i];
                var node = AcquireNode(ref idx);
                node.Entity = e;

                bool isHovered = string.Equals(hoveredEntityKey, e.Key, StringComparison.Ordinal);
                bool isSelected = string.Equals(selectedEntityKey, e.Key, StringComparison.Ordinal);
                float targetScale = isHovered ? 1.16f : (isSelected ? 1.10f : 1.0f);
                node.CurrentScale = Mathf.Lerp(node.CurrentScale, targetScale, Mathf.Clamp01(dt));

                float sizePx = e.BaseSizePx * node.CurrentScale;
                if (float.IsNaN(node.LastPos.x) || (node.LastPos - e.LocalPos).sqrMagnitude > 0.04f)
                {
                    node.LastPos = e.LocalPos;
                    node.Root.anchoredPosition = e.LocalPos;
                }
                if (Mathf.Abs(node.LastSize - sizePx) > 0.1f)
                {
                    node.LastSize = sizePx;
                    node.Root.sizeDelta = new Vector2(sizePx, sizePx);
                    node.HoverRingRt.sizeDelta = new Vector2(sizePx + 22f, sizePx + 22f);
                    node.TrackRingRt.sizeDelta = new Vector2(sizePx + 26f, sizePx + 26f);
                    float lblY = e.Kind == MapEntityKind.Player ? sizePx * 0.68f : -sizePx * 0.62f;
                    node.Label.rectTransform.anchoredPosition = new Vector2(0f, lblY);
                }

                bool showHover = isHovered || isSelected;
                if (node.HoverRingRt.gameObject.activeSelf != showHover)
                    node.HoverRingRt.gameObject.SetActive(showHover);
                bool showTrack = e.IsTracked && e.Kind != MapEntityKind.Marker;
                if (node.TrackRingRt.gameObject.activeSelf != showTrack)
                    node.TrackRingRt.gameObject.SetActive(showTrack);

                var sp = EmbeddedTextures.GetSprite(e.SpriteKey);
                if (node.LastSprite != sp)
                {
                    node.LastSprite = sp;
                    node.Icon.sprite = sp;
                }
                if (node.LastIconTint != e.IconTint)
                {
                    node.LastIconTint = e.IconTint;
                    node.Icon.color = e.IconTint;
                }
                node.Icon.rectTransform.localEulerAngles = new Vector3(0f, 0f, e.RotationDeg);

                string labelStr = (e.Kind == MapEntityKind.StoryIsland && e.IsEdgePinned) ? e.Subtitle : e.Title;
                if (e.Kind == MapEntityKind.Player) labelStr = "";
                if (!string.Equals(node.LastText, labelStr, StringComparison.Ordinal))
                {
                    node.LastText = labelStr;
                    node.Label.text = labelStr;
                }
                if (node.LastLabelColor != e.LabelColor)
                {
                    node.LastLabelColor = e.LabelColor;
                    node.Label.color = e.LabelColor;
                }
            }

            for (int i = idx; i < nodePool.Count; i++)
            {
                if (nodePool[i].Active)
                {
                    nodePool[i].Active = false;
                    nodePool[i].Entity = null;
                    nodePool[i].Root.gameObject.SetActive(false);
                }
            }
        }

        private NodeVisual AcquireNode(ref int idx)
        {
            while (nodePool.Count <= idx)
            {
                var rt = UiHelpers.CreateRect("Entity_" + nodePool.Count, iconsLayer, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(48f, 48f));
                var hoverRt = UiHelpers.CreateRect("HoverRing", rt, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(68f, 68f));
                UiHelpers.AddImage(hoverRt.gameObject, Color.white, EmbeddedTextures.GetSprite("ds_ring_hover"), raycast: false);
                hoverRt.gameObject.SetActive(false);

                var trackRt = UiHelpers.CreateRect("TrackRing", rt, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(72f, 72f));
                UiHelpers.AddImage(trackRt.gameObject, Color.white, EmbeddedTextures.GetSprite("ds_ring_track"), raycast: false);
                trackRt.gameObject.SetActive(false);

                var iconRt = UiHelpers.CreateRect("Icon", rt, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
                var img = UiHelpers.AddImage(iconRt.gameObject, Color.white, null, raycast: false);

                var txt = UiHelpers.AddText("Label", rt, "", 13, TextAnchor.MiddleCenter, CreamText, new Vector2(0f, -30f), new Vector2(180f, 20f), outline: true);
                nodePool.Add(new NodeVisual
                {
                    Root = rt,
                    HoverRingRt = hoverRt,
                    TrackRingRt = trackRt,
                    Icon = img,
                    Label = txt,
                    Active = true,
                    LastLabelColor = CreamText,
                    LastIconTint = Color.white,
                });
            }
            var node = nodePool[idx++];
            if (!node.Active)
            {
                node.Active = true;
                node.CurrentScale = 1f;
                node.Root.gameObject.SetActive(true);
            }
            return node;
        }

        private void UpdateHoverTooltip()
        {
            if (tooltipCard == null) return;
            if (draggingMarker || (editorCard != null && editorCard.gameObject.activeSelf) || string.IsNullOrEmpty(hoveredEntityKey))
            {
                if (tooltipCard.gameObject.activeSelf) tooltipCard.gameObject.SetActive(false);
                return;
            }

            MapEntity e = null;
            for (int i = 0; i < frameEntities.Count; i++)
            {
                if (frameEntities[i].Key == hoveredEntityKey) { e = frameEntities[i]; break; }
            }
            if (e == null)
            {
                if (tooltipCard.gameObject.activeSelf) tooltipCard.gameObject.SetActive(false);
                return;
            }

            tooltipTitle.text = e.Title;
            string bearing = FormatBearingAndDist(e.AbsPos, data.PlayerAbsPos, cachedIsZh);
            tooltipSub.text = string.IsNullOrEmpty(bearing) ? e.Subtitle : $"{e.Subtitle} · {bearing}";

            Vector2 localMouse;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(viewportRect, Input.mousePosition, null, out localMouse);
            Vector2 vp = GetViewportSize();
            float tx = Mathf.Clamp(localMouse.x + 22f, -vp.x * 0.5f + 16f, vp.x * 0.5f - 280f);
            float ty = Mathf.Clamp(localMouse.y - 16f, -vp.y * 0.5f + 92f, vp.y * 0.5f - 16f);
            tooltipCard.anchoredPosition = new Vector2(tx, ty);
            if (!tooltipCard.gameObject.activeSelf) tooltipCard.gameObject.SetActive(true);
        }

        private void RefreshDetailCardIfOpen()
        {
            if (detailCard == null) return;
            if (string.IsNullOrEmpty(selectedEntityKey))
            {
                if (detailCard.gameObject.activeSelf) detailCard.gameObject.SetActive(false);
                return;
            }

            MapEntity e = null;
            for (int i = 0; i < frameEntities.Count; i++)
            {
                if (frameEntities[i].Key == selectedEntityKey) { e = frameEntities[i]; break; }
            }
            if (e == null)
            {
                ClearSelection();
                return;
            }

            selectedEntitySnapshot = e;
            bool zh = cachedIsZh;
            detailTitle.text = e.Title;
            string bearing = FormatBearingAndDist(e.AbsPos, data.PlayerAbsPos, zh);
            detailMeta.text = string.IsNullOrEmpty(bearing) ? e.Subtitle : $"{e.Subtitle} · {bearing}";

            if (e.Kind == MapEntityKind.StoryIsland && e.BoundStory != null)
            {
                StoryLandmarks.TryGet(e.BoundStory.GetChunkType(), out var info);
                if (!e.BoundStory.Unlocked)
                {
                    detailBody.text = zh
                        ? "该主线区域仍笼罩在迷雾中。获取接收器坐标或航行靠近后即可解锁真实面貌。"
                        : "Shrouded in mystery. Obtain receiver coordinates or sail closer to reveal.";
                }
                else if (info != null)
                {
                    detailBody.text = zh ? info.DescZh : info.DescEn;
                }
            }
            else if (e.Kind == MapEntityKind.Marker && e.BoundMarker != null)
            {
                detailBody.text = zh
                    ? $"提示：可直接左键按住该标记在海图上拖动挪位，并靠近岛屿或木筏自动吸附。({e.Subtitle})"
                    : $"Tip: Drag this pin to move it, or drop near an island/raft to snap-anchor. ({e.Subtitle})";
            }
            else if (e.Kind == MapEntityKind.Raft)
            {
                detailBody.text = zh
                    ? "你的海上移动基地。海图以木筏为中心实时展开，可追踪返航或在其旁锚定标记。"
                    : "Your mobile sea base. The chart tracks a 2.2km active sea around it.";
            }
            else
            {
                detailBody.text = zh
                    ? "点击下方按钮可开启 3D 视野追踪导航，或在该位置锚定一枚自定义标记。"
                    : "Track this entity in 3D view or anchor a custom sea chart pin here.";
            }

            bool canTrack = e.Kind != MapEntityKind.Player;
            bool canPin = e.Kind == MapEntityKind.StoryIsland || e.Kind == MapEntityKind.RegularIsland || e.Kind == MapEntityKind.Raft;
            bool isMarker = e.Kind == MapEntityKind.Marker;

            detailTrackBtnRt.gameObject.SetActive(canTrack);
            detailTrackBtnTxt.text = e.IsTracked ? (zh ? "取消追踪" : "Untrack") : (zh ? "追踪导航" : "Track 3D");
            detailCenterBtnRt.gameObject.SetActive(true);
            detailPinBtnRt.gameObject.SetActive(canPin);
            detailEditBtnRt.gameObject.SetActive(isMarker);
            detailDelBtnRt.gameObject.SetActive(isMarker);

            if (!detailCard.gameObject.activeSelf)
                detailCard.gameObject.SetActive(true);
        }

        private void UpdateScaleBar()
        {
            if (scaleBarLineRt == null || scaleBarText == null) return;
            float mpp = CurrentMetersPerPixel();
            float rawMeters = 120f * mpp;
            float[] steps = { 50f, 100f, 200f, 500f, 1000f, 2000f };
            float chosen = steps[steps.Length - 1];
            for (int i = 0; i < steps.Length; i++)
            {
                if (rawMeters <= steps[i] * 1.35f) { chosen = steps[i]; break; }
            }
            float px = chosen / mpp;
            scaleBarLineRt.sizeDelta = new Vector2(px, 3f);
            if (Mathf.Abs(lastScaleMeters - chosen) > 0.1f)
            {
                lastScaleMeters = chosen;
                scaleBarText.text = chosen >= 1000f ? $"{chosen / 1000f:0.#} km" : $"{chosen:0} m";
            }
        }

        private static string FormatDistShort(float distM)
        {
            return distM >= 1000f ? $"{distM / 1000f:0.0}km" : $"{Mathf.RoundToInt(distM)}m";
        }

        private static string FormatBearingAndDist(Vector3 targetAbs, Vector3 fromAbs, bool zh)
        {
            float dx = targetAbs.x - fromAbs.x;
            float dz = targetAbs.z - fromAbs.z;
            float dist = Mathf.Sqrt(dx * dx + dz * dz);
            if (dist < 1f) return zh ? "就在脚下" : "Here";

            float deg = Mathf.Atan2(dx, dz) * Mathf.Rad2Deg;
            if (deg < 0f) deg += 360f;
            int idx = Mathf.RoundToInt(deg / 45f) % 8;
            string[] dirsEn = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
            string[] dirsZh = { "北 N", "东北 NE", "东 E", "东南 SE", "南 S", "西南 SW", "西 W", "西北 NW" };
            string dirStr = zh ? dirsZh[idx] : dirsEn[idx];
            return $"{dirStr} · {FormatDistShort(dist)}";
        }

        private static bool IsInViewport(Vector2 lp, Vector2 vpSize, float margin)
        {
            return Mathf.Abs(lp.x) <= vpSize.x * 0.5f + margin && Mathf.Abs(lp.y) <= vpSize.y * 0.5f + margin;
        }

        private void ApplyPlayerLockState(bool locked)
        {
            try
            {
                var net = ComponentManager<Raft_Network>.Value;
                var lp = net != null ? net.GetLocalPlayer() : null;
                if (lp == null) return;

                if (lp.playerScript != null)
                    lp.playerScript.SetLockMouseLook(locked);

                if (lp.controller != null)
                {
                    if (locked)
                    {
                        prevMovementFree = lp.controller.IsMovementFree;
                        lp.controller.IsMovementFree = false;
                    }
                    else
                    {
                        lp.controller.IsMovementFree = prevMovementFree;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModMeta.DisplayName}] ApplyPlayerLockState({locked}) failed: {ex.Message}");
            }
        }
    }
}
