using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace RaftUpdater
{
    internal static class UpdaterInputPatches
    {
        internal static void Patch(Harmony harmony)
        {
            if (harmony == null)
                return;

            TryPrefix(harmony, typeof(MouseLook), "Update", null, "PrefixBlockWhenLocked");
            TryPrefix(harmony, typeof(Hotbar), "HandleHotbarSelection", null, "PrefixBlockWhenLocked");
            TryPrefix(harmony, typeof(UseItemController), "Update", null, "PrefixBlockWhenLocked");
            TryPrefix(harmony, typeof(PlayerItemManager), "CanSwitch", null, "PrefixBlockCanSwitch");

            MethodInfo openMenu1 = AccessTools.Method(typeof(CanvasHelper), "OpenMenu", new Type[] { typeof(MenuType), typeof(bool) });
            if (openMenu1 != null)
                harmony.Patch(openMenu1, prefix: new HarmonyMethod(typeof(UpdaterInputPatches), "PrefixSuppressMenu"));

            MethodInfo openMenuCloseOther = AccessTools.Method(typeof(CanvasHelper), "OpenMenuCloseOther", new Type[] { typeof(MenuType), typeof(bool) });
            if (openMenuCloseOther != null)
                harmony.Patch(openMenuCloseOther, prefix: new HarmonyMethod(typeof(UpdaterInputPatches), "PrefixSuppressMenu"));
        }

        private static void TryPrefix(Harmony harmony, Type targetType, string methodName, Type[] argTypes, string prefixName)
        {
            try
            {
                MethodInfo method = argTypes == null
                    ? AccessTools.Method(targetType, methodName)
                    : AccessTools.Method(targetType, methodName, argTypes);
                if (method == null)
                {
                    Debug.LogWarning("[" + ModMeta.Name + "] Input patch skipped missing method: " + targetType.Name + "." + methodName);
                    return;
                }
                harmony.Patch(method, prefix: new HarmonyMethod(typeof(UpdaterInputPatches), prefixName));
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[" + ModMeta.Name + "] Input patch failed on " + targetType.Name + "." + methodName + ": " + ex.Message);
            }
        }

        private static bool PrefixBlockWhenLocked()
        {
            return !UpdaterPanelUi.InputLocked;
        }

        private static bool PrefixBlockCanSwitch(ref bool __result)
        {
            if (!UpdaterPanelUi.InputLocked)
                return true;
            __result = false;
            return false;
        }

        private static bool PrefixSuppressMenu()
        {
            return !UpdaterPanelUi.ShouldSuppressGameMenu();
        }
    }
}
