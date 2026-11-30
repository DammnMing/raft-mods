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
    internal sealed class ChestBadgeUi
    {
        private static ChestBadgeUi instance;

        private static readonly FieldInfo InvRectField = AccessTools.Field(typeof(Inventory), "invRectTransform");

        private readonly AutomationConfig config;
        private readonly WorldStateStore store;
        private readonly MachineRegistry registry;
        private readonly AutomationSync sync;
        private readonly AudioFeedback audio;
        private readonly InteractionController interaction;
        private readonly List<string> summaryParts = new List<string>(8);
        private readonly Vector3[] worldCornersBuffer = new Vector3[4];

        private GameObject rootObj;
        private RectTransform roleBtnRect;
        private Image roleBtnBg;
        private Image roleIconImage;

        private RectTransform linkBtnRect;
        private Image linkBtnBg;
        private Image linkIconImage;

        private GameObject tooltipObj;
        private RectTransform tooltipRect;
        private Image tooltipRoleIcon;
        private Text tooltipTitle;
        private Text tooltipBindings;
        private Text tooltipHint;

        private Storage_Small openChest;
        private int hoveredButtonIndex = -1; // 0 = role, 1 = link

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

            MethodInfo open = AccessTools.Method(typeof(Storage_Small), "Open", new Type[] { typeof(Network_Player) });
            if (open != null)
                harmony.Patch(open, postfix: new HarmonyMethod(typeof(ChestBadgeUi), "PostfixOpen"));

            MethodInfo close = AccessTools.Method(typeof(Storage_Small), "Close", new Type[] { typeof(Network_Player) });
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

            UpdateButtonAnchorPositions();

            Vector2 pos = Input.mousePosition;
            bool hoverRole = roleBtnRect != null
                && roleBtnRect.gameObject.activeInHierarchy
                && RectTransformUtility.RectangleContainsScreenPoint(roleBtnRect, pos, null);
            bool hoverLink = !hoverRole && linkBtnRect != null
                && linkBtnRect.gameObject.activeInHierarchy
                && RectTransformUtility.RectangleContainsScreenPoint(linkBtnRect, pos, null);

            int nextHover = hoverRole ? 0 : (hoverLink ? 1 : -1);
            if (nextHover != hoveredButtonIndex)
            {
                hoveredButtonIndex = nextHover;
                AutomationTheme.ApplyBtnBg(roleBtnBg, hoveredButtonIndex == 0);
                AutomationTheme.ApplyBtnBg(linkBtnBg, hoveredButtonIndex == 1);
                RefreshTooltipContent();
            }

            if (tooltipObj != null && tooltipObj.activeSelf != (hoveredButtonIndex >= 0))
                tooltipObj.SetActive(hoveredButtonIndex >= 0);

            if (hoveredButtonIndex == 0)
            {
                if (Input.GetMouseButtonDown(0))
                {
                    CycleChestRole();
                    return;
                }
                if (Input.GetMouseButtonDown(1))
                {
                    UnbindAllMachines();
                    return;
                }
            }
            else if (hoveredButtonIndex == 1)
            {
                if (Input.GetMouseButtonDown(0))
                {
                    StartLinkModeAndCloseChest();
                }
            }
        }

        public void RefreshIfOpen()
        {
            if (openChest != null && openChest.IsOpen)
                OnChestOpened(openChest);
        }

        private void StartLinkModeAndCloseChest()
        {
            Storage_Small targetChest = openChest;
            if (targetChest == null || targetChest.ObjectIndex == 0) return;

            if (config.PlaySound && audio != null)
                audio.Play(true);

            Hide();

            Raft_Network net = ComponentManager<Raft_Network>.Value;
            Network_Player localPlayer = net != null ? net.GetLocalPlayer() : ComponentManager<Network_Player>.Value;
            bool closed = false;
            if (localPlayer != null && localPlayer.StorageManager != null)
                closed = localPlayer.StorageManager.CloseCurrentStorage();

            if (!closed && localPlayer != null)
                targetChest.Close(localPlayer);

            if (interaction != null)
                interaction.BeginLinkModeFromChest(targetChest);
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
            {
                interaction.MarkHighlightsDirty();
                interaction.PulseChestBadge(openChest.ObjectIndex);
            }
            OnChestOpened(openChest);
        }

        private void UnbindAllMachines()
        {
            if (openChest == null || openChest.ObjectIndex == 0) return;
            if (!store.HasAnyBoundMachine(openChest.ObjectIndex)) return;

            sync.UnbindAllForChest(openChest.ObjectIndex);
            if (config.PlaySound && audio != null)
                audio.Play(false);
            if (interaction != null)
            {
                interaction.MarkHighlightsDirty();
                interaction.PulseChestBadge(openChest.ObjectIndex);
            }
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
            UpdateButtonAnchorPositions();

            ChestRole role = store.GetChestRole(chest.ObjectIndex);
            if (roleIconImage != null)
                roleIconImage.sprite = AutomationTheme.GetRoleIcon(role);

            RefreshTooltipContent();
            if (!rootObj.activeSelf)
                rootObj.SetActive(true);
        }

        private void RefreshTooltipContent()
        {
            if (openChest == null || tooltipTitle == null) return;

            ChestRole role;
            int boundCount;
            MachineDiagnostics.EvaluateChest(openChest, store, registry, out role, out boundCount, summaryParts);

            if (tooltipRoleIcon != null)
                tooltipRoleIcon.sprite = AutomationTheme.GetRoleIcon(role);

            tooltipTitle.text = "储物箱 · " + AutomationTheme.GetRoleLabel(role);
            tooltipTitle.color = AutomationTheme.GetRoleColorOnParchment(role);

            if (boundCount == 0 || summaryParts.Count == 0)
            {
                tooltipBindings.text = "尚未绑定任何机器";
            }
            else
            {
                tooltipBindings.text = "已绑 " + boundCount + " 台：" + string.Join(" · ", summaryParts.ToArray());
            }

            if (tooltipHint != null)
            {
                tooltipHint.text = hoveredButtonIndex == 1
                    ? "左键：关闭箱子并进入 3D 连线绑定模式"
                    : "左键：切换箱子角色   |   右键：解绑全部机器";
            }
        }

        private void UpdateButtonAnchorPositions()
        {
            if (roleBtnRect == null || linkBtnRect == null || openChest == null) return;

            Vector2 topBtnPos = new Vector2(Screen.width * 0.72f, Screen.height * 0.62f);
            Inventory inv = openChest.GetInventoryReference();
            if (inv != null && InvRectField != null)
            {
                RectTransform invRt = InvRectField.GetValue(inv) as RectTransform;
                if (invRt != null && invRt.gameObject.activeInHierarchy)
                {
                    invRt.GetWorldCorners(worldCornersBuffer);
                    Canvas invCanvas = invRt.GetComponentInParent<Canvas>();
                    Camera cam = (invCanvas != null && invCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
                        ? invCanvas.worldCamera
                        : null;

                    float maxX = float.MinValue;
                    float maxY = float.MinValue;
                    for (int i = 0; i < 4; i++)
                    {
                        Vector2 sp = RectTransformUtility.WorldToScreenPoint(cam, worldCornersBuffer[i]);
                        if (sp.x > maxX) maxX = sp.x;
                        if (sp.y > maxY) maxY = sp.y;
                    }

                    if (maxX > 0f && maxY > 0f)
                        topBtnPos = new Vector2(maxX + 38f, maxY - 36f);
                }
            }

            float margin = 32f;
            topBtnPos.x = Mathf.Clamp(topBtnPos.x, margin, Screen.width - margin);
            topBtnPos.y = Mathf.Clamp(topBtnPos.y, margin + 62f, Screen.height - margin);
            roleBtnRect.position = topBtnPos;
            linkBtnRect.position = new Vector2(topBtnPos.x, topBtnPos.y - 58f);

            if (tooltipRect != null)
            {
                Vector2 anchorBtn = hoveredButtonIndex == 1 ? (Vector2)linkBtnRect.position : topBtnPos;
                float cardW = 290f;
                float tx = anchorBtn.x + 34f + cardW * 0.5f;
                if (tx + cardW * 0.5f > Screen.width - 14f)
                    tx = anchorBtn.x - 34f - cardW * 0.5f;
                float ty = Mathf.Clamp(anchorBtn.y - 10f, 64f, Screen.height - 64f);
                tooltipRect.position = new Vector2(tx, ty);
            }
        }

        public void Hide()
        {
            openChest = null;
            hoveredButtonIndex = -1;
            if (tooltipObj != null && tooltipObj.activeSelf)
                tooltipObj.SetActive(false);
            if (rootObj != null && rootObj.activeSelf)
                rootObj.SetActive(false);
        }

        private void EnsureUi()
        {
            if (rootObj != null) return;

            Font font = AutomationTheme.GetUiFont();
            rootObj = new GameObject("RaftAutomation_ChestBadge");
            Object.DontDestroyOnLoad(rootObj);

            Canvas canvas = rootObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 160;

            CanvasScaler scaler = rootObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);

            // 按钮 1：角色切换
            roleBtnRect = CreateIconButton(rootObj.transform, "RoleIconBtn", null, out roleBtnBg, out roleIconImage);
            // 按钮 2：连线绑定
            linkBtnRect = CreateIconButton(rootObj.transform, "LinkIconBtn", EmbeddedTextures.GetSprite("icon_link"), out linkBtnBg, out linkIconImage);

            // 右侧羊皮纸悬浮详情卡（平时隐藏）
            tooltipObj = new GameObject("ParchmentHoverCard");
            tooltipObj.transform.SetParent(rootObj.transform, false);
            tooltipRect = tooltipObj.AddComponent<RectTransform>();
            tooltipRect.sizeDelta = new Vector2(290f, 106f);
            Image tipBg = tooltipObj.AddComponent<Image>();
            AutomationTheme.ApplyCardBg(tipBg);
            tipBg.raycastTarget = false;

            GameObject iconGo = new GameObject("TipRoleIcon");
            iconGo.transform.SetParent(tooltipObj.transform, false);
            RectTransform iconRt = iconGo.AddComponent<RectTransform>();
            iconRt.anchoredPosition = new Vector2(-114f, 24f);
            iconRt.sizeDelta = new Vector2(28f, 28f);
            tooltipRoleIcon = iconGo.AddComponent<Image>();
            tooltipRoleIcon.raycastTarget = false;

            tooltipTitle = CreateCardText(tooltipObj.transform, font, 16, FontStyle.Bold,
                AutomationTheme.InkDark, new Vector2(18f, 24f), new Vector2(220f, 28f));

            tooltipBindings = CreateCardText(tooltipObj.transform, font, 14, FontStyle.Normal,
                AutomationTheme.InkMuted, new Vector2(0f, -2f), new Vector2(252f, 26f));

            tooltipHint = CreateCardText(tooltipObj.transform, font, 12, FontStyle.Bold,
                AutomationTheme.InkDark, new Vector2(0f, -28f), new Vector2(252f, 24f));

            tooltipObj.SetActive(false);
        }

        private static RectTransform CreateIconButton(
            Transform parent,
            string name,
            Sprite iconSprite,
            out Image bgImg,
            out Image iconImg)
        {
            GameObject btnGo = new GameObject(name);
            btnGo.transform.SetParent(parent, false);
            RectTransform rt = btnGo.AddComponent<RectTransform>();
            rt.sizeDelta = new Vector2(50f, 50f);

            bgImg = btnGo.AddComponent<Image>();
            AutomationTheme.ApplyBtnBg(bgImg, false);

            GameObject icoGo = new GameObject("Icon");
            icoGo.transform.SetParent(btnGo.transform, false);
            RectTransform icoRt = icoGo.AddComponent<RectTransform>();
            icoRt.anchorMin = new Vector2(0.5f, 0.5f);
            icoRt.anchorMax = new Vector2(0.5f, 0.5f);
            icoRt.sizeDelta = new Vector2(34f, 34f);

            iconImg = icoGo.AddComponent<Image>();
            iconImg.sprite = iconSprite;
            iconImg.raycastTarget = false;
            return rt;
        }

        private static Text CreateCardText(
            Transform parent,
            Font font,
            int fontSize,
            FontStyle style,
            Color color,
            Vector2 pos,
            Vector2 size)
        {
            GameObject go = new GameObject("Label");
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            Text t = go.AddComponent<Text>();
            t.font = font;
            t.fontSize = fontSize;
            t.fontStyle = style;
            t.color = color;
            t.alignment = TextAnchor.MiddleLeft;
            t.raycastTarget = false;
            return t;
        }

        public void Dispose()
        {
            openChest = null;
            hoveredButtonIndex = -1;
            if (rootObj != null)
            {
                Object.Destroy(rootObj);
                rootObj = null;
            }
            roleBtnRect = null;
            roleBtnBg = null;
            roleIconImage = null;
            linkBtnRect = null;
            linkBtnBg = null;
            linkIconImage = null;
            tooltipObj = null;
            tooltipRect = null;
            tooltipRoleIcon = null;
            tooltipTitle = null;
            tooltipBindings = null;
            tooltipHint = null;
            if (instance == this)
                instance = null;
        }
    }
}
