using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using RaftQoL.Core;
using RaftQoL.Features.Items;
using UnityEngine;
using UnityEngine.UI;

namespace RaftQoL.Features.Hud
{
    public enum DurabilityDisplayMode
    {
        Smart,
        Always,
    }

    // Shows the real remaining uses in the corner of durable item slots (held item or low durability by default).
    // The vanilla durability bar and its gradient are left untouched.
    public sealed class DurabilityDisplay : Feature
    {
        public override string Id => "DurabilityDisplay";
        public override string Module => "HUD";
        public override string Name => "Durability remaining uses";
        public override string Description => "Show remaining uses on durable items (held or low durability by default; batteries show a percentage).";
        public override bool InVanillaPlus => true;

        private static DurabilityDisplay instance;

        private static readonly Color LowStartColor = new Color(1.00f, 0.62f, 0.18f, 1f);
        private static readonly Color LowEndColor = new Color(0.92f, 0.16f, 0.16f, 1f);
        private static readonly string[] NumberCache = new string[1024];
        private static readonly string[] PercentCache = new string[101];

        private ConfigEntry<DurabilityDisplayMode> mode;
        private readonly Dictionary<Text, Color> originalColors = new Dictionary<Text, Color>();
        private readonly List<Slot> touched = new List<Slot>();
        private readonly HashSet<Slot> touchedSet = new HashSet<Slot>();

        protected override void BindSettings()
        {
            mode = Bind("Display mode", DurabilityDisplayMode.Smart, "When to show remaining uses: Smart = held item or low durability, Always = every durable item.");
            mode.SettingChanged += (sender, args) => RefreshTouched();
        }

        protected override void OnEnable()
        {
            instance = this;
            Durability.ItemUsed += OnItemUsed;
        }

        public override void OnWorldUnloaded() => Clear();

        protected override void OnDisable()
        {
            Durability.ItemUsed -= OnItemUsed;
            Clear();
            if (instance == this) instance = null;
        }

        private bool clearing;

        private void Clear()
        {
            clearing = true;
            var list = new List<Slot>(touched);
            touched.Clear();
            touchedSet.Clear();
            var colors = new Dictionary<Text, Color>(originalColors);
            originalColors.Clear();
            foreach (var pair in colors)
            {
                if (pair.Key != null) pair.Key.color = pair.Value;
            }
            for (int i = 0; i < list.Count; i++)
            {
                var slot = list[i];
                if (slot != null) slot.RefreshComponents();
            }
            clearing = false;
        }

        private void RefreshTouched()
        {
            if (!Active) return;
            for (int i = 0; i < touched.Count; i++)
            {
                var slot = touched[i];
                if (slot != null) slot.RefreshComponents();
            }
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
                hot.RefreshComponents();
                return;
            }
            foreach (var equip in inventory.equipSlots)
            {
                Slot slot = equip;
                if (slot != null && slot.itemInstance == item)
                {
                    slot.RefreshComponents();
                    return;
                }
            }
        }

        private void Apply(Slot slot)
        {
            if (slot == null || clearing) return;
            var text = slot.textComponent;
            if (text == null || slot.sliderComponent == null) return;

            var item = slot.itemInstance;
            if (slot.IsEmpty || item == null || item.Amount != 1 || item.BaseItemMaxUses <= 1)
            {
                RestoreColor(text);
                return;
            }

            bool battery = IsBattery(item);
            float ratio = Mathf.Clamp01(item.NormalizedUses);
            int remaining = battery ? 0 : Durability.GetEffectiveRemainingUses(item, slot is Slot_Equip);
            bool low = ratio <= 0.25f || (!battery && remaining <= 5);
            bool show = mode.Value == DurabilityDisplayMode.Always || low || IsHeld(slot);

            if (!show)
            {
                RestoreColor(text);
                return;
            }

            if (touchedSet.Add(slot)) touched.Add(slot);
            string value = battery ? Percent(Mathf.RoundToInt(ratio * 100f)) : Number(remaining);
            if (text.text != value) text.text = value;

            if (!originalColors.ContainsKey(text)) originalColors[text] = text.color;
            if (low)
            {
                float t = battery || remaining > 2 ? Mathf.Clamp01((0.25f - ratio) / 0.15f) : 1f;
                text.color = Color.Lerp(LowStartColor, LowEndColor, t);
            }
            else
            {
                text.color = originalColors[text];
            }
        }

        private void RestoreColor(Text text)
        {
            Color original;
            if (originalColors.TryGetValue(text, out original) && text.color != original)
                text.color = original;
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
                if (instance == null) return;
                if (__state != null) __state.RefreshComponents();
                if (__instance.selectedSlot != null && __instance.selectedSlot != __state)
                    __instance.selectedSlot.RefreshComponents();
            }
        }
    }
}
