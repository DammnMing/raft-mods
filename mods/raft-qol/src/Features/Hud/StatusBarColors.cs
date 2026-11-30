using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using RaftQoL.Core;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace RaftQoL.Features.Hud
{
    // Smoothly colors hunger and thirst bars every frame (no step jumps during recovery), displays percentages on
    // health/thirst/hunger/oxygen bars, and integrates the radial oxygen HUD into a matching bottom-left bar.
    public sealed class StatusBarColors : Feature
    {
        public override string Id => "StatusBarColors";
        public override string Module => "HUD";
        public override string Name => "Status bars & oxygen HUD";
        public override string Description => "Smoothly color hunger/thirst bars, show percentages on all status bars, and integrate oxygen into the bottom-left HUD.";
        public override bool InVanillaPlus => true;

        private static readonly Color BonusHungerColor = new Color(1.00f, 0.84f, 0.25f, 1f);
        private static readonly Color BonusThirstColor = new Color(0.28f, 0.88f, 0.96f, 1f);
        private static readonly Color OxygenFullColor = new Color(0.35f, 0.84f, 1.00f, 1f);
        private static readonly Color OxygenMidColor = new Color(0.24f, 0.72f, 0.92f, 1f);
        private static readonly Color OxygenLowColor = new Color(0.96f, 0.62f, 0.16f, 1f);
        private static readonly Color OxygenCritColor = new Color(0.90f, 0.16f, 0.16f, 1f);
        private static readonly Color PercentTextColor = new Color(1f, 1f, 1f, 0.92f);
        private static readonly Color PercentOutlineColor = new Color(0f, 0f, 0f, 0.82f);

        private static readonly string[] PercentCache = new string[101];
        private static Font fallbackFont;
        private static StatusBarColors instance;

        private ConfigEntry<bool> showPercentages;
        private ConfigEntry<bool> bottomLeftOxygen;

        private readonly Dictionary<Image, Color> originalColors = new Dictionary<Image, Color>();
        private PlayerStats cachedStats;
        private CanvasHelper cachedCanvas;

        private bool hasHungerColor;
        private Color displayedHungerColor;
        private bool hasThirstColor;
        private Color displayedThirstColor;
        private bool hasOxygenColor;
        private Color displayedOxygenColor;

        private Text healthPercentText;
        private Text thirstPercentText;
        private Text hungerPercentText;
        private Text oxygenPercentText;

        private int lastHealthNorm = -1, lastHealthBonus = -1;
        private int lastThirstNorm = -1, lastThirstBonus = -1;
        private int lastHungerNorm = -1, lastHungerBonus = -1;
        private int lastOxygenPct = -1;

        private GameObject oxygenBarRoot;
        private Slider oxygenSlider;
        private Image oxygenFill;
        private bool oxygenShown;

        protected override void BindSettings()
        {
            showPercentages = Bind("Show percentages", true, "Show percentage values inside health, thirst, hunger, and oxygen bars.");
            bottomLeftOxygen = Bind("Bottom-left oxygen bar", true, "Hide the top radial oxygen HUD and display a matching oxygen bar above the bottom-left status bars.");
            showPercentages.SettingChanged += (s, e) => RefreshPercentVisibility();
            bottomLeftOxygen.SettingChanged += (s, e) => RefreshOxygenMode();
        }

        protected override void OnEnable()
        {
            instance = this;
            RefreshNow();
        }

        public override void OnWorldLoaded() => RefreshNow();

        public override void OnWorldUnloaded() => RestoreAndClear();

        protected override void OnDisable()
        {
            RestoreAndClear();
            if (instance == this) instance = null;
        }

        public override void Update()
        {
            if (!Game.InWorld) return;
            var player = Game.LocalPlayer;
            if (player == null || player.Stats == null) return;
            ApplyFrame(player.Stats, Time.unscaledDeltaTime);
        }

        private void RefreshNow()
        {
            var player = Game.LocalPlayer;
            if (player == null || player.Stats == null) return;
            ApplyFrame(player.Stats, 1f);
        }

        private void RefreshPercentVisibility()
        {
            bool show = Active && showPercentages.Value;
            SetTextActive(healthPercentText, show);
            SetTextActive(thirstPercentText, show);
            SetTextActive(hungerPercentText, show);
            SetTextActive(oxygenPercentText, show);
            lastHealthNorm = lastThirstNorm = lastHungerNorm = lastOxygenPct = -1;
        }

        private void RefreshOxygenMode()
        {
            if (!Active) return;
            if (!bottomLeftOxygen.Value)
            {
                DestroyOxygenBar();
                if (cachedCanvas != null && cachedStats != null && cachedStats.stat_oxygen != null)
                    cachedCanvas.SetFatigueSlider(cachedStats.stat_oxygen.NormalValue);
            }
            else if (cachedCanvas != null && cachedCanvas.fatigueParent != null)
            {
                cachedCanvas.fatigueParent.SetActive(false);
            }
        }

        private void ApplyFrame(PlayerStats stats, float dt)
        {
            var canvas = stats.canvas;
            if (canvas == null) return;

            if (cachedStats != stats || cachedCanvas != canvas)
            {
                RestoreAndClear();
                cachedStats = stats;
                cachedCanvas = canvas;
            }

            float lerpT = dt >= 0.99f ? 1f : 1f - Mathf.Exp(-7.5f * Mathf.Max(0.001f, dt));

            if (stats.stat_hunger != null)
            {
                ApplyNormalBar(canvas.hungerSlider, stats.stat_hunger.normalConsumable, ref hasHungerColor, ref displayedHungerColor, lerpT);
                ApplyFixedBar(canvas.bonusHungerSlider, BonusHungerColor);
            }

            if (stats.stat_thirst != null)
            {
                ApplyNormalBar(canvas.thirstSlider, stats.stat_thirst.normalConsumable, ref hasThirstColor, ref displayedThirstColor, lerpT);
                ApplyFixedBar(canvas.bonusThirstSlider, BonusThirstColor);
            }

            UpdateOxygenBar(stats, canvas, lerpT);
            UpdatePercentages(stats, canvas);
        }

        private void ApplyNormalBar(UISlider_Stat slider, Stat_Consumable stat, ref bool hasColor, ref Color displayed, float lerpT)
        {
            if (slider == null || stat == null) return;
            float currentRatio = Mathf.Clamp01(stat.NormalValue);
            Color targetColor = EvaluateSurvivalGradient(currentRatio);

            if (!hasColor)
            {
                displayed = targetColor;
                hasColor = true;
            }
            else
            {
                displayed = Color.Lerp(displayed, targetColor, lerpT);
            }

            ApplyImageRgb(slider.sliderFill, displayed);

            // Recovery preview bar gently brightens the current smooth color instead of jumping ahead to full green.
            Color previewColor = Color.Lerp(displayed, Color.white, 0.35f);
            ApplyImageRgb(slider.targetSliderFill, previewColor);
        }

        private void ApplyFixedBar(UISlider_Stat slider, Color color)
        {
            if (slider == null) return;
            ApplyImageRgb(slider.sliderFill, color);
            ApplyImageRgb(slider.targetSliderFill, color);
        }

        private void UpdateOxygenBar(PlayerStats stats, CanvasHelper canvas, float lerpT)
        {
            if (!bottomLeftOxygen.Value || stats.stat_oxygen == null)
            {
                if (oxygenBarRoot != null && oxygenBarRoot.activeSelf) oxygenBarRoot.SetActive(false);
                return;
            }

            if (canvas.fatigueParent != null && canvas.fatigueParent.activeSelf)
                canvas.fatigueParent.SetActive(false);

            float ratio = Mathf.Clamp01(stats.stat_oxygen.NormalValue);
            bool wantShow = ratio < 0.999f;

            if (!wantShow)
            {
                if (oxygenBarRoot != null && oxygenBarRoot.activeSelf) oxygenBarRoot.SetActive(false);
                oxygenShown = false;
                hasOxygenColor = false;
                return;
            }

            EnsureOxygenBar(canvas);
            if (oxygenBarRoot == null) return;
            if (!oxygenBarRoot.activeSelf) oxygenBarRoot.SetActive(true);
            oxygenShown = true;

            if (oxygenSlider != null) oxygenSlider.value = ratio;

            Color target = EvaluateOxygenGradient(ratio);
            if (!hasOxygenColor)
            {
                displayedOxygenColor = target;
                hasOxygenColor = true;
            }
            else
            {
                displayedOxygenColor = Color.Lerp(displayedOxygenColor, target, lerpT);
            }

            if (oxygenFill != null)
            {
                Color c = oxygenFill.color;
                oxygenFill.color = new Color(displayedOxygenColor.r, displayedOxygenColor.g, displayedOxygenColor.b, c.a > 0.01f ? c.a : 1f);
            }
        }

        private void EnsureOxygenBar(CanvasHelper canvas)
        {
            if (oxygenBarRoot != null) return;
            if (canvas.thirstSlider == null || canvas.healthSlider == null) return;
            Transform parent = canvas.thirstSlider.transform.parent;
            if (parent == null) return;

            GameObject clone = Object.Instantiate(canvas.thirstSlider.gameObject, parent, false);
            clone.name = "RaftQoL_OxygenBar";

            // Remove cloned UISlider_Stat so vanilla Update() will not alter alpha/blinking.
            var statComp = clone.GetComponent<UISlider_Stat>();
            if (statComp != null)
            {
                oxygenSlider = statComp.sliderComponent;
                oxygenFill = statComp.sliderFill;
                if (statComp.targetSliderFill != null)
                    statComp.targetSliderFill.gameObject.SetActive(false);
                if (statComp.blinkImage != null)
                    statComp.blinkImage.gameObject.SetActive(false);
                Object.Destroy(statComp);
            }

            if (oxygenSlider == null) oxygenSlider = clone.GetComponentInChildren<Slider>(true);
            if (oxygenFill == null && oxygenSlider != null && oxygenSlider.fillRect != null)
                oxygenFill = oxygenSlider.fillRect.GetComponent<Image>();

            // Destroy any cloned percentage label that might have come from thirstSlider.
            Transform oldLabel = clone.transform.Find("RaftQoL_BarPercent");
            if (oldLabel != null) Object.Destroy(oldLabel.gameObject);

            var layout = parent.GetComponent<LayoutGroup>();
            if (layout == null)
            {
                var healthRect = canvas.healthSlider.GetComponent<RectTransform>();
                var thirstRect = canvas.thirstSlider.GetComponent<RectTransform>();
                var hungerRect = canvas.hungerSlider != null ? canvas.hungerSlider.GetComponent<RectTransform>() : null;
                var oxyRect = clone.GetComponent<RectTransform>();
                if (healthRect != null && thirstRect != null && oxyRect != null)
                {
                    float maxY = healthRect.anchoredPosition.y;
                    if (thirstRect.anchoredPosition.y > maxY) maxY = thirstRect.anchoredPosition.y;
                    if (hungerRect != null && hungerRect.anchoredPosition.y > maxY) maxY = hungerRect.anchoredPosition.y;

                    float stepY = Mathf.Abs(healthRect.anchoredPosition.y - thirstRect.anchoredPosition.y);
                    if (stepY < 5f && hungerRect != null)
                        stepY = Mathf.Abs(thirstRect.anchoredPosition.y - hungerRect.anchoredPosition.y);
                    if (stepY < 5f)
                        stepY = Mathf.Max(22f, healthRect.rect.height + 6f);

                    oxyRect.anchoredPosition = new Vector2(healthRect.anchoredPosition.x, maxY + stepY);
                }
            }
            else
            {
                clone.transform.SetAsFirstSibling();
            }

            oxygenBarRoot = clone;
            oxygenPercentText = CreatePercentLabel(clone.transform, canvas.healthSlider.transform);
            SetTextActive(oxygenPercentText, showPercentages.Value);
        }

        private void UpdatePercentages(PlayerStats stats, CanvasHelper canvas)
        {
            if (!showPercentages.Value) return;

            if (canvas.healthSlider != null && stats.stat_health != null)
            {
                if (healthPercentText == null) healthPercentText = CreatePercentLabel(canvas.healthSlider.transform, canvas.healthSlider.transform);
                int norm = Mathf.RoundToInt(Mathf.Clamp01(stats.stat_health.NormalValue) * 100f);
                int bonus = stats.stat_BonusHealth != null ? Mathf.RoundToInt(Mathf.Clamp01(stats.stat_BonusHealth.NormalValue) * 100f) : 0;
                ApplyPercentText(healthPercentText, norm, bonus, ref lastHealthNorm, ref lastHealthBonus);
            }

            if (canvas.thirstSlider != null && stats.stat_thirst != null && stats.stat_thirst.Normal != null)
            {
                if (thirstPercentText == null) thirstPercentText = CreatePercentLabel(canvas.thirstSlider.transform, canvas.thirstSlider.transform);
                int norm = Mathf.RoundToInt(Mathf.Clamp01(stats.stat_thirst.Normal.NormalValue) * 100f);
                int bonus = stats.stat_thirst.Bonus != null ? Mathf.RoundToInt(Mathf.Clamp01(stats.stat_thirst.Bonus.NormalValue) * 100f) : 0;
                ApplyPercentText(thirstPercentText, norm, bonus, ref lastThirstNorm, ref lastThirstBonus);
            }

            if (canvas.hungerSlider != null && stats.stat_hunger != null && stats.stat_hunger.Normal != null)
            {
                if (hungerPercentText == null) hungerPercentText = CreatePercentLabel(canvas.hungerSlider.transform, canvas.hungerSlider.transform);
                int norm = Mathf.RoundToInt(Mathf.Clamp01(stats.stat_hunger.Normal.NormalValue) * 100f);
                int bonus = stats.stat_hunger.Bonus != null ? Mathf.RoundToInt(Mathf.Clamp01(stats.stat_hunger.Bonus.NormalValue) * 100f) : 0;
                ApplyPercentText(hungerPercentText, norm, bonus, ref lastHungerNorm, ref lastHungerBonus);
            }

            if (oxygenShown && oxygenPercentText != null && stats.stat_oxygen != null)
            {
                int oxy = Mathf.RoundToInt(Mathf.Clamp01(stats.stat_oxygen.NormalValue) * 100f);
                if (oxy != lastOxygenPct)
                {
                    lastOxygenPct = oxy;
                    oxygenPercentText.text = CachedPercent(oxy);
                }
            }
        }

        private static void ApplyPercentText(Text label, int norm, int bonus, ref int lastNorm, ref int lastBonus)
        {
            if (label == null) return;
            if (!label.gameObject.activeSelf) label.gameObject.SetActive(true);
            if (norm == lastNorm && bonus == lastBonus) return;
            lastNorm = norm;
            lastBonus = bonus;
            label.text = bonus > 0 ? CachedPercent(norm) + "+" + CachedPercent(bonus) : CachedPercent(norm);
        }

        private static Text CreatePercentLabel(Transform parent, Transform fontSource)
        {
            if (parent == null) return null;
            Transform existing = parent.Find("RaftQoL_BarPercent");
            if (existing != null)
            {
                var exText = existing.GetComponent<Text>();
                if (exText != null) return exText;
            }

            var go = new GameObject("RaftQoL_BarPercent", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            go.transform.SetAsLastSibling();

            var rect = (RectTransform)go.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(4f, 0f);
            rect.offsetMax = new Vector2(-4f, 0f);

            var text = go.AddComponent<Text>();
            text.raycastTarget = false;
            text.alignment = TextAnchor.MiddleCenter;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.color = PercentTextColor;
            text.fontSize = 11;
            text.fontStyle = FontStyle.Bold;

            Font font = null;
            if (fontSource != null)
            {
                var srcText = fontSource.GetComponentInChildren<Text>(true);
                if (srcText != null) font = srcText.font;
            }
            if (font == null)
            {
                if (fallbackFont == null) fallbackFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
                font = fallbackFont;
            }
            text.font = font;

            var outline = go.AddComponent<Outline>();
            outline.effectColor = PercentOutlineColor;
            outline.effectDistance = new Vector2(0.9f, -0.9f);

            return text;
        }

        private static string CachedPercent(int value)
        {
            value = Mathf.Clamp(value, 0, 100);
            return PercentCache[value] ?? (PercentCache[value] = value + "%");
        }

        private static void SetTextActive(Text text, bool active)
        {
            if (text != null && text.gameObject.activeSelf != active)
                text.gameObject.SetActive(active);
        }

        // Continuous perceptual gradient from 0% (red) -> 25% (orange) -> 55% (warm yellow) -> 80% (lime) -> 100% (emerald).
        private static Color EvaluateSurvivalGradient(float ratio)
        {
            ratio = Mathf.Clamp01(ratio);
            float h;
            if (ratio < 0.25f)
                h = Mathf.Lerp(0.00f, 0.06f, ratio / 0.25f);
            else if (ratio < 0.55f)
                h = Mathf.Lerp(0.06f, 0.13f, (ratio - 0.25f) / 0.30f);
            else if (ratio < 0.80f)
                h = Mathf.Lerp(0.13f, 0.24f, (ratio - 0.55f) / 0.25f);
            else
                h = Mathf.Lerp(0.24f, 0.36f, (ratio - 0.80f) / 0.20f);

            float s = Mathf.Lerp(0.84f, 0.72f, ratio);
            float v = Mathf.Lerp(0.88f, 0.86f, ratio);
            return Color.HSVToRGB(h, s, v);
        }

        private static Color EvaluateOxygenGradient(float ratio)
        {
            ratio = Mathf.Clamp01(ratio);
            if (ratio >= 0.55f) return Color.Lerp(OxygenMidColor, OxygenFullColor, (ratio - 0.55f) / 0.45f);
            if (ratio >= 0.20f) return Color.Lerp(OxygenLowColor, OxygenMidColor, (ratio - 0.20f) / 0.35f);
            return Color.Lerp(OxygenCritColor, OxygenLowColor, ratio / 0.20f);
        }

        private void ApplyImageRgb(Image image, Color rgbSource)
        {
            if (image == null) return;
            if (!originalColors.ContainsKey(image))
                originalColors[image] = image.color;

            Color current = image.color;
            if (Math.Abs(current.r - rgbSource.r) < 0.002f &&
                Math.Abs(current.g - rgbSource.g) < 0.002f &&
                Math.Abs(current.b - rgbSource.b) < 0.002f)
            {
                return;
            }

            image.color = new Color(rgbSource.r, rgbSource.g, rgbSource.b, current.a);
        }

        private void DestroyOxygenBar()
        {
            if (oxygenBarRoot != null) Object.Destroy(oxygenBarRoot);
            oxygenBarRoot = null;
            oxygenSlider = null;
            oxygenFill = null;
            oxygenPercentText = null;
            oxygenShown = false;
            hasOxygenColor = false;
            lastOxygenPct = -1;
        }

        private void RestoreAndClear()
        {
            foreach (var pair in originalColors)
            {
                var image = pair.Key;
                if (image == null) continue;
                var orig = pair.Value;
                image.color = new Color(orig.r, orig.g, orig.b, image.color.a);
            }
            originalColors.Clear();

            if (healthPercentText != null) Object.Destroy(healthPercentText.gameObject);
            if (thirstPercentText != null) Object.Destroy(thirstPercentText.gameObject);
            if (hungerPercentText != null) Object.Destroy(hungerPercentText.gameObject);
            healthPercentText = null;
            thirstPercentText = null;
            hungerPercentText = null;

            DestroyOxygenBar();

            if (cachedCanvas != null && cachedStats != null && cachedStats.stat_oxygen != null)
                cachedCanvas.SetFatigueSlider(cachedStats.stat_oxygen.NormalValue);

            cachedStats = null;
            cachedCanvas = null;
            hasHungerColor = false;
            hasThirstColor = false;
            lastHealthNorm = lastHealthBonus = -1;
            lastThirstNorm = lastThirstBonus = -1;
            lastHungerNorm = lastHungerBonus = -1;
        }

        [HarmonyPatch(typeof(CanvasHelper), nameof(CanvasHelper.SetFatigueSlider))]
        private static class HideRadialOxygenPatch
        {
            private static void Postfix(CanvasHelper __instance)
            {
                var self = instance;
                if (self == null || !self.bottomLeftOxygen.Value) return;
                if (__instance != null && __instance.fatigueParent != null && __instance.fatigueParent.activeSelf)
                    __instance.fatigueParent.SetActive(false);
            }
        }

        [HarmonyPatch(typeof(PlayerStats), "UpdateUISliders")]
        private static class UpdateUISlidersPatch
        {
            private static void Postfix(PlayerStats __instance)
            {
                var self = instance;
                if (self == null) return;
                var local = Game.LocalPlayer;
                if (local == null || __instance != local.Stats) return;
                self.ApplyFrame(__instance, Time.unscaledDeltaTime);
            }
        }
    }
}
