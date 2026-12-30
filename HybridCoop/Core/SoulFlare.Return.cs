using UnityEngine;
using static UnityEngine.Mathf;

namespace EasyHKMP.HybridCoop.Core;

// Draws the signature Soul-return arc: silky pure-white Soul ribbons flying from a defeated
// ReviveShade straight into the downed player's cracked shell to reassemble and revive them.
internal sealed class SoulReturn : MonoBehaviour {
    internal const float Duration = 0.45f;
    private SoulFlare _flare;
    private Vector3 _from;
    private Transform _target;
    private Vector3 _fallbackTo;
    private float _start;
    private bool _arrived;

    internal static void Launch(Vector3 from, Transform target, Renderer refBody) {
        if (!refBody) return;
        var go = new GameObject("HybridCoop Soul Return");
        var ret = go.AddComponent<SoulReturn>();
        ret._from = from;
        ret._target = target;
        ret._fallbackTo = target ? target.position : from;
        ret._start = Time.time;
        ret._flare = new SoulFlare(go, refBody);
        NativeFx.SpawnVoidBurst(from, 0.9f, 0.85f);
        ret.LateUpdate();
    }

    private void LateUpdate() {
        float t = Clamp01((Time.time - _start) / Duration);
        Vector3 to = _target ? _target.position + Vector3.up * 0.25f : _fallbackTo;
        _fallbackTo = to;
        _flare.DrawSoulReturn(_from, to, t, Time.time);

        if (t >= 1f && !_arrived) {
            _arrived = true;
            NativeFx.SpawnFocusBurst(to, 1.2f, 1.5f);
            Destroy(gameObject, 0.12f);
        }
    }

    private void OnDestroy() => _flare?.Dispose();
}

// Plays on the rescuer's screen when defeating a partner's remote vanilla Shade:
// a Void burst followed by 4 silky pure-white Soul ribbons soaring skyward toward the owner.
internal sealed class SoulAscend : MonoBehaviour {
    private const float Duration = 0.85f;
    private SoulFlare _flare;
    private Vector3 _origin;
    private float _start;

    internal static void Launch(Vector3 from, Renderer refBody) {
        if (!refBody) return;
        var go = new GameObject("HybridCoop Soul Ascend");
        var ascend = go.AddComponent<SoulAscend>();
        ascend._origin = from;
        ascend._start = Time.time;
        ascend._flare = new SoulFlare(go, refBody);
        NativeFx.SpawnVoidBurst(from, 0.95f, 0.85f);
        NativeFx.PlaySfx(NativeFx.TryGetFocusHealClip(), 0.72f, 1.04f);
        NativeFx.PlaySfx(NativeFx.TryGetShadowDashClip(), 0.42f, 1.18f);
        ascend.LateUpdate();
    }

    private void LateUpdate() {
        float t = Clamp01((Time.time - _start) / Duration);
        _flare.DrawSoulAscend(_origin, t, Time.time);
        if (t >= 1f) Destroy(gameObject);
    }

    private void OnDestroy() => _flare?.Dispose();
}

internal sealed partial class SoulFlare {
    internal void DrawSoulAscend(Vector3 origin, float t, float clock) {
        BeginFrame();
        float fade = 1f - SmoothStep(0.55f, 1f, t);
        if (t < 0.45f) {
            Impact(origin, t / 0.45f, 1.85f, Blue);
        }

        // 4 silky Soul strands spiraling upward into the air toward the distant owner.
        float climb = SmoothStep(0f, 1f, t) * 11.5f;
        for (int j = 0; j < 4; j++) {
            var col = j % 2 == 0 ? Pearl : Blue;
            float basePhase = j * (PI * 0.5f);
            for (int i = 0; i <= 22; i++) {
                float s = i / 22f;
                float h = Max(0f, climb - s * 3.8f);
                float a = basePhase + h * (j % 2 == 0 ? 0.55f : -0.48f) + clock * 3.4f;
                float radius = (0.35f + 0.14f * h) * (1f - 0.35f * s);
                var p = origin + new Vector3(Cos(a) * radius, h, -0.15f);
                float env = Sin(PI * s) * fade;
                float w = (j % 2 == 0 ? 0.085f : 0.055f) * (1f - s * 0.6f);
                RibbonPoint(_light, p, Vector3.right * w, col, env * 0.86f, s, i);
            }
        }

        Vector3 head = origin + Vector3.up * climb;
        Glow(head, 1.15f, Blue, fade * 0.62f);
        Glow(head, 0.52f, Pearl, fade * 0.92f);
        Submit();
    }
    internal void DrawSoulReturn(Vector3 from, Vector3 to, float t, float clock) {
        BeginFrame();
        from.z = to.z = Min(from.z, to.z) - 0.15f;
        float side = to.x >= from.x ? 1f : -1f;
        float ease = SmoothStep(0f, 1f, t);

        // Departure Void & Soul burst at the defeated Shade's position.
        if (t < 0.55f) {
            Impact(from, t / 0.55f, 1.65f, Blue);
        }

        // 4 silky Soul strands arcing from the defeated Shade into the cracked shell.
        Vector3 head = Vector3.Lerp(from, to, ease) + Vector3.up * (Sin(PI * ease) * 1.45f);
        for (int j = 0; j < 4; j++) {
            float spread = (j - 1.5f) * 0.36f;
            var col = j % 2 == 0 ? Pearl : Blue;
            for (int i = 0; i <= 20; i++) {
                float s = i / 20f;
                float u = Clamp01(ease - s * 0.38f);
                float arch = Sin(PI * u) * (1.35f + spread * 0.55f);
                var p = Vector3.Lerp(from, to, u) + new Vector3(side * spread * Sin(PI * u) * 0.45f, arch + 0.12f * Sin(u * 9f + clock * 5f + j), 0f);
                float env = Sin(PI * s) * (1f - t * 0.25f);
                float w = (j % 2 == 0 ? 0.085f : 0.055f) * (1f - s * 0.65f);
                RibbonPoint(_light, p, new Vector3(-side * 0.25f, 1f, 0f) * w, col, env * 0.85f, s, i);
            }
        }

        Glow(head, 0.85f, Blue, (1f - 0.3f * ease) * 0.68f);
        Glow(head, 0.42f, Pearl, 0.95f);

        // Arrival flash as the Soul snaps into the shell.
        if (t > 0.78f) {
            Impact(to, (t - 0.78f) / 0.22f, 1.9f, Blue);
        }
        Submit();
    }

    internal void DrawShade(Vector3 pos, Vector3 shellPos, float clock, float windup, float hitFlash,
        int remaining, int maxHits, float facing, bool enraged = false, bool hasVanillaVisual = false) {
        BeginFrame();
        pos.z = Min(pos.z, shellPos.z) - 0.12f;

        // Subtle dark-soul tether connecting the Shade to its abandoned shell on the ground.
        float dist = Vector3.Distance(pos, shellPos);
        if (dist > 0.4f && dist < 14f) {
            for (int i = 0; i <= 14; i++) {
                float s = i / 14f;
                Vector3 p = Vector3.Lerp(shellPos + Vector3.up * 0.15f, pos, s) +
                    new Vector3(Sin(s * PI * 2f + clock * 2.4f) * 0.16f * Sin(PI * s), 0f, 0f);
                float env = Sin(PI * s) * 0.32f;
                RibbonPoint(_ink, p, Vector3.right * 0.09f, Ink, env, s, i);
                RibbonPoint(_light, p, Vector3.right * 0.032f, Blue, env * 0.55f, s, i);
            }
        }

        // Deeper Void aura & dark wisps when enraged (4+ boss downs), even over the vanilla Shade sprite.
        if (enraged) {
            float auraPulse = 1.32f + 0.16f * Sin(clock * 6.5f);
            Glow(pos, auraPulse, Ink, 0.72f);
            for (int k = 0; k < 4; k++) {
                float a = clock * 2.2f + k * (PI * 0.5f);
                Streak(pos + Dir(a) * 0.38f, a + 0.8f, 0.75f, 0.11f, Ink, 0.65f);
            }
        }

        if (!hasVanillaVisual) {
            // Procedural Ink & Soul fallback silhouette if the vanilla Shade prefab wasn't loaded.
            for (int j = 0; j < 3; j++) {
                float xOff = (j - 1) * 0.18f;
                for (int i = 0; i <= 12; i++) {
                    float s = i / 12f;
                    float sway = Sin(clock * 4.2f - s * 4.5f + j * 1.3f) * (0.14f + 0.12f * s);
                    var p = pos + new Vector3(xOff + sway, -0.15f - s * 1.05f, 0f);
                    float w = (0.28f - 0.05f * Abs(j - 1)) * (1f - s * 0.78f);
                    RibbonPoint(_ink, p, Vector3.right * w, Ink, (1f - s * 0.75f) * 0.92f, s, i);
                }
            }

            Glow(pos + Vector3.up * 0.05f, enraged ? 0.98f : 0.88f, Ink, 0.96f);
            Glow(pos + Vector3.up * 0.08f, 0.62f, Ink, 0.98f);
            Streak(pos + new Vector3(-0.22f, 0.25f, 0f), PI * 0.5f + 0.34f, enraged ? 0.72f : 0.62f, 0.16f, Ink, 0.95f);
            Streak(pos + new Vector3(0.22f, 0.25f, 0f), PI * 0.5f - 0.34f, enraged ? 0.72f : 0.62f, 0.16f, Ink, 0.95f);
        }

        // Luminous eye accent (always drawn on fallback; drawn as an intense gleam when enraged on vanilla sprite).
        if (!hasVanillaVisual || enraged) {
            float eyeBoost = (enraged ? 1.38f : 1f) + windup * 0.65f;
            float eyeShift = facing * 0.12f;
            Vector3 leftEye = pos + new Vector3(eyeShift - 0.13f, 0.08f, 0f);
            Vector3 rightEye = pos + new Vector3(eyeShift + 0.13f, 0.08f, 0f);
            if (enraged) {
                Glow(leftEye, 0.22f * eyeBoost, Blue, 0.62f, 1.35f);
                Glow(rightEye, 0.22f * eyeBoost, Blue, 0.62f, 1.35f);
            }
            Glow(leftEye, 0.11f * eyeBoost, Pearl, enraged ? 0.95f : 0.98f, 1.35f);
            Glow(rightEye, 0.11f * eyeBoost, Pearl, enraged ? 0.95f : 0.98f, 1.35f);
        }

        // Subtle pale Soul aura around the Shade during melee windup or hit flash.
        if (windup > 0.05f) {
            Halo(pos, 0.55f + (1f - windup) * 0.45f, Blue, windup * 0.58f, 1f, clock * 2f);
        }
        if (hitFlash > 0.02f) {
            Glow(pos, 1.05f, Pearl, hitFlash * 0.72f);
            Halo(pos, 0.45f + (1f - hitFlash) * 0.95f, Pearl, hitFlash * 0.85f);
        }

        // Arched diegetic Soul pips right above the Shade's horns (1 pip for awakening, up to 6 proportional pips for real HP).
        if (maxHits > 0 && remaining > 0) {
            int pipCount = maxHits == 1 ? 1 : Min(maxHits, 6);
            float ratio = Clamp01(1f - remaining / (float)maxHits);
            int filled = Clamp(FloorToInt(ratio * pipCount + 0.001f), 0, pipCount);
            float spread = Min(2.0f, 0.30f * (pipCount - 1));
            var basePos = pos + new Vector3(0f, 1.08f, 0f);
            for (int i = 0; i < pipCount; i++) {
                float u = pipCount == 1 ? 0f : (i / (float)(pipCount - 1)) * 2f - 1f;
                float x = u * (spread * 0.5f);
                float y = (1f - u * u) * 0.22f + 0.03f * Sin(clock * 3.4f + i * 0.7f);
                var pip = basePos + new Vector3(x, y, 0f);
                if (i < filled) {
                    float pulse = 0.88f + 0.12f * Sin(clock * 5f + i);
                    Glow(pip, 0.22f, Ink, 0.45f);
                    Glow(pip, 0.20f * pulse, Blue, 0.55f);
                    Glow(pip, 0.11f * pulse, Pearl, 0.95f);
                } else {
                    Glow(pip, 0.18f, Ink, 0.42f);
                    Halo(pip, 0.115f, Pearl, 0.46f);
                }
            }
        }
        Submit();
    }

    internal void DrawVoidOrb(Vector3 pos, float clock) {
        BeginFrame();
        float pulse = 0.9f + 0.1f * Sin(clock * 12f);
        Glow(pos, 0.52f * pulse, Ink, 0.92f);
        Halo(pos, 0.36f * pulse, Blue, 0.58f, 1f, clock * 3f);
        Glow(pos, 0.20f * pulse, Pearl, 0.88f);
        Submit();
    }

    // Shared ratio-based diegetic partner health aura for both Co-op and Trial of Rivals
    // (shown only on the partner/opponent body; local knight uses vanilla cues):
    //   > 50%           : clean (nothing rendered)
    //   25% .. 50%      : subtle pale Soul mist wisps
    //   <= 25% or 1 HP  : pitch-black Void particles + faint white Soul fracture rays
    internal void DrawPartnerDamageAura(Vector3 pos, float clock, int current, int max) {
        BeginFrame();
        if (current <= 0 || max <= 0) {
            Submit();
            return;
        }
        float ratio = current / (float)max;
        if (ratio <= 0.25f || current <= 1) {
            for (int i = 0; i < 7; i++) {
                float age = Repeat(clock * 1.25f + i * 0.19f, 1f);
                float ang = i * 1.85f + clock * 0.9f;
                var p = pos + new Vector3(Cos(ang) * (0.25f + age * 0.55f), -0.1f + age * 1.45f, 0f);
                Glow(p, 0.26f * (1f - 0.35f * age), Ink, Sin(age * PI) * 0.72f);
            }
            for (int i = 0; i < 5; i++) {
                float a = i * (2f * PI / 5f) + clock * 0.85f;
                float pulse = 0.65f + 0.35f * Sin(clock * 11f + i);
                Streak(pos + Dir(a) * 0.18f, a, 0.72f * pulse, 0.036f, Pearl, 0.58f * pulse);
            }
        } else if (ratio <= 0.50f) {
            for (int i = 0; i < 4; i++) {
                float age = Repeat(clock * 0.85f + i * 0.27f, 1f);
                var p = pos + new Vector3(Sin(clock * 2.4f + i * 1.7f) * 0.35f, -0.15f + age * 1.25f, 0f);
                Glow(p, 0.22f * (1f - 0.3f * age), Blue, Sin(age * PI) * 0.34f);
            }
        }
        Submit();
    }
}
