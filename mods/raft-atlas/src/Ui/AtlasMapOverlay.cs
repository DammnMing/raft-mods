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
        private const float MapWidth = 1080f;
        private const float MapHeight = 620f;
        private const float BaseMetersPerPixel = 4.0f; // at zoom = 1.0, 1080px = 4320m across
        private const float OceanTileMeters = 960f;
        private const float ParchmentTileMeters = 1600f;
        private const int FogTexWidth = 224;
        private const int FogTexHeight = 132;

        // Hand-drawn nautical palette
        private static readonly Color InkDark = new Color(0.23f, 0.14f, 0.08f, 1f);
        private static readonly Color InkMuted = new Color(0.36f, 0.25f, 0.16f, 0.95f);
        private static readonly Color WoodFrameDark = new Color(0.28f, 0.17f, 0.09f, 1f);
        private static readonly Color BrassGold = new Color(0.76f, 0.58f, 0.25f, 1f);
        private static readonly Color WarmCreamText = new Color(0.99f, 0.95f, 0.85f, 1f);

        private sealed class MapItemNode
        {
            internal RectTransform Root;
            internal Image Icon;
            internal Text Label;
            internal Button ClickBtn;
            internal bool Active;
            internal Sprite LastSprite;
            internal string LastText;
            internal Color LastLabelColor;
            internal float LastSize = -1f;
            internal Vector2 LastPos = new Vector2(float.NaN, 0f);
            internal bool LastInteractable;
            internal StoryIslandRecord BoundStory;
            internal AtlasMarker BoundMarker;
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
        private RectTransform panelRoot;
        private RectTransform viewportRect;
        private RawImage oceanRawImage;
        private RawImage fogRawImage;
        private Texture2D fogTexture;
        private Color32[] fogPixels;
        private Color32[] parchmentPixels;
        private int parchmentTexW;
        private int parchmentTexH;

        private RectTransform gridLayer;
        private RectTransform iconsLayer;
        private RectTransform closeBtnRect;

        // Story info popup card
        private RectTransform infoCard;
        private Text infoTitle;
        private Text infoBody;
        private RectTransform infoCloseBtnRect;

        // Right-click marker editor popup
        private RectTransform editorCard;
        private RectTransform editorInputRect;
        private InputField editorNameInput;
        private Text editorSharedBtnText;
        private Text editorTrackedBtnText;
        private RectTransform editorSharedBtnRect;
        private RectTransform editorTrackedBtnRect;
        private RectTransform editorSaveBtnRect;
        private RectTransform editorDeleteBtnRect;
        private RectTransform editorCancelBtnRect;
        private GameObject editorDeleteBtnGo;
        private readonly Button[] iconChoiceBtns = new Button[4];
        private readonly RectTransform[] iconChoiceRects = new RectTransform[4];
        private string editingMarkerId;
        private Vector3 editingAbsPos;
        private MarkerIconType editingIcon = MarkerIconType.Flag;
        private bool editingShared = true;
        private bool editingTracked = true;

        private readonly List<MapItemNode> nodePool = new List<MapItemNode>();
        private MapItemNode playerNode;
        private MapItemNode raftNode;

        private Vector2 viewCenterAbs;
        private float zoom = 1.0f;
        private bool dragging;
        private Vector2 lastMousePos;
        private Vector2 mouseDownPos;

        private int lastFogRev = -1;
        private Vector2 lastFogCenter = new Vector2(float.NaN, 0f);
        private float lastFogZoom = -1f;
        private float nextFogDragTime;
        private bool fogDeferredWhileDragging;
        private bool needsSiblingOrderRefresh = true;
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

            CenterOnPlayer();
            if (infoCard != null) infoCard.gameObject.SetActive(false);
            CloseEditorCard();
            if (canvasGo != null) canvasGo.SetActive(true);
            needsSiblingOrderRefresh = true;
            fogDeferredWhileDragging = false;
            ForceFogRedraw();
        }

        internal void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            InputLocked = false;
            dragging = false;
            CloseEditorCard();
            if (infoCard != null) infoCard.gameObject.SetActive(false);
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
                else if (infoCard != null && infoCard.gameObject.activeSelf)
                    infoCard.gameObject.SetActive(false);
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
                CenterOnPlayer();
                ForceFogRedraw();
            }

            Helper.SetCursorVisibleAndLockState(true, CursorLockMode.None);

            if (HandleOverlayPointerClicks())
                return;

            HandleViewportInput();
            UpdateOceanUv();
            RefreshFogIfNeeded();
            RefreshMapNodes();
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
                    {
                        SaveEditedMarker();
                        return true;
                    }
                    if (editorDeleteBtnGo != null && editorDeleteBtnGo.activeSelf && editorDeleteBtnRect != null
                        && RectTransformUtility.RectangleContainsScreenPoint(editorDeleteBtnRect, mp))
                    {
                        DeleteEditedMarker();
                        return true;
                    }
                    if (editorCancelBtnRect != null && RectTransformUtility.RectangleContainsScreenPoint(editorCancelBtnRect, mp))
                    {
                        CloseEditorCard();
                        return true;
                    }
                    if (editorSharedBtnRect != null && RectTransformUtility.RectangleContainsScreenPoint(editorSharedBtnRect, mp))
                    {
                        editingShared = !editingShared;
                        RefreshEditorToggleTexts();
                        return true;
                    }
                    if (editorTrackedBtnRect != null && RectTransformUtility.RectangleContainsScreenPoint(editorTrackedBtnRect, mp))
                    {
                        editingTracked = !editingTracked;
                        RefreshEditorToggleTexts();
                        return true;
                    }
                    for (int i = 0; i < iconChoiceRects.Length; i++)
                    {
                        if (iconChoiceRects[i] != null && RectTransformUtility.RectangleContainsScreenPoint(iconChoiceRects[i], mp))
                        {
                            SelectEditorIcon((MarkerIconType)i);
                            return true;
                        }
                    }
                    if (editorInputRect != null && RectTransformUtility.RectangleContainsScreenPoint(editorInputRect, mp))
                    {
                        editorNameInput.ActivateInputField();
                        return true;
                    }
                    if (RectTransformUtility.RectangleContainsScreenPoint(editorCard, mp))
                    {
                        return true;
                    }
                }
            }

            if (infoCard != null && infoCard.gameObject.activeSelf && Input.GetMouseButtonDown(0))
            {
                Vector2 mp = Input.mousePosition;
                if (infoCloseBtnRect != null && RectTransformUtility.RectangleContainsScreenPoint(infoCloseBtnRect, mp))
                {
                    infoCard.gameObject.SetActive(false);
                    return true;
                }
                if (RectTransformUtility.RectangleContainsScreenPoint(infoCard, mp))
                {
                    return true;
                }
            }

            if (closeBtnRect != null && Input.GetMouseButtonDown(0)
                && RectTransformUtility.RectangleContainsScreenPoint(closeBtnRect, Input.mousePosition))
            {
                Close();
                return true;
            }

            return false;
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

        internal void Dispose()
        {
            if (IsOpen) Close();
            InputLocked = false;
            if (fogTexture != null) Object.Destroy(fogTexture);
            fogTexture = null;
            if (canvasGo != null) Object.Destroy(canvasGo);
            canvasGo = null;
            nodePool.Clear();
            parchmentPixels = null;
            built = false;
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

        private void CenterOnPlayer()
        {
            viewCenterAbs = new Vector2(data.PlayerAbsPos.x, data.PlayerAbsPos.z);
        }

        private void ForceFogRedraw()
        {
            lastFogRev = -1;
        }

        private void BuildUi()
        {
            built = true;
            bool zh = UiHelpers.IsChineseLocale();
            cachedIsZh = zh;

            var oceanTex = EmbeddedTextures.GetTexture("ocean_tex", TextureWrapMode.Repeat);
            var parchmentTex = EmbeddedTextures.GetTexture("parchment_tex", TextureWrapMode.Repeat, readable: true);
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

            // Warm dark backdrop
            var bgRt = UiHelpers.CreateRect("Backdrop", canvasGo.transform, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            UiHelpers.AddImage(bgRt.gameObject, new Color(0.03f, 0.04f, 0.06f, 0.68f), UiHelpers.WhiteSprite, raycast: true);

            // Outer parchment panel + hand-drawn wooden frame (extra padding so 46px wood rim never covers title)
            float panelW = MapWidth + 116f;
            float panelH = MapHeight + 146f;
            panelRoot = UiHelpers.CreateRect("AtlasPanel", canvasGo.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(panelW, panelH));

            var panelBgRt = UiHelpers.CreateRect("ParchmentBg", panelRoot, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-46f, -46f));
            var panelBgRaw = panelBgRt.gameObject.AddComponent<RawImage>();
            panelBgRaw.texture = parchmentTex;
            panelBgRaw.color = new Color(0.96f, 0.92f, 0.84f, 0.99f);
            panelBgRaw.uvRect = new Rect(0f, 0f, 1.8f, 1.1f);
            panelBgRaw.raycastTarget = true;

            // Title bar (safely inside the wooden frame)
            float headerY = MapHeight * 0.5f + 4f;
            var titleTxt = UiHelpers.AddText("Title", panelRoot, zh ? "航海图志 · 探索海图" : "Raft Atlas · Sea Chart", 24, TextAnchor.MiddleLeft,
                InkDark, new Vector2(-MapWidth * 0.5f + 225f, headerY), new Vector2(440f, 34f), outline: false);
            titleTxt.fontStyle = FontStyle.Bold;

            // Viewport (hand-drawn ocean)
            viewportRect = UiHelpers.CreateRect("Viewport", panelRoot, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, -18f), new Vector2(MapWidth, MapHeight));
            UiHelpers.AddImage(viewportRect.gameObject, new Color(0.06f, 0.38f, 0.50f, 1f), UiHelpers.WhiteSprite, raycast: true);
            viewportRect.gameObject.AddComponent<RectMask2D>();

            var oceanRt = UiHelpers.CreateRect("OceanLayer", viewportRect, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            oceanRawImage = oceanRt.gameObject.AddComponent<RawImage>();
            oceanRawImage.texture = oceanTex;
            oceanRawImage.color = Color.white;
            oceanRawImage.raycastTarget = false;

            // Subtle nautical ink grid lines
            gridLayer = UiHelpers.CreateRect("GridLayer", viewportRect, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            for (int i = -4; i <= 4; i++)
            {
                var vLine = UiHelpers.CreateRect("V_" + i, gridLayer, new Vector2(0.5f, 0f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f), new Vector2(i * 120f, 0f), new Vector2(1f, 0f));
                UiHelpers.AddImage(vLine.gameObject, new Color(0.22f, 0.15f, 0.08f, 0.16f), UiHelpers.WhiteSprite);
            }
            for (int j = -3; j <= 3; j++)
            {
                var hLine = UiHelpers.CreateRect("H_" + j, gridLayer, new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, j * 110f), new Vector2(0f, 1f));
                UiHelpers.AddImage(hLine.gameObject, new Color(0.22f, 0.15f, 0.08f, 0.16f), UiHelpers.WhiteSprite);
            }

            // Warm parchment fog-of-war texture layer
            fogTexture = new Texture2D(FogTexWidth, FogTexHeight, TextureFormat.RGBA32, false);
            fogTexture.filterMode = FilterMode.Bilinear;
            fogTexture.wrapMode = TextureWrapMode.Clamp;
            fogPixels = new Color32[FogTexWidth * FogTexHeight];
            var fogRt = UiHelpers.CreateRect("FogLayer", viewportRect, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            fogRawImage = fogRt.gameObject.AddComponent<RawImage>();
            fogRawImage.texture = fogTexture;
            fogRawImage.raycastTarget = false;

            // Icons & markers container
            iconsLayer = UiHelpers.CreateRect("IconsLayer", viewportRect, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(MapWidth, MapHeight));

            raftNode = CreateStaticNode("RaftNode", "raft", 36f, zh ? "木筏" : "Raft", WarmCreamText);
            playerNode = CreateStaticNode("PlayerNode", "player", 30f, zh ? "我" : "You", new Color(1f, 0.94f, 0.65f, 1f));

            // Inner brass trim around viewport
            AddPopupBorder(viewportRect, new Color(0.26f, 0.16f, 0.08f, 0.9f), 2f);

            // Hand-drawn 9-sliced wooden frame overlay on top of panel edges (non-raycast)
            var frameRt = UiHelpers.CreateRect("WoodFrameOverlay", panelRoot, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            var frameSprite = EmbeddedTextures.GetSlicedSprite("wood_frame", new Vector4(115f, 115f, 115f, 125f));
            if (frameSprite != null)
            {
                var frameImg = UiHelpers.AddImage(frameRt.gameObject, Color.white, frameSprite, raycast: false);
                frameImg.type = Image.Type.Sliced;
            }

            BuildCloseButton(panelW, panelH);
            BuildInfoCard(zh, parchmentTex);
            BuildEditorCard(zh, parchmentTex);

            canvasGo.SetActive(false);
        }

        private static void AddPopupBorder(RectTransform target, Color borderColor, float thickness)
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

        private MapItemNode CreateStaticNode(string name, string spriteKey, float size, string label, Color labelColor)
        {
            var rt = UiHelpers.CreateRect(name, iconsLayer, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(size, size));
            var img = UiHelpers.AddImage(rt.gameObject, Color.white, EmbeddedTextures.GetSprite(spriteKey));
            var txt = UiHelpers.AddText("Label", rt, label, 12, TextAnchor.MiddleCenter, labelColor, new Vector2(0f, -size * 0.68f), new Vector2(140f, 18f));
            return new MapItemNode { Root = rt, Icon = img, Label = txt, Active = true };
        }

        private void BuildCloseButton(float panelW, float panelH)
        {
            const float btnSize = 54f;
            var pos = new Vector2(panelW * 0.5f + 8f + btnSize * 0.5f, panelH * 0.5f - btnSize * 0.5f);
            closeBtnRect = UiHelpers.CreateRect("CloseBtnFrame", panelRoot,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                pos, new Vector2(btnSize, btnSize));

            var bgImg = UiHelpers.AddImage(closeBtnRect.gameObject, new Color(0.58f, 0.16f, 0.13f, 1f), UiHelpers.WhiteSprite, raycast: true);
            var btn = closeBtnRect.gameObject.AddComponent<Button>();
            btn.targetGraphic = bgImg;
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.16f, 1.08f, 1.08f, 1f);
            colors.pressedColor = new Color(0.82f, 0.82f, 0.82f, 1f);
            btn.colors = colors;

            var txt = UiHelpers.AddText("Label", closeBtnRect, "✕", 22, TextAnchor.MiddleCenter,
                WarmCreamText, Vector2.zero, new Vector2(btnSize, btnSize), outline: true);
            txt.fontStyle = FontStyle.Bold;

            // Matching wooden + brass border & corner rivets (non-raycast)
            AddPopupBorder(closeBtnRect, WoodFrameDark, 5f);
            var innerTrim = UiHelpers.CreateRect("InnerTrim", closeBtnRect, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-10f, -10f));
            AddPopupBorder(innerTrim, BrassGold, 2f);

            Vector2[] corners =
            {
                new Vector2(-btnSize * 0.5f + 3.5f,  btnSize * 0.5f - 3.5f),
                new Vector2( btnSize * 0.5f - 3.5f,  btnSize * 0.5f - 3.5f),
                new Vector2(-btnSize * 0.5f + 3.5f, -btnSize * 0.5f + 3.5f),
                new Vector2( btnSize * 0.5f - 3.5f, -btnSize * 0.5f + 3.5f)
            };
            for (int i = 0; i < corners.Length; i++)
            {
                var rivet = UiHelpers.CreateRect("Rivet_" + i, closeBtnRect,
                    new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                    corners[i], new Vector2(7f, 7f));
                UiHelpers.AddImage(rivet.gameObject, BrassGold, UiHelpers.WhiteSprite, raycast: false);
            }
        }

        private void BuildInfoCard(bool zh, Texture2D parchmentTex)
        {
            infoCard = UiHelpers.CreateRect("StoryInfoCard", panelRoot, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(-MapWidth * 0.5f + 195f, -MapHeight * 0.5f + 101f), new Vector2(350f, 178f));
            var bg = infoCard.gameObject.AddComponent<RawImage>();
            bg.texture = parchmentTex;
            bg.color = new Color(0.98f, 0.94f, 0.86f, 0.98f);
            bg.raycastTarget = true;
            AddPopupBorder(infoCard, WoodFrameDark, 4f);

            infoTitle = UiHelpers.AddText("Title", infoCard, "", 18, TextAnchor.MiddleLeft, new Color(0.55f, 0.16f, 0.10f, 1f),
                new Vector2(-12f, 60f), new Vector2(280f, 28f), outline: false);
            infoTitle.fontStyle = FontStyle.Bold;
            infoBody = UiHelpers.AddText("Body", infoCard, "", 14, TextAnchor.UpperLeft, InkDark,
                new Vector2(0f, -14f), new Vector2(314f, 110f), outline: false);
            infoBody.horizontalOverflow = HorizontalWrapMode.Wrap;
            infoBody.verticalOverflow = VerticalWrapMode.Truncate;
            var closeBtn = UiHelpers.AddButton("CloseInfo", infoCard, zh ? "关闭" : "Close", 12, WoodFrameDark,
                new Vector2(132f, 62f), new Vector2(54f, 24f), null);
            closeBtn.GetComponentInChildren<Text>().color = WarmCreamText;
            infoCloseBtnRect = closeBtn.GetComponent<RectTransform>();
            infoCard.gameObject.SetActive(false);
        }

        private void BuildEditorCard(bool zh, Texture2D parchmentTex)
        {
            editorCard = UiHelpers.CreateRect("MarkerEditor", panelRoot, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(336f, 260f));
            var bg = editorCard.gameObject.AddComponent<RawImage>();
            bg.texture = parchmentTex;
            bg.color = new Color(0.98f, 0.94f, 0.86f, 0.99f);
            bg.raycastTarget = true;
            AddPopupBorder(editorCard, WoodFrameDark, 4f);

            var title = UiHelpers.AddText("Title", editorCard, zh ? "编辑海图标记" : "Edit Waypoint", 18, TextAnchor.MiddleCenter,
                InkDark, new Vector2(0f, 100f), new Vector2(280f, 28f), outline: false);
            title.fontStyle = FontStyle.Bold;

            // Name InputField
            var inputRt = UiHelpers.CreateRect("NameInput", editorCard, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, 58f), new Vector2(276f, 34f));
            editorInputRect = inputRt;
            UiHelpers.AddImage(inputRt.gameObject, new Color(0.99f, 0.97f, 0.91f, 1f), UiHelpers.WhiteSprite, raycast: true);
            AddPopupBorder(inputRt, new Color(0.45f, 0.32f, 0.18f, 0.9f), 2f);
            var inputText = UiHelpers.AddText("Text", inputRt, "", 15, TextAnchor.MiddleLeft, InkDark, Vector2.zero, new Vector2(256f, 28f), outline: false);
            inputText.supportRichText = false;
            var phText = UiHelpers.AddText("Placeholder", inputRt, zh ? "输入标记名称..." : "Waypoint name...", 14, TextAnchor.MiddleLeft,
                new Color(0.52f, 0.42f, 0.30f, 0.75f), Vector2.zero, new Vector2(256f, 28f), outline: false);
            editorNameInput = inputRt.gameObject.AddComponent<InputField>();
            editorNameInput.textComponent = inputText;
            editorNameInput.placeholder = phText;
            editorNameInput.characterLimit = 24;

            // Icon choices (4 icons)
            string[] iconKeys = { "flag", "chest", "danger", "camp" };
            for (int i = 0; i < 4; i++)
            {
                var btnRt = UiHelpers.CreateRect("Icon_" + i, editorCard, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                    new Vector2(-96f + i * 64f, 6f), new Vector2(48f, 48f));
                var icoBg = UiHelpers.AddImage(btnRt.gameObject, new Color(0.84f, 0.76f, 0.62f, 0.9f), UiHelpers.WhiteSprite, raycast: true);
                var icoRt = UiHelpers.CreateRect("Img", btnRt, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(36f, 36f));
                UiHelpers.AddImage(icoRt.gameObject, Color.white, EmbeddedTextures.GetSprite(iconKeys[i]));
                var btn = btnRt.gameObject.AddComponent<Button>();
                btn.targetGraphic = icoBg;
                iconChoiceBtns[i] = btn;
                iconChoiceRects[i] = btnRt;
            }

            // Shared & Tracked toggles
            var sharedBtn = UiHelpers.AddButton("SharedBtn", editorCard, "", 13, new Color(0.34f, 0.23f, 0.13f, 1f),
                new Vector2(-70f, -46f), new Vector2(132f, 30f), null);
            editorSharedBtnText = sharedBtn.GetComponentInChildren<Text>();
            editorSharedBtnText.color = WarmCreamText;
            editorSharedBtnRect = sharedBtn.GetComponent<RectTransform>();

            var trackedBtn = UiHelpers.AddButton("TrackedBtn", editorCard, "", 13, new Color(0.34f, 0.23f, 0.13f, 1f),
                new Vector2(70f, -46f), new Vector2(132f, 30f), null);
            editorTrackedBtnText = trackedBtn.GetComponentInChildren<Text>();
            editorTrackedBtnText.color = WarmCreamText;
            editorTrackedBtnRect = trackedBtn.GetComponent<RectTransform>();

            // Save / Delete / Cancel
            var saveBtn = UiHelpers.AddButton("SaveBtn", editorCard, zh ? "保存" : "Save", 14, new Color(0.22f, 0.48f, 0.26f, 1f),
                new Vector2(-84f, -94f), new Vector2(78f, 30f), null);
            saveBtn.GetComponentInChildren<Text>().color = WarmCreamText;
            editorSaveBtnRect = saveBtn.GetComponent<RectTransform>();

            var delBtn = UiHelpers.AddButton("DelBtn", editorCard, zh ? "删除" : "Delete", 14, new Color(0.62f, 0.19f, 0.16f, 1f),
                new Vector2(0f, -94f), new Vector2(78f, 30f), null);
            delBtn.GetComponentInChildren<Text>().color = WarmCreamText;
            editorDeleteBtnGo = delBtn.gameObject;
            editorDeleteBtnRect = delBtn.GetComponent<RectTransform>();

            var cancelBtn = UiHelpers.AddButton("CancelBtn", editorCard, zh ? "取消" : "Cancel", 14, new Color(0.42f, 0.35f, 0.27f, 1f),
                new Vector2(84f, -94f), new Vector2(78f, 30f), null);
            cancelBtn.GetComponentInChildren<Text>().color = WarmCreamText;
            editorCancelBtnRect = cancelBtn.GetComponent<RectTransform>();

            editorCard.gameObject.SetActive(false);
        }

        private void SelectEditorIcon(MarkerIconType icon)
        {
            editingIcon = icon;
            for (int i = 0; i < iconChoiceBtns.Length; i++)
            {
                if (iconChoiceBtns[i] == null) continue;
                var img = iconChoiceBtns[i].GetComponent<Image>();
                img.color = i == (int)icon
                    ? BrassGold
                    : new Color(0.84f, 0.76f, 0.62f, 0.85f);
            }
        }

        private void RefreshEditorToggleTexts()
        {
            bool zh = UiHelpers.IsChineseLocale();
            if (editorSharedBtnText != null)
                editorSharedBtnText.text = zh ? (editingShared ? "共享: 全队" : "共享: 仅自己") : (editingShared ? "Share: Team" : "Share: Private");
            if (editorTrackedBtnText != null)
                editorTrackedBtnText.text = zh ? (editingTracked ? "HUD: 显示" : "HUD: 隐藏") : (editingTracked ? "HUD: Shown" : "HUD: Hidden");
        }

        private void OpenMarkerEditor(AtlasMarker existing, Vector3 absPos)
        {
            bool zh = UiHelpers.IsChineseLocale();
            if (existing != null)
            {
                editingMarkerId = existing.Id;
                editingAbsPos = existing.GetAbsPos();
                editingIcon = existing.Icon;
                editingShared = existing.Shared;
                editingTracked = existing.Tracked;
                editorNameInput.text = existing.Name ?? "";
                editorDeleteBtnGo.SetActive(true);
            }
            else
            {
                editingMarkerId = null;
                editingAbsPos = absPos;
                editingIcon = MarkerIconType.Flag;
                editingShared = true;
                editingTracked = true;
                editorNameInput.text = zh ? "新标记" : "Waypoint";
                editorDeleteBtnGo.SetActive(false);
            }

            SelectEditorIcon(editingIcon);
            RefreshEditorToggleTexts();
            editorCard.gameObject.SetActive(true);
            editorNameInput.ActivateInputField();
        }

        private void SaveEditedMarker()
        {
            string name = (editorNameInput.text ?? "").Trim();
            if (string.IsNullOrEmpty(name))
                name = UiHelpers.IsChineseLocale() ? "标记" : "Waypoint";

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
            };
            marker.SetAbsPos(editingAbsPos);

            store.UpsertMarker(marker);
            if (marker.Shared)
                sync.BroadcastUpsert(marker);
            else if (wasShared)
                sync.BroadcastRemove(marker.Id);

            CloseEditorCard();
        }

        private void DeleteEditedMarker()
        {
            if (!string.IsNullOrEmpty(editingMarkerId))
            {
                var existing = store.FindMarker(editingMarkerId);
                bool wasShared = existing != null && existing.Shared;
                if (store.RemoveMarker(editingMarkerId) && wasShared)
                    sync.BroadcastRemove(editingMarkerId);
            }
            CloseEditorCard();
        }

        private void HandleViewportInput()
        {
            Vector2 localMouse;
            bool insideViewport = RectTransformUtility.ScreenPointToLocalPointInRectangle(viewportRect, Input.mousePosition, null, out localMouse)
                && Mathf.Abs(localMouse.x) <= MapWidth * 0.5f
                && Mathf.Abs(localMouse.y) <= MapHeight * 0.5f;

            bool blockedByPopup = (editorCard != null && editorCard.gameObject.activeSelf && RectTransformUtility.RectangleContainsScreenPoint(editorCard, Input.mousePosition))
                || (infoCard != null && infoCard.gameObject.activeSelf && RectTransformUtility.RectangleContainsScreenPoint(infoCard, Input.mousePosition));

            if (insideViewport && !blockedByPopup)
            {
                float scroll = Input.mouseScrollDelta.y;
                if (Mathf.Abs(scroll) > 0.01f)
                {
                    float factor = scroll > 0f ? 1.15f : 0.87f;
                    zoom = Mathf.Clamp(zoom * factor, 0.25f, 4.0f);
                }

                if (Input.GetMouseButtonDown(0))
                {
                    dragging = true;
                    lastMousePos = Input.mousePosition;
                    mouseDownPos = lastMousePos;
                }

                if (Input.GetMouseButtonDown(1))
                {
                    Vector3 worldAbs = LocalToWorld(localMouse);
                    AtlasMarker hit = FindMarkerNear(localMouse, 24f);
                    OpenMarkerEditor(hit, worldAbs);
                }
            }

            if (dragging)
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
                    dragging = false;
                    Vector2 upPos = Input.mousePosition;
                    if ((upPos - mouseDownPos).sqrMagnitude <= 36f)
                    {
                        for (int i = nodePool.Count - 1; i >= 0; i--)
                        {
                            var node = nodePool[i];
                            if (!node.Active || !node.LastInteractable) continue;
                            if (RectTransformUtility.RectangleContainsScreenPoint(node.Root, upPos))
                            {
                                OnNodeClicked(node);
                                break;
                            }
                        }
                    }
                }
            }
        }

        private AtlasMarker FindMarkerNear(Vector2 localMouse, float radiusPx)
        {
            var markers = data.Markers;
            float rSq = radiusPx * radiusPx;
            for (int i = 0; i < markers.Count; i++)
            {
                Vector2 mp = WorldToLocal(markers[i].GetAbsPos());
                if ((mp - localMouse).sqrMagnitude <= rSq)
                    return markers[i];
            }
            return null;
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
            float mpp = CurrentMetersPerPixel();
            float spanW = (MapWidth * mpp) / OceanTileMeters;
            float spanH = (MapHeight * mpp) / OceanTileMeters;
            float u = viewCenterAbs.x / OceanTileMeters - spanW * 0.5f;
            float v = viewCenterAbs.y / OceanTileMeters - spanH * 0.5f;
            oceanRawImage.uvRect = new Rect(u, v, spanW, spanH);
        }

        private void RefreshFogIfNeeded()
        {
            if (fogTexture == null) return;
            bool revChanged = lastFogRev != data.FogRevision;
            bool zoomChanged = Mathf.Abs(lastFogZoom - zoom) >= 0.001f;
            bool centerChanged = float.IsNaN(lastFogCenter.x) || (lastFogCenter - viewCenterAbs).sqrMagnitude >= 1f;

            if (!revChanged && !zoomChanged && !centerChanged && !fogDeferredWhileDragging)
            {
                return;
            }

            if (dragging && !revChanged && !zoomChanged && Time.unscaledTime < nextFogDragTime)
            {
                fogDeferredWhileDragging = true;
                return;
            }

            fogDeferredWhileDragging = false;
            if (dragging)
                nextFogDragTime = Time.unscaledTime + 0.04f;

            lastFogRev = data.FogRevision;
            lastFogZoom = zoom;
            lastFogCenter = viewCenterAbs;

            float mpp = CurrentMetersPerPixel();
            float worldW = MapWidth * mpp;
            float worldH = MapHeight * mpp;
            float startX = viewCenterAbs.x - worldW * 0.5f;
            float startZ = viewCenterAbs.y - worldH * 0.5f;
            float stepX = worldW / FogTexWidth;
            float stepZ = worldH / FogTexHeight;

            var fallbackFog = new Color32(228, 206, 165, 245);
            var clear = new Color32(0, 0, 0, 0);
            bool hasParchment = parchmentPixels != null && parchmentTexW > 0 && parchmentTexH > 0;
            const float cellSize = SaveStore.FogCellSize;
            const float featherM = 28f;
            float maxRem = cellSize - featherM;

            for (int py = 0; py < FogTexHeight; py++)
            {
                float wz = startZ + (py + 0.5f) * stepZ;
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
                    int cx = Mathf.FloorToInt(wx / cellSize);
                    float remX = wx - cx * cellSize;

                    bool centerExplored = store.IsExploredCell(cx, cz);
                    int fogCount = centerExplored ? 0 : 2;
                    if (!(checkPosZ ? store.IsExploredCell(cx, cz + 1) : centerExplored)) fogCount++;
                    if (!(checkNegZ ? store.IsExploredCell(cx, cz - 1) : centerExplored)) fogCount++;
                    if (!(remX > maxRem ? store.IsExploredCell(cx + 1, cz) : centerExplored)) fogCount++;
                    if (!(remX < featherM ? store.IsExploredCell(cx - 1, cz) : centerExplored)) fogCount++;

                    if (fogCount == 0)
                    {
                        fogPixels[rowOffset + px] = clear;
                    }
                    else
                    {
                        byte alpha = (byte)((fogCount * 248) / 6);
                        if (hasParchment)
                        {
                            float u = Repeat01(wx / ParchmentTileMeters);
                            int ix = Mathf.Clamp((int)(u * parchmentTexW), 0, parchmentTexW - 1);
                            Color32 c = parchmentPixels[pRow + ix];
                            c.a = alpha;
                            fogPixels[rowOffset + px] = c;
                        }
                        else
                        {
                            var fc = fallbackFog;
                            fc.a = alpha;
                            fogPixels[rowOffset + px] = fc;
                        }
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

        private void RefreshMapNodes()
        {
            bool zh = cachedIsZh;
            float iconScale = Mathf.Clamp(0.68f + zoom * 0.42f, 0.72f, 1.85f);
            int poolIdx = 0;
            int prevPoolCount = nodePool.Count;

            // Active regular islands (dynamic: disappear when Raft unloads them)
            var islands = data.ActiveIslands;
            for (int i = 0; i < islands.Count; i++)
            {
                var isl = islands[i];
                if (!isl.Explored) continue;
                Vector2 lp = WorldToLocal(isl.AbsPos);
                if (!IsInViewport(lp, 90f)) continue;
                float sizePx = Mathf.Clamp((isl.ApproxRadius * 2f) / CurrentMetersPerPixel(), 44f * iconScale, 112f * iconScale);
                var node = AcquireNode(ref poolIdx);
                ApplyNodeVisual(
                    node,
                    lp,
                    sizePx,
                    -sizePx * 0.56f,
                    EmbeddedTextures.GetSprite("island"),
                    Color.white,
                    StoryLandmarks.RegularIslandName(isl.Type, zh),
                    WarmCreamText,
                    interactable: false,
                    story: null,
                    marker: null);
            }

            // Persistent story islands (spoiler-free silhouette until unlocked, dedicated hand-drawn landmark once unlocked)
            float storySize = 66f * iconScale;
            foreach (var rec in data.StoryIslands)
            {
                Vector2 lp = WorldToLocal(rec.GetAbsPos());
                if (!IsInViewport(lp, 100f)) continue;

                StoryLandmarkInfo info;
                StoryLandmarks.TryGet(rec.GetChunkType(), out info);

                string unlockedKey = (info != null && !string.IsNullOrEmpty(info.SpriteKey)) ? info.SpriteKey : "story_unlocked";
                string title = rec.Unlocked && info != null ? (zh ? info.NameZh : info.NameEn) : "???";
                Color col = rec.Unlocked ? new Color(1f, 0.90f, 0.50f, 1f) : new Color(0.95f, 0.88f, 0.72f, 0.95f);

                var node = AcquireNode(ref poolIdx);
                ApplyNodeVisual(
                    node,
                    lp,
                    storySize,
                    -storySize * 0.58f,
                    EmbeddedTextures.GetSprite(rec.Unlocked ? unlockedKey : "story_locked"),
                    Color.white,
                    title,
                    col,
                    interactable: true,
                    story: rec,
                    marker: null);
            }

            // Custom waypoints
            float markerSize = 40f * iconScale;
            var markers = data.Markers;
            for (int i = 0; i < markers.Count; i++)
            {
                var m = markers[i];
                Vector2 lp = WorldToLocal(m.GetAbsPos());
                if (!IsInViewport(lp, 70f)) continue;
                var node = AcquireNode(ref poolIdx);
                ApplyNodeVisual(
                    node,
                    lp,
                    markerSize,
                    -markerSize * 0.62f,
                    EmbeddedTextures.GetSprite(CompassBarHud.MarkerKey(m.Icon)),
                    Color.white,
                    m.Name ?? "",
                    WarmCreamText,
                    interactable: true,
                    story: null,
                    marker: m);
            }

            // Teammates
            float mateSize = 36f * iconScale;
            var mates = data.Teammates;
            for (int i = 0; i < mates.Count; i++)
            {
                Vector2 lp = WorldToLocal(mates[i].AbsPos);
                if (!IsInViewport(lp, 70f)) continue;
                var node = AcquireNode(ref poolIdx);
                ApplyNodeVisual(
                    node,
                    lp,
                    mateSize,
                    -mateSize * 0.62f,
                    EmbeddedTextures.GetSprite("player"),
                    new Color(0.55f, 0.95f, 1f, 1f),
                    mates[i].Name,
                    new Color(0.75f, 0.97f, 1f, 1f),
                    interactable: false,
                    story: null,
                    marker: null);
            }

            for (int i = poolIdx; i < nodePool.Count; i++)
            {
                if (nodePool[i].Active)
                {
                    nodePool[i].Active = false;
                    nodePool[i].BoundStory = null;
                    nodePool[i].BoundMarker = null;
                    nodePool[i].Root.gameObject.SetActive(false);
                }
            }

            // Raft & local player always on top (keep Raft upright; only rotate player heading arrow; separate labels)
            float raftSize = 54f * iconScale;
            if (data.HasRaft)
            {
                if (!raftNode.Root.gameObject.activeSelf) raftNode.Root.gameObject.SetActive(true);
                Vector2 raftLp = WorldToLocal(data.RaftAbsPos);
                if (float.IsNaN(raftNode.LastPos.x) || (raftNode.LastPos - raftLp).sqrMagnitude > 0.04f)
                {
                    raftNode.LastPos = raftLp;
                    raftNode.Root.anchoredPosition = raftLp;
                }
                if (Mathf.Abs(raftNode.LastSize - raftSize) > 0.1f)
                {
                    raftNode.LastSize = raftSize;
                    raftNode.Root.sizeDelta = new Vector2(raftSize, raftSize);
                    raftNode.Label.rectTransform.anchoredPosition = new Vector2(0f, -raftSize * 0.60f);
                }
            }
            else if (raftNode.Root.gameObject.activeSelf)
            {
                raftNode.Root.gameObject.SetActive(false);
            }

            float playerSize = 42f * iconScale;
            Vector2 playerLp = WorldToLocal(data.PlayerAbsPos);
            if (float.IsNaN(playerNode.LastPos.x) || (playerNode.LastPos - playerLp).sqrMagnitude > 0.04f)
            {
                playerNode.LastPos = playerLp;
                playerNode.Root.anchoredPosition = playerLp;
            }
            if (Mathf.Abs(playerNode.LastSize - playerSize) > 0.1f)
            {
                playerNode.LastSize = playerSize;
                playerNode.Root.sizeDelta = new Vector2(playerSize, playerSize);
                playerNode.Label.rectTransform.anchoredPosition = new Vector2(0f, playerSize * 0.64f);
            }
            playerNode.Icon.rectTransform.localEulerAngles = new Vector3(0f, 0f, -data.PlayerYawDeg);

            if (needsSiblingOrderRefresh || nodePool.Count != prevPoolCount)
            {
                needsSiblingOrderRefresh = false;
                raftNode.Root.SetAsLastSibling();
                playerNode.Root.SetAsLastSibling();
            }
        }

        private static void ApplyNodeVisual(
            MapItemNode node,
            Vector2 pos,
            float sizePx,
            float labelOffsetY,
            Sprite sprite,
            Color iconColor,
            string text,
            Color labelColor,
            bool interactable,
            StoryIslandRecord story,
            AtlasMarker marker)
        {
            if (float.IsNaN(node.LastPos.x) || (node.LastPos - pos).sqrMagnitude > 0.04f)
            {
                node.LastPos = pos;
                node.Root.anchoredPosition = pos;
            }
            if (Mathf.Abs(node.LastSize - sizePx) > 0.1f)
            {
                node.LastSize = sizePx;
                node.Root.sizeDelta = new Vector2(sizePx, sizePx);
                node.Label.rectTransform.anchoredPosition = new Vector2(0f, labelOffsetY);
            }
            if (node.LastSprite != sprite)
            {
                node.LastSprite = sprite;
                node.Icon.sprite = sprite;
            }
            if (node.Icon.color != iconColor)
                node.Icon.color = iconColor;
            if (!string.Equals(node.LastText, text, StringComparison.Ordinal))
            {
                node.LastText = text;
                node.Label.text = text;
            }
            if (node.LastLabelColor != labelColor)
            {
                node.LastLabelColor = labelColor;
                node.Label.color = labelColor;
            }
            if (node.LastInteractable != interactable)
            {
                node.LastInteractable = interactable;
                node.ClickBtn.interactable = interactable;
            }
            node.BoundStory = story;
            node.BoundMarker = marker;
        }

        private void OnNodeClicked(MapItemNode node)
        {
            if (node.BoundStory != null)
                ShowStoryInfo(node.BoundStory);
            else if (node.BoundMarker != null)
                OpenMarkerEditor(node.BoundMarker, node.BoundMarker.GetAbsPos());
        }

        private void ShowStoryInfo(StoryIslandRecord rec)
        {
            bool zh = UiHelpers.IsChineseLocale();
            StoryLandmarkInfo info;
            StoryLandmarks.TryGet(rec.GetChunkType(), out info);

            if (!rec.Unlocked)
            {
                infoTitle.text = zh ? "未解锁剧情海域" : "Undiscovered Story Island";
                infoBody.text = zh
                    ? "该区域仍笼罩在迷雾中。获取对应无线电接收器坐标或航行靠近后即可解锁真实面貌。"
                    : "Still shrouded in mystery. Obtain the receiver coordinates or sail closer to reveal this island.";
            }
            else if (info != null)
            {
                infoTitle.text = zh ? info.NameZh : info.NameEn;
                infoBody.text = zh ? info.DescZh : info.DescEn;
            }
            infoCard.gameObject.SetActive(true);
        }

        private MapItemNode AcquireNode(ref int idx)
        {
            while (nodePool.Count <= idx)
            {
                var rt = UiHelpers.CreateRect("Node_" + nodePool.Count, iconsLayer, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                    Vector2.zero, new Vector2(32f, 32f));
                var img = UiHelpers.AddImage(rt.gameObject, Color.white, null, raycast: true);
                var btn = rt.gameObject.AddComponent<Button>();
                btn.targetGraphic = img;
                var txt = UiHelpers.AddText("Label", rt, "", 12, TextAnchor.MiddleCenter, WarmCreamText, new Vector2(0f, -24f), new Vector2(150f, 18f));
                var createdNode = new MapItemNode { Root = rt, Icon = img, Label = txt, ClickBtn = btn, Active = true, LastLabelColor = WarmCreamText, LastInteractable = true };
                nodePool.Add(createdNode);
            }
            var node = nodePool[idx++];
            if (!node.Active)
            {
                node.Active = true;
                node.Root.gameObject.SetActive(true);
            }
            return node;
        }

        private static bool IsInViewport(Vector2 lp, float margin)
        {
            return Mathf.Abs(lp.x) <= MapWidth * 0.5f + margin && Mathf.Abs(lp.y) <= MapHeight * 0.5f + margin;
        }
    }
}
