using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;
using RaftQoL.Core;

namespace RaftQoL.Features.Storage
{
    // INV-1 (crafting): the crafting menu counts and uses items in closed chests near the player, after the
    // inventory and any open chest. Host only for now: the host's copy of a closed chest is authoritative and its
    // change reaches every peer through the vanilla close snapshot. As a client the feature does nothing.
    public sealed class CraftFromChests : Feature
    {
        public override string Id => "CraftFromChests";
        public override string Module => "Storage";
        public override string Name => "Craft from nearby chests";
        public override string Description => "Crafting uses items from closed chests within range, after your inventory.";
        public override Authority Authority => Authority.Local;
        public override bool InVanillaPlus => true;

        private static ConfigEntry<float> radius;

        protected override void BindSettings()
        {
            radius = Bind("Range", 20f, "Chests within this distance (metres) are used.", new AcceptableValueRange<float>(5f, 100f));
        }

        private static bool Applies =>
            Game.LocalPlayer != null &&
            !GameModeValueManager.GetCurrentGameModeValue().playerSpecificVariables.unlimitedResources;

        private static readonly HashSet<BuildingUI_CostBox> craftingBoxes = new HashSet<BuildingUI_CostBox>();

        // Only the selected-recipe panel of the crafting menu; build, paint and cooking costs stay vanilla.
        // Only positive results are cached: GetComponentInParent skips inactive parents.
        private static bool IsCraftingBox(BuildingUI_CostBox box)
        {
            if (craftingBoxes.Contains(box)) return true;
            if (box.GetComponentInParent<SelectedRecipeBox>() == null) return false;
            craftingBoxes.Add(box);
            return true;
        }

        // The counts drive the cost boxes, which decide whether the Craft button is enabled.
        [HarmonyPatch(typeof(BuildingUI_CostBox), nameof(BuildingUI_CostBox.SetAmountInInventory))]
        private static class CountChests
        {
            private static void Postfix(BuildingUI_CostBox __instance)
            {
                if (!Applies || !IsCraftingBox(__instance)) return;
                var chests = NearbyChests.Around(radius.Value);
                if (chests.Count == 0) return;
                int extra = 0;
                foreach (var item in __instance.items)
                    if (item != null) extra += NearbyChests.Count(chests, item);
                if (extra > 0) __instance.SetAmount(__instance.amount + extra);
            }
        }

        // CraftingMenu.CraftItem is the only caller. Same order as vanilla (inventory, then the open chest), then the
        // nearby chests, nearest first. Every chest that changed is pushed to the other players.
        [HarmonyPatch(typeof(Inventory), nameof(Inventory.RemoveCostMultipleIncludeSecondaryInventories))]
        private static class DrainChests
        {
            private static bool Prefix(Inventory __instance, CostMultiple[] costMultiple)
            {
                if (!Applies || __instance != Game.LocalPlayer.Inventory) return true;

                var remaining = NearbyChests.Copy(costMultiple);
                __instance.RemoveCostMultiple(remaining, manipulateCostAmount: true);
                __instance.secondInventory?.RemoveCostMultiple(remaining, manipulateCostAmount: true);
                NearbyChests.Drain(remaining, radius.Value);
                return false;
            }
        }

        private static bool HasEnoughWithChests(PlayerInventory inv, CostMultiple[] costs)
        {
            if (inv == null || costs == null) return false;
            var chests = NearbyChests.Around(radius.Value);
            var second = inv.secondInventory;
            for (int c = 0; c < costs.Length; c++)
            {
                var cost = costs[c];
                if (cost == null || cost.amount <= 0) continue;
                int have = 0;
                if (cost.items != null)
                {
                    for (int i = 0; i < cost.items.Length; i++)
                    {
                        var item = cost.items[i];
                        if (item == null) continue;
                        have += inv.GetItemCount(item.UniqueName);
                        if (second != null) have += second.GetItemCount(item.UniqueName);
                        have += NearbyChests.Count(chests, item);
                    }
                }
                if (have < cost.amount) return false;
            }
            return true;
        }

        // Sub-menu quick craft button (e.g. crafting a Bolt from the Iron Spear cost box): enable interactable when
        // nearby chests supply the missing ingredients.
        [HarmonyPatch(typeof(BuildingUI_Costbox_Sub_Crafting), "Update")]
        private static class SubCraftInteractable
        {
            private static void Postfix(BuildingUI_Costbox_Sub_Crafting __instance)
            {
                if (!Applies || __instance == null || __instance.quickCraftButton == null) return;
                if (!__instance.quickCraftButton.gameObject.activeInHierarchy || __instance.quickCraftButton.interactable) return;
                var item = __instance.item;
                if (item == null || item.settings_recipe == null || !item.settings_recipe.CanCraft) return;
                var cost = item.settings_recipe.NewCost;
                if (cost == null || cost.Length == 0) return;
                var inv = __instance.costBox != null ? __instance.costBox.PlayerInventory : null;
                if (inv == null) return;
                if (HasEnoughWithChests(inv, cost))
                    __instance.quickCraftButton.interactable = true;
            }
        }

        // Sub-menu quick craft action: drain from inventory, open chest, and nearby chests via the shared DrainChests path.
        [HarmonyPatch(typeof(BuildingUI_Costbox_Sub_Crafting), nameof(BuildingUI_Costbox_Sub_Crafting.OnQuickCraft))]
        private static class SubQuickCraft
        {
            private static bool Prefix(BuildingUI_Costbox_Sub_Crafting __instance)
            {
                if (!Applies || __instance == null || __instance.item == null || __instance.item.settings_recipe == null)
                    return true;
                var inv = __instance.costBox != null ? __instance.costBox.PlayerInventory : null;
                if (inv == null || inv != Game.LocalPlayer.Inventory) return true;
                var cost = __instance.item.settings_recipe.NewCost;
                if (cost == null || cost.Length == 0) return true;
                if (!HasEnoughWithChests(inv, cost)) return false;

                inv.RemoveCostMultipleIncludeSecondaryInventories(cost);
                inv.AddItem(__instance.item.UniqueName, __instance.item.settings_recipe.AmountToCraft);
                return false;
            }
        }

        public override void Update() => NearbyChests.Track();

        // The crafting UI and the chests belong to the world scene and are rebuilt on every load.
        public override void OnWorldUnloaded()
        {
            craftingBoxes.Clear();
            NearbyChests.Forget();
        }
    }
}
