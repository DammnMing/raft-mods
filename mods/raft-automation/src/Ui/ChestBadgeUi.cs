using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using RaftAutomation.Core;
using RaftAutomation.Net;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace RaftAutomation.Ui
{
    internal sealed class ChestBadgeUi
    {
        private static ChestBadgeUi instance;

        private readonly AutomationConfig config;
        private readonly WorldStateStore store;
        private readonly MachineRegistry registry;
        private readonly AutomationSync sync;
        private readonly AudioFeedback audio;
        private readonly InteractionController interaction;
        private readonly ChestAssociationSummary summary = new ChestAssociationSummary();
        private readonly StringBuilder sb = new StringBuilder(128);

        private GameObject rootObj;
        private RectTransform roleBtnRect;
        private Image roleBtnBg;
        private Text roleBtnText;
        private Text badgeText;
        private GameObject unbindBtnObj;
        private RectTransform unbindBtnRect;
        private Storage_Small openChest;

        public ChestBadgeUi(
            AutomationConfig config,
            WorldStateStore store,
            MachineRegistry registry,
            AutomationSync sync,
            AudioFeedback audio,
            InteractionController interaction)
        {
            this.config = config;
            this.store = store;
            this.registry = registry;
            this.sync = sync;
            this.audio = audio;
            this.interaction = interaction;
            instance = this;
        }

        public static void Patch(Harmony harmony)
        {
            if (harmony == null) return;

            MethodInfo open = AccessTools.Method(typeof(Storage_Small), "Open", new System.Type[] { typeof(Network_Player) });
            if (open != null)
                harmony.Patch(open, postfix: new HarmonyMethod(typeof(ChestBadgeUi), "PostfixOpen"));

            MethodInfo close = AccessTools.Method(typeof(Storage_Small), "Close", new System.Type[] { typeof(Network_Player) });
            if (close != null)
                harmony.Patch(close, postfix: new HarmonyMethod(typeof(ChestBadgeUi), "PostfixClose"));
        }

        private static void PostfixOpen(Storage_Small __instance, Network_Player player)
        {
            if (instance == null || __instance == null || player == null || !player.IsLocalPlayer)
                return;
            instance.OnChestOpened(__instance);
        }

        private static void PostfixClose(Storage_Small __instance, Network_Player player)
        {
            if (instance == null) return;
            if (player != null && !player.IsLocalPlayer && instance.openChest != __instance)
                return;
            instance.Hide();
        }

        public void Tick()
        {
            if (rootObj == null || !rootObj.activeSelf || openChest == null || !openChest.IsOpen)
                return;

            if (Input.GetMouseButtonDown(0))
            {
                Vector2 pos = Input.mousePosition;
                if (roleBtnRect != null && roleBtnRect.gameObject.activeInHierarchy
                    && RectTransformUtility.RectangleContainsScreenPoint(roleBtnRect, pos, null))
                {
                    CycleChestRole();
                    return;
                }

                if (unbindBtnRect != null && unbindBtnRect.gameObject.activeInHierarchy
                    && RectTransformUtility.RectangleContainsScreenPoint(unbindBtnRect, pos, null))
                {
                    UnbindAllMachines();
                }
            }
        }

        public void RefreshIfOpen()
        {
            if (openChest != null && openChest.IsOpen)
                OnChestOpened(openChest);
        }

        private void CycleChestRole()
        {
            if (openChest == null || openChest.ObjectIndex == 0) return;

            ChestRole cur = store.GetChestRole(openChest.ObjectIndex);
            ChestRole next;
            switch (cur)
            {
                case ChestRole.None: next = ChestRole.Input; break;
                case ChestRole.Input: next = ChestRole.Output; break;
                case ChestRole.Output: next = ChestRole.InputOutput; break;
                default: next = ChestRole.None; break;
            }

            sync.SetChestRole(openChest.ObjectIndex, next);
            if (config.PlaySound && audio != null)
                audio.Play(next != ChestRole.None);
            if (interaction != null)
                interaction.MarkHighlightsDirty();
            OnChestOpened(openChest);
        }

        private void UnbindAllMachines()
        {
            if (openChest == null || openChest.ObjectIndex == 0) return;

            sync.UnbindAllForChest(openChest.ObjectIndex);
            if (config.PlaySound && audio != null)
                audio.Play(false);
            if (interaction != null)
                interaction.MarkHighlightsDirty();
            OnChestOpened(openChest);
        }

        private void OnChestOpened(Storage_Small chest)
        {
            openChest = chest;
            if (!config.Enabled || !config.ShowChestBadge || chest == null || chest.ObjectIndex == 0)
            {
                Hide();
                return;
            }

            Inventory inv = chest.GetInventoryReference();
            if (inv == null || inv is Inventory_Trashcan)
            {
                Hide();
                return;
            }

            EnsureUi();

            ChestRole role = store.GetChestRole(chest.ObjectIndex);
            UpdateRoleButtonVisual(role);

            registry.CollectChestAssociations(chest, config, store, summary);
            bool hasBound = summary.HasAny;
            if (unbindBtnObj != null && unbindBtnObj.activeSelf != hasBound)
                unbindBtnObj.SetActive(hasBound);

            sb.Length = 0;
            if (hasBound)
            {
                sb.Append("已绑定：");
                bool first = true;
                foreach (KeyValuePair<string, int> kv in summary.PrimaryCounts)
                {
                    if (!first) sb.Append(" · ");
                    first = false;
                    sb.Append(kv.Key).Append(" ×").Append(kv.Value);
                }
            }
            else
            {
                sb.Append("未绑定机器（Shift+右键箱子开始绑定）");
            }

            badgeText.text = sb.ToString();
            if (!rootObj.activeSelf)
                rootObj.SetActive(true);
        }

        private void UpdateRoleButtonVisual(ChestRole role)
        {
            if (roleBtnBg == null || roleBtnText == null) return;
            switch (role)
            {
                case ChestRole.Input:
                    roleBtnBg.color = new Color(0.16f, 0.38f, 0.65f, 1f);
                    roleBtnText.text = "⬇ 输入";
                    roleBtnText.color = Color.white;
                    break;
                case ChestRole.Output:
                    roleBtnBg.color = new Color(0.16f, 0.48f, 0.30f, 1f);
                    roleBtnText.text = "⬆ 输出";
                    roleBtnText.color = Color.white;
                    break;
                case ChestRole.InputOutput:
                    roleBtnBg.color = new Color(0.62f, 0.47f, 0.14f, 1f);
                    roleBtnText.text = "⇅ 输入输出";
                    roleBtnText.color = Color.white;
                    break;
                default:
                    roleBtnBg.color = new Color(0.26f, 0.29f, 0.33f, 1f);
                    roleBtnText.text = "普通（不参与）";
                    roleBtnText.color = new Color(0.88f, 0.90f, 0.92f, 1f);
                    break;
            }
        }

        public void Hide()
        {
            openChest = null;
            if (rootObj != null && rootObj.activeSelf)
                rootObj.SetActive(false);
        }

        private void EnsureUi()
        {
            if (rootObj != null) return;

            Font font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            rootObj = new GameObject("RaftAutomation_ChestBadge");
            Object.DontDestroyOnLoad(rootObj);

            Canvas canvas = rootObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 160;

            CanvasScaler scaler = rootObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);

            GameObject panel = new GameObject("Panel");
            panel.transform.SetParent(rootObj.transform, false);
            RectTransform rt = panel.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.88f);
            rt.anchorMax = new Vector2(0.5f, 0.88f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(760f, 44f);

            Image bg = panel.AddComponent<Image>();
            bg.color = new Color(0.10f, 0.13f, 0.17f, 0.92f);
            bg.raycastTarget = false;

            // 左侧状态切换按钮
            GameObject roleGo = new GameObject("RoleBtn");
            roleGo.transform.SetParent(panel.transform, false);
            roleBtnRect = roleGo.AddComponent<RectTransform>();
            roleBtnRect.anchoredPosition = new Vector2(-285f, 0f);
            roleBtnRect.sizeDelta = new Vector2(166f, 32f);
            roleBtnBg = roleGo.AddComponent<Image>();
            roleBtnBg.color = new Color(0.26f, 0.29f, 0.33f, 1f);
            roleBtnText = CreateText(roleGo.transform, font, "普通（不参与）", 15, FontStyle.Bold, Color.white, Vector2.zero, new Vector2(160f, 32f), TextAnchor.MiddleCenter);

            // 中间绑定信息
            badgeText = CreateText(panel.transform, font, "", 16, FontStyle.Bold, new Color(0.98f, 0.84f, 0.35f, 1f),
                new Vector2(20f, 0f), new Vector2(410f, 36f), TextAnchor.MiddleLeft);

            // 右侧解绑全部按钮
            unbindBtnObj = new GameObject("UnbindBtn");
            unbindBtnObj.transform.SetParent(panel.transform, false);
            unbindBtnRect = unbindBtnObj.AddComponent<RectTransform>();
            unbindBtnRect.anchoredPosition = new Vector2(306f, 0f);
            unbindBtnRect.sizeDelta = new Vector2(120f, 32f);
            Image uBg = unbindBtnObj.AddComponent<Image>();
            uBg.color = new Color(0.52f, 0.20f, 0.20f, 1f);
            CreateText(unbindBtnObj.transform, font, "解绑全部", 15, FontStyle.Bold, Color.white, Vector2.zero, new Vector2(116f, 32f), TextAnchor.MiddleCenter);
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
            TextAnchor align)
        {
            GameObject go = new GameObject("Text");
            go.transform.SetParent(parent, false);
            RectTransform trt = go.AddComponent<RectTransform>();
            trt.anchoredPosition = pos;
            trt.sizeDelta = size;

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

        public void Dispose()
        {
            openChest = null;
            if (rootObj != null)
            {
                Object.Destroy(rootObj);
                rootObj = null;
            }
            roleBtnRect = null;
            roleBtnBg = null;
            roleBtnText = null;
            badgeText = null;
            unbindBtnObj = null;
            unbindBtnRect = null;
            if (instance == this)
                instance = null;
        }
    }
}
