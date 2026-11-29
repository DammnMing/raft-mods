using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace RaftUpdater
{
    internal sealed class UpdaterPanelUi
    {
        private readonly UpdaterRunner runner;
        private GameObject canvasObj;
        private GameObject panelRoot;
        private Text statusLabel;
        private Text autoDownloadBtnLabel;
        private Text autoEnableBtnLabel;
        private Button refreshBtn;
        private Button updateAllBtn;
        private ScrollRect scrollRect;
        private RectTransform viewportRect;
        private RectTransform listContent;
        private Font cachedFont;

        private bool isVisible;
        private bool prevCursorVisible;
        private CursorLockMode prevCursorLock;
        private bool prevMovementFree = true;
        private static float suppressMenuUntil;
        internal static bool InputLocked { get; private set; }
        private readonly List<GameObject> rowObjects = new List<GameObject>();
        private readonly List<ClickTarget> staticButtons = new List<ClickTarget>();
        private readonly List<ClickTarget> rowButtons = new List<ClickTarget>();

        internal static bool ShouldSuppressGameMenu()
        {
            return InputLocked || Time.unscaledTime < suppressMenuUntil;
        }

        private sealed class ClickTarget
        {
            public Button Button;
            public RectTransform Rect;
            public Action OnClick;
        }

        public bool IsVisible { get { return isVisible; } }

        public UpdaterPanelUi(UpdaterRunner updaterRunner)
        {
            runner = updaterRunner;
        }

        public void Initialize()
        {
            BuildUi();
            runner.OnCatalogChanged += RefreshView;
            isVisible = false;
            if (panelRoot != null)
                panelRoot.SetActive(false);
        }

        public void Toggle()
        {
            SetVisible(!isVisible);
        }

        public void HandleMouseClick(Vector2 screenPos)
        {
            if (!isVisible)
                return;

            for (int i = 0; i < staticButtons.Count; i++)
            {
                ClickTarget t = staticButtons[i];
                if (t.Button != null && t.Button.interactable && t.Rect != null
                    && RectTransformUtility.RectangleContainsScreenPoint(t.Rect, screenPos))
                {
                    if (t.OnClick != null)
                        t.OnClick();
                    return;
                }
            }

            if (viewportRect != null && RectTransformUtility.RectangleContainsScreenPoint(viewportRect, screenPos))
            {
                for (int i = 0; i < rowButtons.Count; i++)
                {
                    ClickTarget t = rowButtons[i];
                    if (t.Button != null && t.Button.interactable && t.Rect != null
                        && RectTransformUtility.RectangleContainsScreenPoint(t.Rect, screenPos))
                    {
                        if (t.OnClick != null)
                            t.OnClick();
                        return;
                    }
                }
            }
        }

        public void HandleMouseScroll(float deltaY)
        {
            if (!isVisible || scrollRect == null || viewportRect == null || listContent == null)
                return;

            if (!RectTransformUtility.RectangleContainsScreenPoint(viewportRect, Input.mousePosition))
                return;

            float contentH = listContent.rect.height;
            float viewH = viewportRect.rect.height;
            if (contentH <= viewH + 1f)
                return;

            float step = (deltaY * 72f) / (contentH - viewH);
            scrollRect.verticalNormalizedPosition = Mathf.Clamp01(scrollRect.verticalNormalizedPosition + step);
        }

        public void SetVisible(bool visible)
        {
            if (panelRoot == null)
                return;

            if (isVisible == visible)
                return;

            isVisible = visible;
            panelRoot.SetActive(visible);

            if (visible)
            {
                InputLocked = true;
                prevCursorVisible = Cursor.visible;
                prevCursorLock = Cursor.lockState;
                ApplyPlayerLockState(true);
                SetCursorSafe(true, CursorLockMode.None);

                if (runner.Catalog.Count == 0 && !runner.IsBusy)
                    runner.TriggerRefresh(false);
                else
                    RefreshView();
            }
            else
            {
                InputLocked = false;
                suppressMenuUntil = Time.unscaledTime + 0.15f;
                ApplyPlayerLockState(false);
                SetCursorSafe(prevCursorVisible, prevCursorLock);
            }
        }

        private static readonly FieldInfo MovementFreeField = typeof(PersonController).GetField("movementFree", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        private void ApplyPlayerLockState(bool locking)
        {
            try
            {
                if (MovementFreeField == null)
                    return;

                PersonController pc = Object.FindObjectOfType<PersonController>();
                if (pc == null)
                    return;

                if (locking)
                {
                    object val = MovementFreeField.GetValue(pc);
                    prevMovementFree = val is bool ? (bool)val : true;
                    MovementFreeField.SetValue(pc, false);
                }
                else
                {
                    MovementFreeField.SetValue(pc, prevMovementFree);
                }
            }
            catch
            {
                // Ignore if PersonController is unavailable (e.g. main menu).
            }
        }

        private static void SetCursorSafe(bool visible, CursorLockMode lockMode)
        {
            try
            {
                Helper.SetCursorVisibleAndLockState(visible, lockMode);
            }
            catch
            {
                Cursor.visible = visible;
                Cursor.lockState = lockMode;
            }
        }

        public void RefreshView()
        {
            if (panelRoot == null || !isVisible)
                return;

            UpdaterConfig cfg = runner.Config;
            string repoText = cfg != null ? string.Join(", ", cfg.Repos.ToArray()) : "";
            string timeText = string.IsNullOrEmpty(runner.LastRefreshTimeText) ? "" : (" | 上次刷新: " + runner.LastRefreshTimeText);
            if (statusLabel != null)
                statusLabel.text = "仓库: " + repoText + timeText + "\n" + runner.StatusText;

            if (autoDownloadBtnLabel != null && cfg != null)
                autoDownloadBtnLabel.text = "启动自动更新: " + (cfg.AutoDownload ? "开" : "关");

            if (autoEnableBtnLabel != null && cfg != null)
                autoEnableBtnLabel.text = "新装自动自启: " + (cfg.AutoEnableOnInstall ? "开" : "关");

            if (refreshBtn != null)
                refreshBtn.interactable = !runner.IsBusy;

            int updatableCount = 0;
            IList<CatalogEntry> entries = runner.Catalog;
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].State == CatalogItemState.UpdateAvailable)
                    updatableCount++;
            }

            if (updateAllBtn != null)
                updateAllBtn.interactable = !runner.IsBusy && updatableCount > 0;

            RebuildRows(entries);
        }

        public void Destroy()
        {
            if (runner != null)
                runner.OnCatalogChanged -= RefreshView;

            if (isVisible)
            {
                InputLocked = false;
                ApplyPlayerLockState(false);
                SetCursorSafe(prevCursorVisible, prevCursorLock);
                isVisible = false;
            }
            else
            {
                InputLocked = false;
            }

            ClearRows();
            if (canvasObj != null)
            {
                Object.Destroy(canvasObj);
                canvasObj = null;
                panelRoot = null;
            }
        }

        private void RebuildRows(IList<CatalogEntry> entries)
        {
            ClearRows();
            if (listContent == null)
                return;

            if (entries.Count == 0)
            {
                GameObject emptyObj = CreateEmptyRow(runner.IsBusy ? "正在加载仓库模组列表..." : "暂无可用模组，请点击上方「刷新列表」重试。");
                rowObjects.Add(emptyObj);
                return;
            }

            for (int i = 0; i < entries.Count; i++)
            {
                GameObject row = CreateModRow(entries[i]);
                rowObjects.Add(row);
            }
        }

        private void ClearRows()
        {
            rowButtons.Clear();
            for (int i = 0; i < rowObjects.Count; i++)
            {
                if (rowObjects[i] != null)
                    Object.Destroy(rowObjects[i]);
            }
            rowObjects.Clear();
        }

        private void BuildUi()
        {
            canvasObj = new GameObject("RaftUpdater_Canvas");
            canvasObj.hideFlags = HideFlags.HideAndDontSave;
            Object.DontDestroyOnLoad(canvasObj);

            Canvas canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 5500;

            CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            canvasObj.AddComponent<GraphicRaycaster>();

            panelRoot = CreateRectObject("Backdrop", canvasObj.transform);
            RectTransform bgRt = panelRoot.GetComponent<RectTransform>();
            bgRt.anchorMin = Vector2.zero;
            bgRt.anchorMax = Vector2.one;
            bgRt.offsetMin = Vector2.zero;
            bgRt.offsetMax = Vector2.zero;
            Image bgImg = panelRoot.AddComponent<Image>();
            bgImg.color = new Color(0.03f, 0.05f, 0.08f, 0.65f);

            GameObject card = CreateRectObject("StoreCard", panelRoot.transform);
            RectTransform cardRt = card.GetComponent<RectTransform>();
            cardRt.anchorMin = new Vector2(0.5f, 0.5f);
            cardRt.anchorMax = new Vector2(0.5f, 0.5f);
            cardRt.sizeDelta = new Vector2(860f, 620f);
            Image cardImg = card.AddComponent<Image>();
            cardImg.color = new Color(0.09f, 0.12f, 0.16f, 0.97f);
            Outline cardOutline = card.AddComponent<Outline>();
            cardOutline.effectColor = new Color(0.28f, 0.45f, 0.62f, 0.85f);
            cardOutline.effectDistance = new Vector2(2f, -2f);

            // Top bar
            GameObject topBar = CreateRectObject("TopBar", card.transform);
            RectTransform topRt = topBar.GetComponent<RectTransform>();
            topRt.anchorMin = new Vector2(0f, 1f);
            topRt.anchorMax = new Vector2(1f, 1f);
            topRt.pivot = new Vector2(0.5f, 1f);
            topRt.anchoredPosition = Vector2.zero;
            topRt.sizeDelta = new Vector2(0f, 58f);
            Image topImg = topBar.AddComponent<Image>();
            topImg.color = new Color(0.12f, 0.17f, 0.23f, 1f);

            Text title = CreateText("Title", topBar.transform, "Raft Updater · 仓库模组商店 (v" + ModMeta.Version + ")", 20, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.94f, 0.96f, 0.99f, 1f));
            RectTransform titleRt = title.GetComponent<RectTransform>();
            titleRt.anchorMin = new Vector2(0f, 0f);
            titleRt.anchorMax = new Vector2(0.55f, 1f);
            titleRt.offsetMin = new Vector2(20f, 0f);
            titleRt.offsetMax = new Vector2(0f, 0f);

            refreshBtn = CreateButton(topBar.transform, "刷新列表", new Color(0.20f, 0.44f, 0.68f, 1f), new Vector2(-196f, 0f), new Vector2(108f, 36f), delegate
            {
                runner.TriggerRefresh(false);
            });

            updateAllBtn = CreateButton(topBar.transform, "更新全部", new Color(0.80f, 0.49f, 0.16f, 1f), new Vector2(-80f, 0f), new Vector2(108f, 36f), delegate
            {
                runner.TriggerUpdateAll();
            });

            CreateButton(topBar.transform, "关闭", new Color(0.58f, 0.22f, 0.22f, 1f), new Vector2(20f, 0f), new Vector2(72f, 36f), delegate
            {
                SetVisible(false);
            });
            RectTransform closeRt = topBar.transform.GetChild(topBar.transform.childCount - 1).GetComponent<RectTransform>();
            closeRt.anchorMin = new Vector2(1f, 0.5f);
            closeRt.anchorMax = new Vector2(1f, 0.5f);
            closeRt.pivot = new Vector2(1f, 0.5f);
            closeRt.anchoredPosition = new Vector2(-16f, 0f);

            RectTransform updAllRt = updateAllBtn.GetComponent<RectTransform>();
            updAllRt.anchorMin = new Vector2(1f, 0.5f);
            updAllRt.anchorMax = new Vector2(1f, 0.5f);
            updAllRt.pivot = new Vector2(1f, 0.5f);
            updAllRt.anchoredPosition = new Vector2(-98f, 0f);

            RectTransform refRt = refreshBtn.GetComponent<RectTransform>();
            refRt.anchorMin = new Vector2(1f, 0.5f);
            refRt.anchorMax = new Vector2(1f, 0.5f);
            refRt.pivot = new Vector2(1f, 0.5f);
            refRt.anchoredPosition = new Vector2(-216f, 0f);

            // Status bar
            GameObject statusBar = CreateRectObject("StatusBar", card.transform);
            RectTransform sbRt = statusBar.GetComponent<RectTransform>();
            sbRt.anchorMin = new Vector2(0f, 1f);
            sbRt.anchorMax = new Vector2(1f, 1f);
            sbRt.pivot = new Vector2(0.5f, 1f);
            sbRt.anchoredPosition = new Vector2(0f, -58f);
            sbRt.sizeDelta = new Vector2(0f, 50f);
            Image sbImg = statusBar.AddComponent<Image>();
            sbImg.color = new Color(0.07f, 0.09f, 0.12f, 1f);

            statusLabel = CreateText("StatusText", statusBar.transform, "", 13, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.75f, 0.83f, 0.92f, 1f));
            RectTransform stRt = statusLabel.GetComponent<RectTransform>();
            stRt.anchorMin = Vector2.zero;
            stRt.anchorMax = Vector2.one;
            stRt.offsetMin = new Vector2(20f, 4f);
            stRt.offsetMax = new Vector2(-20f, -4f);

            // ScrollRect
            GameObject scrollObj = CreateRectObject("ScrollView", card.transform);
            RectTransform scrollRt = scrollObj.GetComponent<RectTransform>();
            scrollRt.anchorMin = new Vector2(0f, 0f);
            scrollRt.anchorMax = new Vector2(1f, 1f);
            scrollRt.offsetMin = new Vector2(16f, 58f);
            scrollRt.offsetMax = new Vector2(-16f, -116f);

            scrollRect = scrollObj.AddComponent<ScrollRect>();
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.scrollSensitivity = 32f;

            GameObject viewport = CreateRectObject("Viewport", scrollObj.transform);
            viewportRect = viewport.GetComponent<RectTransform>();
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.offsetMin = Vector2.zero;
            viewportRect.offsetMax = Vector2.zero;
            Image vpImg = viewport.AddComponent<Image>();
            vpImg.color = new Color(0.06f, 0.08f, 0.11f, 0.85f);
            vpImg.raycastTarget = false;
            Mask vpMask = viewport.AddComponent<Mask>();
            vpMask.showMaskGraphic = true;
            scrollRect.viewport = viewportRect;

            GameObject content = CreateRectObject("Content", viewport.transform);
            listContent = content.GetComponent<RectTransform>();
            listContent.anchorMin = new Vector2(0f, 1f);
            listContent.anchorMax = new Vector2(1f, 1f);
            listContent.pivot = new Vector2(0.5f, 1f);
            listContent.anchoredPosition = Vector2.zero;
            listContent.sizeDelta = new Vector2(0f, 0f);

            VerticalLayoutGroup vlg = content.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(10, 10, 10, 10);
            vlg.spacing = 8f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            ContentSizeFitter csf = content.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scrollRect.content = listContent;

            // Bottom bar
            GameObject bottomBar = CreateRectObject("BottomBar", card.transform);
            RectTransform bbRt = bottomBar.GetComponent<RectTransform>();
            bbRt.anchorMin = new Vector2(0f, 0f);
            bbRt.anchorMax = new Vector2(1f, 0f);
            bbRt.pivot = new Vector2(0.5f, 0f);
            bbRt.anchoredPosition = Vector2.zero;
            bbRt.sizeDelta = new Vector2(0f, 52f);
            Image bbImg = bottomBar.AddComponent<Image>();
            bbImg.color = new Color(0.11f, 0.15f, 0.20f, 1f);

            Button autoDlBtn = CreateButton(bottomBar.transform, "启动自动更新: 开", new Color(0.20f, 0.28f, 0.38f, 1f), Vector2.zero, new Vector2(170f, 32f), delegate
            {
                if (runner.Config != null)
                {
                    runner.Config.AutoDownload = !runner.Config.AutoDownload;
                    runner.Config.Save();
                    RefreshView();
                }
            });
            RectTransform adlRt = autoDlBtn.GetComponent<RectTransform>();
            adlRt.anchorMin = new Vector2(0f, 0.5f);
            adlRt.anchorMax = new Vector2(0f, 0.5f);
            adlRt.pivot = new Vector2(0f, 0.5f);
            adlRt.anchoredPosition = new Vector2(16f, 0f);
            autoDownloadBtnLabel = autoDlBtn.GetComponentInChildren<Text>();

            Button autoEnBtn = CreateButton(bottomBar.transform, "新装自动自启: 开", new Color(0.20f, 0.28f, 0.38f, 1f), Vector2.zero, new Vector2(170f, 32f), delegate
            {
                if (runner.Config != null)
                {
                    runner.Config.AutoEnableOnInstall = !runner.Config.AutoEnableOnInstall;
                    runner.Config.Save();
                    RefreshView();
                }
            });
            RectTransform aenRt = autoEnBtn.GetComponent<RectTransform>();
            aenRt.anchorMin = new Vector2(0f, 0.5f);
            aenRt.anchorMax = new Vector2(0f, 0.5f);
            aenRt.pivot = new Vector2(0f, 0.5f);
            aenRt.anchoredPosition = new Vector2(196f, 0f);
            autoEnableBtnLabel = autoEnBtn.GetComponentInChildren<Text>();

            string keyName = runner.Config != null ? runner.Config.ToggleKey.ToString() : "F8";
            Text hint = CreateText("Hint", bottomBar.transform, "按 " + keyName + " / Esc 关闭 · 更新后自动在 RML 卸载并重载生效", 13, FontStyle.Normal, TextAnchor.MiddleRight, new Color(0.68f, 0.76f, 0.85f, 1f));
            RectTransform hintRt = hint.GetComponent<RectTransform>();
            hintRt.anchorMin = new Vector2(0.45f, 0f);
            hintRt.anchorMax = new Vector2(1f, 1f);
            hintRt.offsetMin = new Vector2(0f, 0f);
            hintRt.offsetMax = new Vector2(-18f, 0f);
        }

        private GameObject CreateEmptyRow(string message)
        {
            GameObject row = CreateRectObject("EmptyRow", listContent);
            LayoutElement le = row.AddComponent<LayoutElement>();
            le.preferredHeight = 72f;
            Text txt = CreateText("Msg", row.transform, message, 15, FontStyle.Normal, TextAnchor.MiddleCenter, new Color(0.70f, 0.76f, 0.84f, 1f));
            RectTransform rt = txt.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            return row;
        }

        private GameObject CreateModRow(CatalogEntry entry)
        {
            GameObject row = CreateRectObject("Row_" + entry.Slug, listContent);
            LayoutElement le = row.AddComponent<LayoutElement>();
            le.preferredHeight = 76f;

            Image bg = row.AddComponent<Image>();
            bg.color = new Color(0.13f, 0.17f, 0.22f, 0.95f);

            string sizeText = entry.AssetSize > 0 ? string.Format("{0:F1} KB", entry.AssetSize / 1024f) : "";
            string titleLine = string.Format("{0}   <color=#7FA8D6>[{1}]</color>   <color=#9AD49A>v{2}</color>", entry.DisplayName, entry.Slug, entry.RemoteVersion);
            string subLine;
            if (entry.IsInstalled)
                subLine = string.Format("本地版本: v{0}  |  文件: {1}  {2}", entry.LocalVersion, entry.FixedFileName, sizeText);
            else
                subLine = string.Format("未安装  |  安装文件名: {0}  {1}", entry.FixedFileName, sizeText);

            if (!string.IsNullOrEmpty(entry.Summary))
                subLine += "\n" + entry.Summary;

            Text titleTxt = CreateText("Title", row.transform, titleLine, 16, FontStyle.Bold, TextAnchor.UpperLeft, new Color(0.95f, 0.97f, 1f, 1f));
            titleTxt.supportRichText = true;
            RectTransform trt = titleTxt.GetComponent<RectTransform>();
            trt.anchorMin = new Vector2(0f, 0.55f);
            trt.anchorMax = new Vector2(1f, 1f);
            trt.offsetMin = new Vector2(16f, 0f);
            trt.offsetMax = new Vector2(-150f, -8f);

            Text subTxt = CreateText("Sub", row.transform, subLine, 12, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.70f, 0.78f, 0.87f, 1f));
            RectTransform srt = subTxt.GetComponent<RectTransform>();
            srt.anchorMin = new Vector2(0f, 0f);
            srt.anchorMax = new Vector2(1f, 0.56f);
            srt.offsetMin = new Vector2(16f, 6f);
            srt.offsetMax = new Vector2(-150f, 0f);

            string btnText;
            Color btnColor;
            bool interactable;
            switch (entry.State)
            {
                case CatalogItemState.NotInstalled:
                    btnText = "安装";
                    btnColor = new Color(0.18f, 0.50f, 0.82f, 1f);
                    interactable = !runner.IsBusy;
                    break;
                case CatalogItemState.UpdateAvailable:
                    btnText = "更新";
                    btnColor = new Color(0.84f, 0.50f, 0.14f, 1f);
                    interactable = !runner.IsBusy;
                    break;
                case CatalogItemState.Downloading:
                    btnText = "下载中...";
                    btnColor = new Color(0.32f, 0.36f, 0.42f, 1f);
                    interactable = false;
                    break;
                case CatalogItemState.InstalledPendingRestart:
                    btnText = "重启生效";
                    btnColor = new Color(0.22f, 0.56f, 0.32f, 1f);
                    interactable = false;
                    break;
                case CatalogItemState.Failed:
                    btnText = "重试";
                    btnColor = new Color(0.68f, 0.24f, 0.24f, 1f);
                    interactable = !runner.IsBusy;
                    break;
                default:
                    btnText = "已是最新";
                    btnColor = new Color(0.24f, 0.28f, 0.34f, 1f);
                    interactable = false;
                    break;
            }

            CatalogEntry captured = entry;
            Button actionBtn = CreateButton(row.transform, btnText, btnColor, Vector2.zero, new Vector2(114f, 38f), delegate
            {
                runner.TriggerInstallOrUpdate(captured);
            }, false);
            actionBtn.interactable = interactable;
            RectTransform brt = actionBtn.GetComponent<RectTransform>();
            brt.anchorMin = new Vector2(1f, 0.5f);
            brt.anchorMax = new Vector2(1f, 0.5f);
            brt.pivot = new Vector2(1f, 0.5f);
            brt.anchoredPosition = new Vector2(-16f, 0f);

            return row;
        }

        private Font GetUiFont()
        {
            if (cachedFont != null)
                return cachedFont;

            try
            {
                cachedFont = Font.CreateDynamicFontFromOSFont(new string[] { "Microsoft YaHei", "SimHei", "Arial" }, 16);
            }
            catch
            {
                cachedFont = null;
            }

            if (cachedFont == null)
                cachedFont = Resources.GetBuiltinResource<Font>("Arial.ttf");

            return cachedFont;
        }

        private static GameObject CreateRectObject(string name, Transform parent)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<RectTransform>();
            return go;
        }

        private Text CreateText(string name, Transform parent, string content, int size, FontStyle style, TextAnchor align, Color color)
        {
            GameObject go = CreateRectObject(name, parent);
            Text t = go.AddComponent<Text>();
            t.font = GetUiFont();
            t.text = content;
            t.fontSize = size;
            t.fontStyle = style;
            t.alignment = align;
            t.color = color;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Truncate;
            t.raycastTarget = false;
            return t;
        }

        private Button CreateButton(Transform parent, string label, Color normalColor, Vector2 pos, Vector2 size, Action onClick, bool isStatic = true)
        {
            GameObject go = CreateRectObject("Btn_" + label, parent);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            Image img = go.AddComponent<Image>();
            img.color = normalColor;
            img.raycastTarget = false;

            Button btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            ColorBlock cb = btn.colors;
            cb.normalColor = normalColor;
            cb.highlightedColor = new Color(Mathf.Min(1f, normalColor.r + 0.12f), Mathf.Min(1f, normalColor.g + 0.12f), Mathf.Min(1f, normalColor.b + 0.12f), 1f);
            cb.pressedColor = new Color(normalColor.r * 0.8f, normalColor.g * 0.8f, normalColor.b * 0.8f, 1f);
            cb.disabledColor = new Color(normalColor.r * 0.55f, normalColor.g * 0.55f, normalColor.b * 0.55f, 0.75f);
            btn.colors = cb;

            if (onClick != null)
            {
                var target = new ClickTarget
                {
                    Button = btn,
                    Rect = rt,
                    OnClick = onClick
                };
                if (isStatic)
                    staticButtons.Add(target);
                else
                    rowButtons.Add(target);
            }

            Text txt = CreateText("Label", go.transform, label, 14, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            RectTransform trt = txt.GetComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(4f, 0f);
            trt.offsetMax = new Vector2(-4f, 0f);

            return btn;
        }
    }
}
