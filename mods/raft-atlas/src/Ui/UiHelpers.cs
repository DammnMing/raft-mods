using UnityEngine;
using UnityEngine.UI;

namespace RaftAtlas.Ui
{
    internal static class UiHelpers
    {
        private static Font cachedFont;
        private static Sprite whiteSprite;

        internal static Font DefaultFont
        {
            get
            {
                if (cachedFont != null) return cachedFont;
                var anyText = Object.FindObjectOfType<Text>();
                if (anyText != null && anyText.font != null)
                    cachedFont = anyText.font;
                else
                    cachedFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
                return cachedFont;
            }
        }

        internal static Sprite WhiteSprite
        {
            get
            {
                if (whiteSprite != null) return whiteSprite;
                var tex = Texture2D.whiteTexture;
                whiteSprite = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f));
                return whiteSprite;
            }
        }

        internal static bool IsChineseLocale()
        {
            try
            {
                return I2.Loc.LocalizationManager.CurrentLanguageCode == "zh-CN"
                    || I2.Loc.LocalizationManager.CurrentLanguage == "Chinese (Simplified)";
            }
            catch
            {
                return false;
            }
        }

        internal static RectTransform CreateRect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 anchoredPos, Vector2 sizeDelta)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = sizeDelta;
            return rt;
        }

        internal static Image AddImage(GameObject go, Color color, Sprite sprite = null, bool raycast = false)
        {
            var img = go.AddComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.raycastTarget = raycast;
            return img;
        }

        internal static Text AddText(string name, Transform parent, string text, int fontSize, TextAnchor align, Color color, Vector2 pos, Vector2 size, bool outline = true)
        {
            var rt = CreateRect(name, parent, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), pos, size);
            var t = rt.gameObject.AddComponent<Text>();
            t.font = DefaultFont;
            t.text = text;
            t.fontSize = fontSize;
            t.alignment = align;
            t.color = color;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            if (outline)
            {
                var ol = rt.gameObject.AddComponent<Outline>();
                ol.effectColor = new Color(0f, 0f, 0f, 0.85f);
                ol.effectDistance = new Vector2(1f, -1f);
            }
            return t;
        }

        internal static Button AddButton(string name, Transform parent, string label, int fontSize, Color bgColor, Vector2 pos, Vector2 size, UnityEngine.Events.UnityAction onClick)
        {
            var rt = CreateRect(name, parent, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), pos, size);
            var img = AddImage(rt.gameObject, bgColor, WhiteSprite, raycast: true);
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            if (onClick != null) btn.onClick.AddListener(onClick);
            var t = AddText("Label", rt, label, fontSize, TextAnchor.MiddleCenter, Color.white, Vector2.zero, size, outline: false);
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            return btn;
        }
    }
}
