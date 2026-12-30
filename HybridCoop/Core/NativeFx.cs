using Hkmp.Util;
using HutongGames.PlayMaker.Actions;
using UnityEngine;

namespace EasyHKMP.HybridCoop.Core;

// Borrows Hollow Knight's own Focus/Void particles, burst sprites and audio clips
// so every custom co-op visual and sound shares the base game's authentic palette.
internal static class NativeFx {
    private const int SourcePoolSize = 10;
    private static GameObject _audioHost;
    private static AudioSource[] _sources;
    private static AudioSource _channelSource;
    private static AudioSource _cueSource;
    private static int _cueGeneration;
    private static int _nextSource;

    // Scene-owned clips can disappear on a transition. Do not keep the arena loaded.
    internal static AudioClip FindClip(string name) {
        foreach (var clip in Resources.FindObjectsOfTypeAll<AudioClip>())
            if (clip && clip.name == name) return clip;
        return null;
    }

    internal static void SpawnFocusBurst(Vector3 position, float scale = 1f, float lifetime = 1.6f) {
        try {
            var hero = HeroController.SilentInstance;
            var spellControl = hero ? hero.spellControl : null;
            var activate = spellControl ? spellControl.GetFirstAction<ActivateGameObject>("Focus Heal") : null;
            var prefab = activate?.gameObject?.GameObject?.Value;
            if (!prefab) return;

            var burst = Object.Instantiate(prefab, position, Quaternion.identity);
            burst.name = "HybridCoop Focus Burst";
            burst.transform.localScale = Vector3.Scale(prefab.transform.localScale, new Vector3(scale, scale, 1f));
            burst.SetActive(true);
            Object.Destroy(burst, lifetime);
        } catch {
            // Fall back silently if a mod or game version altered the Focus Heal FSM state.
        }
    }

    internal static ParticleSystem SpawnFocusDust(Transform parent, Vector3 localOffset, float emissionRate = 28f) {
        try {
            var hero = HeroController.SilentInstance;
            var spellControl = hero ? hero.spellControl : null;
            var action = spellControl ? spellControl.GetAction<SetParticleEmissionRate>("Focus", 9) : null;
            var prefab = action?.gameObject?.GameObject?.Value;
            if (!prefab) return null;

            var dust = Object.Instantiate(prefab, parent);
            dust.name = "HybridCoop Soul Dust";
            dust.transform.localPosition = localOffset;
            dust.SetActive(true);

            var ps = dust.GetComponent<ParticleSystem>();
            if (!ps) {
                Object.Destroy(dust);
                return null;
            }

#pragma warning disable 0618
            ps.emissionRate = emissionRate;
#pragma warning restore 0618
            ps.Play();
            return ps;
        } catch {
            return null;
        }
    }

    internal static void SpawnVoidBurst(Vector3 position, float scale = 0.85f, float lifetime = 0.9f) {
        try {
            var hero = HeroController.SilentInstance;
            var prefab = hero ? hero.shadowdashBurstPrefab : null;
            if (!prefab) return;

            var puff = Object.Instantiate(prefab, position, Quaternion.identity);
            puff.name = "HybridCoop Void Puff";
            puff.transform.localScale = new Vector3(scale, scale, 1f);
            puff.SetActive(true);
            Object.Destroy(puff, lifetime);
        } catch {
            // Optional accent only.
        }
    }

    internal static void PlaySfx(AudioClip clip, float volume = 0.7f, float pitch = 1f) {
        if (!clip) return;
        try {
            var hero = HeroController.SilentInstance;
            if (!hero || !hero.TryGetComponent<AudioSource>(out var original) || !original.outputAudioMixerGroup) return;

            if (!_audioHost) {
                _audioHost = new GameObject("HybridCoop Native Audio");
                Object.DontDestroyOnLoad(_audioHost);
                _sources = new AudioSource[SourcePoolSize];
                for (int i = 0; i < SourcePoolSize; i++) {
                    var s = _audioHost.AddComponent<AudioSource>();
                    s.playOnAwake = false;
                    s.spatialBlend = 0f;
                    _sources[i] = s;
                }
            }

            var src = _sources[_nextSource++ % SourcePoolSize];
            src.outputAudioMixerGroup = original.outputAudioMixerGroup;
            src.pitch = Mathf.Clamp(pitch, 0.4f, 2f);
            src.PlayOneShot(clip, Mathf.Clamp01(volume));
        } catch {
            // Never disrupt gameplay if audio routing is temporarily unavailable.
        }
    }

    // The native Focus sustain lasts over 19 seconds. A brief cue gets its own
    // voice and envelope so it cannot stack or interrupt the held bench warp.
    internal static void PlayChargeCue(AudioClip clip, float volume, float pitch, float duration = 0.55f) {
        if (!clip) return;
        try {
            var hero = HeroController.SilentInstance;
            var runner = MonoBehaviourUtil.Instance;
            if (!runner || !hero || !hero.TryGetComponent<AudioSource>(out var original) ||
                !original.outputAudioMixerGroup) return;
            if (!_cueSource) {
                _cueSource = runner.gameObject.AddComponent<AudioSource>();
                _cueSource.playOnAwake = false;
                _cueSource.spatialBlend = 0f;
            }
            float clampedVol = Mathf.Clamp01(volume);
            float clampedPitch = Mathf.Clamp(pitch, 0.4f, 2f);
            float clampedDur = Mathf.Max(0.15f, duration);
            _cueSource.Stop();
            _cueSource.outputAudioMixerGroup = original.outputAudioMixerGroup;
            _cueSource.pitch = clampedPitch;
            _cueSource.volume = clampedVol;
            _cueSource.clip = clip;
            _cueSource.Play();
            _cueSource.SetScheduledEndTime(AudioSettings.dspTime + clampedDur);
            runner.StartCoroutine(FadeCue(++_cueGeneration, clampedVol, clampedDur));
        } catch {
            // Never disrupt gameplay if audio routing is temporarily unavailable.
        }
    }

    private static System.Collections.IEnumerator FadeCue(int generation, float volume, float duration) {
        float end = Time.unscaledTime + duration;
        while (generation == _cueGeneration && _cueSource && _cueSource.isPlaying) {
            float remaining = end - Time.unscaledTime;
            if (remaining <= 0f) { _cueSource.Stop(); yield break; }
            _cueSource.volume = volume * Mathf.SmoothStep(0f, 1f, remaining / 0.12f);
            yield return null;
        }
    }

    internal static void StartChannelSfx(AudioClip clip, float volume = 0.42f, float pitch = 1f) {
        if (!clip) return;
        try {
            var hero = HeroController.SilentInstance;
            if (!hero || !hero.TryGetComponent<AudioSource>(out var original) || !original.outputAudioMixerGroup) return;

            if (!_audioHost) {
                _audioHost = new GameObject("HybridCoop Native Audio");
                Object.DontDestroyOnLoad(_audioHost);
                _sources = new AudioSource[SourcePoolSize];
                for (int i = 0; i < SourcePoolSize; i++) {
                    var s = _audioHost.AddComponent<AudioSource>();
                    s.playOnAwake = false;
                    s.spatialBlend = 0f;
                    _sources[i] = s;
                }
            }

            if (!_channelSource) {
                _channelSource = _audioHost.AddComponent<AudioSource>();
                _channelSource.playOnAwake = false;
                _channelSource.spatialBlend = 0f;
            }

            _channelSource.Stop();
            _channelSource.outputAudioMixerGroup = original.outputAudioMixerGroup;
            _channelSource.clip = clip;
            _channelSource.volume = Mathf.Clamp01(volume);
            _channelSource.pitch = Mathf.Clamp(pitch, 0.4f, 2f);
            _channelSource.loop = false;
            _channelSource.Play();
        } catch {
        }
    }

    internal static void StopChannelSfx() {
        if (_channelSource && _channelSource.isPlaying) _channelSource.Stop();
    }

    internal static void PlayBeaconChime(bool urgent = false) =>
        PlaySfx(TryGetNailArtChimeClip(), urgent ? 0.34f : 0.26f, urgent ? 1.06f : 1.18f);

    internal static void PlayHopSfx() =>
        PlaySfx(TryGetWallJumpClip() ?? TryGetDashClip(), 0.44f, 1.14f);

    // Disables any physics colliders tk2dBaseSprite creates from sprite definitions, and keeps them
    // disabled across animation frame changes (UpdateCollider() re-enables BoxCollider2D before SpriteChanged).
    internal static void DisableSpriteColliders(tk2dBaseSprite sprite) {
        if (!sprite) return;
        SuppressSpriteColliders(sprite);
        sprite.SpriteChanged -= SuppressSpriteColliders;
        sprite.SpriteChanged += SuppressSpriteColliders;
    }

    private static void SuppressSpriteColliders(tk2dBaseSprite sprite) {
        if (!sprite) return;
        foreach (var col in sprite.GetComponents<Collider2D>()) {
            if (col && col.enabled) col.enabled = false;
        }
    }

    // Clones only the hand-drawn tk2dSprite & tk2dSpriteAnimator from Hollow Knight's real
    // SceneManager.hollowShadeObject prefab—zero stray FSMs, colliders or damage components.
    internal static Transform AttachVanillaShadeVisual(Transform parent, Renderer refBody) {
        try {
            var sm = GameManager.UnsafeInstance ? GameManager.UnsafeInstance.sm : null;
            var prefab = sm ? sm.hollowShadeObject : null;
            if (!prefab) return null;

            var srcSprite = prefab.GetComponent<tk2dSprite>();
            if (!srcSprite || !srcSprite.Collection) return null;

            var visual = new GameObject("Vanilla Shade Visual");
            visual.transform.SetParent(parent, false);
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localScale = prefab.transform.localScale;

            var sprite = tk2dSprite.AddComponent(visual, srcSprite.Collection, srcSprite.spriteId);
            DisableSpriteColliders(sprite);
            if (sprite.TryGetComponent<Renderer>(out var rend) && refBody) {
                rend.sortingLayerID = refBody.sortingLayerID;
                // Ink (+4) < Vanilla Shade (+5) < SoulFlare Light/Pips/Eyes/Flash (+6)
                rend.sortingOrder = refBody.sortingOrder + 5;
            }

            var srcAnim = prefab.GetComponent<tk2dSpriteAnimator>();
            if (srcAnim && srcAnim.Library) {
                var anim = visual.AddComponent<tk2dSpriteAnimator>();
                anim.Library = srcAnim.Library;
                anim.DefaultClipId = srcAnim.DefaultClipId;
                var clip = anim.GetClipByName("Idle") ?? anim.GetClipByName("Fly") ?? anim.DefaultClip;
                if (clip != null) anim.Play(clip);
            }

            return visual.transform;
        } catch {
            return null;
        }
    }

    internal static AudioClip TryGetFocusHealClip() {
        try {
            var hero = HeroController.SilentInstance;
            var spellControl = hero ? hero.spellControl : null;
            var action = spellControl ? spellControl.GetFirstAction<AudioPlayerOneShotSingle>("Focus Heal") : null;
            return action?.audioClip?.Value as AudioClip;
        } catch {
            return null;
        }
    }

    internal static AudioClip TryGetFocusChargeClip() {
        try {
            var hero = HeroController.SilentInstance;
            var spellControl = hero ? hero.spellControl : null;
            var action = spellControl ? spellControl.GetFirstAction<AudioPlay>("Focus Start") : null;
            if (action == null) return null;
            var target = action.Fsm?.GetOwnerDefaultTarget(action.gameObject);
            var source = target ? target.GetComponent<AudioSource>() : null;
            return source ? source.clip : null;
        } catch {
            return null;
        }
    }

    internal static AudioClip TryGetTakeHitClip() {
        try {
            var hero = HeroController.SilentInstance;
            var audio = hero ? hero.GetComponent<HeroAudioController>() : null;
            return audio && audio.takeHit ? audio.takeHit.clip : null;
        } catch {
            return null;
        }
    }

    internal static AudioClip TryGetImpactTapClip() {
        try {
            var hero = HeroController.SilentInstance;
            var audio = hero ? hero.GetComponent<HeroAudioController>() : null;
            return audio && audio.hardLanding ? audio.hardLanding.clip : null;
        } catch {
            return null;
        }
    }

    internal static AudioClip TryGetDashClip() {
        try {
            var hero = HeroController.SilentInstance;
            var audio = hero ? hero.GetComponent<HeroAudioController>() : null;
            return audio && audio.dash ? audio.dash.clip : null;
        } catch {
            return null;
        }
    }

    internal static AudioClip TryGetWallJumpClip() {
        try {
            var hero = HeroController.SilentInstance;
            var audio = hero ? hero.GetComponent<HeroAudioController>() : null;
            return audio && audio.walljump ? audio.walljump.clip : null;
        } catch {
            return null;
        }
    }

    internal static AudioClip TryGetShadowDashClip() {
        try {
            var hero = HeroController.SilentInstance;
            return hero ? hero.shadowDashClip : null;
        } catch {
            return null;
        }
    }

    internal static AudioClip TryGetNailArtChimeClip() {
        try {
            var hero = HeroController.SilentInstance;
            return hero ? hero.nailArtChargeComplete : null;
        } catch {
            return null;
        }
    }
}
