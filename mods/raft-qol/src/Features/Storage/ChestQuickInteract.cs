using BepInEx.Configuration;
using HarmonyLib;
using RaftQoL.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace RaftQoL.Features.Storage
{
    // Quick container transfers (Minecraft / Don't Starve style) compatible with vanilla Shift+Left-Click and dragging:
    // - Right-click in place: move 1 item to the paired inventory (hold right-click to repeat).
    // - Ctrl + Right-click: move half of the stack (rounded up) to the paired inventory.
    public sealed class ChestQuickInteract : Feature
    {
        public override string Id => "ChestQuickInteract";
        public override string Module => "Storage";
        public override string Name => "Chest quick transfer";
        public override string Description => "Right-click moves 1 item (hold to repeat) and Ctrl+Right-click moves half a stack between inventory and chests, keeping vanilla drag.";
        public override bool InVanillaPlus => true;

        private static ChestQuickInteract instance;

        private ConfigEntry<bool> holdRepeat;
        private ConfigEntry<float> holdDelay;
        private ConfigEntry<float> repeatInterval;

        private Slot pressedSlot;
        private float pressTime;
        private Vector3 pressPos;
        private bool holdTriggered;
        private float nextRepeatAt;

        protected override void BindSettings()
        {
            holdRepeat = Bind("Hold right-click repeat", true, "Holding right-click on a slot continuously transfers items one by one.");
            holdDelay = Bind("Hold delay", 0.30f, "Seconds before holding right-click starts repeating.", new AcceptableValueRange<float>(0.15f, 0.80f));
            repeatInterval = Bind("Repeat interval", 0.09f, "Seconds between repeated right-click transfers.", new AcceptableValueRange<float>(0.04f, 0.25f));
        }

        protected override void OnEnable()
        {
            instance = this;
        }

        public override void OnWorldUnloaded() => ClearPress();

        protected override void OnDisable()
        {
            ClearPress();
            if (instance == this) instance = null;
        }

        private void ClearPress()
        {
            pressedSlot = null;
            pressTime = 0f;
            pressPos = Vector3.zero;
            holdTriggered = false;
            nextRepeatAt = 0f;
        }

        public override void Update()
        {
            if (pressedSlot == null) return;
            if (!Input.GetMouseButton(1) || !CanQuickTransfer(pressedSlot) || global::Inventory.hoverSlot != pressedSlot)
            {
                ClearPress();
                return;
            }

            if ((Input.mousePosition - pressPos).sqrMagnitude > 100f)
            {
                ClearPress();
                return;
            }

            if (!holdRepeat.Value) return;

            float now = Time.unscaledTime;
            if (now - pressTime < holdDelay.Value) return;

            if (!holdTriggered)
            {
                pressedSlot.inventory.ResetMoveSlots();
                holdTriggered = true;
                nextRepeatAt = now;
            }

            if (now >= nextRepeatAt)
            {
                bool ok = TransferAmount(pressedSlot, 1);
                nextRepeatAt = now + repeatInterval.Value;
                if (!ok || pressedSlot.IsEmpty)
                    ClearPress();
            }
        }

        private static bool CanQuickTransfer(Slot slot)
        {
            if (slot == null || slot.locked || slot.IsEmpty || slot.slotType == SlotType.Equipment)
                return false;

            var inv = slot.inventory;
            if (inv == null || inv.secondInventory == null)
                return false;

            if (inv is Inventory_ResearchTable || inv is Inventory_Trashcan ||
                inv.secondInventory is Inventory_ResearchTable || inv.secondInventory is Inventory_Trashcan)
                return false;

            var pi = PlayerInput.GetPlayerByIndex(0);
            if (pi != null && pi.currentControlScheme == "Gamepad")
                return false;

            return true;
        }

        private static bool TransferAmount(Slot slot, int requestedCount)
        {
            if (!CanQuickTransfer(slot)) return false;
            var item = slot.itemInstance;
            if (item == null || item.Amount <= 0) return false;

            int count = Mathf.Clamp(requestedCount, 1, item.Amount);
            var target = slot.inventory.secondInventory;
            var chunk = item.Clone();
            chunk.Amount = count;

            Items.SmartInventory.Suppressed++;
            try
            {
                target.AddItem(chunk, false);
            }
            finally
            {
                Items.SmartInventory.Suppressed--;
            }

            int moved = count - chunk.Amount;
            if (moved <= 0) return false;

            if (moved >= item.Amount)
            {
                slot.SetItem((ItemInstance)null);
            }
            else
            {
                item.Amount -= moved;
                slot.RefreshComponents();
            }

            var playerInv = slot.inventory as PlayerInventory;
            if (playerInv != null && playerInv.hotbar != null && playerInv.hotbar.IsSelectedHotSlot(slot))
                playerInv.hotbar.ReselectCurrentSlot();

            return true;
        }

        [HarmonyPatch(typeof(Slot), nameof(Slot.OnPointerDown))]
        private static class PointerDownPatch
        {
            private static bool Prefix(Slot __instance, PointerEventData eventData)
            {
                var self = instance;
                if (self == null || eventData == null || eventData.button != PointerEventData.InputButton.Right)
                    return true;
                if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
                    return true;
                if (!CanQuickTransfer(__instance))
                    return true;

                if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))
                {
                    int half = Mathf.CeilToInt(__instance.itemInstance.Amount / 2f);
                    TransferAmount(__instance, half);
                    self.ClearPress();
                    return false;
                }

                self.pressedSlot = __instance;
                self.pressTime = Time.unscaledTime;
                self.pressPos = Input.mousePosition;
                self.holdTriggered = false;
                self.nextRepeatAt = 0f;
                return true;
            }
        }

        [HarmonyPatch(typeof(Slot), nameof(Slot.OnPointerUp))]
        private static class PointerUpPatch
        {
            private static bool Prefix(Slot __instance, PointerEventData eventData)
            {
                var self = instance;
                if (self == null || eventData == null || eventData.button != PointerEventData.InputButton.Right || self.pressedSlot == null)
                    return true;

                var slot = self.pressedSlot;
                bool wasHold = self.holdTriggered;
                self.ClearPress();

                bool sameSlot = __instance == slot && (global::Inventory.toSlot == null || global::Inventory.toSlot == slot);
                if (!sameSlot)
                    return true;

                if (slot.inventory != null)
                    slot.inventory.ResetMoveSlots();

                if (!wasHold)
                    TransferAmount(slot, 1);

                return false;
            }
        }

        [HarmonyPatch(typeof(global::Inventory), nameof(global::Inventory.OnMenuClose))]
        private static class MenuClosePatch
        {
            private static void Postfix()
            {
                var self = instance;
                if (self != null) self.ClearPress();
            }
        }
    }
}
