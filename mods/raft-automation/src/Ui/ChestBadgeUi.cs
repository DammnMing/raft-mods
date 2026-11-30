using System;
using System.Collections.Generic;
using System.Reflection;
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

        private static readonly FieldInfo InvRectField = AccessTools.Field(typeof(Inventory), "invRectTransform");
        private static readonly FieldInfo SortButtonField = AccessTools.Field(typeof(Inventory), "sortButton");

        private readonly AutomationConfig config;
        private readonly WorldStateStore store;
        private readonly MachineRegistry registry;
        private readonly AutomationSync sync;
        private readonly AudioFeedback audio;
        private readonly InteractionController interaction;
        private readonly ChestAssociationSummary summary = new ChestAssociationSummary();
        private readonly Vector3[] worldCornersBuffer = new Vector3[4];

        private GameObject rootObj;
        private RectTransform roleBtnRect;
        private Image roleBtnBg;
        private Image roleBtnBorder;
        private RawImage roleIconImage;

        private GameObject tooltipObj;
        private RectTransform tooltipRect;
        private Text tooltipText;

        private Texture2D texNone;
        private Texture2D texInput;
        private Texture2D texOutput;
        private Texture2D texBoth;

        private Storage_Small openChest;
        private bool vanillaStyleApplied;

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

            UpdateButtonAnchorPosition();

            Vector2 pos = Input.mousePosition;
            bool hovering = roleBtnRect != null
                && roleBtnRect.gameObject.activeInHierarchy
                && RectTransformUtility.RectangleContainsScreenPoint(roleBtnRect, pos, null);

            if (tooltipObj != null && tooltipObj.activeSelf != hovering)
                tooltipObj.SetActive(hovering);

            if (!hovering)
                return;

            if (Input.GetMouseButtonDown(0))
            {
                CycleChestRole();
                return;
            }

            if (Input.GetMouseButtonDown(1))
            {
                UnbindAllMachines();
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
            TryApplyVanillaButtonStyle(inv);
            UpdateButtonAnchorPosition();

            ChestRole role = store.GetChestRole(chest.ObjectIndex);
            registry.CollectChestAssociations(chest, config, store, summary);
            int boundTotal = 0;
            foreach (KeyValuePair<string, int> kv in summary.PrimaryCounts)
                boundTotal += kv.Value;

            UpdateButtonVisual(role, boundTotal);
            if (!rootObj.activeSelf)
                rootObj.SetActive(true);
        }

        private void TryApplyVanillaButtonStyle(Inventory inv)
        {
            if (vanillaStyleApplied || inv == null || roleBtnBg == null || SortButtonField == null)
                return;

            GameObject sortGo = SortButtonField.GetValue(inv) as GameObject;
            if (sortGo == null) return;

            Image sortImg = sortGo.GetComponent<Image>();
            if (sortImg != null && sortImg.sprite != null)
            {
                roleBtnBg.sprite = sortImg.sprite;
                roleBtnBg.type = sortImg.type;
                roleBtnBg.color = new Color(0.54f, 0.39f, 0.24f, 0.96f);
                if (roleBtnBorder != null)
                    roleBtnBorder.color = new Color(0.24f, 0.16f, 0.09f, 0.92f);
                vanillaStyleApplied = true;
            }
        }

        private void UpdateButtonAnchorPosition()
        {
            if (roleBtnRect == null || openChest == null) return;

            Vector2 targetScreenPos = new Vector2(Screen.width * 0.72f, Screen.height * 0.62f);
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
                        targetScreenPos = new Vector2(maxX + 34f, maxY - 34f);
                }
            }

            float margin = 30f;
            targetScreenPos.x = Mathf.Clamp(targetScreenPos.x, margin, Screen.width - margin);
            targetScreenPos.y = Mathf.Clamp(targetScreenPos.y, margin, Screen.height - margin);
            roleBtnRect.position = targetScreenPos;

            if (tooltipRect != null)
            {
                float tx = Mathf.Clamp(targetScreenPos.x, 120f, Screen.width - 120f);
                float ty = Mathf.Clamp(targetScreenPos.y - 44f, 24f, Screen.height - 24f);
                tooltipRect.position = new Vector2(tx, ty);
            }
        }

        private void UpdateButtonVisual(ChestRole role, int boundCount)
        {
            EnsureIconTextures();
            if (roleIconImage != null)
            {
                switch (role)
                {
                    case ChestRole.Input: roleIconImage.texture = texInput; break;
                    case ChestRole.Output: roleIconImage.texture = texOutput; break;
                    case ChestRole.InputOutput: roleIconImage.texture = texBoth; break;
                    default: roleIconImage.texture = texNone; break;
                }
            }

            if (roleBtnBg != null && !vanillaStyleApplied)
            {
                switch (role)
                {
                    case ChestRole.Input: roleBtnBg.color = new Color(0.24f, 0.34f, 0.44f, 0.96f); break;
                    case ChestRole.Output: roleBtnBg.color = new Color(0.24f, 0.38f, 0.28f, 0.96f); break;
                    case ChestRole.InputOutput: roleBtnBg.color = new Color(0.46f, 0.36f, 0.18f, 0.96f); break;
                    default: roleBtnBg.color = new Color(0.36f, 0.28f, 0.20f, 0.94f); break;
                }
            }

            if (tooltipText != null)
            {
                string roleName;
                switch (role)
                {
                    case ChestRole.Input: roleName = "输入"; break;
                    case ChestRole.Output: roleName = "输出"; break;
                    case ChestRole.InputOutput: roleName = "输入输出"; break;
                    default: roleName = "普通"; break;
                }

                tooltipText.text = boundCount > 0
                    ? (roleName + " · 左键切换 / 右键全解绑(" + boundCount + "机)")
                    : (roleName + " · 左键切换状态");
            }
        }

        public void Hide()
        {
            openChest = null;
            if (tooltipObj != null && tooltipObj.activeSelf)
                tooltipObj.SetActive(false);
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

            // 单按钮容器（默认暖木外框）
            GameObject btnGo = new GameObject("RoleIconBtn");
            btnGo.transform.SetParent(rootObj.transform, false);
            roleBtnRect = btnGo.AddComponent<RectTransform>();
            roleBtnRect.sizeDelta = new Vector2(46f, 46f);
            roleBtnBorder = btnGo.AddComponent<Image>();
            roleBtnBorder.color = new Color(0.22f, 0.15f, 0.09f, 0.95f);

            GameObject innerGo = new GameObject("InnerBg");
            innerGo.transform.SetParent(btnGo.transform, false);
            RectTransform innerRt = innerGo.AddComponent<RectTransform>();
            innerRt.anchorMin = Vector2.zero;
            innerRt.anchorMax = Vector2.one;
            innerRt.offsetMin = new Vector2(3f, 3f);
            innerRt.offsetMax = new Vector2(-3f, -3f);
            roleBtnBg = innerGo.AddComponent<Image>();
            roleBtnBg.color = new Color(0.36f, 0.28f, 0.20f, 0.95f);
            roleBtnBg.raycastTarget = false;

            GameObject iconGo = new GameObject("Icon");
            iconGo.transform.SetParent(innerGo.transform, false);
            RectTransform iconRt = iconGo.AddComponent<RectTransform>();
            iconRt.anchorMin = new Vector2(0.5f, 0.5f);
            iconRt.anchorMax = new Vector2(0.5f, 0.5f);
            iconRt.sizeDelta = new Vector2(30f, 30f);
            roleIconImage = iconGo.AddComponent<RawImage>();
            roleIconImage.raycastTarget = false;

            // 悬停微提示（平时隐藏，无常驻文字）
            tooltipObj = new GameObject("HoverTooltip");
            tooltipObj.transform.SetParent(rootObj.transform, false);
            tooltipRect = tooltipObj.AddComponent<RectTransform>();
            tooltipRect.sizeDelta = new Vector2(236f, 28f);
            Image tipBg = tooltipObj.AddComponent<Image>();
            tipBg.color = new Color(0.12f, 0.10f, 0.08f, 0.92f);
            tipBg.raycastTarget = false;

            GameObject tipTextGo = new GameObject("Label");
            tipTextGo.transform.SetParent(tooltipObj.transform, false);
            RectTransform tipTextRt = tipTextGo.AddComponent<RectTransform>();
            tipTextRt.anchorMin = Vector2.zero;
            tipTextRt.anchorMax = Vector2.one;
            tipTextRt.offsetMin = new Vector2(6f, 0f);
            tipTextRt.offsetMax = new Vector2(-6f, 0f);
            tooltipText = tipTextGo.AddComponent<Text>();
            tooltipText.font = font;
            tooltipText.fontSize = 13;
            tooltipText.fontStyle = FontStyle.Bold;
            tooltipText.alignment = TextAnchor.MiddleCenter;
            tooltipText.color = new Color(0.96f, 0.90f, 0.72f, 1f);
            tooltipText.raycastTarget = false;

            tooltipObj.SetActive(false);
        }

        private void EnsureIconTextures()
        {
            if (texNone != null) return;
            texNone = BuildRoleTexture(ChestRole.None);
            texInput = BuildRoleTexture(ChestRole.Input);
            texOutput = BuildRoleTexture(ChestRole.Output);
            texBoth = BuildRoleTexture(ChestRole.InputOutput);
        }

        private static Texture2D BuildRoleTexture(ChestRole role)
        {
            const int size = 64;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;

            Color[] pixels = new Color[size * size];
            Color clear = new Color(0f, 0f, 0f, 0f);
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = clear;

            if (role == ChestRole.None)
            {
                Color c = new Color(0.84f, 0.84f, 0.82f, 0.92f);
                DrawRing(pixels, size, 32f, 32f, 19f, 4.2f, c);
                DrawLine(pixels, size, 19f, 19f, 45f, 45f, 4.0f, c);
            }
            else if (role == ChestRole.Input)
            {
                Color c = new Color(0.42f, 0.78f, 1.0f, 1f);
                // 向下箭头 + 底部托盘
                DrawLine(pixels, size, 32f, 52f, 32f, 22f, 5.2f, c);
                DrawLine(pixels, size, 18f, 33f, 32f, 19f, 5.0f, c);
                DrawLine(pixels, size, 46f, 33f, 32f, 19f, 5.0f, c);
                DrawLine(pixels, size, 15f, 12f, 49f, 12f, 4.5f, c);
            }
            else if (role == ChestRole.Output)
            {
                Color c = new Color(0.45f, 0.92f, 0.56f, 1f);
                // 向上箭头 + 底部托盘
                DrawLine(pixels, size, 32f, 18f, 32f, 48f, 5.2f, c);
                DrawLine(pixels, size, 18f, 37f, 32f, 51f, 5.0f, c);
                DrawLine(pixels, size, 46f, 37f, 32f, 51f, 5.0f, c);
                DrawLine(pixels, size, 15f, 12f, 49f, 12f, 4.5f, c);
            }
            else
            {
                Color c = new Color(1.0f, 0.80f, 0.28f, 1f);
                // 左向下 + 右向上双向箭头
                DrawLine(pixels, size, 21f, 50f, 21f, 14f, 4.6f, c);
                DrawLine(pixels, size, 11f, 24f, 21f, 13f, 4.4f, c);
                DrawLine(pixels, size, 31f, 24f, 21f, 13f, 4.4f, c);

                DrawLine(pixels, size, 43f, 14f, 43f, 50f, 4.6f, c);
                DrawLine(pixels, size, 33f, 40f, 43f, 51f, 4.4f, c);
                DrawLine(pixels, size, 53f, 40f, 43f, 51f, 4.4f, c);
            }

            tex.SetPixels(pixels);
            tex.Apply(false, true);
            return tex;
        }

        private static void DrawRing(Color[] pixels, int size, float cx, float cy, float radius, float thickness, Color color)
        {
            float half = thickness * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - cx;
                    float dy = y + 0.5f - cy;
                    float d = Mathf.Abs(Mathf.Sqrt(dx * dx + dy * dy) - radius);
                    if (d <= half + 1.0f)
                    {
                        float alpha = Mathf.Clamp01((half + 1.0f - d));
                        BlendPixel(pixels, y * size + x, color, alpha);
                    }
                }
            }
        }

        private static void DrawLine(Color[] pixels, int size, float x0, float y0, float x1, float y1, float thickness, Color color)
        {
            float half = thickness * 0.5f;
            float vx = x1 - x0;
            float vy = y1 - y0;
            float lenSqr = vx * vx + vy * vy;
            if (lenSqr <= 0.0001f) return;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float px = x + 0.5f - x0;
                    float py = y + 0.5f - y0;
                    float t = Mathf.Clamp01((px * vx + py * vy) / lenSqr);
                    float dx = px - t * vx;
                    float dy = py - t * vy;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    if (d <= half + 1.0f)
                    {
                        float alpha = Mathf.Clamp01(half + 1.0f - d);
                        BlendPixel(pixels, y * size + x, color, alpha);
                    }
                }
            }
        }

        private static void BlendPixel(Color[] pixels, int idx, Color src, float coverage)
        {
            float a = src.a * coverage;
            if (a <= 0.001f) return;
            Color dst = pixels[idx];
            if (a > dst.a)
                pixels[idx] = new Color(src.r, src.g, src.b, a);
        }

        public void Dispose()
        {
            openChest = null;
            if (rootObj != null)
            {
                Object.Destroy(rootObj);
                rootObj = null;
            }
            if (texNone != null) { Object.Destroy(texNone); texNone = null; }
            if (texInput != null) { Object.Destroy(texInput); texInput = null; }
            if (texOutput != null) { Object.Destroy(texOutput); texOutput = null; }
            if (texBoth != null) { Object.Destroy(texBoth); texBoth = null; }

            roleBtnRect = null;
            roleBtnBg = null;
            roleBtnBorder = null;
            roleIconImage = null;
            tooltipObj = null;
            tooltipRect = null;
            tooltipText = null;
            vanillaStyleApplied = false;
            if (instance == this)
                instance = null;
        }
    }
}
