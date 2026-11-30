using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using RaftQoL.Core;
using RaftQoL.Features.Items;
using UnityEngine;

namespace RaftQoL.Features.Hud
{
    // HUD-2: the inventory's item description gets a line of numbers: hunger and thirst from food and drink,
    // real live/maximum durability, and what an item cooks into.
    public sealed class ItemTooltips : Feature
    {
        public override string Id => "ItemTooltips";
        public override string Module => "HUD";
        public override string Name => "Item details";
        public override string Description => "Item descriptions show food and water values, durability and what an item cooks into.";
        public override bool InVanillaPlus => true;

        private static ConfigEntry<bool> food;
        private static ConfigEntry<bool> durability;
        private static ConfigEntry<bool> cooking;

        protected override void BindSettings()
        {
            food = Bind("Food values", true, "Show hunger and thirst restored.");
            durability = Bind("Durability", true, "Show remaining/maximum durability of tools, equipment and consumables.");
            cooking = Bind("Cooking result", true, "Show what an item cooks into and how long it takes.");
        }

        internal static string Details(Item_Base item, ItemInstance instance = null)
        {
            var parts = new List<string>();
            var eat = item.settings_consumeable;
            if (food.Value && eat != null && (eat.HungerYield != 0f || eat.ThirstYield != 0f))
            {
                if (eat.HungerYield != 0f) parts.Add(Locale.F("tooltip.food", "Food {0}{1}", Number(eat.HungerYield), Bonus(eat.BonusHungerYield)));
                if (eat.ThirstYield != 0f) parts.Add(Locale.F("tooltip.water", "Water {0}{1}", Number(eat.ThirstYield), Bonus(eat.BonusThirstYield)));
                if (eat.IsRaw) parts.Add(Locale.T("tooltip.raw", "raw"));
            }
            if (durability.Value && item.MaxUses > 1)
            {
                bool isBattery = item.UniqueName != null && item.UniqueName.IndexOf("Battery", StringComparison.OrdinalIgnoreCase) >= 0;
                if (instance != null)
                {
                    if (isBattery)
                        parts.Add(Locale.F("tooltip.battery", "Charge {0}%", Mathf.RoundToInt(Mathf.Clamp01(instance.NormalizedUses) * 100f)));
                    else
                    {
                        int rem = Durability.GetEffectiveRemainingUses(instance);
                        int max = Durability.GetEffectiveMaxUses(item);
                        parts.Add(Locale.F("tooltip.durability_live", "Durability {0}/{1}", rem, max));
                    }
                }
                else if (!item.settings_Inventory.Stackable)
                {
                    parts.Add(Locale.F("tooltip.durability", "Durability {0}", Durability.GetEffectiveMaxUses(item)));
                }
            }
            var cook = item.settings_cookable;
            if (cooking.Value && cook != null && cook.CookingResult?.item != null)
                parts.Add(Locale.F("tooltip.cooks_into", "Cooks into {0} ({1}s)", cook.CookingResult.item.settings_Inventory.DisplayName, cook.CookingTime.ToString("0")));
            return parts.Count == 0 ? null : string.Join("  ·  ", parts);
        }

        private static string Number(float value) => value.ToString(value % 1f == 0f ? "0" : "0.#");
        private static string Bonus(float value) => value > 0f ? $" (+{Number(value)})" : "";

        [HarmonyPatch(typeof(PlayerInventory), nameof(PlayerInventory.SetItemDescription))]
        private static class AppendDetails
        {
            private static void Postfix(PlayerInventory __instance, Item_Base item)
            {
                if (item == null) return;
                Slot hover = global::Inventory.hoverSlot;
                ItemInstance instance = hover != null && !hover.IsEmpty && hover.itemInstance != null && hover.itemInstance.baseItem == item
                    ? hover.itemInstance
                    : null;
                string details = Details(item, instance);
                if (details != null) __instance.itemDescriptionText.text += "\n\n" + details;
            }
        }
    }
}
