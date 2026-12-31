using EasyHKMP.HybridCoop.Core;
using UnityEngine;

namespace EasyHKMP.HybridCoop.Revive;

// Plays layered Hollow Knight native audio clips on the local SFX mixer bus so every
// shatter, rescue strike, soul intake and revival burst blends seamlessly with base-game audio.
internal sealed class MaskRattle : MonoBehaviour {
    private const int Rate = 44100;
    private AudioClip _fallbackTap, _fallbackBreak, _fallbackRise, _fallbackBurst;

    internal void Fracture(bool localHit) {
        var hit = NativeFx.TryGetTakeHitClip();
        var tap = NativeFx.TryGetImpactTapClip();
        var crack = NativeFx.FindClip("crystal_break_1");
        if ((hit && !localHit) || tap || crack) {
            if (hit && !localHit) NativeFx.PlaySfx(hit, 0.45f, 0.82f);
            if (tap) NativeFx.PlaySfx(tap, 0.18f, 1.38f);
            if (crack) NativeFx.PlaySfx(crack, 0.29f, 0.92f);
            return;
        }
        _fallbackBreak ??= BreakShell();
        NativeFx.PlaySfx(_fallbackBreak, 0.72f, 1f);
    }

    internal void Release() {
        var heal = NativeFx.TryGetFocusHealClip();
        if (heal) {
            NativeFx.PlaySfx(heal, 0.88f, 1f);
            NativeFx.PlaySfx(NativeFx.TryGetNailArtChimeClip(), 0.26f, 1.05f);
            return;
        }
        var chime = NativeFx.TryGetNailArtChimeClip() ?? NativeFx.TryGetFocusChargeClip();
        if (chime) {
            NativeFx.PlaySfx(chime, 0.65f, 1.02f);
            return;
        }
        _fallbackBurst ??= Soul(true);
        NativeFx.PlaySfx(_fallbackBurst, 0.82f, 1f);
    }

    internal void Strike(bool last) {
        var tap = NativeFx.TryGetImpactTapClip();
        var wall = NativeFx.TryGetWallJumpClip();
        if (tap || wall) {
            float jitter = Random.Range(-0.06f, 0.08f);
            if (tap) NativeFx.PlaySfx(tap, 0.34f, 1.48f + jitter);
            if (wall) NativeFx.PlaySfx(wall, 0.24f, 1.32f + jitter);
        } else {
            _fallbackTap ??= CreateClip();
            NativeFx.PlaySfx(_fallbackTap, 0.58f, 1f);
        }

        if (last) {
            var charge = NativeFx.TryGetFocusChargeClip();
            if (charge) {
                NativeFx.PlayChargeCue(charge, 0.52f, 1.06f, 0.45f);
            } else {
                _fallbackRise ??= Soul(false);
                NativeFx.PlaySfx(_fallbackRise, 0.76f, 1f);
            }
        }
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
                    + 0.24f * (float)(2 * random.NextDouble() - 1) * Mathf.Exp(-420 * t);
                samples[i] += gain * Mathf.Min(1, 6500 * t) * sound;
            }
        }
        Tap(0, 0.85f, 1);
        Tap(0.068f, 0.52f, 0.86f);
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
        return Make("Shell fracture", samples);
    }

    private static AudioClip Soul(bool burst) {
        var samples = new float[(int)(Rate * (burst ? 1.1f : 0.58f))];
        var random = new System.Random(512);
        float air = 0, wind = 0;
        for (int i = 0; i < samples.Length; i++) {
            float t = i / (float)Rate;
            float n = (float)(random.NextDouble() * 2 - 1);
            air += (n - air) * 0.34f;
            wind += (air - wind) * 0.038f;
            if (burst) {
                float wave = Mathf.Sin(6.283185f * (52 * t + 4.4f * (1 - Mathf.Exp(-28 * t))));
                samples[i] = 0.72f * wave * Mathf.Exp(-9 * t) + 0.52f * air * Mathf.Exp(-5.5f * t) + 1.35f * wind * Mathf.Exp(-4.2f * t);
            } else {
                float k = t / 0.58f;
                samples[i] = k * k * (1.5f * wind + 0.2f * air);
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
        var setter = typeof(AudioClip).GetMethod("SetData", new[] { typeof(float[]), typeof(int) });
        if (setter?.Invoke(clip, new object[] { samples, 0 }) is true) return clip;
        Destroy(clip);
        return null;
    }

    private void OnDestroy() {
        if (_fallbackTap) Destroy(_fallbackTap);
        if (_fallbackBreak) Destroy(_fallbackBreak);
        if (_fallbackRise) Destroy(_fallbackRise);
        if (_fallbackBurst) Destroy(_fallbackBurst);
    }
}
