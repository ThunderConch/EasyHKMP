using UnityEngine;

namespace EasyHKMP.HybridCoop.Revive;

// Plays on the local effects bus so the last impact can outlive the downed pose.
internal sealed class MaskRattle : MonoBehaviour {
    private AudioSource _source;
    private const int Rate = 44100;
    private AudioClip _clip, _break, _rise, _burst;

    private void Awake() {
        _clip = CreateClip();
        _break = BreakShell();
        _rise = Soul(false);
        _burst = Soul(true);
    }

    internal void Fracture() => Play(_break, 0.84f);
    internal void Release() => Play(_burst, 0.9f);

    internal void Strike(bool last) {
        Play(_clip, 0.75f);
        if (last) Play(_rise, 0.88f);
    }

    private void Play(AudioClip clip, float volume) {
        if (!clip) return;
        var hero = HeroController.SilentInstance;
        if (!hero || !hero.TryGetComponent<AudioSource>(out var original) || !original.outputAudioMixerGroup) return;
        if (!_source) {
            _source = gameObject.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.spatialBlend = 0;
        }
        _source.outputAudioMixerGroup = original.outputAudioMixerGroup;
        _source.PlayOneShot(clip, volume);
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
        return Make("Mask rattle", samples);
    }

    // The initial crack splits into scattered, increasingly small ceramic contacts.
    private static AudioClip BreakShell() {
        var samples = new float[Rate * 4 / 5];
        var random = new System.Random(511);
        float previous = 0;
        for (int i = 0; i < samples.Length; i++) {
            float t = i / (float)Rate;
            float n = (float)(random.NextDouble() * 2 - 1);
            float snap = (n - previous) * 0.32f * Mathf.Exp(-96*t);
            previous = n;
            samples[i] = snap + 0.49f * Mathf.Sin(6.283185f * (98*t + 3.1f*(1-Mathf.Exp(-65*t)))) * Mathf.Exp(-20*t);
        }
        for (int j = 0; j < 19; j++) {
            float pitch = 1050 + (float)random.NextDouble()*2190;
            float gain = 0.33f * Mathf.Exp(-j*0.118f);
            int start = (int)(Rate * (0.005f + 0.00165f*j*j));
            for (int i = start; i < samples.Length && i-start < Rate/5; i++) {
                float t = (i-start)/(float)Rate;
                float w = 6.283185f*pitch*t;
                samples[i] += gain*Mathf.Min(t*8000,1) * (Mathf.Sin(w)*Mathf.Exp(-33*t)
                    + 0.68f*Mathf.Sin(1.83f*w)*Mathf.Exp(-72*t)
                    + (float)(random.NextDouble()*2-1)*Mathf.Exp(-320*t));
            }
        }
        return Make("Shell fracture", samples);
    }

    // Air rushes inward, followed by a low impulse and a widening, airy tail.
    private static AudioClip Soul(bool burst) {
        var samples = new float[(int)(Rate * (burst ? 1.3f : 0.58f))];
        var random = new System.Random(512);
        float air = 0, wind = 0;
        for (int i = 0; i < samples.Length; i++) {
            float t = i / (float)Rate;
            float n = (float)(random.NextDouble()*2-1);
            air += (n-air)*0.38f;
            wind += (air-wind)*0.041f;
            if (burst) {
                float wave = Mathf.Sin(6.283185f*(52*t + 4.8f*(1-Mathf.Exp(-30*t))));
                samples[i] = 0.78f*wave*Mathf.Exp(-9*t) + 0.61f*air*Mathf.Exp(-5*t)
                    + 1.5f*wind*Mathf.Exp(-3.8f*t) + 0.095f*Mathf.Sin(6.283185f*(995*t-68*t*t))*Mathf.Exp(-5.8f*t);
            } else {
                float k = t/0.58f;
                samples[i] = k*k*(1.65f*wind + 0.23f*air + 0.13f*Mathf.Sin(6.283185f*(208*t+604*t*t)));
            }
        }
        return Make(burst ? "Soul release" : "Soul intake", samples);
    }

    private static AudioClip Make(string name, float[] samples) {
        for (int i = 0; i < samples.Length; i++) {
            float fade = Mathf.Min(1, i/32f) * Mathf.Min(1, (samples.Length-1-i)/480f);
            samples[i] = Mathf.Clamp(samples[i]*fade, -0.98f, 0.98f);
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
        if (_clip) Destroy(_clip);
        if (_break) Destroy(_break);
        if (_rise) Destroy(_rise);
        if (_burst) Destroy(_burst);
    }
}
