using UnityEngine;

namespace EasyHKMP.HybridCoop.Revive;

// Plays on the local effects bus so the last impact can outlive the downed pose.
internal sealed class MaskRattle : MonoBehaviour {
    private AudioSource _source;
    private AudioClip _clip;

    internal void Play() {
        var hero = HeroController.SilentInstance;
        if (!hero || !hero.TryGetComponent<AudioSource>(out var original) || !original.outputAudioMixerGroup) return;
        if (!_source) {
            _source = gameObject.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.spatialBlend = 0;
        }
        _source.outputAudioMixerGroup = original.outputAudioMixerGroup;
        if (!_clip) _clip = CreateClip();
        if (_clip) _source.PlayOneShot(_clip, 0.75f);
    }

    private static AudioClip CreateClip() {
        const int rate = 44100;
        var samples = new float[rate / 3];
        var random = new System.Random(83);
        // Four ceramic contacts with successively shorter rebounds.
        void Tap(float delay, float gain, float pitch) {
            int first = (int)(rate * delay);
            for (int i = first; i < samples.Length; i++) {
                float t = (i - first) / (float)rate;
                float w = 2 * Mathf.PI * pitch * t;
                float sound = 0.30f * Mathf.Sin(w * 814) * Mathf.Exp(-45 * t)
                    + 0.24f * Mathf.Sin(w * 1842) * Mathf.Exp(-34 * t)
                    + 0.22f * Mathf.Sin(w * 3187) * Mathf.Exp(-59 * t)
                    + 0.32f * (float)(2 * random.NextDouble() - 1) * Mathf.Exp(-380 * t);
                samples[i] += gain * Mathf.Min(1, 6500 * t) * sound;
            }
        }
        Tap(0, 0.92f, 1);
        Tap(0.072f, 0.65f, 0.82f);
        Tap(0.119f, 0.42f, 1.13f);
        Tap(0.155f, 0.17f, 0.95f);
        var clip = AudioClip.Create("HybridCoop mask rattle", samples.Length, 1, rate, false);
        // Avoid the newer Span overload when compiling against net472.
        var setter = typeof(AudioClip).GetMethod("SetData", new[] { typeof(float[]), typeof(int) });
        if (setter?.Invoke(clip, new object[] { samples, 0 }) is true) return clip;
        Destroy(clip);
        return null;
    }

    private void OnDestroy() {
        if (_source) Destroy(_source);
        if (_clip) Destroy(_clip);
    }
}
