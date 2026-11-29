using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RaftAutomation.Core;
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

        private readonly AutomationConfig config;
        private readonly List<ClickRegion> clickRegions = new List<ClickRegion>();

        private GameObject rootObj;
        private Canvas canvas;
        private bool isOpen;
        private bool prevCursorVisible;
        private CursorLockMode prevCursorLock;

        // 控件文本引用
        private Text enabledVal;
        private Text radiusVal;
        private Text reserveVal;
        private Text pollVal;
        private Text fuelVal;
        private Text fallbackVal;
        private Text soundVal;
        private Text badgeVal;
        private Text machineBadgeVal;
        private Text keyVal;

        public static bool InputLocked { get; private set; }
        public bool IsOpen { get { return isOpen; } }

        public SettingsPanelUi(AutomationConfig config)
        {
            this.config = config;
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
            if (!ModMeta.IsInWorld())
            {
                if (isOpen) SetOpen(false);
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

        public void SetOpen(bool open)
        {
            if (isOpen == open) return;
            isOpen = open;
            InputLocked = open;

            if (open)
            {
                EnsureUi();
                prevCursorVisible = Cursor.visible;
                prevCursorLock = Cursor.lockState;
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
                RefreshLabels();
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

        private void EnsureUi()
        {
            if (rootObj != null) return;

            Font font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            rootObj = new GameObject("RaftAutomation_SettingsPanel");
            Object.DontDestroyOnLoad(rootObj);

            canvas = rootObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 220;

            CanvasScaler scaler = rootObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);

            GameObject backdrop = new GameObject("Backdrop");
            backdrop.transform.SetParent(rootObj.transform, false);
            RectTransform bdRt = backdrop.AddComponent<RectTransform>();
            bdRt.anchorMin = Vector2.zero;
            bdRt.anchorMax = Vector2.one;
            bdRt.offsetMin = Vector2.zero;
            bdRt.offsetMax = Vector2.zero;
            Image bdImg = backdrop.AddComponent<Image>();
            bdImg.color = new Color(0f, 0f, 0f, 0.45f);

            GameObject panel = new GameObject("Panel");
            panel.transform.SetParent(rootObj.transform, false);
            RectTransform pRt = panel.AddComponent<RectTransform>();
            pRt.anchorMin = new Vector2(0.5f, 0.5f);
            pRt.anchorMax = new Vector2(0.5f, 0.5f);
            pRt.pivot = new Vector2(0.5f, 0.5f);
            pRt.sizeDelta = new Vector2(620f, 590f);

            Image pBg = panel.AddComponent<Image>();
            pBg.color = new Color(0.11f, 0.14f, 0.18f, 0.96f);

            CreateText(panel.transform, font, "Raft Automation — 木筏自动化设置", 24, FontStyle.Bold,
                new Color(0.98f, 0.85f, 0.42f, 1f), new Vector2(0f, 255f), new Vector2(540f, 38f));

            CreateButton(panel.transform, font, "×", new Vector2(275f, 257f), new Vector2(36f, 36f),
                new Color(0.55f, 0.20f, 0.20f, 1f), () => SetOpen(false));

            float y = 195f;
            float step = 46f;

            enabledVal = CreateToggleRow(panel.transform, font, "自动化总开关", y, () => { config.Enabled = !config.Enabled; SaveAndRefresh(); }); y -= step;
            radiusVal = CreateStepperRow(panel.transform, font, "箱子搜索半径 (米)", y,
                () => { config.SearchRadius -= 0.5f; SaveAndRefresh(); },
                () => { config.SearchRadius += 0.5f; SaveAndRefresh(); }); y -= step;
            reserveVal = CreateStepperRow(panel.transform, font, "默认保留原料数量", y,
                () => { config.ReserveCount -= 1; SaveAndRefresh(); },
                () => { config.ReserveCount += 1; SaveAndRefresh(); }); y -= step;
            pollVal = CreateStepperRow(panel.transform, font, "轮询检查间隔 (秒)", y,
                () => { config.PollInterval -= 0.5f; SaveAndRefresh(); },
                () => { config.PollInterval += 0.5f; SaveAndRefresh(); }); y -= step;
            fuelVal = CreateToggleRow(panel.transform, font, "木板燃料补充策略", y,
                () => { config.FuelMode = (config.FuelMode == 0) ? 1 : 0; SaveAndRefresh(); }); y -= step;
            fallbackVal = CreateToggleRow(panel.transform, font, "允许原料/成品顺延箱子", y,
                () => { config.AllowPrimaryChestFallback = !config.AllowPrimaryChestFallback; SaveAndRefresh(); }); y -= step;
            soundVal = CreateToggleRow(panel.transform, font, "开关提示音效", y,
                () => { config.PlaySound = !config.PlaySound; SaveAndRefresh(); }); y -= step;
            badgeVal = CreateToggleRow(panel.transform, font, "打开箱子时显示关联提示", y,
                () => { config.ShowChestBadge = !config.ShowChestBadge; SaveAndRefresh(); }); y -= step;
            machineBadgeVal = CreateToggleRow(panel.transform, font, "机器顶部显示自动化标", y,
                () => { config.ShowMachineBadges = !config.ShowMachineBadges; SaveAndRefresh(); }); y -= step;
            keyVal = CreateToggleRow(panel.transform, font, "快捷开关方式", y,
                () => { config.ToggleWithShiftRightClick = !config.ToggleWithShiftRightClick; SaveAndRefresh(); });

            CreateText(panel.transform, font,
                "操作说明：对着机器或配方纸按住 Shift+右键 开关/绑定；按 F7 或 Esc 关闭面板",
                14, FontStyle.Normal, new Color(0.75f, 0.80f, 0.85f, 1f),
                new Vector2(0f, -264f), new Vector2(580f, 32f));

            rootObj.SetActive(false);
        }

        private void SaveAndRefresh()
        {
            config.Save();
            RefreshLabels();
        }

        private void RefreshLabels()
        {
            if (enabledVal == null) return;
            enabledVal.text = config.Enabled ? "已开启" : "已关闭";
            radiusVal.text = config.SearchRadius.ToString("0.0") + " m";
            reserveVal.text = config.ReserveCount + " 个";
            pollVal.text = config.PollInterval.ToString("0.0") + " s";
            fuelVal.text = config.GetFuelMode() == FuelRefillMode.RefillFullWhenLow ? "剩≤1补满" : "低于3补1";
            fallbackVal.text = config.AllowPrimaryChestFallback ? "允许顺延" : "仅最近1个";
            soundVal.text = config.PlaySound ? "开启" : "静音";
            badgeVal.text = config.ShowChestBadge ? "显示" : "隐藏";
            machineBadgeVal.text = config.ShowMachineBadges ? "显示" : "隐藏";
            keyVal.text = config.ToggleWithShiftRightClick ? "Shift + 右键" : "已禁用右键";
        }

        private Text CreateToggleRow(Transform parent, Font font, string label, float y, Action onToggle)
        {
            CreateText(parent, font, label, 18, FontStyle.Normal, Color.white,
                new Vector2(-115f, y), new Vector2(320f, 34f), TextAnchor.MiddleLeft);

            return CreateButton(parent, font, "-", new Vector2(160f, y), new Vector2(180f, 34f),
                new Color(0.20f, 0.30f, 0.42f, 1f), onToggle);
        }

        private Text CreateStepperRow(Transform parent, Font font, string label, float y, Action onMinus, Action onPlus)
        {
            CreateText(parent, font, label, 18, FontStyle.Normal, Color.white,
                new Vector2(-115f, y), new Vector2(320f, 34f), TextAnchor.MiddleLeft);

            CreateButton(parent, font, "-", new Vector2(86f, y), new Vector2(36f, 34f),
                new Color(0.25f, 0.29f, 0.35f, 1f), onMinus);

            Text val = CreateText(parent, font, "-", 18, FontStyle.Bold, new Color(0.98f, 0.88f, 0.55f, 1f),
                new Vector2(160f, y), new Vector2(96f, 34f), TextAnchor.MiddleCenter);

            CreateButton(parent, font, "+", new Vector2(234f, y), new Vector2(36f, 34f),
                new Color(0.25f, 0.29f, 0.35f, 1f), onPlus);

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

        private Text CreateButton(
            Transform parent,
            Font font,
            string text,
            Vector2 pos,
            Vector2 size,
            Color bgColor,
            Action onClick)
        {
            GameObject go = new GameObject("Btn");
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            Image img = go.AddComponent<Image>();
            img.color = bgColor;

            clickRegions.Add(new ClickRegion { Rect = rt, OnClick = onClick });

            return CreateText(go.transform, font, text, 17, FontStyle.Bold, Color.white, Vector2.zero, size);
        }

        public void Dispose()
        {
            if (isOpen)
                SetOpen(false);
            InputLocked = false;
            clickRegions.Clear();
            if (rootObj != null)
            {
                Object.Destroy(rootObj);
                rootObj = null;
            }
            canvas = null;
        }
    }
}
