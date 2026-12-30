using Hkmp.Util;
using HutongGames.PlayMaker.Actions;
using UnityEngine;

namespace EasyHKMP.HybridCoop.Core;

// Borrows Hollow Knight's own Focus/Void particles, burst sprites and audio clips
// so custom co-op effects share the base game's hand-drawn look and sound palette.
internal static class NativeFx {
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

    internal static AudioClip TryGetShadowDashClip() {
        try {
            var hero = HeroController.SilentInstance;
            return hero ? hero.shadowDashClip : null;
        } catch {
            return null;
        }
    }
}
