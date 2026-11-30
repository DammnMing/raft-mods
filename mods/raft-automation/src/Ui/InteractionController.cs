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
    internal sealed class InteractionController
    {
        private sealed class BadgeVisual
        {
            public GameObject Root;
            public Image Bg;
            public Image Icon;
            public Text Label;
            public bool Armed = true;
            public float HideAtTime;
        }

        private const float RayDistance = 4.5f;
        private const float BadgeTriggerDistSqr = 12.25f; // 3.5m 靠近触发
        private const float BadgeRearmDistSqr = 25.0f;    // 5.0m 离开重置
        private const float BadgeShowDuration = 3.0f;     // 显示 3 秒自动隐藏
        private const float BindModeVisibleDistSqr = 64.0f; // 连线模式 8m 内显示
        private const float LinkLineRangeSqr = 144.0f;     // 按住 Shift 查看 12m 内连线

        public static bool IsLinkModeActive { get; private set; }
        private static float suppressPauseUntilTime;

        private readonly AutomationConfig config;
        private readonly WorldStateStore store;
        private readonly MachineRegistry registry;
        private readonly AutomationSync sync;
        private readonly AudioFeedback audio;
        private readonly LinkLineRenderer lineRenderer = new LinkLineRenderer();

        private readonly Dictionary<CookingTable_Recipe_UI, BadgeVisual> highlightBadges = new Dictionary<CookingTable_Recipe_UI, BadgeVisual>();
        private readonly HashSet<CookingTable_Recipe_UI> desiredHighlighted = new HashSet<CookingTable_Recipe_UI>();
        private readonly List<CookingTable_Recipe_UI> staleUis = new List<CookingTable_Recipe_UI>();

        private readonly Dictionary<uint, BadgeVisual> machineBadges = new Dictionary<uint, BadgeVisual>();
        private readonly HashSet<uint> desiredMachines = new HashSet<uint>();
        private readonly List<uint> staleMachineIds = new List<uint>();

        private readonly Dictionary<uint, BadgeVisual> chestBadges = new Dictionary<uint, BadgeVisual>();
        private readonly HashSet<uint> desiredChests = new HashSet<uint>();
        private readonly List<uint> staleChestIds = new List<uint>();

        private readonly List<uint> linkChestIdBuffer = new List<uint>(4);
        private readonly List<string> chestSummaryScratch = new List<string>(8);
        private readonly RaycastHit[] hitBuffer = new RaycastHit[16];

        private Camera cachedCam;
        private float nextCamLookupTime;
        private float nextHoverCheckTime;
        private float nextHighlightSyncTime;

        private uint selectedChestId;
        private Storage_Small selectedChestRef;
        private float linkIgnoreClickUntil;

        // 瞄准即现羊皮纸状态诊断卡
        private GameObject cardRoot;
        private Image cardIcon;
        private Text cardTitle;
        private Text cardStatus;
        private Text cardDetail;
        private Text cardHint;

        // 顶部连线模式横幅 & 操作 Toast 横幅
        private GameObject bannerRoot;
        private Image bannerIcon;
        private Text bannerText;

        private GameObject toastRoot;
        private Text toastText;
        private float toastExpireTime;

        public InteractionController(
            AutomationConfig config,
            WorldStateStore store,
            MachineRegistry registry,
            AutomationSync sync,
            AudioFeedback audio)
        {
            this.config = config;
            this.store = store;
            this.registry = registry;
            this.sync = sync;
            this.audio = audio;
        }

        public static void Patch(Harmony harmony)
        {
            if (harmony == null) return;

            TryPrefix(harmony, typeof(UseItemController), "Update", null, "PrefixBlockInLinkMode");
            TryPrefix(harmony, typeof(Axe), "Update", null, "PrefixBlockInLinkMode");
            TryPrefix(harmony, typeof(Hammer), "Update", null, "PrefixBlockInLinkMode");
            TryPrefix(harmony, typeof(Hook), "Update", null, "PrefixBlockInLinkMode");
            TryPrefix(harmony, typeof(BlockCreator), "Update", null, "PrefixBlockInLinkMode");
            TryPrefix(harmony, typeof(PaintBrush), "Update", null, "PrefixBlockPaintBrush");
            TryPrefix(harmony, typeof(Throwable), "Update", null, "PrefixBlockInLinkMode");
            TryPrefix(harmony, typeof(MeleeWeapon), "OnMeleeStart", null, "PrefixBlockInLinkMode");

            TryPrefix(harmony, typeof(MyInput), "GetButtonDown", new Type[] { typeof(string) }, "PrefixBlockMyInput");
            TryPrefix(harmony, typeof(MyInput), "GetButton", new Type[] { typeof(string) }, "PrefixBlockMyInput");
            TryPrefix(harmony, typeof(MyInput), "GetButtonUp", new Type[] { typeof(string) }, "PrefixBlockMyInput");

            TryPrefix(harmony, typeof(CanvasHelper), "OpenMenu", new Type[] { typeof(MenuType), typeof(bool) }, "PrefixBlockPauseMenu");
            TryPrefix(harmony, typeof(CanvasHelper), "OpenMenuCloseOther", new Type[] { typeof(MenuType), typeof(bool) }, "PrefixBlockPauseMenu");
        }

        private static void TryPrefix(Harmony harmony, Type t, string methodName, Type[] args, string prefix)
        {
            MethodInfo m = args == null
                ? AccessTools.Method(t, methodName)
                : AccessTools.Method(t, methodName, args);
            if (m != null)
                harmony.Patch(m, prefix: new HarmonyMethod(typeof(InteractionController), prefix));
        }

        private static bool PrefixBlockInLinkMode()
        {
            return !IsLinkModeActive;
        }

        private static bool PrefixBlockPaintBrush(ref bool __result)
        {
            if (!IsLinkModeActive) return true;
            __result = false;
            return false;
        }

        private static bool PrefixBlockMyInput(string identifier, ref bool __result)
        {
            if (!IsLinkModeActive || string.IsNullOrEmpty(identifier)) return true;
            if (identifier == "LMB" || identifier == "RMB" || identifier == "Attack" || identifier == "Use"
                || identifier == "Primary" || identifier == "Secondary")
            {
                __result = false;
                return false;
            }
            return true;
        }

        private static bool PrefixBlockPauseMenu(MenuType menuType, ref bool __result)
        {
            if ((IsLinkModeActive || Time.unscaledTime < suppressPauseUntilTime) && menuType == MenuType.PauseMenu)
            {
                __result = false;
                return false;
            }
            return true;
        }

        public void BeginLinkModeFromChest(Storage_Small chest)
        {
            if (chest == null || chest.ObjectIndex == 0) return;
            selectedChestId = chest.ObjectIndex;
            selectedChestRef = chest;
            IsLinkModeActive = true;
            linkIgnoreClickUntil = Time.unscaledTime + 0.18f;
            MarkHighlightsDirty();
            UpdateBannerUi();
        }

        public void TriggerLocateBeacon(Vector3 worldPos, string label)
        {
            lineRenderer.ShowBeacon(worldPos, 4.5f);
            if (!string.IsNullOrEmpty(label))
                ShowToast("已定位：" + label + "（金色光柱指引 4 秒）", 2.8f);
        }

        public void MarkHighlightsDirty()
        {
            nextHighlightSyncTime = 0f;
        }

        public void Tick(bool settingsOpen)
        {
            if (!ModMeta.IsWorldReady())
            {
                ExitLinkMode(false);
                HideCard();
                HideBanner();
                HideToast();
                lineRenderer.HideAll();
                return;
            }

            if (selectedChestId != 0)
            {
                bool menuPressed = Input.GetKeyDown(KeyCode.Escape)
                    || Input.GetKeyDown(KeyCode.Tab)
                    || Input.GetKeyDown(config.GetSettingsKey())
                    || Input.GetKeyDown(KeyCode.M)
                    || Input.GetKeyDown(KeyCode.F8);

                if (menuPressed)
                {
                    if (Input.GetKeyDown(KeyCode.Escape))
                        suppressPauseUntilTime = Time.unscaledTime + 0.22f;
                    ExitLinkMode(true);
                    if (config.PlaySound && audio != null) audio.Play(false);
                    ShowToast("已退出 3D 连线绑定模式", 1.6f);
                }
                else if (selectedChestRef == null || settingsOpen || CanvasHelper.ActiveMenu != MenuType.None)
                {
                    ExitLinkMode(true);
                }
            }

            if (Time.unscaledTime >= nextHighlightSyncTime)
            {
                nextHighlightSyncTime = Time.unscaledTime + 0.8f;
                SyncRecipeHighlights();
                SyncMachineBadges();
                SyncChestBadges();
            }

            UpdateBillboardRotations();

            if (toastRoot != null && toastRoot.activeSelf && Time.unscaledTime >= toastExpireTime)
                HideToast();

            if (settingsOpen || CanvasHelper.ActiveMenu != MenuType.None)
            {
                HideCard();
                HideBanner();
                lineRenderer.BeginFrame();
                Camera c = GetMainCamera();
                lineRenderer.EndFrame(c != null ? c.transform.position : Vector3.zero, c != null ? c.transform.forward : Vector3.forward);
                return;
            }

            if (IsLinkModeActive)
            {
                UpdateBannerUi();
                HandleLinkModeClicks();
            }
            else
            {
                HideBanner();
                KeyCode toggleKey = config.GetMachineToggleKey();
                if (toggleKey != KeyCode.None && Input.GetKeyDown(toggleKey))
                    HandleToggleKeyPressed();
            }

            if (Time.unscaledTime >= nextHoverCheckTime)
            {
                nextHoverCheckTime = Time.unscaledTime + 0.1f;
                UpdateTargetCard();
            }

            UpdateLinkLines();
        }

        public void PulseMachineBadge(uint objectIndex)
        {
            BadgeVisual visual;
            if (machineBadges.TryGetValue(objectIndex, out visual) && visual != null)
            {
                visual.HideAtTime = Time.unscaledTime + BadgeShowDuration;
                visual.Armed = false;
            }
        }

        public void PulseChestBadge(uint chestObjectIndex)
        {
            BadgeVisual visual;
            if (chestBadges.TryGetValue(chestObjectIndex, out visual) && visual != null)
            {
                visual.HideAtTime = Time.unscaledTime + BadgeShowDuration;
                visual.Armed = false;
            }
        }

        private void ExitLinkMode(bool dirty)
        {
            IsLinkModeActive = false;
            if (selectedChestId == 0 && selectedChestRef == null)
            {
                HideBanner();
                return;
            }

            selectedChestId = 0;
            selectedChestRef = null;
            HideBanner();

            Camera cam = GetMainCamera();
            Vector3 camPos = cam != null ? cam.transform.position : Vector3.zero;
            float now = Time.unscaledTime;

            foreach (KeyValuePair<uint, BadgeVisual> kv in machineBadges)
            {
                BadgeVisual v = kv.Value;
                if (v == null || v.Root == null) continue;
                if (now >= v.HideAtTime)
                    v.HideAtTime = 0f;
                if (cam != null)
                    v.Armed = (v.Root.transform.position - camPos).sqrMagnitude > BadgeRearmDistSqr;
            }

            if (dirty) MarkHighlightsDirty();
        }

        private void HandleLinkModeClicks()
        {
            if (Time.unscaledTime < linkIgnoreClickUntil) return;

            bool leftClick = Input.GetMouseButtonDown(0);
            bool rightClick = Input.GetMouseButtonDown(1);
            if (!leftClick && !rightClick) return;

            Camera cam = GetMainCamera();
            if (cam == null) return;

            Ray ray = new Ray(cam.transform.position, cam.transform.forward);
            MachineEntry entry;
            float mDist;
            if (!RaycastMachine(ray, out entry, out mDist))
                return;

            if (selectedChestRef == null || selectedChestId == 0)
            {
                ExitLinkMode(true);
                return;
            }

            string machineName = MachineRegistry.GetDisplayName(entry.Kind);
            bool alreadyBound = store.IsBound(entry.ObjectIndex, selectedChestId);

            if (leftClick)
            {
                float maxDist = config.MaxBindDistance;
                if (entry.Transform != null && (entry.Transform.position - selectedChestRef.transform.position).sqrMagnitude > maxDist * maxDist)
                {
                    if (config.PlaySound && audio != null) audio.Play(false);
                    ShowToast("距离过远（超过 " + maxDist.ToString("0") + "m 绑定上限）", 2.0f);
                    return;
                }

                if (alreadyBound)
                {
                    ShowToast(machineName + " 已绑定此箱（右键可解绑）", 1.8f);
                    return;
                }

                bool autoActivated;
                BindingOpResult res = sync.ToggleMachineChestBinding(entry.ObjectIndex, selectedChestId, out autoActivated);
                int count = store.GetBoundChestCount(entry.ObjectIndex);

                if (res == BindingOpResult.MachineFull)
                {
                    if (config.PlaySound && audio != null) audio.Play(false);
                    ShowToast(machineName + " 已绑满 2/2 个箱子，请先右键解绑后再试", 2.2f);
                }
                else
                {
                    if (config.PlaySound && audio != null) audio.Play(true);
                    string suffix = autoActivated ? "，箱子已自动激活为输入输出" : "";
                    ShowToast("已绑定：" + machineName + "（" + count + "/2）" + suffix, 2.0f);
                }

                MarkHighlightsDirty();
                PulseMachineBadge(entry.ObjectIndex);
                PulseChestBadge(selectedChestId);
            }
            else if (rightClick)
            {
                if (!alreadyBound)
                {
                    if (config.PlaySound && audio != null) audio.Play(false);
                    ShowToast(machineName + " 未与此箱子绑定", 1.6f);
                    return;
                }

                bool dummy;
                sync.ToggleMachineChestBinding(entry.ObjectIndex, selectedChestId, out dummy);
                int count = store.GetBoundChestCount(entry.ObjectIndex);
                if (config.PlaySound && audio != null) audio.Play(false);
                ShowToast("已解绑：" + machineName + "（当前 " + count + "/2）", 1.8f);
                MarkHighlightsDirty();
                PulseMachineBadge(entry.ObjectIndex);
                PulseChestBadge(selectedChestId);
            }
        }

        private void HandleToggleKeyPressed()
        {
            Camera cam = GetMainCamera();
            if (cam == null) return;

            Ray ray = new Ray(cam.transform.position, cam.transform.forward);
            CookingTable_Recipe_UI recipeUi = RaycastRecipeUi(ray);
            if (recipeUi != null && recipeUi.Recipe != null)
            {
                ToggleRecipeUi(recipeUi);
                return;
            }

            MachineEntry entry;
            float machineDist;
            if (RaycastMachine(ray, out entry, out machineDist))
            {
                ToggleMachine(entry);
            }
        }

        private void ToggleRecipeUi(CookingTable_Recipe_UI recipeUi)
        {
            CookingTable table = registry.FindNearestTableForRecipe(recipeUi, 5.0f);
            if (table == null || table.ObjectIndex == 0)
            {
                ShowToast("附近未找到匹配的烹饪锅/榨汁机", 2.0f);
                return;
            }

            int currentBound;
            int targetIndex = (int)recipeUi.Recipe.RecipeIndex;
            bool binding = !(store.TryGetRecipeIndex(table.ObjectIndex, out currentBound) && currentBound == targetIndex);
            int nextIndex = binding ? targetIndex : -1;

            sync.SetRecipeBinding(table.ObjectIndex, nextIndex);
            if (binding)
                sync.SetMachineEnabled(table.ObjectIndex, (table is CookingTable_Juicer) ? MachineKind.Juicer : MachineKind.CookingPot, true);

            if (config.PlaySound && audio != null)
                audio.Play(binding);

            string recipeName = recipeUi.Recipe.Result != null && recipeUi.Recipe.Result.settings_Inventory != null
                ? recipeUi.Recipe.Result.settings_Inventory.DisplayName
                : ("配方 #" + targetIndex);

            ShowToast(binding
                ? ("已绑定自动配方：" + recipeName)
                : ("已取消自动配方：" + recipeName), 2.2f);
            MarkHighlightsDirty();
            nextHoverCheckTime = 0f;
        }

        private void ToggleMachine(MachineEntry entry)
        {
            bool current;
            if (entry.Kind == MachineKind.CookingPot || entry.Kind == MachineKind.Juicer)
            {
                bool ov;
                current = !(store.TryGetOverride(entry.ObjectIndex, out ov) && !ov);
            }
            else
            {
                current = MachineRegistry.IsMachineEnabled(entry.Kind, entry.ObjectIndex, store);
            }

            bool next = !current;
            sync.SetMachineEnabled(entry.ObjectIndex, entry.Kind, next);

            if (config.PlaySound && audio != null)
                audio.Play(next);

            string name = MachineRegistry.GetDisplayName(entry.Kind);
            ShowToast(name + "自动化：" + (next ? "已开启" : "已关闭"), 2.0f);
            MarkHighlightsDirty();
            PulseMachineBadge(entry.ObjectIndex);
            nextHoverCheckTime = 0f;
        }

        private void UpdateTargetCard()
        {
            Camera cam = GetMainCamera();
            if (cam == null) { HideCard(); return; }

            Ray ray = new Ray(cam.transform.position, cam.transform.forward);
            string keyHint = AutomationTheme.GetKeyDisplayName(config.GetMachineToggleKey());

            // 1. 配方纸优先
            CookingTable_Recipe_UI recipeUi = RaycastRecipeUi(ray);
            if (recipeUi != null && recipeUi.Recipe != null)
            {
                CookingTable table = registry.FindNearestTableForRecipe(recipeUi, 5.0f);
                if (table != null)
                {
                    int boundIdx;
                    bool isBound = store.TryGetRecipeIndex(table.ObjectIndex, out boundIdx)
                        && boundIdx == (int)recipeUi.Recipe.RecipeIndex;
                    string rName = recipeUi.Recipe.Result != null && recipeUi.Recipe.Result.settings_Inventory != null
                        ? recipeUi.Recipe.Result.settings_Inventory.DisplayName
                        : "配方";
                    ShowCard(
                        EmbeddedTextures.GetSprite("icon_recipe"),
                        "食谱 · " + rName,
                        isBound ? "★ 已设为自动配方" : "未绑定",
                        isBound ? AutomationTheme.InkGreen : AutomationTheme.InkMuted,
                        "绑定后自动投入材料并在熟后自动盛出",
                        IsLinkModeActive ? "连线模式中 · 请点击机器本体完成绑定" : ("[" + keyHint + "] 绑定/取消此配方   ·   [F7] 自动化中心"));
                    return;
                }
            }

            MachineEntry entry;
            float machineDist;
            bool hitMachine = RaycastMachine(ray, out entry, out machineDist);

            Storage_Small chest;
            float chestDist;
            bool hitChest = RaycastChest(ray, out chest, out chestDist);

            // 2. 箱子卡
            if (hitChest && (!hitMachine || chestDist <= machineDist))
            {
                ChestRole role;
                int boundCount;
                MachineDiagnostics.EvaluateChest(chest, store, registry, out role, out boundCount, chestSummaryScratch);
                string bindText = (boundCount == 0 || chestSummaryScratch.Count == 0)
                    ? "尚未绑定任何机器"
                    : ("已绑 " + boundCount + " 台：" + string.Join(" · ", chestSummaryScratch.ToArray()));
                string hintText = IsLinkModeActive
                    ? "当前正在连线模式 · 请左键机器绑定 / 右键解绑"
                    : "打开箱子点击右侧 🔗 连线   ·   按住 [Shift] 看连线";

                ShowCard(
                    AutomationTheme.GetRoleIcon(role),
                    "储物箱",
                    AutomationTheme.GetRoleLabel(role),
                    AutomationTheme.GetRoleColorOnParchment(role),
                    bindText,
                    hintText);
                return;
            }

            // 3. 机器状态诊断卡
            if (hitMachine)
            {
                MachineDiagnostic diag;
                MachineDiagnostics.Evaluate(entry, config, store, out diag);
                string title = MachineRegistry.GetDisplayName(entry.Kind) + "  (" + diag.BoundCount + "/2 箱)";
                string hint;
                if (IsLinkModeActive)
                {
                    bool boundHere = store.IsBound(entry.ObjectIndex, selectedChestId);
                    hint = boundHere
                        ? "[右键] 解绑此箱   ·   [Esc / Tab] 退出连线"
                        : (diag.BoundCount >= WorldStateStore.MaxBoundChestsPerMachine
                            ? "已满 2/2 箱 · 请先右键解绑其他箱"
                            : "[左键] 绑定到此机器   ·   [Esc / Tab] 退出连线");
                }
                else
                {
                    hint = "[" + keyHint + "] 开关自动化   ·   按住 [Shift] 看连线   ·   [F7] 总览";
                }

                ShowCard(
                    AutomationTheme.GetStatusIcon(diag.Level),
                    title,
                    diag.ShortStatus,
                    AutomationTheme.GetStatusTextColorOnParchment(diag.Level),
                    diag.Detail,
                    hint);
                return;
            }

            HideCard();
        }

        private void UpdateLinkLines()
        {
            Camera cam = GetMainCamera();
            if (cam == null) return;
            Vector3 camPos = cam.transform.position;
            Vector3 camFwd = cam.transform.forward;

            lineRenderer.BeginFrame();

            bool shiftHeld = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            bool drawAll = IsLinkModeActive || shiftHeld;

            if (!drawAll && config.AlwaysShowLinksOnHover)
            {
                Ray ray = new Ray(camPos, camFwd);
                MachineEntry hoverM;
                float md;
                Storage_Small hoverC;
                float cd;
                if (RaycastMachine(ray, out hoverM, out md) && hoverM.Transform != null)
                {
                    DrawMachineLinks(hoverM);
                }
                else if (RaycastChest(ray, out hoverC, out cd) && hoverC != null)
                {
                    DrawChestLinks(hoverC);
                }
            }
            else if (drawAll)
            {
                if (IsLinkModeActive && selectedChestRef != null)
                {
                    DrawLiveTether(camPos, camFwd);
                }

                Dictionary<uint, Storage_Small> chestMap = BuildChestLookup();
                foreach (KeyValuePair<uint, MachineEntry> kv in registry.AllMachines)
                {
                    MachineEntry m = kv.Value;
                    if (m.Transform == null) continue;
                    if ((m.Transform.position - camPos).sqrMagnitude > LinkLineRangeSqr) continue;

                    store.GetBoundChests(m.ObjectIndex, linkChestIdBuffer);
                    for (int i = 0; i < linkChestIdBuffer.Count; i++)
                    {
                        uint cid = linkChestIdBuffer[i];
                        Storage_Small ch;
                        if (!chestMap.TryGetValue(cid, out ch) || ch == null) continue;
                        ChestRole role = store.GetChestRole(cid);
                        bool highlight = IsLinkModeActive && cid == selectedChestId;
                        Color col = LinkLineRenderer.GetRoleLineColor(role);
                        lineRenderer.DrawArc(
                            ch.transform.position + new Vector3(0f, 0.55f, 0f),
                            m.Transform.position + new Vector3(0f, 0.65f, 0f),
                            col,
                            highlight ? 0.055f : 0.036f,
                            highlight);
                    }
                }
            }

            lineRenderer.EndFrame(camPos, camFwd);
        }

        private void DrawLiveTether(Vector3 camPos, Vector3 camFwd)
        {
            Vector3 start = selectedChestRef.transform.position + new Vector3(0f, 0.65f, 0f);
            Ray ray = new Ray(camPos, camFwd);
            MachineEntry m;
            float d;
            Vector3 end = camPos + camFwd * 3.2f;
            Color col = AutomationTheme.LineBothColor;

            if (RaycastMachine(ray, out m, out d) && m.Transform != null)
            {
                end = m.Transform.position + new Vector3(0f, 0.7f, 0f);
                if (store.IsBound(m.ObjectIndex, selectedChestId))
                    col = AutomationTheme.LineOutputColor;
                else if (store.GetBoundChestCount(m.ObjectIndex) >= WorldStateStore.MaxBoundChestsPerMachine)
                    col = AutomationTheme.LineDangerColor;
                else
                    col = new Color(1.0f, 0.90f, 0.35f, 0.98f);
            }

            lineRenderer.DrawArc(start, end, col, 0.055f, true);
        }

        private void DrawMachineLinks(MachineEntry m)
        {
            Dictionary<uint, Storage_Small> chestMap = BuildChestLookup();
            store.GetBoundChests(m.ObjectIndex, linkChestIdBuffer);
            for (int i = 0; i < linkChestIdBuffer.Count; i++)
            {
                uint cid = linkChestIdBuffer[i];
                Storage_Small ch;
                if (!chestMap.TryGetValue(cid, out ch) || ch == null) continue;
                Color col = LinkLineRenderer.GetRoleLineColor(store.GetChestRole(cid));
                lineRenderer.DrawArc(
                    ch.transform.position + new Vector3(0f, 0.55f, 0f),
                    m.Transform.position + new Vector3(0f, 0.65f, 0f),
                    col, 0.04f, false);
            }
        }

        private void DrawChestLinks(Storage_Small chest)
        {
            store.CollectMachinesBoundToChest(chest.ObjectIndex, linkChestIdBuffer);
            Color col = LinkLineRenderer.GetRoleLineColor(store.GetChestRole(chest.ObjectIndex));
            Vector3 cPos = chest.transform.position + new Vector3(0f, 0.55f, 0f);
            for (int i = 0; i < linkChestIdBuffer.Count; i++)
            {
                MachineEntry m;
                if (!registry.TryGetMachine(linkChestIdBuffer[i], out m) || m.Transform == null) continue;
                lineRenderer.DrawArc(cPos, m.Transform.position + new Vector3(0f, 0.65f, 0f), col, 0.04f, false);
            }
        }

        private static Dictionary<uint, Storage_Small> BuildChestLookup()
        {
            Dictionary<uint, Storage_Small> map = new Dictionary<uint, Storage_Small>();
            List<Storage_Small> all = StorageManager.allStorages;
            if (all == null) return map;
            for (int i = 0; i < all.Count; i++)
            {
                Storage_Small c = all[i];
                if (c != null && c.ObjectIndex != 0)
                    map[c.ObjectIndex] = c;
            }
            return map;
        }

        private void UpdateBillboardRotations()
        {
            Camera cam = GetMainCamera();
            if (cam == null) return;

            Quaternion camRot = cam.transform.rotation;
            Vector3 camPos = cam.transform.position;
            float now = Time.unscaledTime;

            foreach (KeyValuePair<CookingTable_Recipe_UI, BadgeVisual> kv in highlightBadges)
                UpdateProximityBadge(kv.Value, camPos, camRot, now, false);

            foreach (KeyValuePair<uint, BadgeVisual> kv in machineBadges)
                UpdateProximityBadge(kv.Value, camPos, camRot, now, IsLinkModeActive);

            foreach (KeyValuePair<uint, BadgeVisual> kv in chestBadges)
                UpdateProximityBadge(kv.Value, camPos, camRot, now, IsLinkModeActive && kv.Key == selectedChestId);
        }

        private static void UpdateProximityBadge(
            BadgeVisual visual,
            Vector3 camPos,
            Quaternion camRot,
            float now,
            bool forceVisibleInRange)
        {
            if (visual == null || visual.Root == null) return;
            GameObject go = visual.Root;
            float distSqr = (go.transform.position - camPos).sqrMagnitude;

            bool visible;
            if (forceVisibleInRange)
            {
                visible = distSqr <= BindModeVisibleDistSqr;
            }
            else
            {
                if (distSqr > BadgeRearmDistSqr)
                    visual.Armed = true;
                else if (visual.Armed && distSqr <= BadgeTriggerDistSqr)
                {
                    visual.Armed = false;
                    visual.HideAtTime = now + BadgeShowDuration;
                }
                visible = (now < visual.HideAtTime) && (distSqr <= BadgeRearmDistSqr);
            }

            if (go.activeSelf != visible)
                go.SetActive(visible);
            if (visible)
                go.transform.rotation = camRot;
        }

        private CookingTable_Recipe_UI RaycastRecipeUi(Ray ray)
        {
            int count = Physics.RaycastNonAlloc(ray, hitBuffer, RayDistance, ~0, QueryTriggerInteraction.Collide);
            float bestPhysDist = float.MaxValue;
            CookingTable_Recipe_UI physUi = null;

            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = hitBuffer[i];
                if (hit.collider == null || hit.distance >= bestPhysDist) continue;
                CookingTable_Recipe_UI ui = hit.collider.GetComponentInParent<CookingTable_Recipe_UI>();
                if (ui != null && ui.Recipe != null)
                {
                    bestPhysDist = hit.distance;
                    physUi = ui;
                }
            }
            if (physUi != null) return physUi;

            registry.RefreshIfDue(false);
            IReadOnlyList<CookingTable_Recipe_UI> uis = registry.RecipeUis;
            float bestDist = RayDistance;
            CookingTable_Recipe_UI best = null;

            for (int i = 0; i < uis.Count; i++)
            {
                CookingTable_Recipe_UI ui = uis[i];
                if (ui == null || !ui.gameObject.activeInHierarchy || ui.Recipe == null) continue;
                Renderer rend = ui.paperRenderer != null ? ui.paperRenderer : ui.GetComponentInChildren<Renderer>();
                if (rend == null) continue;

                Bounds b = rend.bounds;
                b.Expand(0.08f);
                float dist;
                if (b.IntersectRay(ray, out dist) && dist <= bestDist)
                {
                    bestDist = dist;
                    best = ui;
                }
            }

            return best;
        }

        private bool RaycastChest(Ray ray, out Storage_Small chest, out float bestDist)
        {
            chest = null;
            bestDist = float.MaxValue;
            int count = Physics.RaycastNonAlloc(ray, hitBuffer, RayDistance, ~0, QueryTriggerInteraction.Collide);
            if (count <= 0) return false;

            bool found = false;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = hitBuffer[i];
                if (hit.collider == null || hit.distance >= bestDist) continue;

                Storage_Small cand = hit.collider.GetComponentInParent<Storage_Small>();
                if (cand == null || cand.ObjectIndex == 0) continue;
                Inventory inv = cand.GetInventoryReference();
                if (inv == null || inv is Inventory_Trashcan) continue;

                bestDist = hit.distance;
                chest = cand;
                found = true;
            }
            return found;
        }

        private bool RaycastMachine(Ray ray, out MachineEntry entry, out float bestDist)
        {
            entry = default(MachineEntry);
            bestDist = float.MaxValue;
            int count = Physics.RaycastNonAlloc(ray, hitBuffer, RayDistance, ~0, QueryTriggerInteraction.Collide);
            if (count <= 0) return false;

            bool found = false;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = hitBuffer[i];
                if (hit.collider == null || hit.distance >= bestDist) continue;

                MachineEntry candidate;
                if (TryExtractMachine(hit.collider.transform, out candidate))
                {
                    bestDist = hit.distance;
                    entry = candidate;
                    found = true;
                }
            }
            return found;
        }

        private static bool TryExtractMachine(Transform t, out MachineEntry entry)
        {
            entry = default(MachineEntry);
            if (t == null) return false;

            Block_CookingStand stand = t.GetComponentInParent<Block_CookingStand>();
            CookingStand net = t.GetComponentInParent<CookingStand>();
            if (stand == null && net != null)
                stand = net.blockCookingStand;
            if (stand != null && !(stand is Block_CookingStand_Purifier))
            {
                if (net == null) net = stand.GetComponentInParent<CookingStand>();
                if (net != null && net.ObjectIndex != 0)
                {
                    entry = new MachineEntry
                    {
                        ObjectIndex = net.ObjectIndex,
                        Kind = MachineRegistry.ClassifyStand(stand),
                        Component = stand,
                        StandNetwork = net,
                        Transform = stand.transform,
                    };
                    return true;
                }
            }

            CookingTable table = t.GetComponentInParent<CookingTable>();
            if (table != null && table.ObjectIndex != 0)
            {
                entry = new MachineEntry
                {
                    ObjectIndex = table.ObjectIndex,
                    Kind = (table is CookingTable_Juicer) ? MachineKind.Juicer : MachineKind.CookingPot,
                    Component = table,
                    Transform = table.transform,
                };
                return true;
            }

            Placeable_BiofuelExtractor bio = t.GetComponentInParent<Placeable_BiofuelExtractor>();
            if (bio != null && bio.ObjectIndex != 0)
            {
                entry = new MachineEntry
                {
                    ObjectIndex = bio.ObjectIndex,
                    Kind = MachineKind.BiofuelExtractor,
                    Component = bio,
                    Transform = bio.transform,
                };
                return true;
            }

            Placeable_RecyclerExtractor rec = t.GetComponentInParent<Placeable_RecyclerExtractor>();
            if (rec != null && rec.ObjectIndex != 0)
            {
                entry = new MachineEntry
                {
                    ObjectIndex = rec.ObjectIndex,
                    Kind = MachineKind.Recycler,
                    Component = rec,
                    Transform = rec.transform,
                };
                return true;
            }

            return false;
        }

        private void SyncRecipeHighlights()
        {
            registry.RefreshIfDue(false);
            desiredHighlighted.Clear();

            IReadOnlyList<CookingTable> tables = registry.CookingTables;
            IReadOnlyList<CookingTable_Recipe_UI> uis = registry.RecipeUis;

            for (int i = 0; i < tables.Count; i++)
            {
                CookingTable table = tables[i];
                if (table == null || table.ObjectIndex == 0) continue;

                int boundIdx;
                if (!store.TryGetRecipeIndex(table.ObjectIndex, out boundIdx) || boundIdx < 0)
                    continue;

                Vector3 tablePos = table.transform.position;
                for (int j = 0; j < uis.Count; j++)
                {
                    CookingTable_Recipe_UI ui = uis[j];
                    if (ui == null || ui.Recipe == null) continue;
                    if (ui.Recipe.recipeType != table.cookingType) continue;
                    if ((int)ui.Recipe.RecipeIndex != boundIdx) continue;

                    CookingTable owner = ui.GetComponentInParent<CookingTable>();
                    bool matches = (owner == table) || (owner == null && (ui.transform.position - tablePos).sqrMagnitude <= 25f);
                    if (matches)
                        desiredHighlighted.Add(ui);
                }
            }

            staleUis.Clear();
            foreach (KeyValuePair<CookingTable_Recipe_UI, BadgeVisual> kv in highlightBadges)
            {
                if (kv.Key == null || !desiredHighlighted.Contains(kv.Key))
                {
                    if (kv.Value != null && kv.Value.Root != null) Object.Destroy(kv.Value.Root);
                    staleUis.Add(kv.Key);
                }
            }
            for (int i = 0; i < staleUis.Count; i++)
                highlightBadges.Remove(staleUis[i]);

            foreach (CookingTable_Recipe_UI ui in desiredHighlighted)
            {
                if (!highlightBadges.ContainsKey(ui))
                    highlightBadges[ui] = CreateWorldBadge(ui.transform, new Vector3(0f, 0.24f, 0f),
                        EmbeddedTextures.GetSprite("icon_recipe"), "自动配方", AutomationTheme.GoldLabel, false);
            }
        }

        private void SyncMachineBadges()
        {
            desiredMachines.Clear();

            if (config.Enabled && (config.ShowMachineBadges || IsLinkModeActive))
            {
                foreach (KeyValuePair<uint, MachineEntry> kv in registry.AllMachines)
                {
                    MachineEntry entry = kv.Value;
                    if (entry.Component == null || entry.Transform == null) continue;
                    if (IsLinkModeActive)
                    {
                        desiredMachines.Add(entry.ObjectIndex);
                    }
                    else if (entry.Kind == MachineKind.CookingPot || entry.Kind == MachineKind.Juicer)
                    {
                        bool ov;
                        bool manuallyOff = store.TryGetOverride(entry.ObjectIndex, out ov) && !ov;
                        if (!manuallyOff && store.GetBoundChestCount(entry.ObjectIndex) > 0)
                            desiredMachines.Add(entry.ObjectIndex);
                    }
                    else if (MachineRegistry.IsMachineEnabled(entry.Kind, entry.ObjectIndex, store))
                    {
                        desiredMachines.Add(entry.ObjectIndex);
                    }
                }
            }

            staleMachineIds.Clear();
            foreach (KeyValuePair<uint, BadgeVisual> kv in machineBadges)
            {
                if (kv.Value == null || kv.Value.Root == null || !desiredMachines.Contains(kv.Key))
                {
                    if (kv.Value != null && kv.Value.Root != null) Object.Destroy(kv.Value.Root);
                    staleMachineIds.Add(kv.Key);
                }
            }
            for (int i = 0; i < staleMachineIds.Count; i++)
                machineBadges.Remove(staleMachineIds[i]);

            foreach (uint id in desiredMachines)
            {
                MachineEntry entry;
                if (!registry.TryGetMachine(id, out entry) || entry.Transform == null) continue;

                Sprite icon;
                string text;
                Color textColor;
                bool activeBg = false;
                int boundCount = store.GetBoundChestCount(id);

                if (IsLinkModeActive)
                {
                    if (store.IsBound(id, selectedChestId))
                    {
                        icon = EmbeddedTextures.GetSprite("icon_link");
                        text = "已连 (" + boundCount + "/2)";
                        textColor = AutomationTheme.EmeraldBright;
                        activeBg = true;
                    }
                    else if (boundCount >= WorldStateStore.MaxBoundChestsPerMachine)
                    {
                        icon = EmbeddedTextures.GetSprite("icon_status_err");
                        text = "已满 (2/2)";
                        textColor = AutomationTheme.CrimsonBright;
                    }
                    else
                    {
                        icon = EmbeddedTextures.GetSprite("icon_gear");
                        text = "可连 (" + boundCount + "/2)";
                        textColor = AutomationTheme.GoldLabel;
                    }
                }
                else
                {
                    MachineDiagnostic diag;
                    MachineDiagnostics.Evaluate(entry, config, store, out diag);
                    icon = AutomationTheme.GetStatusIcon(diag.Level);
                    text = diag.ShortStatus;
                    textColor = AutomationTheme.GetStatusTextColorOnDark(diag.Level);
                }

                BadgeVisual visual;
                if (!machineBadges.TryGetValue(id, out visual) || visual == null || visual.Root == null)
                {
                    Vector3 worldPos = ComputeTransformBadgePosition(entry.Transform);
                    Vector3 localOffset = entry.Transform.InverseTransformPoint(worldPos);
                    visual = CreateWorldBadge(entry.Transform, localOffset, icon, text, textColor, activeBg);
                    machineBadges[id] = visual;
                }
                else
                {
                    UpdateWorldBadge(visual, icon, text, textColor, activeBg);
                }
            }
        }

        private void SyncChestBadges()
        {
            desiredChests.Clear();
            List<Storage_Small> all = StorageManager.allStorages;
            Dictionary<uint, Storage_Small> chestLookup = null;

            if (config.Enabled && (config.ShowMachineBadges || IsLinkModeActive) && all != null)
            {
                chestLookup = new Dictionary<uint, Storage_Small>(all.Count);
                for (int i = 0; i < all.Count; i++)
                {
                    Storage_Small c = all[i];
                    if (c == null || c.ObjectIndex == 0) continue;
                    Inventory inv = c.GetInventoryReference();
                    if (inv == null || inv is Inventory_Trashcan) continue;

                    ChestRole role = store.GetChestRole(c.ObjectIndex);
                    bool isSelected = (c.ObjectIndex == selectedChestId);
                    bool hasBound = store.HasAnyBoundMachine(c.ObjectIndex);
                    if (isSelected || role != ChestRole.None || hasBound)
                    {
                        desiredChests.Add(c.ObjectIndex);
                        chestLookup[c.ObjectIndex] = c;
                    }
                }
            }

            staleChestIds.Clear();
            foreach (KeyValuePair<uint, BadgeVisual> kv in chestBadges)
            {
                if (kv.Value == null || kv.Value.Root == null || !desiredChests.Contains(kv.Key))
                {
                    if (kv.Value != null && kv.Value.Root != null) Object.Destroy(kv.Value.Root);
                    staleChestIds.Add(kv.Key);
                }
            }
            for (int i = 0; i < staleChestIds.Count; i++)
                chestBadges.Remove(staleChestIds[i]);

            if (chestLookup == null) return;

            foreach (uint cid in desiredChests)
            {
                Storage_Small chest;
                if (!chestLookup.TryGetValue(cid, out chest) || chest == null) continue;

                ChestRole role = store.GetChestRole(cid);
                bool isSelected = (cid == selectedChestId);
                Sprite icon = isSelected ? EmbeddedTextures.GetSprite("icon_link") : AutomationTheme.GetRoleIcon(role);
                string text = isSelected ? "连线源箱" : AutomationTheme.GetRoleLabel(role);
                Color textColor = isSelected ? AutomationTheme.GoldLabel : AutomationTheme.CreamText;

                BadgeVisual visual;
                if (!chestBadges.TryGetValue(cid, out visual) || visual == null || visual.Root == null)
                {
                    Vector3 worldPos = ComputeTransformBadgePosition(chest.transform);
                    Vector3 localOffset = chest.transform.InverseTransformPoint(worldPos);
                    visual = CreateWorldBadge(chest.transform, localOffset, icon, text, textColor, isSelected);
                    chestBadges[cid] = visual;
                }
                else
                {
                    UpdateWorldBadge(visual, icon, text, textColor, isSelected);
                }
            }
        }

        private static Vector3 ComputeTransformBadgePosition(Transform tr)
        {
            Renderer[] rends = tr.GetComponentsInChildren<Renderer>();
            if (rends != null && rends.Length > 0)
            {
                Bounds combined = rends[0].bounds;
                for (int i = 1; i < rends.Length; i++)
                {
                    if (rends[i] != null)
                        combined.Encapsulate(rends[i].bounds);
                }
                return new Vector3(combined.center.x, combined.max.y + 0.22f, combined.center.z);
            }
            return tr.position + new Vector3(0f, 1.25f, 0f);
        }

        private static void UpdateWorldBadge(BadgeVisual visual, Sprite icon, string text, Color textColor, bool activeBg)
        {
            if (visual == null) return;
            if (visual.Bg != null)
                AutomationTheme.ApplyBtnBg(visual.Bg, activeBg);
            if (visual.Icon != null && icon != null && visual.Icon.sprite != icon)
                visual.Icon.sprite = icon;
            if (visual.Label != null)
            {
                if (visual.Label.text != text) visual.Label.text = text;
                if (visual.Label.color != textColor) visual.Label.color = textColor;
            }
        }

        private static BadgeVisual CreateWorldBadge(
            Transform parent,
            Vector3 localOffset,
            Sprite icon,
            string text,
            Color textColor,
            bool activeBg)
        {
            GameObject root = new GameObject("RaftAutomation_WorldBadge");
            root.transform.SetParent(parent, false);
            root.transform.localPosition = localOffset;
            root.transform.localRotation = Quaternion.identity;
            root.transform.localScale = new Vector3(0.0026f, 0.0026f, 0.0026f);

            Canvas canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;

            RectTransform rt = root.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(158f, 42f);

            Image bg = root.AddComponent<Image>();
            AutomationTheme.ApplyBtnBg(bg, activeBg);
            bg.raycastTarget = false;

            GameObject icoGo = new GameObject("Icon");
            icoGo.transform.SetParent(root.transform, false);
            RectTransform irt = icoGo.AddComponent<RectTransform>();
            irt.anchoredPosition = new Vector2(-52f, 0f);
            irt.sizeDelta = new Vector2(28f, 28f);
            Image icoImg = icoGo.AddComponent<Image>();
            icoImg.sprite = icon;
            icoImg.raycastTarget = false;

            GameObject textGo = new GameObject("Label");
            textGo.transform.SetParent(root.transform, false);
            RectTransform trt = textGo.AddComponent<RectTransform>();
            trt.anchoredPosition = new Vector2(16f, 0f);
            trt.sizeDelta = new Vector2(106f, 32f);

            Text label = textGo.AddComponent<Text>();
            label.font = AutomationTheme.GetUiFont();
            label.fontSize = 18;
            label.fontStyle = FontStyle.Bold;
            label.alignment = TextAnchor.MiddleCenter;
            label.color = textColor;
            label.text = text;
            label.raycastTarget = false;

            root.SetActive(false);
            return new BadgeVisual { Root = root, Bg = bg, Icon = icoImg, Label = label };
        }

        private void EnsureCardUi()
        {
            if (cardRoot != null) return;
            Font font = AutomationTheme.GetUiFont();

            cardRoot = new GameObject("RaftAutomation_TargetCard");
            Object.DontDestroyOnLoad(cardRoot);

            Canvas canvas = cardRoot.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 148;

            CanvasScaler scaler = cardRoot.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);

            GameObject box = new GameObject("Card");
            box.transform.SetParent(cardRoot.transform, false);
            RectTransform brt = box.AddComponent<RectTransform>();
            brt.anchorMin = new Vector2(0.5f, 0.19f);
            brt.anchorMax = new Vector2(0.5f, 0.19f);
            brt.pivot = new Vector2(0.5f, 0.5f);
            brt.sizeDelta = new Vector2(450f, 108f);

            Image bg = box.AddComponent<Image>();
            AutomationTheme.ApplyCardBg(bg);
            bg.raycastTarget = false;

            GameObject icoGo = new GameObject("Icon");
            icoGo.transform.SetParent(box.transform, false);
            RectTransform irt = icoGo.AddComponent<RectTransform>();
            irt.anchoredPosition = new Vector2(-180f, 14f);
            irt.sizeDelta = new Vector2(42f, 42f);
            cardIcon = icoGo.AddComponent<Image>();
            cardIcon.raycastTarget = false;

            cardTitle = CreateOverlayText(box.transform, font, 19, FontStyle.Bold,
                AutomationTheme.InkDark, new Vector2(-28f, 24f), new Vector2(236f, 28f), TextAnchor.MiddleLeft);

            cardStatus = CreateOverlayText(box.transform, font, 17, FontStyle.Bold,
                AutomationTheme.InkGreen, new Vector2(142f, 24f), new Vector2(118f, 28f), TextAnchor.MiddleRight);

            cardDetail = CreateOverlayText(box.transform, font, 14, FontStyle.Normal,
                AutomationTheme.InkMuted, new Vector2(22f, -3f), new Vector2(342f, 26f), TextAnchor.MiddleLeft);

            cardHint = CreateOverlayText(box.transform, font, 13, FontStyle.Bold,
                AutomationTheme.InkDark, new Vector2(0f, -31f), new Vector2(404f, 24f), TextAnchor.MiddleCenter);

            cardRoot.SetActive(false);
        }

        private void ShowCard(Sprite icon, string title, string status, Color statusColor, string detail, string hint)
        {
            EnsureCardUi();
            if (cardIcon != null && icon != null) cardIcon.sprite = icon;
            if (cardTitle != null) cardTitle.text = title;
            if (cardStatus != null)
            {
                cardStatus.text = status;
                cardStatus.color = statusColor;
            }
            if (cardDetail != null) cardDetail.text = detail;
            if (cardHint != null) cardHint.text = hint;
            if (!cardRoot.activeSelf) cardRoot.SetActive(true);
        }

        private void HideCard()
        {
            if (cardRoot != null && cardRoot.activeSelf)
                cardRoot.SetActive(false);
        }

        private void UpdateBannerUi()
        {
            EnsureBannerUi();
            ChestRole role = selectedChestId != 0 ? store.GetChestRole(selectedChestId) : ChestRole.None;
            if (bannerText != null)
            {
                bannerText.text = "3D 连线绑定中（来源箱：" + AutomationTheme.GetRoleLabel(role)
                    + "）   |   左键 绑定机器   ·   右键 解绑机器   ·   Esc / Tab 退出";
            }
            if (!bannerRoot.activeSelf)
                bannerRoot.SetActive(true);
        }

        private void EnsureBannerUi()
        {
            if (bannerRoot != null) return;
            Font font = AutomationTheme.GetUiFont();

            bannerRoot = new GameObject("RaftAutomation_LinkBanner");
            Object.DontDestroyOnLoad(bannerRoot);

            Canvas canvas = bannerRoot.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 155;

            CanvasScaler scaler = bannerRoot.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);

            GameObject box = new GameObject("Box");
            box.transform.SetParent(bannerRoot.transform, false);
            RectTransform brt = box.AddComponent<RectTransform>();
            brt.anchorMin = new Vector2(0.5f, 0.92f);
            brt.anchorMax = new Vector2(0.5f, 0.92f);
            brt.pivot = new Vector2(0.5f, 0.5f);
            brt.sizeDelta = new Vector2(740f, 52f);

            Image bg = box.AddComponent<Image>();
            AutomationTheme.ApplyBannerBg(bg);
            bg.raycastTarget = false;

            GameObject icoGo = new GameObject("Icon");
            icoGo.transform.SetParent(box.transform, false);
            RectTransform irt = icoGo.AddComponent<RectTransform>();
            irt.anchoredPosition = new Vector2(-334f, 0f);
            irt.sizeDelta = new Vector2(30f, 30f);
            bannerIcon = icoGo.AddComponent<Image>();
            bannerIcon.sprite = EmbeddedTextures.GetSprite("icon_link");
            bannerIcon.raycastTarget = false;

            bannerText = CreateOverlayText(box.transform, font, 17, FontStyle.Bold,
                AutomationTheme.GoldLabel, new Vector2(18f, 0f), new Vector2(666f, 36f), TextAnchor.MiddleCenter);

            bannerRoot.SetActive(false);
        }

        private void HideBanner()
        {
            if (bannerRoot != null && bannerRoot.activeSelf)
                bannerRoot.SetActive(false);
        }

        private void ShowToast(string msg, float seconds)
        {
            EnsureToastUi();
            toastExpireTime = Time.unscaledTime + seconds;
            if (toastText != null) toastText.text = msg;
            if (!toastRoot.activeSelf) toastRoot.SetActive(true);
        }

        private void EnsureToastUi()
        {
            if (toastRoot != null) return;
            Font font = AutomationTheme.GetUiFont();

            toastRoot = new GameObject("RaftAutomation_Toast");
            Object.DontDestroyOnLoad(toastRoot);

            Canvas canvas = toastRoot.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 156;

            CanvasScaler scaler = toastRoot.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);

            GameObject box = new GameObject("Box");
            box.transform.SetParent(toastRoot.transform, false);
            RectTransform brt = box.AddComponent<RectTransform>();
            brt.anchorMin = new Vector2(0.5f, 0.84f);
            brt.anchorMax = new Vector2(0.5f, 0.84f);
            brt.pivot = new Vector2(0.5f, 0.5f);
            brt.sizeDelta = new Vector2(540f, 44f);

            Image bg = box.AddComponent<Image>();
            AutomationTheme.ApplyBannerBg(bg);
            bg.raycastTarget = false;

            toastText = CreateOverlayText(box.transform, font, 16, FontStyle.Bold,
                AutomationTheme.CreamText, Vector2.zero, new Vector2(500f, 32f), TextAnchor.MiddleCenter);

            toastRoot.SetActive(false);
        }

        private void HideToast()
        {
            if (toastRoot != null && toastRoot.activeSelf)
                toastRoot.SetActive(false);
        }

        private static Text CreateOverlayText(
            Transform parent,
            Font font,
            int fontSize,
            FontStyle style,
            Color color,
            Vector2 pos,
            Vector2 size,
            TextAnchor align)
        {
            GameObject tgo = new GameObject("Text");
            tgo.transform.SetParent(parent, false);
            RectTransform trt = tgo.AddComponent<RectTransform>();
            trt.anchoredPosition = pos;
            trt.sizeDelta = size;
            Text t = tgo.AddComponent<Text>();
            t.font = font;
            t.fontSize = fontSize;
            t.fontStyle = style;
            t.color = color;
            t.alignment = align;
            t.raycastTarget = false;
            return t;
        }

        private Camera GetMainCamera()
        {
            if (cachedCam == null && Time.unscaledTime >= nextCamLookupTime)
            {
                nextCamLookupTime = Time.unscaledTime + 1.0f;
                cachedCam = Camera.main;
            }
            return cachedCam;
        }

        public void ClearHighlights()
        {
            ExitLinkMode(false);
            HideCard();
            HideBanner();
            HideToast();
            lineRenderer.HideAll();

            foreach (KeyValuePair<CookingTable_Recipe_UI, BadgeVisual> kv in highlightBadges)
            {
                if (kv.Value != null && kv.Value.Root != null) Object.Destroy(kv.Value.Root);
            }
            highlightBadges.Clear();
            desiredHighlighted.Clear();

            foreach (KeyValuePair<uint, BadgeVisual> kv in machineBadges)
            {
                if (kv.Value != null && kv.Value.Root != null) Object.Destroy(kv.Value.Root);
            }
            machineBadges.Clear();
            desiredMachines.Clear();

            foreach (KeyValuePair<uint, BadgeVisual> kv in chestBadges)
            {
                if (kv.Value != null && kv.Value.Root != null) Object.Destroy(kv.Value.Root);
            }
            chestBadges.Clear();
            desiredChests.Clear();
        }

        public void Dispose()
        {
            ClearHighlights();
            lineRenderer.Dispose();
            if (cardRoot != null) { Object.Destroy(cardRoot); cardRoot = null; }
            if (bannerRoot != null) { Object.Destroy(bannerRoot); bannerRoot = null; }
            if (toastRoot != null) { Object.Destroy(toastRoot); toastRoot = null; }
            cardIcon = null;
            cardTitle = null;
            cardStatus = null;
            cardDetail = null;
            cardHint = null;
            bannerIcon = null;
            bannerText = null;
            toastText = null;
        }
    }
}
