using EasyHKMP.HybridCoop.Core;
using UnityEngine;

namespace EasyHKMP.HybridCoop.Revive;

// Plays on the local effects bus so the last impact can outlive the downed pose.
// Prefers Hollow Knight's own Focus/impact audio clips so sound tone matches the base game,
// keeping lightweight procedural clips only as subtle ceramic accents or fallbacks.
internal sealed class MaskRattle : MonoBehaviour {
    private AudioSource _source;
    private AudioSource _pitchedSource;
    private const int Rate = 44100;
    private AudioClip _clip, _break, _rise, _burst;

    private void Awake() {
        _clip = CreateClip();
        _break = BreakShell();
        _rise = Soul(false);
        _burst = Soul(true);
    }

    internal void Fracture() {
        var nativeHit = NativeFx.TryGetTakeHitClip();
        if (nativeHit) {
            PlayPitched(nativeHit, 0.7f, 0.86f);
            Play(_break, 0.34f);
        } else {
            Play(_break, 0.78f);
        }
    }

    internal void Release() {
        var nativeHeal = NativeFx.TryGetFocusHealClip();
        Play(nativeHeal ? nativeHeal : _burst, nativeHeal ? 0.92f : 0.85f);
    }

    internal void Strike(bool last) {
        var nativeTap = NativeFx.TryGetImpactTapClip();
        if (nativeTap) {
            PlayPitched(nativeTap, 0.42f, 1.45f);
            Play(_clip, 0.32f);
        } else {
            Play(_clip, 0.62f);
        }

        if (last) {
            var nativeCharge = NativeFx.TryGetFocusChargeClip();
            Play(nativeCharge ? nativeCharge : _rise, nativeCharge ? 0.78f : 0.82f);
        }
    }

    private AudioSource EnsureSource(ref AudioSource slot) {
        var hero = HeroController.SilentInstance;
        if (!hero || !hero.TryGetComponent<AudioSource>(out var original) || !original.outputAudioMixerGroup) return null;
        if (!slot) {
            slot = gameObject.AddComponent<AudioSource>();
            slot.playOnAwake = false;
            slot.spatialBlend = 0f;
        }
        slot.outputAudioMixerGroup = original.outputAudioMixerGroup;
        return slot;
    }

    private void Play(AudioClip clip, float volume) {
        if (!clip) return;
        var src = EnsureSource(ref _source);
        if (!src) return;
        src.pitch = 1f;
        src.PlayOneShot(clip, volume);
    }

    private void PlayPitched(AudioClip clip, float volume, float pitch) {
        if (!clip) return;
        var src = EnsureSource(ref _pitchedSource);
        if (!src) return;
        src.pitch = pitch;
        src.PlayOneShot(clip, volume);
    }

    private static AudioClip CreateClip() {
        const int rate = 44100;
        var samples = new float[rate / 3];
        var random = new System.Random(83);
        void Tap(float delay, float gain, float pitch) {
            int first = (int)(rate * delay);
            for (int i = first; i < samples.Length; i++) {
                float t = (i - first) / (float)rate;
                float w = 2 * Mathf.PI * pitch * t;
                float sound = 0.28f * Mathf.Sin(w * 790) * Mathf.Exp(-52 * t)
                    + 0.20f * Mathf.Sin(w * 1720) * Mathf.Exp(-44 * t)
                    + 0.16f * Mathf.Sin(w * 2940) * Mathf.Exp(-68 * t)
                    + 0.26f * (float)(2 * random.NextDouble() - 1) * Mathf.Exp(-420 * t);
                samples[i] += gain * Mathf.Min(1, 6500 * t) * sound;
            }
        }
        Tap(0, 0.85f, 1);
        Tap(0.068f, 0.55f, 0.86f);
        Tap(0.112f, 0.32f, 1.09f);
        return Make("Mask rattle", samples);
    }

    private static AudioClip BreakShell() {
        var samples = new float[Rate * 4 / 5];
        var random = new System.Random(511);
        float previous = 0;
        for (int i = 0; i < samples.Length; i++) {
            float t = i / (float)Rate;
            float n = (float)(random.NextDouble() * 2 - 1);
            float snap = (n - previous) * 0.28f * Mathf.Exp(-105 * t);
            previous = n;
            samples[i] = snap + 0.42f * Mathf.Sin(6.283185f * (92 * t + 2.8f * (1 - Mathf.Exp(-65 * t)))) * Mathf.Exp(-24 * t);
        }
        for (int j = 0; j < 14; j++) {
            float pitch = 1020 + (float)random.NextDouble() * 1950;
            float gain = 0.28f * Mathf.Exp(-j * 0.14f);
            int start = (int)(Rate * (0.005f + 0.0019f * j * j));
            for (int i = start; i < samples.Length && i - start < Rate / 5; i++) {
                float t = (i - start) / (float)Rate;
                float w = 6.283185f * pitch * t;
                samples[i] += gain * Mathf.Min(t * 8000, 1) * (Mathf.Sin(w) * Mathf.Exp(-38 * t)
                    + 0.55f * Mathf.Sin(1.83f * w) * Mathf.Exp(-78 * t)
                    + (float)(random.NextDouble() * 2 - 1) * Mathf.Exp(-360 * t));
            }
        }
        return Make("Shell fracture", samples);
    }

    private static AudioClip Soul(bool burst) {
        var samples = new float[(int)(Rate * (burst ? 1.2f : 0.58f))];
        var random = new System.Random(512);
        float air = 0, wind = 0;
        for (int i = 0; i < samples.Length; i++) {
            float t = i / (float)Rate;
            float n = (float)(random.NextDouble() * 2 - 1);
            air += (n - air) * 0.34f;
            wind += (air - wind) * 0.038f;
            if (burst) {
                float wave = Mathf.Sin(6.283185f * (52 * t + 4.4f * (1 - Mathf.Exp(-28 * t))));
                samples[i] = 0.72f * wave * Mathf.Exp(-9 * t) + 0.52f * air * Mathf.Exp(-5.5f * t)
                    + 1.35f * wind * Mathf.Exp(-4.2f * t) + 0.08f * Mathf.Sin(6.283185f * (940 * t - 58 * t * t)) * Mathf.Exp(-6.2f * t);
            } else {
                float k = t / 0.58f;
                samples[i] = k * k * (1.5f * wind + 0.2f * air + 0.1f * Mathf.Sin(6.283185f * (196 * t + 540 * t * t)));
            }
        }
        return Make(burst ? "Soul release" : "Soul intake", samples);
    }

    private static AudioClip Make(string name, float[] samples) {
        for (int i = 0; i < samples.Length; i++) {
            float fade = Mathf.Min(1, i / 32f) * Mathf.Min(1, (samples.Length - 1 - i) / 480f);
            samples[i] = Mathf.Clamp(samples[i] * fade, -0.98f, 0.98f);
        }
        var clip = AudioClip.Create(name, samples.Length, 1, Rate, false);
        // Avoid the newer Span overload when compiling against net472.
        var setter = typeof(AudioClip).GetMethod("SetData", new[] { typeof(float[]), typeof(int) });
        if (setter?.Invoke(clip, new object[] { samples, 0 }) is true) return clip;
        Destroy(clip);
        return null;
    }

    private void OnDestroy() {
        if (_source) Destroy(_source);
        if (_pitchedSource) Destroy(_pitchedSource);
        if (_clip) Destroy(_clip);
        if (_break) Destroy(_break);
        if (_rise) Destroy(_rise);
        if (_burst) Destroy(_burst);
    }
}
