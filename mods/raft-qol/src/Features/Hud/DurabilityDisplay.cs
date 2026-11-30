using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using RaftQoL.Core;
using RaftQoL.Features.Items;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace RaftQoL.Features.Hud
{
    public enum DurabilityDisplayMode
    {
        Hover,
        Smart,
        Always,
    }

    // Shows the real remaining uses in the bottom-left corner of durable item slots (hover-only by default,
    // using a small calm off-white label so low durability doesn't clash with the red bar).
    public sealed class DurabilityDisplay : Feature
    {
        public override string Id => "DurabilityDisplay";
        public override string Module => "HUD";
        public override string Name => "Durability remaining uses";
        public override string Description => "Show remaining uses in the bottom-left corner of durable items (hover-only by default; batteries show a percentage).";
        public override bool InVanillaPlus => true;

        private static DurabilityDisplay instance;

        private static readonly Color LabelColor = new Color(0.95f, 0.96f, 0.98f, 0.90f);
        private static readonly Color OutlineColor = new Color(0f, 0f, 0f, 0.72f);
        private static readonly string[] NumberCache = new string[2048];
        private static readonly string[] PercentCache = new string[101];
        private static Font fallbackFont;

        private ConfigEntry<DurabilityDisplayMode> mode;
        private readonly Dictionary<Slot, Text> labels = new Dictionary<Slot, Text>();
        private readonly List<Slot> slotBuffer = new List<Slot>();
        private Slot hoveredSlot;

        protected override void BindSettings()
        {
            mode = Bind("Display mode", DurabilityDisplayMode.Hover, "When to show remaining uses: Hover = hovered item only, Smart = hovered/held/low durability, Always = every durable item.");
            mode.SettingChanged += (sender, args) => RefreshKnown();
        }

        protected override void OnEnable()
        {
            instance = this;
            Durability.ItemUsed += OnItemUsed;
            Durability.TiersChanged += RefreshKnown;
        }

        public override void OnWorldUnloaded() => Clear();

        protected override void OnDisable()
        {
            Durability.ItemUsed -= OnItemUsed;
            Durability.TiersChanged -= RefreshKnown;
            Clear();
            if (instance == this) instance = null;
        }

        private void Clear()
        {
            hoveredSlot = null;
            slotBuffer.Clear();
            foreach (var pair in labels)
            {
                if (pair.Value != null) Object.Destroy(pair.Value.gameObject);
            }
            labels.Clear();
        }

        private void RefreshKnown()
        {
            if (!Active) return;
            slotBuffer.Clear();
            foreach (var pair in labels)
            {
                if (pair.Key != null) slotBuffer.Add(pair.Key);
            }
            for (int i = 0; i < slotBuffer.Count; i++)
                Apply(slotBuffer[i]);
            slotBuffer.Clear();
        }

        private void OnItemUsed(ItemInstance item)
        {
            var player = Game.LocalPlayer;
            if (player == null || item == null) return;
            var inventory = player.Inventory;
            if (inventory == null) return;

            var hot = inventory.GetSelectedHotbarSlot();
            if (hot != null && hot.itemInstance == item)
            {
                Apply(hot);
                return;
            }
            foreach (var equip in inventory.equipSlots)
            {
                Slot slot = equip;
                if (slot != null && slot.itemInstance == item)
                {
                    Apply(slot);
                    return;
                }
            }
        }

        private void SetHovered(Slot next)
        {
            if (hoveredSlot == next) return;
            var prev = hoveredSlot;
            hoveredSlot = next;
            if (prev != null) Apply(prev);
            if (next != null) Apply(next);
        }

        private void Apply(Slot slot)
        {
            if (slot == null) return;
            if (slot.sliderComponent == null) return;

            var item = slot.itemInstance;
            if (slot.IsEmpty || item == null || item.Amount != 1 || item.BaseItemMaxUses <= 1)
            {
                HideLabel(slot);
                return;
            }

            bool isHovered = slot == hoveredSlot;
            DurabilityDisplayMode currentMode = mode.Value;
            bool show;
            if (currentMode == DurabilityDisplayMode.Hover)
                show = isHovered;
            else if (currentMode == DurabilityDisplayMode.Always)
                show = true;
            else
            {
                float ratio = Mathf.Clamp01(item.NormalizedUses);
                bool battery = IsBattery(item);
                int remCheck = battery ? 0 : Durability.GetEffectiveRemainingUses(item);
                bool low = ratio <= 0.25f || (!battery && remCheck <= 5);
                show = isHovered || IsHeld(slot) || low;
            }

            if (!show)
            {
                HideLabel(slot);
                return;
            }

            bool isBattery = IsBattery(item);
            string value = isBattery
                ? Percent(Mathf.RoundToInt(Mathf.Clamp01(item.NormalizedUses) * 100f))
                : Number(Durability.GetEffectiveRemainingUses(item));

            Text label = GetOrCreateLabel(slot);
            if (label == null) return;
            if (!label.gameObject.activeSelf) label.gameObject.SetActive(true);
            if (label.text != value) label.text = value;
        }

        private void HideLabel(Slot slot)
        {
            Text label;
            if (labels.TryGetValue(slot, out label) && label != null && label.gameObject.activeSelf)
                label.gameObject.SetActive(false);
        }

        private Text GetOrCreateLabel(Slot slot)
        {
            Text existing;
            if (labels.TryGetValue(slot, out existing))
            {
                if (existing != null) return existing;
                labels.Remove(slot);
            }

            var go = new GameObject("RaftQoL_DurabilityText", typeof(RectTransform));
            go.transform.SetParent(slot.transform, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.zero;
            rect.pivot = Vector2.zero;
            rect.anchoredPosition = new Vector2(4f, 6f);
            rect.sizeDelta = new Vector2(48f, 18f);

            var text = go.AddComponent<Text>();
            text.raycastTarget = false;
            text.alignment = TextAnchor.LowerLeft;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.color = LabelColor;

            Font font = slot.textComponent != null ? slot.textComponent.font : null;
            if (font == null)
            {
                if (fallbackFont == null) fallbackFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
                font = fallbackFont;
            }
            text.font = font;

            int baseSize = slot.textComponent != null && slot.textComponent.fontSize > 0 ? slot.textComponent.fontSize : 15;
            text.fontSize = Mathf.Clamp(Mathf.RoundToInt(baseSize * 0.72f), 10, 12);
            text.fontStyle = FontStyle.Normal;

            var outline = go.AddComponent<Outline>();
            outline.effectColor = OutlineColor;
            outline.effectDistance = new Vector2(0.8f, -0.8f);

            labels[slot] = text;
            return text;
        }

        private static bool IsHeld(Slot slot)
        {
            var player = Game.LocalPlayer;
            if (player == null || player.Inventory == null || player.Inventory.hotbar == null) return false;
            return player.Inventory.hotbar.IsSelectedHotSlot(slot);
        }

        private static bool IsBattery(ItemInstance item)
        {
            var baseItem = item.baseItem;
            if (baseItem == null) return false;
            string name = baseItem.UniqueName;
            return name != null && name.IndexOf("Battery", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string Number(int value)
        {
            if (value < 0) value = 0;
            if (value >= NumberCache.Length) return value.ToString();
            return NumberCache[value] ?? (NumberCache[value] = value.ToString());
        }

        private static string Percent(int value)
        {
            value = Mathf.Clamp(value, 0, 100);
            return PercentCache[value] ?? (PercentCache[value] = value + "%");
        }

        [HarmonyPatch(typeof(Slot), nameof(Slot.RefreshComponents))]
        private static class RefreshPatch
        {
            private static void Postfix(Slot __instance)
            {
                var self = instance;
                if (self != null) self.Apply(__instance);
            }
        }

        [HarmonyPatch(typeof(Hotbar), nameof(Hotbar.SelectHotslot))]
        private static class SelectPatch
        {
            private static void Prefix(Hotbar __instance, out Slot __state)
            {
                __state = __instance.selectedSlot;
            }

            private static void Postfix(Hotbar __instance, Slot __state)
            {
                var self = instance;
                if (self == null) return;
                if (__state != null) self.Apply(__state);
                if (__instance.selectedSlot != null && __instance.selectedSlot != __state)
                    self.Apply(__instance.selectedSlot);
            }
        }

        [HarmonyPatch(typeof(global::Inventory), nameof(global::Inventory.HoverEnter))]
        private static class HoverEnterPatch
        {
            private static void Postfix(Slot slot)
            {
                var self = instance;
                if (self != null) self.SetHovered(slot);
            }
        }

        [HarmonyPatch(typeof(global::Inventory), nameof(global::Inventory.HoverExit))]
        private static class HoverExitPatch
        {
            private static void Postfix(Slot slot)
            {
                var self = instance;
                if (self != null && self.hoveredSlot == slot) self.SetHovered(null);
            }
        }

        [HarmonyPatch(typeof(global::Inventory), nameof(global::Inventory.OnMenuClose))]
        private static class MenuClosePatch
        {
            private static void Postfix()
            {
                var self = instance;
                if (self != null) self.SetHovered(null);
            }
        }
    }
}
