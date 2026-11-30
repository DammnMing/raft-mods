using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RaftQoL.Core;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RaftQoL.Features.Hud
{
    // Injects a dynamic OS CJK fallback font into RML's ModManagerPage TextMeshPro texts and enables wrapping/autosizing
    // on the mod description box so Chinese descriptions render crisply without tofu squares or clipping.
    public sealed class RmlChineseFont : Feature
    {
        public override string Id => "RmlChineseFont";
        public override string Module => "HUD";
        public override string Name => "RML Chinese font fix";
        public override string Description => "Fixes missing Chinese glyphs (tofu squares) and clipped descriptions in the RML Mod Manager UI.";
        public override bool InVanillaPlus => true;
        public override bool UsesPresets => false;

        private static RmlChineseFont instance;

        private Harmony rmlHarmony;
        private Type modManagerType;
        private FieldInfo modlistCanvasField;
        private FieldInfo modInfoObjField;

        private Font osFont;
        private TMP_FontAsset cjkFallback;
        private bool addedToGlobalSettings;
        private readonly HashSet<TMP_FontAsset> patchedFonts = new HashSet<TMP_FontAsset>();
        private float nextAttachCheck;

        protected override void OnEnable()
        {
            instance = this;
            modManagerType = AccessTools.TypeByName("HMLLibrary.ModManagerPage");
            if (modManagerType == null) return;

            modlistCanvasField = AccessTools.Field(modManagerType, "modlistCanvas");
            modInfoObjField = AccessTools.Field(modManagerType, "modInfoObj");

            EnsureFallbackFont();
            PatchRmlMethods();
            AttachToRmlUi();
        }

        protected override void OnDisable()
        {
            if (rmlHarmony != null)
            {
                try
                {
                    foreach (var method in rmlHarmony.GetPatchedMethods())
                        rmlHarmony.Unpatch(method, HarmonyPatchType.All, rmlHarmony.Id);
                }
                catch { }
                rmlHarmony = null;
            }

            RemoveFallbackFont();
            if (instance == this) instance = null;
        }

        public override void Update()
        {
            if (modManagerType == null || cjkFallback == null) return;
            if (Time.unscaledTime < nextAttachCheck) return;
            nextAttachCheck = Time.unscaledTime + 1.5f;
            AttachToRmlUi();
        }

        private void EnsureFallbackFont()
        {
            if (cjkFallback != null) return;
            try
            {
                osFont = Font.CreateDynamicFontFromOSFont(
                    new[] { "Microsoft YaHei", "Microsoft YaHei UI", "SimHei", "SimSun" },
                    28);
                if (osFont == null) return;
                osFont.hideFlags = HideFlags.HideAndDontSave;

                cjkFallback = TMP_FontAsset.CreateFontAsset(osFont);
                if (cjkFallback == null)
                {
                    Object.Destroy(osFont);
                    osFont = null;
                    return;
                }
                cjkFallback.name = "RaftQoL_RML_CJK_Fallback";
                cjkFallback.hideFlags = HideFlags.HideAndDontSave;

                var globalList = TMP_Settings.fallbackFontAssets;
                if (globalList != null && !globalList.Contains(cjkFallback))
                {
                    globalList.Add(cjkFallback);
                    addedToGlobalSettings = true;
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"RmlChineseFont: failed to create dynamic OS font: {e.Message}");
            }
        }

        private void RemoveFallbackFont()
        {
            if (cjkFallback != null)
            {
                if (addedToGlobalSettings && TMP_Settings.fallbackFontAssets != null)
                    TMP_Settings.fallbackFontAssets.Remove(cjkFallback);

                foreach (var font in patchedFonts)
                {
                    if (font != null && font.fallbackFontAssetTable != null)
                        font.fallbackFontAssetTable.Remove(cjkFallback);
                }
            }
            patchedFonts.Clear();
            addedToGlobalSettings = false;

            if (cjkFallback != null) Object.Destroy(cjkFallback);
            if (osFont != null) Object.Destroy(osFont);
            cjkFallback = null;
            osFont = null;
        }

        private void PatchRmlMethods()
        {
            if (modManagerType == null) return;
            try
            {
                rmlHarmony = new Harmony($"{Plugin.Guid}.{Id}.Dynamic");
                var showModInfo = AccessTools.Method(modManagerType, "ShowModInfo");
                if (showModInfo != null)
                {
                    var postfix = new HarmonyMethod(typeof(RmlChineseFont), nameof(OnShowModInfoPostfix));
                    rmlHarmony.Patch(showModInfo, postfix: postfix);
                }

                var refreshModState = AccessTools.Method(modManagerType, "RefreshModState");
                if (refreshModState != null)
                {
                    var postfix = new HarmonyMethod(typeof(RmlChineseFont), nameof(OnRefreshModStatePostfix));
                    rmlHarmony.Patch(refreshModState, postfix: postfix);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"RmlChineseFont: failed to patch ModManagerPage: {e.Message}");
            }
        }

        private void AttachToRmlUi()
        {
            if (cjkFallback == null || modManagerType == null) return;
            try
            {
                var canvas = modlistCanvasField != null ? modlistCanvasField.GetValue(null) as Component : null;
                if (canvas != null) AttachUnder(canvas.gameObject);

                var infoObj = modInfoObjField != null ? modInfoObjField.GetValue(null) as GameObject : null;
                if (infoObj != null) AttachUnder(infoObj);
            }
            catch { }
        }

        private void AttachUnder(GameObject rootObj)
        {
            if (rootObj == null || cjkFallback == null) return;
            var texts = rootObj.GetComponentsInChildren<TMP_Text>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                var tmp = texts[i];
                if (tmp == null) continue;
                var font = tmp.font;
                if (font != null)
                {
                    if (font.fallbackFontAssetTable == null)
                        font.fallbackFontAssetTable = new List<TMP_FontAsset>();
                    if (!font.fallbackFontAssetTable.Contains(cjkFallback))
                    {
                        font.fallbackFontAssetTable.Add(cjkFallback);
                        patchedFonts.Add(font);
                    }
                }
                tmp.ForceMeshUpdate();
            }
        }

        private static void OnShowModInfoPostfix()
        {
            var self = instance;
            if (self == null) return;
            self.AttachToRmlUi();

            try
            {
                var infoObj = self.modInfoObjField != null ? self.modInfoObjField.GetValue(null) as GameObject : null;
                if (infoObj == null) return;
                var descTf = infoObj.transform.Find("Description");
                var descTmp = descTf != null ? descTf.GetComponent<TextMeshProUGUI>() : null;
                if (descTmp != null)
                {
                    float maxSize = descTmp.enableAutoSizing ? descTmp.fontSizeMax : Mathf.Max(13f, descTmp.fontSize);
                    descTmp.enableWordWrapping = true;
                    descTmp.overflowMode = TextOverflowModes.Truncate;
                    descTmp.enableAutoSizing = true;
                    descTmp.fontSizeMin = 10.5f;
                    descTmp.fontSizeMax = maxSize;
                    descTmp.ForceMeshUpdate();
                }
            }
            catch { }
        }

        private static void OnRefreshModStatePostfix()
        {
            var self = instance;
            if (self != null) self.AttachToRmlUi();
        }
    }
}
