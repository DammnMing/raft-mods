using BepInEx.Configuration;
using RaftQoL.Core;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace RaftQoL.Features.Hud
{
    public enum OxygenVoiceLanguage
    {
        Chinese,
        English,
    }

    // Screen-edge glow for low oxygen (red, highest priority) and approaching hunger/thirst penalty (amber),
    // plus three-tier system voice warnings (30%/15% voice-only, 5% + repeating beep loop).
    public sealed class LowOxygenAlert : Feature
    {
        public override string Id => "LowOxygenAlert";
        public override string Module => "HUD";
        public override string Name => "Low oxygen & survival alerts";
        public override string Description => "Screen-edge glow for low oxygen (red) and low hunger/thirst near the 15% penalty line (amber), plus low-oxygen voice alerts.";
        public override bool InVanillaPlus => true;

        private const float Stage1 = 0.30f;
        private const float Stage2 = 0.15f;
        private const float Stage3 = 0.05f;
        private const float Stage3LoopInterval = 2.5f;

        private const float SurvivalWarnStart = 0.28f;
        private const float SurvivalPenaltyLine = 0.15f;

        private static readonly Color OxygenColor = new Color(0.84f, 0.08f, 0.08f, 1f);
        private static readonly Color SurvivalWarnColor = new Color(1.00f, 0.78f, 0.20f, 1f);
        private static readonly Color SurvivalPenaltyColor = new Color(1.00f, 0.56f, 0.14f, 1f);

        private ConfigEntry<bool> vignetteEnabled;
        private ConfigEntry<bool> survivalVignetteEnabled;
        private ConfigEntry<bool> voiceEnabled;
        private ConfigEntry<OxygenVoiceLanguage> voiceLanguage;
        private ConfigEntry<float> voiceVolume;

        private GameObject root;
        private RawImage image;
        private Texture2D texture;
        private AudioSource audioSource;
        private float alpha;
        private float lastAlpha = -1f;
        private Color currentColor = OxygenColor;
        private Color lastColor = Color.clear;
        private bool warned30;
        private bool warned15;
        private bool warned5;
        private float nextStage3BeepAt;
        private float worldLoadedAt;

        protected override void BindSettings()
        {
            vignetteEnabled = Bind("Red edge vignette", true, "Pulse a red glow around the screen edges when oxygen is low.");
            survivalVignetteEnabled = Bind("Survival warning vignette", true, "Pulse a soft amber glow around the screen edges when hunger or thirst approaches the 15% penalty threshold (starts at 28%).");
            voiceEnabled = Bind("Voice warning", true, "Play system voice warnings at 30%, 15% (voice only), and 5% oxygen (with repeating alert below 5%).");
            voiceLanguage = Bind("Voice language", OxygenVoiceLanguage.Chinese, "Language of the low-oxygen system voice warnings.");
            voiceVolume = Bind("Voice volume", 0.85f, "Volume of the voice warnings.", new AcceptableValueRange<float>(0f, 1f));
        }

        public override void OnWorldLoaded()
        {
            worldLoadedAt = Time.unscaledTime;
            warned30 = false;
            warned15 = false;
            warned5 = false;
            nextStage3BeepAt = 0f;
        }

        public override void OnWorldUnloaded() => Teardown();

        protected override void OnDisable()
        {
            Teardown();
            OxygenVoiceAssets.Release();
        }

        private void Teardown()
        {
            if (root != null) Object.Destroy(root);
            if (texture != null) Object.Destroy(texture);
            root = null;
            image = null;
            texture = null;
            audioSource = null;
            alpha = 0f;
            lastAlpha = -1f;
            currentColor = OxygenColor;
            lastColor = Color.clear;
            warned30 = false;
            warned15 = false;
            warned5 = false;
            nextStage3BeepAt = 0f;
        }

        public override void Update()
        {
            var player = Game.LocalPlayer;
            PlayerStats stats = player != null ? player.Stats : null;
            float ratio = 1f;
            bool valid = false;
            if (Game.InWorld && stats != null && stats.stat_oxygen != null && !stats.IsDead)
            {
                ratio = Mathf.Clamp01(stats.stat_oxygen.NormalValue);
                valid = true;
            }

            float targetAlpha = 0f;
            Color targetColor = currentColor;

            if (valid && vignetteEnabled.Value && ratio < Stage1)
            {
                bool urgent = ratio < Stage2;
                float depth = urgent ? 1f - ratio / Stage2 : 1f - (ratio - Stage2) / (Stage1 - Stage2);
                float freq = ratio < Stage3 ? 3.2f : (urgent ? 2.2f : 1.0f);
                float max = urgent ? Mathf.Lerp(0.30f, 0.62f, depth) : Mathf.Lerp(0.08f, 0.28f, depth);
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * freq * 2f * Mathf.PI);
                targetAlpha = max * (0.35f + 0.65f * pulse);
                targetColor = OxygenColor;
            }
            else if (valid && survivalVignetteEnabled.Value)
            {
                float hunger = stats.stat_hunger != null && stats.stat_hunger.Normal != null
                    ? Mathf.Clamp01(stats.stat_hunger.Normal.NormalValue)
                    : 1f;
                float thirst = stats.stat_thirst != null && stats.stat_thirst.Normal != null
                    ? Mathf.Clamp01(stats.stat_thirst.Normal.NormalValue)
                    : 1f;
                float minStat = Mathf.Min(hunger, thirst);

                if (minStat <= SurvivalWarnStart)
                {
                    if (minStat > SurvivalPenaltyLine)
                    {
                        float depth = 1f - (minStat - SurvivalPenaltyLine) / (SurvivalWarnStart - SurvivalPenaltyLine);
                        float max = Mathf.Lerp(0.06f, 0.20f, depth);
                        float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 0.65f * 2f * Mathf.PI);
                        targetAlpha = max * (0.40f + 0.60f * pulse);
                        targetColor = SurvivalWarnColor;
                    }
                    else
                    {
                        float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 0.95f * 2f * Mathf.PI);
                        targetAlpha = 0.24f * (0.45f + 0.55f * pulse);
                        targetColor = SurvivalPenaltyColor;
                    }
                }
            }

            float dt = Time.unscaledDeltaTime;
            alpha = Mathf.MoveTowards(alpha, targetAlpha, dt * (targetAlpha > alpha ? 2.5f : 1.2f));
            currentColor = alpha <= 0.002f ? targetColor : Color.Lerp(currentColor, targetColor, 1f - Mathf.Exp(-8f * Mathf.Max(0.001f, dt)));
            UpdateVignette();

            if (valid) UpdateVoice(ratio);
            else
            {
                warned30 = false;
                warned15 = false;
                warned5 = false;
                nextStage3BeepAt = 0f;
            }
        }

        private void UpdateVignette()
        {
            if (alpha <= 0.002f)
            {
                if (root != null && root.activeSelf) root.SetActive(false);
                lastAlpha = -1f;
                return;
            }
            if (root == null) CreateVignette();
            if (!root.activeSelf) root.SetActive(true);
            if (Mathf.Abs(alpha - lastAlpha) > 0.002f ||
                Mathf.Abs(currentColor.r - lastColor.r) > 0.005f ||
                Mathf.Abs(currentColor.g - lastColor.g) > 0.005f ||
                Mathf.Abs(currentColor.b - lastColor.b) > 0.005f)
            {
                image.color = new Color(currentColor.r, currentColor.g, currentColor.b, alpha);
                lastAlpha = alpha;
                lastColor = currentColor;
            }
        }

        private void UpdateVoice(float ratio)
        {
            if (ratio >= 0.40f) warned30 = false;
            if (ratio >= 0.25f) warned15 = false;
            if (ratio >= 0.10f)
            {
                warned5 = false;
                nextStage3BeepAt = 0f;
            }

            float now = Time.unscaledTime;
            bool warmup = now - worldLoadedAt < 1f;
            bool play = voiceEnabled.Value && !warmup && voiceVolume.Value > 0.001f;
            OxygenVoiceLanguage lang = voiceLanguage.Value;

            if (ratio <= Stage3)
            {
                if (!warned5)
                {
                    warned5 = true;
                    warned15 = true;
                    warned30 = true;
                    nextStage3BeepAt = now + Stage3LoopInterval;
                    if (play) Play(OxygenVoiceAssets.GetWarn5(lang));
                }
                else if (play && now >= nextStage3BeepAt)
                {
                    nextStage3BeepAt = now + Stage3LoopInterval;
                    Play(OxygenVoiceAssets.Alert5Loop);
                }
            }
            else if (ratio <= Stage2 && !warned15)
            {
                warned15 = true;
                warned30 = true;
                if (play) Play(OxygenVoiceAssets.GetWarn15(lang));
            }
            else if (ratio <= Stage1 && !warned30)
            {
                warned30 = true;
                if (play) Play(OxygenVoiceAssets.GetWarn30(lang));
            }
        }

        private void Play(AudioClip clip)
        {
            if (clip == null) return;
            if (audioSource == null)
            {
                if (root == null) CreateVignette();
                audioSource = root.AddComponent<AudioSource>();
                audioSource.spatialBlend = 0f;
                audioSource.playOnAwake = false;
            }
            audioSource.PlayOneShot(clip, voiceVolume.Value);
        }

        private void CreateVignette()
        {
            root = new GameObject("RaftQoL_LowOxygen", typeof(RectTransform));
            root.hideFlags = HideFlags.HideAndDontSave;
            Object.DontDestroyOnLoad(root);
            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 0;

            var imageGo = new GameObject("Vignette", typeof(RectTransform));
            imageGo.transform.SetParent(root.transform, false);
            image = imageGo.AddComponent<RawImage>();
            image.raycastTarget = false;
            image.texture = BuildTexture();
            image.color = new Color(1f, 1f, 1f, 0f);
            var rect = image.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private Texture2D BuildTexture()
        {
            const int size = 128;
            texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float ny = (y + 0.5f) / size * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x + 0.5f) / size * 2f - 1f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny) / 1.4142f;
                    float t = Mathf.Clamp01((r - 0.45f) / 0.55f);
                    float a = t * t * (3f - 2f * t);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }
    }
}
