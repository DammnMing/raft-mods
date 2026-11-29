using System;
using System.Reflection;
using HarmonyLib;
using RaftAtlas.Core;
using UnityEngine;

namespace RaftAtlas.Ui
{
    internal static class AtlasInputPatches
    {
        internal static void Patch(Harmony harmony)
        {
            if (harmony == null) return;

            TryPrefix(harmony, typeof(MouseLook), "Update", null, nameof(PrefixBlockWhenLocked));
            TryPrefix(harmony, typeof(Hotbar), "HandleHotbarSelection", null, nameof(PrefixBlockWhenLocked));
            TryPrefix(harmony, typeof(UseItemController), "Update", null, nameof(PrefixBlockWhenLocked));
            TryPrefix(harmony, typeof(PlayerItemManager), "CanSwitch", null, nameof(PrefixBlockCanSwitch));

            // Suppress CanvasHelper.OpenMenu overloads while map is open or just closed via Escape
            var openMenu1 = AccessTools.Method(typeof(CanvasHelper), "OpenMenu", new[] { typeof(MenuType), typeof(bool) });
            if (openMenu1 != null)
                harmony.Patch(openMenu1, prefix: new HarmonyMethod(typeof(AtlasInputPatches), nameof(PrefixSuppressMenu)));

            var openMenuCloseOther = AccessTools.Method(typeof(CanvasHelper), "OpenMenuCloseOther", new[] { typeof(MenuType), typeof(bool) });
            if (openMenuCloseOther != null)
                harmony.Patch(openMenuCloseOther, prefix: new HarmonyMethod(typeof(AtlasInputPatches), nameof(PrefixSuppressMenu)));
        }

        private static void TryPrefix(Harmony harmony, Type targetType, string methodName, Type[] argTypes, string prefixName)
        {
            try
            {
                var method = argTypes == null
                    ? AccessTools.Method(targetType, methodName)
                    : AccessTools.Method(targetType, methodName, argTypes);
                if (method == null)
                {
                    Debug.LogWarning($"[{ModMeta.DisplayName}] Input patch skipped missing method: {targetType.Name}.{methodName}");
                    return;
                }
                harmony.Patch(method, prefix: new HarmonyMethod(typeof(AtlasInputPatches), prefixName));
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModMeta.DisplayName}] Input patch failed on {targetType.Name}.{methodName}: {ex.Message}");
            }
        }

        private static bool PrefixBlockWhenLocked()
        {
            return !AtlasMapOverlay.InputLocked;
        }

        private static bool PrefixBlockCanSwitch(ref bool __result)
        {
            if (!AtlasMapOverlay.InputLocked) return true;
            __result = false;
            return false;
        }

        private static bool PrefixSuppressMenu()
        {
            return !AtlasMapOverlay.ShouldSuppressGameMenu();
        }
    }
}
