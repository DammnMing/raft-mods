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
        private const float RayDistance = 4.5f;
        private const float MachineBadgeVisibleDistSqr = 64.0f; // 8m 内显示

        private readonly AutomationConfig config;
        private readonly WorldStateStore store;
        private readonly MachineRegistry registry;
        private readonly AutomationSync sync;
        private readonly AudioFeedback audio;

        private readonly Dictionary<CookingTable_Recipe_UI, GameObject> highlightBadges = new Dictionary<CookingTable_Recipe_UI, GameObject>();
        private readonly HashSet<CookingTable_Recipe_UI> desiredHighlighted = new HashSet<CookingTable_Recipe_UI>();
        private readonly List<CookingTable_Recipe_UI> staleUis = new List<CookingTable_Recipe_UI>();

        private readonly Dictionary<uint, GameObject> machineBadges = new Dictionary<uint, GameObject>();
        private readonly HashSet<uint> desiredMachines = new HashSet<uint>();
        private readonly List<uint> staleMachineIds = new List<uint>();

        private readonly RaycastHit[] hitBuffer = new RaycastHit[16];

        private Camera cachedCam;
        private float nextCamLookupTime;
        private float nextHoverCheckTime;
        private float nextHighlightSyncTime;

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
                HideHud();
                return;
            }

            if (Time.unscaledTime >= nextHighlightSyncTime)
            {
                nextHighlightSyncTime = Time.unscaledTime + 1.0f;
                SyncRecipeHighlights();
                SyncMachineBadges();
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

            if (shiftHeld && config.ToggleWithShiftRightClick)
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

        private void UpdateBillboardRotations()
        {
            Camera cam = GetMainCamera();
            if (cam == null) return;

            Quaternion camRot = cam.transform.rotation;
            Vector3 camPos = cam.transform.position;

            foreach (KeyValuePair<CookingTable_Recipe_UI, GameObject> kv in highlightBadges)
            {
                GameObject go = kv.Value;
                if (go != null && go.activeSelf)
                    go.transform.rotation = camRot;
            }

            foreach (KeyValuePair<uint, GameObject> kv in machineBadges)
            {
                GameObject go = kv.Value;
                if (go == null) continue;
                bool visible = (go.transform.position - camPos).sqrMagnitude <= MachineBadgeVisibleDistSqr;
                if (go.activeSelf != visible)
                    go.SetActive(visible);
                if (visible)
                    go.transform.rotation = camRot;
            }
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
            if (RaycastMachine(ray, out entry))
            {
                suppressUseItemThisFrame = true;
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
            if (RaycastMachine(ray, out entry))
            {
                bool enabled = MachineRegistry.IsMachineEnabled(entry.Kind, entry.ObjectIndex, store);
                string name = MachineRegistry.GetDisplayName(entry.Kind);
                ShowHud("[右键] " + name + "自动化（当前：" + (enabled ? "开启" : "关闭") + "）");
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

        private bool RaycastMachine(Ray ray, out MachineEntry entry)
        {
            entry = default(MachineEntry);
            int count = Physics.RaycastNonAlloc(ray, hitBuffer, RayDistance, ~0, QueryTriggerInteraction.Collide);
            if (count <= 0) return false;

            float bestDist = float.MaxValue;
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
            foreach (KeyValuePair<CookingTable_Recipe_UI, GameObject> kv in highlightBadges)
            {
                if (kv.Key == null || !desiredHighlighted.Contains(kv.Key))
                {
                    if (kv.Value != null) Object.Destroy(kv.Value);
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

            if (config.Enabled && config.ShowMachineBadges)
            {
                foreach (KeyValuePair<uint, MachineEntry> kv in registry.AllMachines)
                {
                    MachineEntry entry = kv.Value;
                    if (entry.Component == null || entry.Transform == null) continue;
                    if (entry.Kind == MachineKind.CookingPot || entry.Kind == MachineKind.Juicer) continue;
                    if (MachineRegistry.IsMachineEnabled(entry.Kind, entry.ObjectIndex, store))
                        desiredMachines.Add(entry.ObjectIndex);
                }
            }

            staleMachineIds.Clear();
            foreach (KeyValuePair<uint, GameObject> kv in machineBadges)
            {
                if (kv.Value == null || !desiredMachines.Contains(kv.Key))
                {
                    if (kv.Value != null) Object.Destroy(kv.Value);
                    staleMachineIds.Add(kv.Key);
                }
            }
            for (int i = 0; i < staleMachineIds.Count; i++)
                machineBadges.Remove(staleMachineIds[i]);

            foreach (uint id in desiredMachines)
            {
                if (machineBadges.ContainsKey(id)) continue;
                MachineEntry entry;
                if (!registry.TryGetMachine(id, out entry) || entry.Transform == null) continue;

                Vector3 worldPos = ComputeMachineBadgePosition(entry);
                Vector3 localOffset = entry.Transform.InverseTransformPoint(worldPos);
                GameObject badge = CreateWorldBadge(entry.Transform, localOffset, "⚙ 自动中",
                    new Color(0.12f, 0.18f, 0.24f, 0.90f), new Color(0.98f, 0.85f, 0.40f, 1f), 140f, 34f);
                machineBadges[id] = badge;
            }
        }

        private static Vector3 ComputeMachineBadgePosition(MachineEntry entry)
        {
            Renderer[] rends = entry.Transform.GetComponentsInChildren<Renderer>();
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
            return entry.Transform.position + new Vector3(0f, 1.25f, 0f);
        }

        private static GameObject CreateWorldBadge(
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

            return root;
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
            foreach (KeyValuePair<CookingTable_Recipe_UI, GameObject> kv in highlightBadges)
            {
                if (kv.Value != null) Object.Destroy(kv.Value);
            }
            highlightBadges.Clear();
            desiredHighlighted.Clear();

            foreach (KeyValuePair<uint, GameObject> kv in machineBadges)
            {
                if (kv.Value != null) Object.Destroy(kv.Value);
            }
            machineBadges.Clear();
            desiredMachines.Clear();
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
