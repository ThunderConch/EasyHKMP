using UnityEngine;
using static UnityEngine.Mathf;

namespace EasyHKMP.HybridCoop.Core;

internal sealed partial class SoulFlare {
    internal void Fracture(bool rising, float time, Vector3 center, int remaining = 0, int maxHits = 0, float clock = 0f) {
        BeginFrame();
        if (rising && time < 0.58f) {
            float t = time / 0.58f;
            float env = Sin(PI * t);
            Glow(center, 1.55f, Ink, env * 0.36f);

            // Silky pale soul strands converging into the reassembling mask.
            for (int i = 0; i < 8; i++) {
                float baseAngle = i * (PI / 4f) + 0.22f * Sin(i * 2.7f);
                var color = i % 2 == 0 ? Pearl : Blue;
                for (int j = 0; j <= 14; j++) {
                    float u = j / 14f;
                    float f = Clamp01(t * 1.28f - u * 0.26f);
                    float a = baseAngle + 1.45f * f;
                    var d = Dir(a);
                    var p = center + d * ((1f - f * f) * (1.75f + 0.35f * Sin(i * 3f)));
                    var normal = new Vector3(-d.y, d.x, 0f);
                    RibbonPoint(_light, p, normal * (0.055f * (1f - u) * (0.5f + 0.5f * f)),
                        color, (1f - u) * Sin(PI * f) * 0.72f, u, j);
                }
            }

            Halo(center, 1.65f * (1f - t * 0.75f), Blue, t * (1f - 0.35f * t) * 0.55f, 1f, t * 1.2f);
            Glow(center, 1.15f * t, Blue, t * t * 0.55f);
            Glow(center, 0.58f * t, Pearl, t * t * 0.9f);
        } else if (rising || time <= 0.7f) {
            float t = Clamp01((time - (rising ? 0.58f : 0f)) / (rising ? 0.67f : 0.69f));
            float k = 1f - t;
            var origin = rising ? center : new Vector3(0f, 0.25f, 0f);

            if (rising) {
                Impact(origin, t, 2.35f, Blue);
                Glow(origin, 2.6f, Pearl, k * k * 0.55f);
                Streak(origin + Vector3.down * 0.25f, PI * 0.5f, k * 4.2f, 0.24f * k, Pearl, k * 0.78f);
            } else {
                // Downing shatter: crisp Void ink burst + brief white shell crack gleam.
                Glow(origin, 1.95f * (0.75f + 0.35f * t), Ink, k * 0.62f);
                Glow(origin, 0.92f, Pearl, k * k * 0.78f);
                Halo(origin, 0.35f + 1.15f * (1f - k * k), Pearl, k * k * 0.65f);
                for (int i = 0; i < 8; i++) {
                    float a = i * (PI / 4f) + 0.3f * Sin(i * 3.7f);
                    Streak(origin + Dir(a) * 0.12f, a, (1.35f + 0.45f * Sin(i * 2.1f)) * k, 0.11f * k, Ink, k * 0.78f);
                }
            }

            // Restrained drifting droplets (Void ink on shatter, pale Soul motes on revive).
            for (int i = 0; i < 18; i++) {
                float angle = i * 2.39996f;
                var d = Dir(angle);
                float spread = (1f - k * k) * (1.25f + 0.55f * Sin(i * 1.9f)) * (rising ? 1.35f : 0.95f);
                var pos = origin + d * spread;
                pos.y += rising ? 1.35f * t * t : 1.35f * t - 2.15f * t * t;
                if (pos.y < -0.95f) continue;

                bool bright = rising || i % 4 == 0;
                var color = bright ? Pearl : Ink;
                float r = k * (0.095f + 0.045f * Cos(i * 2.3f));
                Glow(pos, r, color, k * (bright ? 0.82f : 0.72f));
                Streak(pos, angle + PI, k * 0.34f, k * 0.036f, color, k * 0.55f);
            }
        }

        // Diegetic Soul pips arched above the downed mask (1 pip for awakening, up to 6 proportional pips for real HP).
        if (!rising && maxHits > 0 && remaining > 0) {
            float fadeIn = SmoothStep(0f, 1f, time * 2.5f);
            int pipCount = maxHits == 1 ? 1 : Min(maxHits, 6);
            float ratio = Clamp01(1f - remaining / (float)maxHits);
            int filled = Clamp(FloorToInt(ratio * pipCount + 0.001f), 0, pipCount);
            float spread = Min(2.0f, 0.30f * (pipCount - 1));
            var basePos = center + new Vector3(0f, 1.18f, 0f);
            for (int i = 0; i < pipCount; i++) {
                float u = pipCount == 1 ? 0f : (i / (float)(pipCount - 1)) * 2f - 1f;
                float x = u * (spread * 0.5f);
                float y = (1f - u * u) * 0.22f + 0.03f * Sin(clock * 3.4f + i * 0.7f);
                var pip = basePos + new Vector3(x, y, 0f);
                bool completed = i < filled;
                if (completed) {
                    // Struck pips glow brightly with Soul light, filling up toward revival.
                    float pulse = 0.88f + 0.12f * Sin(clock * 5f + i);
                    Glow(pip, 0.22f, Ink, 0.45f * fadeIn);
                    Glow(pip, 0.20f * pulse, Blue, 0.55f * fadeIn);
                    Glow(pip, 0.11f * pulse, Pearl, 0.95f * fadeIn);
                } else {
                    // Remaining HP appears as delicate dim hollow rings waiting to be filled.
                    Glow(pip, 0.18f, Ink, 0.42f * fadeIn);
                    Halo(pip, 0.115f, Pearl, 0.42f * fadeIn);
                }
            }
        }
        Submit();
    }
}
