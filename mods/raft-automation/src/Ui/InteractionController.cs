using System.Collections.Generic;
using HarmonyLib;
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
            public Text Label;
            public bool Armed = true;
            public float HideAtTime;
        }

        private const float RayDistance = 4.5f;
        private const float BadgeTriggerDistSqr = 12.25f; // 3.5m 靠近触发
        private const float BadgeRearmDistSqr = 25.0f;    // 5.0m 离开重置
        private const float BadgeShowDuration = 3.0f;     // 显示 3 秒自动隐藏
        private const float BindModeVisibleDistSqr = 64.0f; // 绑定模式 8m 内显示

        private readonly AutomationConfig config;
        private readonly WorldStateStore store;
        private readonly MachineRegistry registry;
        private readonly AutomationSync sync;
        private readonly AudioFeedback audio;

        private readonly Dictionary<CookingTable_Recipe_UI, BadgeVisual> highlightBadges = new Dictionary<CookingTable_Recipe_UI, BadgeVisual>();
        private readonly HashSet<CookingTable_Recipe_UI> desiredHighlighted = new HashSet<CookingTable_Recipe_UI>();
        private readonly List<CookingTable_Recipe_UI> staleUis = new List<CookingTable_Recipe_UI>();

        private readonly Dictionary<uint, BadgeVisual> machineBadges = new Dictionary<uint, BadgeVisual>();
        private readonly HashSet<uint> desiredMachines = new HashSet<uint>();
        private readonly List<uint> staleMachineIds = new List<uint>();

        private readonly Dictionary<uint, BadgeVisual> chestBadges = new Dictionary<uint, BadgeVisual>();
        private readonly HashSet<uint> desiredChests = new HashSet<uint>();
        private readonly List<uint> staleChestIds = new List<uint>();

        private readonly RaycastHit[] hitBuffer = new RaycastHit[16];

        private Camera cachedCam;
        private float nextCamLookupTime;
        private float nextHoverCheckTime;
        private float nextHighlightSyncTime;

        private uint selectedChestId;
        private Storage_Small selectedChestRef;

        private static bool suppressUseItemThisFrame;

        // 轻量 HUD 提示条
        private GameObject hudRoot;
        private Text hudText;
        private Image hudBg;
        private string lastHudMsg = "";
        private string toastMsg = "";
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
            System.Reflection.MethodInfo useItemUpdate = AccessTools.Method(typeof(UseItemController), "Update");
            if (useItemUpdate != null)
            {
                harmony.Patch(
                    useItemUpdate,
                    prefix: new HarmonyMethod(typeof(InteractionController), "PrefixUseItemUpdate"));
            }
        }

        private static bool PrefixUseItemUpdate()
        {
            if (suppressUseItemThisFrame)
            {
                suppressUseItemThisFrame = false;
                return false;
            }
            return true;
        }

        public void MarkHighlightsDirty()
        {
            nextHighlightSyncTime = 0f;
        }

        public void Tick(bool settingsOpen)
        {
            suppressUseItemThisFrame = false;

            if (!ModMeta.IsInWorld())
            {
                ExitBindMode(false);
                HideHud();
                return;
            }

            if (selectedChestId != 0 && (selectedChestRef == null || settingsOpen || CanvasHelper.ActiveMenu != MenuType.None || Input.GetKeyDown(KeyCode.Escape)))
                ExitBindMode(true);

            if (Time.unscaledTime >= nextHighlightSyncTime)
            {
                nextHighlightSyncTime = Time.unscaledTime + 0.8f;
                SyncRecipeHighlights();
                SyncMachineBadges();
                SyncChestBadges();
            }

            UpdateBillboardRotations();

            if (settingsOpen || CanvasHelper.ActiveMenu != MenuType.None)
            {
                HideHud();
                return;
            }

            bool shiftHeld = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            bool triggerPressed = false;
            if (config.ToggleWithShiftRightClick && shiftHeld && Input.GetMouseButtonDown(1))
                triggerPressed = true;
            else
            {
                KeyCode alt = config.GetAlternateToggleKey();
                if (alt != KeyCode.None && Input.GetKeyDown(alt))
                    triggerPressed = true;
            }

            if (triggerPressed)
                HandleToggleAttempt();

            if (Time.unscaledTime < toastExpireTime && !string.IsNullOrEmpty(toastMsg))
            {
                ShowHud(toastMsg);
                return;
            }

            if (selectedChestId != 0)
            {
                if (Time.unscaledTime >= nextHoverCheckTime)
                {
                    nextHoverCheckTime = Time.unscaledTime + 0.1f;
                    UpdateBindModePrompt();
                }
            }
            else if (shiftHeld && config.ToggleWithShiftRightClick)
            {
                if (Time.unscaledTime >= nextHoverCheckTime)
                {
                    nextHoverCheckTime = Time.unscaledTime + 0.1f;
                    UpdateHoverPrompt();
                }
            }
            else
            {
                HideHud();
            }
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

        private void ExitBindMode(bool dirty)
        {
            if (selectedChestId == 0 && selectedChestRef == null) return;
            selectedChestId = 0;
            selectedChestRef = null;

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

        private void UpdateBillboardRotations()
        {
            Camera cam = GetMainCamera();
            if (cam == null) return;

            Quaternion camRot = cam.transform.rotation;
            Vector3 camPos = cam.transform.position;
            float now = Time.unscaledTime;
            bool inBindMode = selectedChestId != 0;

            foreach (KeyValuePair<CookingTable_Recipe_UI, BadgeVisual> kv in highlightBadges)
            {
                UpdateProximityBadge(kv.Value, camPos, camRot, now, false);
            }

            foreach (KeyValuePair<uint, BadgeVisual> kv in machineBadges)
            {
                UpdateProximityBadge(kv.Value, camPos, camRot, now, inBindMode);
            }

            foreach (KeyValuePair<uint, BadgeVisual> kv in chestBadges)
            {
                bool forceShow = inBindMode && kv.Key == selectedChestId;
                UpdateProximityBadge(kv.Value, camPos, camRot, now, forceShow);
            }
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

        private void HandleToggleAttempt()
        {
            Camera cam = GetMainCamera();
            if (cam == null) return;

            Ray ray = new Ray(cam.transform.position, cam.transform.forward);
            CookingTable_Recipe_UI recipeUi = RaycastRecipeUi(ray);
            if (recipeUi != null && recipeUi.Recipe != null)
            {
                suppressUseItemThisFrame = true;
                ToggleRecipeUi(recipeUi);
                return;
            }

            MachineEntry entry;
            float machineDist;
            bool hitMachine = RaycastMachine(ray, out entry, out machineDist);

            Storage_Small chest;
            float chestDist;
            bool hitChest = RaycastChest(ray, out chest, out chestDist);

            if (selectedChestId != 0)
            {
                if (hitMachine && (!hitChest || machineDist <= chestDist + 0.1f))
                {
                    suppressUseItemThisFrame = true;
                    HandleBindMachineClick(entry);
                    return;
                }

                if (hitChest)
                {
                    suppressUseItemThisFrame = true;
                    if (chest.ObjectIndex == selectedChestId)
                    {
                        ExitBindMode(true);
                        if (config.PlaySound) audio.Play(false);
                        ShowToast("⚙ 已取消箱子绑定", 1.8f);
                    }
                    else
                    {
                        selectedChestId = chest.ObjectIndex;
                        selectedChestRef = chest;
                        if (config.PlaySound) audio.Play(true);
                        ShowToast("⚙ 已切换箱子，请 Shift+右键 点 1 台机器完成绑定（Esc 取消）", 2.4f);
                        MarkHighlightsDirty();
                    }
                    return;
                }

                suppressUseItemThisFrame = true;
                ExitBindMode(true);
                if (config.PlaySound) audio.Play(false);
                ShowToast("⚙ 已取消箱子绑定", 1.8f);
                return;
            }

            if (hitChest && (!hitMachine || chestDist <= machineDist))
            {
                suppressUseItemThisFrame = true;
                selectedChestId = chest.ObjectIndex;
                selectedChestRef = chest;
                if (config.PlaySound) audio.Play(true);
                ShowToast("⚙ 已选中箱子，请 Shift+右键 点 1 台机器完成绑定/解绑（Esc 取消）", 2.4f);
                MarkHighlightsDirty();
                return;
            }

            if (hitMachine)
            {
                suppressUseItemThisFrame = true;
                ToggleMachine(entry);
            }
        }

        private void HandleBindMachineClick(MachineEntry entry)
        {
            if (selectedChestRef == null || selectedChestId == 0)
            {
                ExitBindMode(true);
                return;
            }

            uint boundChestId = selectedChestId;
            float maxDist = config.MaxBindDistance;
            if (entry.Transform != null && (entry.Transform.position - selectedChestRef.transform.position).sqrMagnitude > maxDist * maxDist)
            {
                if (config.PlaySound) audio.Play(false);
                ShowToast("距离过远（超过 " + maxDist.ToString("0") + "m 绑定上限），已退出绑定", 2.2f);
                ExitBindMode(true);
                return;
            }

            bool autoActivated;
            BindingOpResult res = sync.ToggleMachineChestBinding(entry.ObjectIndex, boundChestId, out autoActivated);
            string machineName = MachineRegistry.GetDisplayName(entry.Kind);
            int count = store.GetBoundChestCount(entry.ObjectIndex);

            if (res == BindingOpResult.MachineFull)
            {
                if (config.PlaySound) audio.Play(false);
                ShowToast("✕ " + machineName + " 已绑满 2 个箱子，请先解绑后再试", 2.4f);
            }
            else if (res == BindingOpResult.Unbound)
            {
                if (config.PlaySound) audio.Play(false);
                ShowToast("⚙ 已解绑：" + machineName + "（当前 " + count + "/2）", 2.0f);
            }
            else
            {
                if (config.PlaySound) audio.Play(true);
                string suffix = autoActivated ? "，箱子已自动设为输入输出" : "";
                ShowToast("★ 已绑定：" + machineName + "（" + count + "/2）" + suffix, 2.2f);
            }

            ExitBindMode(true);
            PulseMachineBadge(entry.ObjectIndex);
            PulseChestBadge(boundChestId);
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

            if (config.PlaySound)
                audio.Play(binding);

            string recipeName = recipeUi.Recipe.Result != null && recipeUi.Recipe.Result.settings_Inventory != null
                ? recipeUi.Recipe.Result.settings_Inventory.DisplayName
                : ("配方 #" + targetIndex);

            ShowToast(binding
                ? ("⚙ 已绑定自动配方：" + recipeName)
                : ("⚙ 已取消自动配方：" + recipeName), 2.2f);
            MarkHighlightsDirty();
        }

        private void ToggleMachine(MachineEntry entry)
        {
            if (entry.Kind == MachineKind.CookingPot || entry.Kind == MachineKind.Juicer)
            {
                int r;
                if (!store.TryGetRecipeIndex(entry.ObjectIndex, out r) || r < 0)
                {
                    if (config.PlaySound) audio.Play(false);
                    ShowToast("请先按住 Shift+右键 点击想要自动制作的配方纸", 2.4f);
                    return;
                }
            }

            bool current = MachineRegistry.IsMachineEnabled(entry.Kind, entry.ObjectIndex, store);
            bool next = !current;
            sync.SetMachineEnabled(entry.ObjectIndex, entry.Kind, next);

            if (config.PlaySound)
                audio.Play(next);

            string name = MachineRegistry.GetDisplayName(entry.Kind);
            ShowToast("⚙ " + name + " 自动化：" + (next ? "已开启" : "已关闭"), 2.0f);
            MarkHighlightsDirty();
            PulseMachineBadge(entry.ObjectIndex);
        }

        private void UpdateBindModePrompt()
        {
            Camera cam = GetMainCamera();
            if (cam == null) { HideHud(); return; }

            Ray ray = new Ray(cam.transform.position, cam.transform.forward);
            MachineEntry entry;
            float mDist;
            if (RaycastMachine(ray, out entry, out mDist))
            {
                string name = MachineRegistry.GetDisplayName(entry.Kind);
                int count = store.GetBoundChestCount(entry.ObjectIndex);
                if (store.IsBound(entry.ObjectIndex, selectedChestId))
                    ShowHud("单次绑定 | Shift+右键 解绑 " + name + "（当前 " + count + "/2，完成后退出）");
                else if (count >= WorldStateStore.MaxBoundChestsPerMachine)
                    ShowHud("单次绑定 | " + name + " 已满 2/2，请先解绑其他箱子");
                else
                    ShowHud("单次绑定 | Shift+右键 绑定到 " + name + "（当前 " + count + "/2，完成后退出）");
                return;
            }

            ShowHud("单次绑定中：Shift+右键 点 1 台机器完成绑定 | 点原箱/空处或 Esc 取消");
        }

        private void UpdateHoverPrompt()
        {
            Camera cam = GetMainCamera();
            if (cam == null) { HideHud(); return; }

            Ray ray = new Ray(cam.transform.position, cam.transform.forward);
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
                    ShowHud(isBound
                        ? ("[右键] 取消自动配方：" + rName)
                        : ("[右键] 绑定自动配方：" + rName));
                    return;
                }
            }

            MachineEntry entry;
            float machineDist;
            bool hitMachine = RaycastMachine(ray, out entry, out machineDist);

            Storage_Small chest;
            float chestDist;
            bool hitChest = RaycastChest(ray, out chest, out chestDist);

            if (hitChest && (!hitMachine || chestDist <= machineDist))
            {
                string roleLabel = GetChestRoleLabel(store.GetChestRole(chest.ObjectIndex));
                ShowHud("[右键] 选中箱子绑定机器（当前状态：" + roleLabel + "）");
                return;
            }

            if (hitMachine)
            {
                bool enabled = MachineRegistry.IsMachineEnabled(entry.Kind, entry.ObjectIndex, store);
                string name = MachineRegistry.GetDisplayName(entry.Kind);
                int boundCount = store.GetBoundChestCount(entry.ObjectIndex);
                ShowHud("[右键] " + name + "自动化（" + (enabled ? "开启" : "关闭") + " | 绑箱 " + boundCount + "/2）");
                return;
            }

            HideHud();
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
                    highlightBadges[ui] = CreateWorldBadge(ui.transform, new Vector3(0f, 0.24f, 0f), "★ 自动配方",
                        new Color(0.95f, 0.72f, 0.12f, 0.94f), new Color(0.12f, 0.08f, 0.02f, 1f), 170f, 40f);
            }
        }

        private void SyncMachineBadges()
        {
            desiredMachines.Clear();
            bool inBindMode = selectedChestId != 0;

            if (config.Enabled && (config.ShowMachineBadges || inBindMode))
            {
                foreach (KeyValuePair<uint, MachineEntry> kv in registry.AllMachines)
                {
                    MachineEntry entry = kv.Value;
                    if (entry.Component == null || entry.Transform == null) continue;
                    if (inBindMode)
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

                string text;
                Color bgColor;
                Color textColor;
                int boundCount = store.GetBoundChestCount(id);

                if (inBindMode)
                {
                    if (store.IsBound(id, selectedChestId))
                    {
                        text = "★ 已绑定 (" + boundCount + "/2)";
                        bgColor = new Color(0.14f, 0.45f, 0.24f, 0.94f);
                        textColor = Color.white;
                    }
                    else if (boundCount >= WorldStateStore.MaxBoundChestsPerMachine)
                    {
                        text = "✕ 已满 (2/2)";
                        bgColor = new Color(0.48f, 0.16f, 0.16f, 0.92f);
                        textColor = Color.white;
                    }
                    else
                    {
                        text = "○ 可绑定 (" + boundCount + "/2)";
                        bgColor = new Color(0.16f, 0.24f, 0.34f, 0.92f);
                        textColor = new Color(0.92f, 0.95f, 1f, 1f);
                    }
                }
                else if (boundCount == 0)
                {
                    text = "⚙ 未绑箱";
                    bgColor = new Color(0.28f, 0.20f, 0.10f, 0.90f);
                    textColor = new Color(1.0f, 0.72f, 0.28f, 1f);
                }
                else if (entry.Kind == MachineKind.CookingPot || entry.Kind == MachineKind.Juicer)
                {
                    int rIdx;
                    bool hasRecipe = store.TryGetRecipeIndex(id, out rIdx) && rIdx >= 0;
                    text = hasRecipe ? "⚙ 自动中" : "⚙ 自动盛出";
                    bgColor = new Color(0.12f, 0.18f, 0.24f, 0.90f);
                    textColor = hasRecipe ? new Color(0.98f, 0.85f, 0.40f, 1f) : new Color(0.65f, 0.90f, 1.0f, 1f);
                }
                else
                {
                    text = "⚙ 自动中";
                    bgColor = new Color(0.12f, 0.18f, 0.24f, 0.90f);
                    textColor = new Color(0.98f, 0.85f, 0.40f, 1f);
                }

                BadgeVisual visual;
                if (!machineBadges.TryGetValue(id, out visual) || visual == null || visual.Root == null)
                {
                    Vector3 worldPos = ComputeTransformBadgePosition(entry.Transform);
                    Vector3 localOffset = entry.Transform.InverseTransformPoint(worldPos);
                    visual = CreateWorldBadge(entry.Transform, localOffset, text, bgColor, textColor, 166f, 34f);
                    machineBadges[id] = visual;
                }
                else
                {
                    UpdateWorldBadge(visual, text, bgColor, textColor);
                }
            }
        }

        private void SyncChestBadges()
        {
            desiredChests.Clear();
            List<Storage_Small> all = StorageManager.allStorages;
            Dictionary<uint, Storage_Small> chestLookup = null;

            if (config.Enabled && (config.ShowMachineBadges || selectedChestId != 0) && all != null)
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

                string text;
                Color bgColor;
                Color textColor = Color.white;

                if (cid == selectedChestId)
                {
                    text = "★ 选中箱子";
                    bgColor = new Color(0.68f, 0.48f, 0.10f, 0.95f);
                }
                else
                {
                    ChestRole role = store.GetChestRole(cid);
                    switch (role)
                    {
                        case ChestRole.Input:
                            text = "⬇ 输入";
                            bgColor = new Color(0.15f, 0.36f, 0.62f, 0.90f);
                            break;
                        case ChestRole.Output:
                            text = "⬆ 输出";
                            bgColor = new Color(0.15f, 0.46f, 0.28f, 0.90f);
                            break;
                        case ChestRole.InputOutput:
                            text = "⇅ 输入输出";
                            bgColor = new Color(0.55f, 0.42f, 0.12f, 0.90f);
                            break;
                        default:
                            text = "⏸ 已停用";
                            bgColor = new Color(0.24f, 0.26f, 0.29f, 0.88f);
                            textColor = new Color(0.82f, 0.84f, 0.86f, 1f);
                            break;
                    }
                }

                BadgeVisual visual;
                if (!chestBadges.TryGetValue(cid, out visual) || visual == null || visual.Root == null)
                {
                    Vector3 worldPos = ComputeTransformBadgePosition(chest.transform);
                    Vector3 localOffset = chest.transform.InverseTransformPoint(worldPos);
                    visual = CreateWorldBadge(chest.transform, localOffset, text, bgColor, textColor, 148f, 32f);
                    chestBadges[cid] = visual;
                }
                else
                {
                    UpdateWorldBadge(visual, text, bgColor, textColor);
                }
            }
        }

        private static string GetChestRoleLabel(ChestRole role)
        {
            switch (role)
            {
                case ChestRole.Input: return "输入";
                case ChestRole.Output: return "输出";
                case ChestRole.InputOutput: return "输入输出";
                default: return "普通";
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

        private static void UpdateWorldBadge(BadgeVisual visual, string text, Color bgColor, Color textColor)
        {
            if (visual == null) return;
            if (visual.Bg != null && visual.Bg.color != bgColor)
                visual.Bg.color = bgColor;
            if (visual.Label != null)
            {
                if (visual.Label.text != text) visual.Label.text = text;
                if (visual.Label.color != textColor) visual.Label.color = textColor;
            }
        }

        private static BadgeVisual CreateWorldBadge(
            Transform parent,
            Vector3 localOffset,
            string text,
            Color bgColor,
            Color textColor,
            float width,
            float height)
        {
            GameObject root = new GameObject("RaftAutomation_WorldBadge");
            root.transform.SetParent(parent, false);
            root.transform.localPosition = localOffset;
            root.transform.localRotation = Quaternion.identity;
            root.transform.localScale = new Vector3(0.0028f, 0.0028f, 0.0028f);

            Canvas canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;

            RectTransform rt = root.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(width, height);

            Image bg = root.AddComponent<Image>();
            bg.color = bgColor;
            bg.raycastTarget = false;

            GameObject textGo = new GameObject("Label");
            textGo.transform.SetParent(root.transform, false);
            RectTransform trt = textGo.AddComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = Vector2.zero;
            trt.offsetMax = Vector2.zero;

            Text label = textGo.AddComponent<Text>();
            label.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            label.fontSize = 20;
            label.fontStyle = FontStyle.Bold;
            label.alignment = TextAnchor.MiddleCenter;
            label.color = textColor;
            label.text = text;
            label.raycastTarget = false;

            root.SetActive(false);
            return new BadgeVisual { Root = root, Bg = bg, Label = label };
        }

        private void ShowToast(string msg, float seconds)
        {
            toastMsg = msg;
            toastExpireTime = Time.unscaledTime + seconds;
            ShowHud(msg);
        }

        private void EnsureHud()
        {
            if (hudRoot != null) return;

            hudRoot = new GameObject("RaftAutomation_HudPrompt");
            Object.DontDestroyOnLoad(hudRoot);

            Canvas canvas = hudRoot.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 150;

            CanvasScaler scaler = hudRoot.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);

            GameObject box = new GameObject("Box");
            box.transform.SetParent(hudRoot.transform, false);
            RectTransform brt = box.AddComponent<RectTransform>();
            brt.anchorMin = new Vector2(0.5f, 0.28f);
            brt.anchorMax = new Vector2(0.5f, 0.28f);
            brt.pivot = new Vector2(0.5f, 0.5f);
            brt.sizeDelta = new Vector2(480f, 38f);

            hudBg = box.AddComponent<Image>();
            hudBg.color = new Color(0.08f, 0.1f, 0.12f, 0.82f);
            hudBg.raycastTarget = false;

            GameObject tgo = new GameObject("Text");
            tgo.transform.SetParent(box.transform, false);
            RectTransform trt = tgo.AddComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(10f, 0f);
            trt.offsetMax = new Vector2(-10f, 0f);

            hudText = tgo.AddComponent<Text>();
            hudText.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            hudText.fontSize = 18;
            hudText.alignment = TextAnchor.MiddleCenter;
            hudText.color = new Color(0.98f, 0.92f, 0.65f, 1f);
            hudText.raycastTarget = false;
        }

        private void ShowHud(string msg)
        {
            EnsureHud();
            if (!hudRoot.activeSelf)
                hudRoot.SetActive(true);
            if (lastHudMsg != msg)
            {
                lastHudMsg = msg;
                hudText.text = msg;
            }
        }

        private void HideHud()
        {
            if (hudRoot != null && hudRoot.activeSelf)
                hudRoot.SetActive(false);
            lastHudMsg = "";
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
            ExitBindMode(false);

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
            if (hudRoot != null)
            {
                Object.Destroy(hudRoot);
                hudRoot = null;
            }
            hudText = null;
            hudBg = null;
        }
    }
}
