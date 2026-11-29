using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RaftAutomation.Ui
{
    internal sealed class AudioFeedback
    {
        private GameObject hostObj;
        private AudioSource source;
        private AudioClip enableClip;
        private AudioClip disableClip;

        public void Initialize()
        {
            if (hostObj != null) return;
            hostObj = new GameObject("RaftAutomation_Audio");
            Object.DontDestroyOnLoad(hostObj);
            source = hostObj.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.volume = 0.45f;

            enableClip = CreateChimeClip("AutoEnable", 660f, 880f, 0.14f);
            disableClip = CreateChimeClip("AutoDisable", 520f, 360f, 0.14f);
        }

        public void Play(bool enabled)
        {
            if (source == null) Initialize();
            if (source == null) return;
            AudioClip clip = enabled ? enableClip : disableClip;
            if (clip != null)
                source.PlayOneShot(clip, 0.55f);
        }

        public void Dispose()
        {
            if (enableClip != null) { Object.Destroy(enableClip); enableClip = null; }
            if (disableClip != null) { Object.Destroy(disableClip); disableClip = null; }
            if (hostObj != null) { Object.Destroy(hostObj); hostObj = null; }
            source = null;
        }

        private static AudioClip CreateChimeClip(string name, float freqStart, float freqEnd, float durationSec)
        {
            const int sampleRate = 22050;
            int samples = Mathf.Max(128, (int)(sampleRate * durationSec));
            float[] data = new float[samples];

            int split = samples / 2;
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)sampleRate;
                float freq = (i < split) ? freqStart : freqEnd;
                float localT = (i < split) ? (i / (float)split) : ((i - split) / (float)(samples - split));
                float env = Mathf.Sin(Mathf.PI * Mathf.Clamp01(localT));
                float wave = Mathf.Sin(2f * Mathf.PI * freq * t) * 0.7f
                           + Mathf.Sin(4f * Mathf.PI * freq * t) * 0.2f;
                data[i] = wave * env * 0.6f;
            }

            AudioClip clip = AudioClip.Create(name, samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
