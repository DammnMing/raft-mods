using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using RaftAutomation.Core;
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
        private readonly ChestAssociationSummary summary = new ChestAssociationSummary();
        private readonly StringBuilder sb = new StringBuilder(128);

        private GameObject rootObj;
        private Text badgeText;
        private Storage_Small openChest;

        public ChestBadgeUi(AutomationConfig config, WorldStateStore store, MachineRegistry registry)
        {
            this.config = config;
            this.store = store;
            this.registry = registry;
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

        public void RefreshIfOpen()
        {
            if (openChest != null && openChest.IsOpen)
                OnChestOpened(openChest);
        }

        private void OnChestOpened(Storage_Small chest)
        {
            openChest = chest;
            if (!config.Enabled || !config.ShowChestBadge)
            {
                Hide();
                return;
            }

            registry.CollectChestAssociations(chest, config, store, summary);
            if (!summary.HasAny)
            {
                Hide();
                return;
            }

            sb.Length = 0;
            sb.Append("⚙ 自动化关联：");
            bool first = true;
            foreach (KeyValuePair<string, int> kv in summary.PrimaryCounts)
            {
                if (!first) sb.Append(" · ");
                first = false;
                sb.Append(kv.Key).Append(" ×").Append(kv.Value).Append("（原料/成品）");
            }
            foreach (KeyValuePair<string, int> kv in summary.SupplyCounts)
            {
                if (!first) sb.Append(" · ");
                first = false;
                sb.Append(kv.Key).Append(" ×").Append(kv.Value).Append("（燃料/耗材）");
            }

            EnsureUi();
            badgeText.text = sb.ToString();
            if (!rootObj.activeSelf)
                rootObj.SetActive(true);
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
            rt.sizeDelta = new Vector2(680f, 40f);

            Image bg = panel.AddComponent<Image>();
            bg.color = new Color(0.11f, 0.14f, 0.18f, 0.90f);
            bg.raycastTarget = false;

            GameObject txtGo = new GameObject("Text");
            txtGo.transform.SetParent(panel.transform, false);
            RectTransform trt = txtGo.AddComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(14f, 2f);
            trt.offsetMax = new Vector2(-14f, -2f);

            badgeText = txtGo.AddComponent<Text>();
            badgeText.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            badgeText.fontSize = 18;
            badgeText.fontStyle = FontStyle.Bold;
            badgeText.alignment = TextAnchor.MiddleCenter;
            badgeText.color = new Color(0.98f, 0.84f, 0.35f, 1f);
            badgeText.raycastTarget = false;
        }

        public void Dispose()
        {
            openChest = null;
            if (rootObj != null)
            {
                Object.Destroy(rootObj);
                rootObj = null;
            }
            badgeText = null;
            if (instance == this)
                instance = null;
        }
    }
}
