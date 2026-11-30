using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RaftAutomation.Assets;
using RaftAutomation.Core;
using RaftAutomation.Net;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace RaftAutomation.Ui
{
    internal sealed class SettingsPanelUi
    {
        private sealed class ClickRegion
        {
            public RectTransform Rect;
            public Action OnClick;
        }

        private sealed class OverviewRowVisual
        {
            public GameObject Root;
            public Image Bg;
            public Image Icon;
            public Text Title;
            public Text Status;
            public Text Detail;
            public RectTransform BtnToggleRt;
            public Image BtnToggleBg;
            public Text BtnToggleText;
            public RectTransform BtnUnbindRt;
            public Image BtnUnbindBg;
            public Text BtnUnbindText;
            public RectTransform BtnLocateRt;
            public Image BtnLocateBg;
            public Text BtnLocateText;

            public bool IsMachine;
            public uint TargetId;
            public Vector3 WorldPos;
            public string DisplayName;
            public MachineKind Kind;
            public bool CurrentEnabled;
        }

        private sealed class OverviewItemData
        {
            public bool IsMachine;
            public uint TargetId;
            public Vector3 WorldPos;
            public string Title;
            public string Status;
            public Color StatusColor;
            public string Detail;
            public Sprite Icon;
            public MachineKind Kind;
            public bool Enabled;
            public int BoundCount;
        }

        private enum OverviewFilter
        {
            AllMachines = 0,
            IssuesOnly = 1,
            Chests = 2,
        }

        private const int RowsPerPage = 6;

        private readonly AutomationConfig config;
        private readonly WorldStateStore store;
        private readonly MachineRegistry registry;
        private readonly AutomationSync sync;
        private readonly InteractionController interaction;
        private readonly AudioFeedback audio;

        private readonly List<ClickRegion> clickRegions = new List<ClickRegion>();
        private readonly List<OverviewRowVisual> rowPool = new List<OverviewRowVisual>(RowsPerPage);
        private readonly List<OverviewItemData> filteredItems = new List<OverviewItemData>(64);
        private readonly List<string> chestSummaryScratch = new List<string>(8);

        private GameObject rootObj;
        private bool isOpen;
        private bool prevCursorVisible;
        private CursorLockMode prevCursorLock;

        private int activeTab; // 0 = 设备总览, 1 = 设置与存档
        private OverviewFilter overviewFilter = OverviewFilter.AllMachines;
        private int scrollOffset;
        private bool listeningForHotkey;
        private bool confirmRestorePending;
        private string backupFeedbackMsg = "";

        private GameObject overviewPageGo;
        private GameObject settingsPageGo;
        private Image tab0Bg;
        private Image tab1Bg;
        private Text tab0Text;
        private Text tab1Text;

        // 页签 1 控件
        private Image filterAllBg;
        private Image filterIssueBg;
        private Image filterChestBg;
        private Text summaryBarText;
        private Text pageInfoText;

        // 页签 2 控件
        private Text enabledVal;
        private Text bindDistVal;
        private Text reserveVal;
        private Text pollVal;
        private Text fuelVal;
        private Text soundVal;
        private Text badgeVal;
        private Text machineBadgeVal;
        private Text hoverLinksVal;
        private Text hotkeyVal;
        private Image hotkeyBtnBg;

        private Text saveWorldText;
        private Text saveCountsText;
        private Text saveBackupStatusText;
        private Text restoreBtnText;

        public static bool InputLocked { get; private set; }
        public bool IsOpen { get { return isOpen; } }

        public SettingsPanelUi(
            AutomationConfig config,
            WorldStateStore store,
            MachineRegistry registry,
            AutomationSync sync,
            InteractionController interaction,
            AudioFeedback audio)
        {
            this.config = config;
            this.store = store;
            this.registry = registry;
            this.sync = sync;
            this.interaction = interaction;
            this.audio = audio;
        }

        public static void Patch(Harmony harmony)
        {
            if (harmony == null) return;
            TryPrefix(harmony, typeof(MouseLook), "Update", null, "PrefixBlockWhenLocked");
            TryPrefix(harmony, typeof(Hotbar), "HandleHotbarSelection", null, "PrefixBlockWhenLocked");
            TryPrefix(harmony, typeof(UseItemController), "Update", null, "PrefixBlockWhenLocked");
            TryPrefix(harmony, typeof(PlayerItemManager), "CanSwitch", null, "PrefixBlockCanSwitch");

            MethodInfo open1 = AccessTools.Method(typeof(CanvasHelper), "OpenMenu", new Type[] { typeof(MenuType), typeof(bool) });
            if (open1 != null)
                harmony.Patch(open1, prefix: new HarmonyMethod(typeof(SettingsPanelUi), "PrefixBlockWhenLocked"));

            MethodInfo open2 = AccessTools.Method(typeof(CanvasHelper), "OpenMenuCloseOther", new Type[] { typeof(MenuType), typeof(bool) });
            if (open2 != null)
                harmony.Patch(open2, prefix: new HarmonyMethod(typeof(SettingsPanelUi), "PrefixBlockWhenLocked"));
        }

        private static void TryPrefix(Harmony harmony, Type targetType, string methodName, Type[] argTypes, string prefixName)
        {
            MethodInfo method = argTypes == null
                ? AccessTools.Method(targetType, methodName)
                : AccessTools.Method(targetType, methodName, argTypes);
            if (method != null)
                harmony.Patch(method, prefix: new HarmonyMethod(typeof(SettingsPanelUi), prefixName));
        }

        private static bool PrefixBlockWhenLocked()
        {
            return !InputLocked;
        }

        private static bool PrefixBlockCanSwitch(ref bool __result)
        {
            if (!InputLocked) return true;
            __result = false;
            return false;
        }

        public void Tick()
        {
            if (!ModMeta.IsWorldReady())
            {
                if (isOpen) SetOpen(false);
                return;
            }

            if (isOpen && listeningForHotkey)
            {
                PollHotkeyCapture();
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
                return;
            }

            KeyCode toggleKey = config.GetSettingsKey();
            if (Input.GetKeyDown(toggleKey) && (isOpen || CanvasHelper.ActiveMenu == MenuType.None))
            {
                SetOpen(!isOpen);
                return;
            }

            if (!isOpen) return;

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                SetOpen(false);
                return;
            }

            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;

            if (activeTab == 0)
            {
                float wheel = Input.GetAxis("Mouse ScrollWheel");
                if (wheel > 0.05f && scrollOffset > 0)
                {
                    scrollOffset--;
                    RefreshOverviewRows();
                }
                else if (wheel < -0.05f && scrollOffset + RowsPerPage < filteredItems.Count)
                {
                    scrollOffset++;
                    RefreshOverviewRows();
                }
            }

            if (Input.GetMouseButtonDown(0))
            {
                Vector2 pos = Input.mousePosition;
                for (int i = 0; i < clickRegions.Count; i++)
                {
                    ClickRegion region = clickRegions[i];
                    if (region.Rect != null && region.Rect.gameObject.activeInHierarchy
                        && RectTransformUtility.RectangleContainsScreenPoint(region.Rect, pos, null))
                    {
                        if (region.OnClick != null) region.OnClick.Invoke();
                        break;
                    }
                }
            }
        }

        public void RefreshIfOpen()
        {
            if (!isOpen) return;
            if (activeTab == 0)
                RebuildOverviewData();
            else
                RefreshSettingsLabels();
        }

        public void SetOpen(bool open)
        {
            if (isOpen == open) return;
            isOpen = open;
            InputLocked = open;
            listeningForHotkey = false;
            confirmRestorePending = false;

            if (open)
            {
                EnsureUi();
                prevCursorVisible = Cursor.visible;
                prevCursorLock = Cursor.lockState;
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
                backupFeedbackMsg = "";
                SwitchTab(activeTab);
                rootObj.SetActive(true);
            }
            else
            {
                if (rootObj != null)
                    rootObj.SetActive(false);
                Cursor.visible = prevCursorVisible;
                Cursor.lockState = prevCursorLock;
                config.Save();
            }
        }

        private void PollHotkeyCapture()
        {
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                listeningForHotkey = false;
                RefreshSettingsLabels();
                return;
            }

            foreach (KeyCode k in Enum.GetValues(typeof(KeyCode)))
            {
                if (k == KeyCode.None || k == KeyCode.Mouse0 || k == KeyCode.Mouse1
                    || k == KeyCode.LeftShift || k == KeyCode.RightShift
                    || k == KeyCode.LeftControl || k == KeyCode.RightControl
                    || k == KeyCode.LeftAlt || k == KeyCode.RightAlt)
                    continue;

                if (Input.GetKeyDown(k))
                {
                    config.MachineToggleKey = (int)k;
                    listeningForHotkey = false;
                    SaveAndRefreshSettings();
                    if (config.PlaySound && audio != null) audio.Play(true);
                    return;
                }
            }
        }

        private void SwitchTab(int tab)
        {
            activeTab = tab;
            confirmRestorePending = false;
            listeningForHotkey = false;

            if (overviewPageGo != null) overviewPageGo.SetActive(tab == 0);
            if (settingsPageGo != null) settingsPageGo.SetActive(tab == 1);

            AutomationTheme.ApplyBtnBg(tab0Bg, tab == 0);
            AutomationTheme.ApplyBtnBg(tab1Bg, tab == 1);
            if (tab0Text != null) tab0Text.color = tab == 0 ? AutomationTheme.GoldLabel : AutomationTheme.CreamText;
            if (tab1Text != null) tab1Text.color = tab == 1 ? AutomationTheme.GoldLabel : AutomationTheme.CreamText;

            if (tab == 0)
                RebuildOverviewData();
            else
                RefreshSettingsLabels();
        }

        private void SetOverviewFilter(OverviewFilter filter)
        {
            overviewFilter = filter;
            scrollOffset = 0;
            RebuildOverviewData();
        }

        private void RebuildOverviewData()
        {
            filteredItems.Clear();
            registry.RefreshIfDue(false);

            int totalMachines = 0;
            int okCount = 0;
            int warnOrErrCount = 0;
            int offCount = 0;

            foreach (KeyValuePair<uint, MachineEntry> kv in registry.AllMachines)
            {
                MachineEntry entry = kv.Value;
                if (entry.Component == null || entry.Transform == null) continue;
                totalMachines++;

                MachineDiagnostic diag;
                MachineDiagnostics.Evaluate(entry, config, store, out diag);
                if (diag.Level == MachineStatusLevel.Ok) okCount++;
                else if (diag.Level == MachineStatusLevel.Off) offCount++;
                else warnOrErrCount++;

                if (overviewFilter == OverviewFilter.AllMachines
                    || (overviewFilter == OverviewFilter.IssuesOnly && (diag.Level == MachineStatusLevel.Warn || diag.Level == MachineStatusLevel.Error)))
                {
                    filteredItems.Add(new OverviewItemData
                    {
                        IsMachine = true,
                        TargetId = entry.ObjectIndex,
                        WorldPos = entry.Transform.position,
                        Title = MachineRegistry.GetDisplayName(entry.Kind) + "  #" + entry.ObjectIndex,
                        Status = diag.ShortStatus,
                        StatusColor = AutomationTheme.GetStatusTextColorOnParchment(diag.Level),
                        Detail = diag.Detail,
                        Icon = AutomationTheme.GetStatusIcon(diag.Level),
                        Kind = entry.Kind,
                        Enabled = diag.IsEnabled,
                        BoundCount = diag.BoundCount,
                    });
                }
            }

            int activeChestCount = 0;
            List<Storage_Small> allChests = StorageManager.allStorages;
            if (allChests != null)
            {
                for (int i = 0; i < allChests.Count; i++)
                {
                    Storage_Small c = allChests[i];
                    if (c == null || c.ObjectIndex == 0) continue;
                    Inventory inv = c.GetInventoryReference();
                    if (inv == null || inv is Inventory_Trashcan) continue;

                    ChestRole role;
                    int boundCount;
                    MachineDiagnostics.EvaluateChest(c, store, registry, out role, out boundCount, chestSummaryScratch);
                    if (role == ChestRole.None && boundCount == 0) continue;

                    activeChestCount++;
                    if (overviewFilter == OverviewFilter.Chests)
                    {
                        string detail = (boundCount == 0 || chestSummaryScratch.Count == 0)
                            ? "未绑定机器（打开箱子点 🔗 绑定）"
                            : ("已绑 " + boundCount + " 台：" + string.Join(" · ", chestSummaryScratch.ToArray()));
                        filteredItems.Add(new OverviewItemData
                        {
                            IsMachine = false,
                            TargetId = c.ObjectIndex,
                            WorldPos = c.transform.position,
                            Title = "储物箱  #" + c.ObjectIndex,
                            Status = AutomationTheme.GetRoleLabel(role),
                            StatusColor = AutomationTheme.GetRoleColorOnParchment(role),
                            Detail = detail,
                            Icon = AutomationTheme.GetRoleIcon(role),
                            BoundCount = boundCount,
                        });
                    }
                }
            }

            if (summaryBarText != null)
            {
                summaryBarText.text = string.Format(
                    "木筏设备共 {0} 台（运行/待机 {1} · 告警 {2} · 关闭 {3}）   |   自动化箱子 {4} 个",
                    totalMachines, okCount, warnOrErrCount, offCount, activeChestCount);
            }

            AutomationTheme.ApplyBtnBg(filterAllBg, overviewFilter == OverviewFilter.AllMachines);
            AutomationTheme.ApplyBtnBg(filterIssueBg, overviewFilter == OverviewFilter.IssuesOnly);
            AutomationTheme.ApplyBtnBg(filterChestBg, overviewFilter == OverviewFilter.Chests);

            int maxOffset = Math.Max(0, filteredItems.Count - RowsPerPage);
            if (scrollOffset > maxOffset) scrollOffset = maxOffset;
            RefreshOverviewRows();
        }

        private void RefreshOverviewRows()
        {
            for (int i = 0; i < rowPool.Count; i++)
            {
                OverviewRowVisual row = rowPool[i];
                int idx = scrollOffset + i;
                if (idx >= filteredItems.Count)
                {
                    row.Root.SetActive(false);
                    continue;
                }

                OverviewItemData item = filteredItems[idx];
                row.IsMachine = item.IsMachine;
                row.TargetId = item.TargetId;
                row.WorldPos = item.WorldPos;
                row.DisplayName = item.Title;
                row.Kind = item.Kind;
                row.CurrentEnabled = item.Enabled;

                if (row.Icon != null) row.Icon.sprite = item.Icon;
                if (row.Title != null) row.Title.text = item.Title;
                if (row.Status != null)
                {
                    row.Status.text = item.Status;
                    row.Status.color = item.StatusColor;
                }
                if (row.Detail != null) row.Detail.text = item.Detail;

                if (row.BtnToggleText != null)
                    row.BtnToggleText.text = item.IsMachine ? (item.Enabled ? "关闭" : "开启") : "切角色";
                if (row.BtnUnbindText != null)
                    row.BtnUnbindText.text = item.IsMachine ? ("解绑(" + item.BoundCount + ")") : "全解绑";

                row.Root.SetActive(true);
            }

            if (pageInfoText != null)
            {
                if (filteredItems.Count == 0)
                    pageInfoText.text = "当前筛选下暂无设备";
                else
                {
                    int end = Math.Min(filteredItems.Count, scrollOffset + RowsPerPage);
                    pageInfoText.text = "显示 " + (scrollOffset + 1) + "-" + end + " / 共 " + filteredItems.Count + " 项（滚轮翻页）";
                }
            }
        }

        private void HandleRowToggle(int rowIdx)
        {
            if (rowIdx < 0 || rowIdx >= rowPool.Count) return;
            OverviewRowVisual row = rowPool[rowIdx];
            if (!row.Root.activeSelf || row.TargetId == 0) return;

            if (row.IsMachine)
            {
                sync.SetMachineEnabled(row.TargetId, row.Kind, !row.CurrentEnabled);
                if (config.PlaySound && audio != null) audio.Play(!row.CurrentEnabled);
            }
            else
            {
                ChestRole cur = store.GetChestRole(row.TargetId);
                ChestRole next;
                switch (cur)
                {
                    case ChestRole.None: next = ChestRole.Input; break;
                    case ChestRole.Input: next = ChestRole.Output; break;
                    case ChestRole.Output: next = ChestRole.InputOutput; break;
                    default: next = ChestRole.None; break;
                }
                sync.SetChestRole(row.TargetId, next);
                if (config.PlaySound && audio != null) audio.Play(next != ChestRole.None);
            }

            if (interaction != null) interaction.MarkHighlightsDirty();
            RebuildOverviewData();
        }

        private void HandleRowUnbind(int rowIdx)
        {
            if (rowIdx < 0 || rowIdx >= rowPool.Count) return;
            OverviewRowVisual row = rowPool[rowIdx];
            if (!row.Root.activeSelf || row.TargetId == 0) return;

            if (row.IsMachine)
                sync.UnbindAllForMachine(row.TargetId);
            else
                sync.UnbindAllForChest(row.TargetId);

            if (config.PlaySound && audio != null) audio.Play(false);
            if (interaction != null) interaction.MarkHighlightsDirty();
            RebuildOverviewData();
        }

        private void HandleRowLocate(int rowIdx)
        {
            if (rowIdx < 0 || rowIdx >= rowPool.Count) return;
            OverviewRowVisual row = rowPool[rowIdx];
            if (!row.Root.activeSelf) return;

            Vector3 pos = row.WorldPos;
            string name = row.DisplayName;
            SetOpen(false);
            if (interaction != null)
                interaction.TriggerLocateBeacon(pos, name);
        }

        private void HandleManualBackup()
        {
            confirmRestorePending = false;
            string msg;
            bool ok = store.CreateManualBackup(out msg);
            backupFeedbackMsg = msg;
            if (config.PlaySound && audio != null) audio.Play(ok);
            RefreshSettingsLabels();
        }

        private void HandleRestoreBackup()
        {
            if (!confirmRestorePending)
            {
                confirmRestorePending = true;
                backupFeedbackMsg = "请再次点击「确认恢复」以从最近备份覆盖当前状态";
                RefreshSettingsLabels();
                return;
            }

            confirmRestorePending = false;
            string msg;
            bool ok = store.RestoreFromLatestBackup(registry, out msg);
            backupFeedbackMsg = msg;
            if (ok)
            {
                sync.BroadcastFullStateToAllConnected();
                if (interaction != null) interaction.MarkHighlightsDirty();
            }
            if (config.PlaySound && audio != null) audio.Play(ok);
            RefreshSettingsLabels();
        }

        private void EnsureUi()
        {
            if (rootObj != null) return;

            Font font = AutomationTheme.GetUiFont();
            rootObj = new GameObject("RaftAutomation_Center");
            Object.DontDestroyOnLoad(rootObj);

            Canvas canvas = rootObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 220;

            CanvasScaler scaler = rootObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);

            // 暗角背景遮罩
            GameObject backdrop = new GameObject("VignetteBackdrop");
            backdrop.transform.SetParent(rootObj.transform, false);
            RectTransform bdRt = backdrop.AddComponent<RectTransform>();
            bdRt.anchorMin = Vector2.zero;
            bdRt.anchorMax = Vector2.one;
            bdRt.offsetMin = Vector2.zero;
            bdRt.offsetMax = Vector2.zero;
            RawImage vigImg = backdrop.AddComponent<RawImage>();
            Texture2D vigTex = EmbeddedTextures.GetTexture("ds_vignette");
            if (vigTex != null)
                vigImg.texture = vigTex;
            else
                vigImg.color = new Color(0f, 0f, 0f, 0.55f);

            // 主窗口（炭褐纸纹底 + 手绘金墨外框）
            GameObject panel = new GameObject("MainWindow");
            panel.transform.SetParent(rootObj.transform, false);
            RectTransform pRt = panel.AddComponent<RectTransform>();
            pRt.anchorMin = new Vector2(0.5f, 0.5f);
            pRt.anchorMax = new Vector2(0.5f, 0.5f);
            pRt.pivot = new Vector2(0.5f, 0.5f);
            pRt.sizeDelta = new Vector2(860f, 650f);

            Image outerBorder = panel.AddComponent<Image>();
            outerBorder.color = new Color(0.08f, 0.06f, 0.04f, 0.98f);

            GameObject innerBgGo = new GameObject("ParchmentDarkBg");
            innerBgGo.transform.SetParent(panel.transform, false);
            RectTransform ibRt = innerBgGo.AddComponent<RectTransform>();
            ibRt.anchorMin = Vector2.zero;
            ibRt.anchorMax = Vector2.one;
            ibRt.offsetMin = new Vector2(4f, 4f);
            ibRt.offsetMax = new Vector2(-4f, -4f);
            RawImage darkPaper = innerBgGo.AddComponent<RawImage>();
            Texture2D darkTex = EmbeddedTextures.GetTexture("ds_dark_parchment", TextureWrapMode.Repeat);
            if (darkTex != null)
            {
                darkPaper.texture = darkTex;
                darkPaper.uvRect = new Rect(0f, 0f, 2.2f, 1.7f);
            }
            else
            {
                darkPaper.color = new Color(0.13f, 0.10f, 0.08f, 0.98f);
            }

            // 顶栏
            GameObject gearGo = new GameObject("HeaderGear");
            gearGo.transform.SetParent(panel.transform, false);
            RectTransform gRt = gearGo.AddComponent<RectTransform>();
            gRt.anchoredPosition = new Vector2(-386f, 286f);
            gRt.sizeDelta = new Vector2(36f, 36f);
            Image gearImg = gearGo.AddComponent<Image>();
            gearImg.sprite = EmbeddedTextures.GetSprite("icon_gear");
            gearImg.raycastTarget = false;

            CreateText(panel.transform, font, "Raft Automation — 木筏自动化中心", 23, FontStyle.Bold,
                AutomationTheme.GoldLabel, new Vector2(-170f, 286f), new Vector2(380f, 36f), TextAnchor.MiddleLeft);

            tab0Text = CreateHandDrawnButton(panel.transform, font, "设备总览与排查",
                new Vector2(90f, 286f), new Vector2(158f, 36f), true, out tab0Bg, () => SwitchTab(0));
            tab1Text = CreateHandDrawnButton(panel.transform, font, "设置与存档安全",
                new Vector2(258f, 286f), new Vector2(158f, 36f), false, out tab1Bg, () => SwitchTab(1));

            Image closeBg;
            CreateHandDrawnButton(panel.transform, font, "×",
                new Vector2(388f, 286f), new Vector2(40f, 36f), false, out closeBg, () => SetOpen(false));

            BuildOverviewPage(panel.transform, font);
            BuildSettingsPage(panel.transform, font);

            rootObj.SetActive(false);
        }

        private void BuildOverviewPage(Transform parent, Font font)
        {
            overviewPageGo = new GameObject("OverviewPage");
            overviewPageGo.transform.SetParent(parent, false);
            RectTransform rt = overviewPageGo.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;

            // 顶部统计羊皮纸条
            GameObject sumGo = new GameObject("SummaryCard");
            sumGo.transform.SetParent(overviewPageGo.transform, false);
            RectTransform sRt = sumGo.AddComponent<RectTransform>();
            sRt.anchoredPosition = new Vector2(0f, 224f);
            sRt.sizeDelta = new Vector2(796f, 44f);
            Image sBg = sumGo.AddComponent<Image>();
            AutomationTheme.ApplyCardBg(sBg);
            sBg.raycastTarget = false;

            summaryBarText = CreateText(sumGo.transform, font, "统计加载中...", 16, FontStyle.Bold,
                AutomationTheme.InkDark, Vector2.zero, new Vector2(760f, 32f), TextAnchor.MiddleCenter);

            // 筛选按钮条
            CreateHandDrawnButton(overviewPageGo.transform, font, "全部机器",
                new Vector2(-286f, 174f), new Vector2(138f, 34f), true, out filterAllBg, () => SetOverviewFilter(OverviewFilter.AllMachines));
            CreateHandDrawnButton(overviewPageGo.transform, font, "仅看异常告警",
                new Vector2(-136f, 174f), new Vector2(142f, 34f), false, out filterIssueBg, () => SetOverviewFilter(OverviewFilter.IssuesOnly));
            CreateHandDrawnButton(overviewPageGo.transform, font, "自动化箱子",
                new Vector2(16f, 174f), new Vector2(142f, 34f), false, out filterChestBg, () => SetOverviewFilter(OverviewFilter.Chests));

            pageInfoText = CreateText(overviewPageGo.transform, font, "", 14, FontStyle.Normal,
                AutomationTheme.HintText, new Vector2(246f, 174f), new Vector2(290f, 30f), TextAnchor.MiddleRight);

            // 6 个复用羊皮纸行槽位
            rowPool.Clear();
            float startY = 114f;
            float rowStep = 66f;
            for (int i = 0; i < RowsPerPage; i++)
            {
                int rowIndex = i;
                OverviewRowVisual rv = CreateOverviewRow(overviewPageGo.transform, font, startY - i * rowStep, rowIndex);
                rowPool.Add(rv);
            }

            CreateText(overviewPageGo.transform, font,
                "提示：在箱子界面右侧点 🔗 进入 3D 连线绑定（左键绑、右键解、Esc/Tab 退出）；点「定位」可在 3D 场景升起指引光柱",
                13, FontStyle.Normal, AutomationTheme.HintText, new Vector2(0f, -296f), new Vector2(800f, 26f), TextAnchor.MiddleCenter);
        }

        private OverviewRowVisual CreateOverviewRow(Transform parent, Font font, float y, int rowIndex)
        {
            GameObject go = new GameObject("Row_" + rowIndex);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = new Vector2(0f, y);
            rt.sizeDelta = new Vector2(796f, 58f);

            Image bg = go.AddComponent<Image>();
            AutomationTheme.ApplyCardBg(bg);
            bg.raycastTarget = false;

            GameObject icoGo = new GameObject("Icon");
            icoGo.transform.SetParent(go.transform, false);
            RectTransform irt = icoGo.AddComponent<RectTransform>();
            irt.anchoredPosition = new Vector2(-366f, 0f);
            irt.sizeDelta = new Vector2(34f, 34f);
            Image ico = icoGo.AddComponent<Image>();
            ico.raycastTarget = false;

            Text title = CreateText(go.transform, font, "-", 16, FontStyle.Bold,
                AutomationTheme.InkDark, new Vector2(-235f, 10f), new Vector2(210f, 24f), TextAnchor.MiddleLeft);

            Text status = CreateText(go.transform, font, "-", 15, FontStyle.Bold,
                AutomationTheme.InkGreen, new Vector2(-60f, 10f), new Vector2(126f, 24f), TextAnchor.MiddleLeft);

            Text detail = CreateText(go.transform, font, "-", 13, FontStyle.Normal,
                AutomationTheme.InkMuted, new Vector2(-132f, -12f), new Vector2(416f, 22f), TextAnchor.MiddleLeft);

            Image tBg, uBg, lBg;
            RectTransform tRt, uRt, lRt;
            Text tTxt = CreateHandDrawnButtonWithRect(go.transform, font, "开关", new Vector2(150f, 0f), new Vector2(74f, 32f), false, out tBg, out tRt, () => HandleRowToggle(rowIndex));
            Text uTxt = CreateHandDrawnButtonWithRect(go.transform, font, "解绑", new Vector2(236f, 0f), new Vector2(86f, 32f), false, out uBg, out uRt, () => HandleRowUnbind(rowIndex));
            Text lTxt = CreateHandDrawnButtonWithRect(go.transform, font, "定位", new Vector2(330f, 0f), new Vector2(78f, 32f), true, out lBg, out lRt, () => HandleRowLocate(rowIndex));

            return new OverviewRowVisual
            {
                Root = go,
                Bg = bg,
                Icon = ico,
                Title = title,
                Status = status,
                Detail = detail,
                BtnToggleRt = tRt,
                BtnToggleBg = tBg,
                BtnToggleText = tTxt,
                BtnUnbindRt = uRt,
                BtnUnbindBg = uBg,
                BtnUnbindText = uTxt,
                BtnLocateRt = lRt,
                BtnLocateBg = lBg,
                BtnLocateText = lTxt,
            };
        }

        private void BuildSettingsPage(Transform parent, Font font)
        {
            settingsPageGo = new GameObject("SettingsPage");
            settingsPageGo.transform.SetParent(parent, false);
            RectTransform rt = settingsPageGo.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;

            float y = 216f;
            float step = 38f;

            enabledVal = CreateToggleRow(settingsPageGo.transform, font, "木筏自动化总开关", y, () => { config.Enabled = !config.Enabled; SaveAndRefreshSettings(); }); y -= step;
            bindDistVal = CreateStepperRow(settingsPageGo.transform, font, "最大连线绑定距离 (米)", y,
                () => { config.MaxBindDistance -= 2.0f; SaveAndRefreshSettings(); },
                () => { config.MaxBindDistance += 2.0f; SaveAndRefreshSettings(); }); y -= step;
            reserveVal = CreateStepperRow(settingsPageGo.transform, font, "箱内默认保留原料数", y,
                () => { config.ReserveCount -= 1; SaveAndRefreshSettings(); },
                () => { config.ReserveCount += 1; SaveAndRefreshSettings(); }); y -= step;
            pollVal = CreateStepperRow(settingsPageGo.transform, font, "自动化轮询间隔 (秒)", y,
                () => { config.PollInterval -= 0.5f; SaveAndRefreshSettings(); },
                () => { config.PollInterval += 0.5f; SaveAndRefreshSettings(); }); y -= step;
            fuelVal = CreateToggleRow(settingsPageGo.transform, font, "木板燃料补充策略", y,
                () => { config.FuelMode = (config.FuelMode == 0) ? 1 : 0; SaveAndRefreshSettings(); }); y -= step;
            soundVal = CreateToggleRow(settingsPageGo.transform, font, "操作提示音效", y,
                () => { config.PlaySound = !config.PlaySound; SaveAndRefreshSettings(); }); y -= step;
            badgeVal = CreateToggleRow(settingsPageGo.transform, font, "开箱右侧手绘操作挂件", y,
                () => { config.ShowChestBadge = !config.ShowChestBadge; SaveAndRefreshSettings(); }); y -= step;
            machineBadgeVal = CreateToggleRow(settingsPageGo.transform, font, "近距头顶 3D 手绘微标", y,
                () => { config.ShowMachineBadges = !config.ShowMachineBadges; SaveAndRefreshSettings(); }); y -= step;
            hoverLinksVal = CreateToggleRow(settingsPageGo.transform, font, "瞄准设备直接亮 3D 连线", y,
                () => { config.AlwaysShowLinksOnHover = !config.AlwaysShowLinksOnHover; SaveAndRefreshSettings(); }); y -= step;

            CreateText(settingsPageGo.transform, font, "机器开关 / 配方绑定快捷键", 16, FontStyle.Normal,
                AutomationTheme.CreamText, new Vector2(-170f, y), new Vector2(360f, 30f), TextAnchor.MiddleLeft);
            hotkeyVal = CreateHandDrawnButton(settingsPageGo.transform, font, "-",
                new Vector2(210f, y), new Vector2(180f, 32f), false, out hotkeyBtnBg, () =>
                {
                    listeningForHotkey = true;
                    RefreshSettingsLabels();
                });

            // 底部羊皮纸持久化保险区
            GameObject saveBox = new GameObject("SaveSafetyCard");
            saveBox.transform.SetParent(settingsPageGo.transform, false);
            RectTransform sbRt = saveBox.AddComponent<RectTransform>();
            sbRt.anchoredPosition = new Vector2(0f, -228f);
            sbRt.sizeDelta = new Vector2(796f, 128f);
            Image sbBg = saveBox.AddComponent<Image>();
            AutomationTheme.ApplyCardBg(sbBg);
            sbBg.raycastTarget = false;

            GameObject icoGo = new GameObject("SaveIcon");
            icoGo.transform.SetParent(saveBox.transform, false);
            RectTransform irt = icoGo.AddComponent<RectTransform>();
            irt.anchoredPosition = new Vector2(-364f, 24f);
            irt.sizeDelta = new Vector2(34f, 34f);
            Image ico = icoGo.AddComponent<Image>();
            ico.sprite = EmbeddedTextures.GetSprite("icon_save");
            ico.raycastTarget = false;

            saveWorldText = CreateText(saveBox.transform, font, "状态持久化：等待世界就绪", 16, FontStyle.Bold,
                AutomationTheme.InkDark, new Vector2(-120f, 34f), new Vector2(440f, 26f), TextAnchor.MiddleLeft);

            saveCountsText = CreateText(saveBox.transform, font, "-", 14, FontStyle.Normal,
                AutomationTheme.InkMuted, new Vector2(-120f, 6f), new Vector2(440f, 24f), TextAnchor.MiddleLeft);

            saveBackupStatusText = CreateText(saveBox.transform, font, "-", 13, FontStyle.Bold,
                AutomationTheme.InkAmber, new Vector2(-120f, -26f), new Vector2(440f, 24f), TextAnchor.MiddleLeft);

            Image b1, b2;
            CreateHandDrawnButton(saveBox.transform, font, "立即备份",
                new Vector2(204f, 12f), new Vector2(126f, 36f), true, out b1, HandleManualBackup);
            restoreBtnText = CreateHandDrawnButton(saveBox.transform, font, "从备份恢复",
                new Vector2(338f, 12f), new Vector2(126f, 36f), false, out b2, HandleRestoreBackup);
        }

        private void SaveAndRefreshSettings()
        {
            config.Save();
            RefreshSettingsLabels();
            if (interaction != null) interaction.MarkHighlightsDirty();
        }

        private void RefreshSettingsLabels()
        {
            if (enabledVal == null) return;
            enabledVal.text = config.Enabled ? "已开启" : "已关闭";
            bindDistVal.text = config.MaxBindDistance.ToString("0.0") + " m";
            reserveVal.text = config.ReserveCount + " 个";
            pollVal.text = config.PollInterval.ToString("0.0") + " s";
            fuelVal.text = config.GetFuelMode() == FuelRefillMode.RefillFullWhenLow ? "剩≤1补满" : "低于3补1";
            soundVal.text = config.PlaySound ? "开启" : "静音";
            badgeVal.text = config.ShowChestBadge ? "显示" : "隐藏";
            machineBadgeVal.text = config.ShowMachineBadges ? "显示" : "隐藏";
            hoverLinksVal.text = config.AlwaysShowLinksOnHover ? "瞄准直出" : "按住 Shift";

            if (hotkeyVal != null)
            {
                hotkeyVal.text = listeningForHotkey
                    ? "请按下新按键 (Esc取消)"
                    : AutomationTheme.GetKeyDisplayName(config.GetMachineToggleKey());
                AutomationTheme.ApplyBtnBg(hotkeyBtnBg, listeningForHotkey);
            }

            if (saveWorldText != null)
            {
                string wKey = !string.IsNullOrEmpty(store.LoadedWorldKey) ? store.LoadedWorldKey : "未加载";
                if (wKey.Length > 16) wKey = wKey.Substring(0, 16) + "...";
                saveWorldText.text = Raft_Network.IsHost
                    ? ("世界存档：" + wKey + "   |   上次落盘：" + store.LastSavedTimeText)
                    : "联机客机模式（状态由房主统一持久化并同步）";
            }

            if (saveCountsText != null)
            {
                string anchorInfo = store.LastRecoveredByAnchorCount > 0
                    ? (" · 坐标迁移 " + store.LastRecoveredByAnchorCount + " 处")
                    : "";
                saveCountsText.text = string.Format(
                    "已保存：开关覆写 {0} · 配方 {1} · 箱子角色 {2} · 机器绑定 {3}{4}",
                    store.MachineOverrideCount, store.RecipeBindingCount, store.ChestRoleCount, store.MachineBindingCount, anchorInfo);
            }

            if (saveBackupStatusText != null)
            {
                if (!string.IsNullOrEmpty(backupFeedbackMsg))
                    saveBackupStatusText.text = backupFeedbackMsg;
                else
                    saveBackupStatusText.text = store.HasBackupFile
                        ? "已存在自动 .bak 容灾备份与原子写盘保护"
                        : "首次保存或点击右侧「立即备份」后将生成 .bak 容灾备份";
            }

            if (restoreBtnText != null)
                restoreBtnText.text = confirmRestorePending ? "确认恢复" : "从备份恢复";
        }

        private Text CreateToggleRow(Transform parent, Font font, string label, float y, Action onToggle)
        {
            CreateText(parent, font, label, 16, FontStyle.Normal, AutomationTheme.CreamText,
                new Vector2(-170f, y), new Vector2(360f, 30f), TextAnchor.MiddleLeft);

            Image dummyBg;
            return CreateHandDrawnButton(parent, font, "-", new Vector2(210f, y), new Vector2(180f, 32f), false, out dummyBg, onToggle);
        }

        private Text CreateStepperRow(Transform parent, Font font, string label, float y, Action onMinus, Action onPlus)
        {
            CreateText(parent, font, label, 16, FontStyle.Normal, AutomationTheme.CreamText,
                new Vector2(-170f, y), new Vector2(360f, 30f), TextAnchor.MiddleLeft);

            Image b1, b2;
            CreateHandDrawnButton(parent, font, "-", new Vector2(138f, y), new Vector2(36f, 32f), false, out b1, onMinus);
            Text val = CreateText(parent, font, "-", 16, FontStyle.Bold, AutomationTheme.GoldLabel,
                new Vector2(210f, y), new Vector2(96f, 32f), TextAnchor.MiddleCenter);
            CreateHandDrawnButton(parent, font, "+", new Vector2(282f, y), new Vector2(36f, 32f), false, out b2, onPlus);
            return val;
        }

        private static Text CreateText(
            Transform parent,
            Font font,
            string text,
            int fontSize,
            FontStyle style,
            Color color,
            Vector2 pos,
            Vector2 size,
            TextAnchor align = TextAnchor.MiddleCenter)
        {
            GameObject go = new GameObject("Text");
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            Text t = go.AddComponent<Text>();
            t.font = font;
            t.text = text;
            t.fontSize = fontSize;
            t.fontStyle = style;
            t.color = color;
            t.alignment = align;
            t.raycastTarget = false;
            return t;
        }

        private Text CreateHandDrawnButton(
            Transform parent,
            Font font,
            string text,
            Vector2 pos,
            Vector2 size,
            bool activeStyle,
            out Image bgImg,
            Action onClick)
        {
            RectTransform dummyRt;
            return CreateHandDrawnButtonWithRect(parent, font, text, pos, size, activeStyle, out bgImg, out dummyRt, onClick);
        }

        private Text CreateHandDrawnButtonWithRect(
            Transform parent,
            Font font,
            string text,
            Vector2 pos,
            Vector2 size,
            bool activeStyle,
            out Image bgImg,
            out RectTransform rectOut,
            Action onClick)
        {
            GameObject go = new GameObject("Btn");
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            bgImg = go.AddComponent<Image>();
            AutomationTheme.ApplyBtnBg(bgImg, activeStyle);

            clickRegions.Add(new ClickRegion { Rect = rt, OnClick = onClick });
            rectOut = rt;

            return CreateText(go.transform, font, text, 15, FontStyle.Bold,
                activeStyle ? AutomationTheme.GoldLabel : AutomationTheme.CreamText, Vector2.zero, size);
        }

        public void Dispose()
        {
            if (isOpen)
                SetOpen(false);
            InputLocked = false;
            clickRegions.Clear();
            rowPool.Clear();
            filteredItems.Clear();
            if (rootObj != null)
            {
                Object.Destroy(rootObj);
                rootObj = null;
            }
            overviewPageGo = null;
            settingsPageGo = null;
        }
    }
}
