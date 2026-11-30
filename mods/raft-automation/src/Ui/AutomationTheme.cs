using RaftAutomation.Assets;
using RaftAutomation.Core;
using UnityEngine;
using UnityEngine.UI;

namespace RaftAutomation.Ui
{
    internal static class AutomationTheme
    {
        // 《饥荒·海难》羊皮纸浅底与炭褐暗底统一色板（与 Raft Atlas 同源）
        public static readonly Color InkDark = new Color(0.12f, 0.08f, 0.05f, 1f);
        public static readonly Color InkMuted = new Color(0.30f, 0.22f, 0.14f, 0.96f);
        public static readonly Color InkGreen = new Color(0.11f, 0.42f, 0.18f, 1f);
        public static readonly Color InkAmber = new Color(0.56f, 0.32f, 0.05f, 1f);
        public static readonly Color InkCrimson = new Color(0.56f, 0.13f, 0.09f, 1f);
        public static readonly Color InkBlue = new Color(0.12f, 0.34f, 0.56f, 1f);

        public static readonly Color CreamText = new Color(0.96f, 0.91f, 0.78f, 1f);
        public static readonly Color GoldLabel = new Color(1.00f, 0.87f, 0.50f, 1f);
        public static readonly Color HintText = new Color(0.84f, 0.77f, 0.62f, 0.90f);
        public static readonly Color CyanBright = new Color(0.54f, 0.85f, 1.00f, 1f);
        public static readonly Color EmeraldBright = new Color(0.54f, 0.92f, 0.58f, 1f);
        public static readonly Color AmberBright = new Color(1.00f, 0.82f, 0.36f, 1f);
        public static readonly Color CrimsonBright = new Color(0.96f, 0.46f, 0.38f, 1f);

        public static readonly Color LineInputColor = new Color(0.35f, 0.72f, 0.95f, 0.92f);
        public static readonly Color LineOutputColor = new Color(0.38f, 0.85f, 0.50f, 0.92f);
        public static readonly Color LineBothColor = new Color(0.96f, 0.75f, 0.27f, 0.94f);
        public static readonly Color LineDangerColor = new Color(0.92f, 0.32f, 0.26f, 0.95f);

        private static Font cachedFont;

        public static Font GetUiFont()
        {
            if (cachedFont != null) return cachedFont;
            try
            {
                cachedFont = Font.CreateDynamicFontFromOSFont(new string[] { "Microsoft YaHei", "SimHei", "PingFang SC", "Arial" }, 18);
            }
            catch
            {
                cachedFont = null;
            }
            if (cachedFont == null)
                cachedFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
            return cachedFont;
        }

        public static void DisposeFont()
        {
            cachedFont = null;
        }

        public static void ApplyCardBg(Image img)
        {
            if (img == null) return;
            Sprite sp = EmbeddedTextures.GetSlicedSprite("ds_card_bg", new Vector4(32f, 32f, 32f, 32f));
            if (sp != null)
            {
                img.sprite = sp;
                img.type = Image.Type.Sliced;
                img.color = Color.white;
            }
            else
            {
                img.color = new Color(0.86f, 0.78f, 0.62f, 0.96f);
            }
        }

        public static void ApplyBtnBg(Image img, bool active)
        {
            if (img == null) return;
            string key = active ? "ds_btn_active_bg" : "ds_btn_bg";
            Sprite sp = EmbeddedTextures.GetSlicedSprite(key, new Vector4(18f, 18f, 18f, 18f));
            if (sp != null)
            {
                img.sprite = sp;
                img.type = Image.Type.Sliced;
                img.color = Color.white;
            }
            else
            {
                img.color = active
                    ? new Color(0.54f, 0.39f, 0.18f, 0.96f)
                    : new Color(0.24f, 0.17f, 0.11f, 0.96f);
            }
        }

        public static void ApplyBannerBg(Image img)
        {
            if (img == null) return;
            Sprite sp = EmbeddedTextures.GetSlicedSprite("ds_banner_bg", new Vector4(28f, 18f, 28f, 18f));
            if (sp != null)
            {
                img.sprite = sp;
                img.type = Image.Type.Sliced;
                img.color = Color.white;
            }
            else
            {
                img.color = new Color(0.12f, 0.09f, 0.07f, 0.94f);
            }
        }

        public static Sprite GetRoleIcon(ChestRole role)
        {
            switch (role)
            {
                case ChestRole.Input: return EmbeddedTextures.GetSprite("icon_role_input");
                case ChestRole.Output: return EmbeddedTextures.GetSprite("icon_role_output");
                case ChestRole.InputOutput: return EmbeddedTextures.GetSprite("icon_role_both");
                default: return EmbeddedTextures.GetSprite("icon_role_none");
            }
        }

        public static Sprite GetStatusIcon(MachineStatusLevel level)
        {
            switch (level)
            {
                case MachineStatusLevel.Ok: return EmbeddedTextures.GetSprite("icon_status_ok");
                case MachineStatusLevel.Warn: return EmbeddedTextures.GetSprite("icon_status_warn");
                case MachineStatusLevel.Error: return EmbeddedTextures.GetSprite("icon_status_err");
                default: return EmbeddedTextures.GetSprite("icon_status_off");
            }
        }

        public static Color GetStatusTextColorOnParchment(MachineStatusLevel level)
        {
            switch (level)
            {
                case MachineStatusLevel.Ok: return InkGreen;
                case MachineStatusLevel.Warn: return InkAmber;
                case MachineStatusLevel.Error: return InkCrimson;
                default: return InkMuted;
            }
        }

        public static Color GetStatusTextColorOnDark(MachineStatusLevel level)
        {
            switch (level)
            {
                case MachineStatusLevel.Ok: return EmeraldBright;
                case MachineStatusLevel.Warn: return AmberBright;
                case MachineStatusLevel.Error: return CrimsonBright;
                default: return HintText;
            }
        }

        public static string GetRoleLabel(ChestRole role)
        {
            switch (role)
            {
                case ChestRole.Input: return "输入";
                case ChestRole.Output: return "输出";
                case ChestRole.InputOutput: return "输入输出";
                default: return "普通(停用)";
            }
        }

        public static Color GetRoleColorOnParchment(ChestRole role)
        {
            switch (role)
            {
                case ChestRole.Input: return InkBlue;
                case ChestRole.Output: return InkGreen;
                case ChestRole.InputOutput: return InkAmber;
                default: return InkMuted;
            }
        }

        public static string GetKeyDisplayName(KeyCode key)
        {
            switch (key)
            {
                case KeyCode.Mouse2: return "鼠标中键";
                case KeyCode.BackQuote: return "~";
                case KeyCode.Return: return "Enter";
                default: return key.ToString();
            }
        }
    }
}
