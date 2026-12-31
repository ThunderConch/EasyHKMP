using UnityEngine;
using static UnityEngine.Mathf;

namespace EasyHKMP.HybridCoop.Core;

internal sealed partial class SoulFlare {
    private static readonly Rect Solid = new(0.25f, 0.25f, 0, 0);
    private SpriteRenderer[] _jarIcons;
    private bool _jarIconsInitialized;

    private void DrawCracks(Vector3 foot, float tilt, int cracks, float clock, TrialOfRivals.BrawlBossKind bossKind) {
        Vector3 P(float x, float y) => foot + new Vector3(x + y * tilt, y, 0) * 1.36f;
        void Line(float x, float y, float u, float v, float w, Color c) {
            var a = P(x, y);
            var b = P(u, v);
            var side = new Vector3(a.y - b.y, b.x - a.x, 0).normalized * w;
            AddQuad(_ink, a - side, b - side, b + side, a + side, Solid, c, 1f);
        }
        void GlowLine(float x, float y, float u, float v, float w, Color c, float aVal) {
            var a = P(x, y);
            var b = P(u, v);
            var d = b - a;
            float len = d.magnitude;
            if (len > 0.01f) Streak(a, Atan2(d.y, d.x), len, w, c, aVal);
        }
        var heart = P(0, 0.76f + 0.065f * Sin(clock * 4f));
        Color soulTint = bossKind == TrialOfRivals.BrawlBossKind.Grimm ? Ember : Blue;
        Glow(heart, 0.66f + cracks * 0.12f, soulTint, 0.34f + cracks * 0.14f);
        void Split(float x, float y, float u, float v, float glowBoost) {
            Line(x, y, u, v, 0.088f, Ink);
            Line(x, y, u, v, 0.044f, Pearl);
            GlowLine(x, y, u, v, 0.072f, Pearl, glowBoost);
        }
        if (cracks >= 1) {
            Split(0.62f, 1.09f, 0.22f, 0.88f, 0.68f);
            Split(0.22f, 0.88f, 0.35f, 0.67f, 0.68f);
            Split(0.35f, 0.67f, 0.02f, 0.56f, 0.72f);
            Glow(P(0.24f, 0.84f), 0.30f, Pearl, 0.45f);
        }
        if (cracks >= 2) {
            Split(-0.66f, 0.35f, -0.26f, 0.58f, 0.82f);
            Split(-0.26f, 0.58f, -0.28f, 0.34f, 0.82f);
            Split(-0.28f, 0.34f, 0.02f, 0.56f, 0.86f);
            Split(0.02f, 0.56f, 0.20f, 0.10f, 0.82f);
            Halo(heart, 0.62f + 0.06f * Sin(clock * 8f), Pearl, 0.52f);
        }
        if (cracks >= 3) {
            Split(0.22f, 0.88f, -0.20f, 1.02f, 0.96f);
            Split(-0.20f, 1.02f, -0.30f, 1.38f, 0.96f);
            Split(-0.26f, 0.58f, -0.56f, 0.92f, 0.92f);
            float beat = 0.5f + 0.5f * Cos(clock * 15f);
            Glow(heart, 1.48f, bossKind == TrialOfRivals.BrawlBossKind.Grimm ? Ember : Blue, 0.34f + 0.42f * beat);
            Glow(heart, 0.72f + 0.18f * beat, Pearl, 0.65f + 0.30f * beat);
            // Unmistakable pure-white pulsing ring right before the 4th winning strike (readable in small windows).
            Halo(heart, 0.92f + 0.36f * beat, Pearl, 0.78f + 0.22f * beat);
            Halo(heart, 1.28f - 0.22f * beat, soulTint, 0.48f + 0.32f * beat);
            for (int i = 0; i < 8; i++) {
                float a = i * PI / 4f + 0.18f + clock * 0.55f;
                Streak(heart + Dir(a) * 0.68f, a, 0.42f + beat * 0.34f, 0.070f, Pearl, 0.76f + 0.24f * beat);
            }
        }
    }

    internal void DrawBossJar(Vector3 pos, float clock, int cracks, float hitFlash, float wobble,
        bool hasGlass = true, TrialOfRivals.BrawlBossKind bossKind = TrialOfRivals.BrawlBossKind.Hornet, bool hasBossSprite = true) {
        BeginFrame();
        Color tint = bossKind == TrialOfRivals.BrawlBossKind.Grimm ? Ember : Blue;
        var center = pos + new Vector3(Sin(clock * 3.8f) * 0.04f + wobble * 0.16f, 1.04f, 0f);
        if (hasGlass) {
            // Subtle contact shadow strictly beneath the bottle base (never painting black over the glass body).
            Glow(pos + Vector3.down * 0.08f, 0.82f, Ink, 0.45f, 0.12f);
        } else {
            // Procedural glass bottle fallback when Collector preload is unavailable.
            float sway = Sin(clock * 3.8f) * 0.04f + wobble * 0.16f;
            var bodyCenter = pos + new Vector3(sway, 0.82f, 0f);
            Glow(pos + Vector3.up * 0.05f, 0.95f, Ink, 0.48f, 0.30f);
            Glow(bodyCenter, 0.72f, Ink, 0.56f, 1.25f);
            Halo(bodyCenter, 0.58f, tint, 0.62f + cracks * 0.12f, 1.28f, sway * 0.5f);
        }
        if (!hasBossSprite) {
            float soulPulse = 0.85f + 0.15f * Sin(clock * (4.5f + cracks * 2.2f));
            Glow(center, (0.44f + cracks * 0.08f) * soulPulse, tint, 0.62f + cracks * 0.12f);
            Glow(center, (0.22f + cracks * 0.05f) * soulPulse, Pearl, 0.94f);
            if (bossKind == TrialOfRivals.BrawlBossKind.Grimm) {
                // Twin flame horns silhouette for Grimm.
                Streak(center + new Vector3(-0.14f, 0.05f, 0f), 1.92f, 0.42f, 0.065f, Ember, 0.92f);
                Streak(center + new Vector3(0.14f, 0.05f, 0f), 1.22f, 0.42f, 0.065f, Ember, 0.92f);
            } else if (bossKind == TrialOfRivals.BrawlBossKind.FalseKnight) {
                // Heavy broad armor dome + mace crest for False Knight.
                Halo(center, 0.36f * soulPulse, Pearl, 0.72f, 0.82f);
                Streak(center + new Vector3(-0.34f, -0.05f, 0f), 0f, 0.68f, 0.085f, Blue, 0.85f);
            } else {
                // Twin curved Hornet mask horns.
                Streak(center + new Vector3(-0.10f, 0.04f, 0f), 1.80f, 0.40f, 0.052f, Pearl, 0.90f);
                Streak(center + new Vector3(0.10f, 0.04f, 0f), 1.34f, 0.40f, 0.052f, Pearl, 0.90f);
            }
        }
        DrawCracks(pos, wobble * 0.10f, cracks, clock, bossKind);
        if (hitFlash > 0.01f) Halo(pos + Vector3.up * 0.92f, 1.55f - hitFlash * 0.68f, Pearl, hitFlash);
        Submit();
    }

    internal void DrawGlassBurst(float t, Vector3 target) {
        BeginFrame();
        Vector3 center = Vector3.up*0.78f;
        for(int i=0;i<12;i++) {
            float u=Clamp01(t*1.45f-i*0.031f);
            var p=Vector3.Lerp(center,target,u*u)+Vector3.up*(Sin(u*PI)*1.8f);
            Glow(p,0.42f-i*0.023f,i==0?Pearl:Blue,(1f-u)*0.82f);
        }
        Submit();
    }

    // Diegetic Boss Armor fracture aura + 0.7s concentric Roar shockwave rings.
    // (No armor bar: 60~25% Soul smoke, <25% white fracture rays.)
    internal void DrawBossArmorOverlay(Vector3 pos, float clock, float armorRatio, float hitFlash, float roarElapsed) {
        BeginFrame();
        if (roarElapsed >= 0f && roarElapsed <= 0.75f) {
            // 4 rapidly expanding concentric Roar shockwave rings (vanilla Boss Roar feel).
            for (int r = 0; r < 4; r++) {
                float age = roarElapsed - r * 0.14f;
                if (age < 0f || age > 0.42f) continue;
                float u = Clamp01(age / 0.42f);
                float radius = Lerp(0.65f, 8.6f, 1f - (1f - u) * (1f - u));
                float alpha = (1f - u) * (r % 2 == 0 ? 0.85f : 0.62f);
                Halo(pos, radius, r % 2 == 0 ? Pearl : Blue, alpha);
            }
            Glow(pos, 1.85f, Pearl, 0.32f * (1f - Clamp01(roarElapsed / 0.7f)));
        }

        if (armorRatio < 0.60f && armorRatio > 0f) {
            bool critical = armorRatio < 0.25f;
            float severity = Clamp01((0.60f - armorRatio) / 0.60f);
            int rays = critical ? 8 : 4;
            for (int i = 0; i < rays; i++) {
                float a = i * (2f * PI / rays) + clock * (critical ? 1.4f : 0.6f);
                float len = (critical ? 1.15f : 0.65f) * (0.75f + 0.25f * Sin(clock * 9f + i));
                Streak(pos + Dir(a) * 0.25f, a, len, critical ? 0.052f : 0.032f,
                    critical ? Pearl : Blue, (0.35f + 0.55f * severity));
            }
            if (critical) {
                float pulse = 0.7f + 0.3f * Sin(clock * 12f);
                Halo(pos, 1.05f * pulse, Pearl, 0.55f * pulse);
            }
        }

        if (hitFlash > 0.02f) {
            Glow(pos, 1.25f, Pearl, hitFlash * 0.62f);
            Halo(pos, 0.5f + (1f - hitFlash) * 1.05f, Pearl, hitFlash * 0.75f);
        }
        Submit();
    }

    // Diegetic body-damage aura for the opponent Knight (replaces opponent 9-mask HUD):
    // - 5~9 masks: clean (nothing rendered)
    // - 3~4 masks: faint porcelain/Soul mist wisps
    // - 1~2 masks: pitch-black Void particles + faint white Soul fracture rays
    internal void DrawKnightDamageAura(Vector3 pos, float clock, int masksLeft) {
        BeginFrame();
        if (masksLeft is >= 3 and <= 4) {
            for (int i = 0; i < 4; i++) {
                float age = Repeat(clock * 0.85f + i * 0.27f, 1f);
                var p = pos + new Vector3(Sin(clock * 2.4f + i * 1.7f) * 0.35f, -0.15f + age * 1.25f, 0f);
                Glow(p, 0.22f * (1f - 0.3f * age), Blue, Sin(age * PI) * 0.34f);
            }
        } else if (masksLeft is >= 1 and <= 2) {
            // Pitch-black Void particles leaking from the cracked shell.
            for (int i = 0; i < 7; i++) {
                float age = Repeat(clock * 1.25f + i * 0.19f, 1f);
                float ang = i * 1.85f + clock * 0.9f;
                var p = pos + new Vector3(Cos(ang) * (0.25f + age * 0.55f), -0.1f + age * 1.45f, 0f);
                Glow(p, 0.26f * (1f - 0.35f * age), Ink, Sin(age * PI) * 0.72f);
            }
            // Faint white Soul fracture rays.
            for (int i = 0; i < 5; i++) {
                float a = i * (2f * PI / 5f) + clock * 0.85f;
                float pulse = 0.65f + 0.35f * Sin(clock * 11f + i);
                Streak(pos + Dir(a) * 0.18f, a, 0.72f * pulse, 0.036f, Pearl, 0.58f * pulse);
            }
        }
        Submit();
    }

    // Hornet's gleaming needle blade + taut trailing white silk thread back toward Hornet.
    internal void DrawHornetNeedle(Vector3 pos, Vector3 threadEndLocal, float facing, float clock) {
        BeginFrame();
        float dirAngle = facing >= 0f ? 0f : PI;
        // Taut silk line connecting needle eye back to Hornet's hand.
        Vector3 toOrigin = threadEndLocal - pos;
        float threadLen = toOrigin.magnitude;
        if (threadLen > 0.1f) {
            float threadAng = Atan2(toOrigin.y, toOrigin.x);
            Streak(pos, threadAng, threadLen, 0.022f, Pearl, 0.68f);
            Streak(pos, threadAng, threadLen, 0.048f, Blue, 0.25f);
        }

        // Sleek silver-white needle blade with dark ink backing for crisp contrast.
        var tail = pos - new Vector3(facing * 0.95f, 0f, 0f);
        Streak(tail, dirAngle, 1.95f, 0.11f, Ink, 0.72f);
        Streak(tail, dirAngle, 1.85f, 0.068f, Pearl, 0.96f);
        Glow(pos + new Vector3(facing * 0.75f, 0f, 0f), 0.35f + 0.06f * Sin(clock * 22f), Pearl, 0.82f);
        Halo(tail, 0.16f, Pearl, 0.85f); // Needle eye ring
        Submit();
    }

    // Hornet's Gossamer Storm (air Spell): swirling silver-white silk thread sphere.
    internal void DrawGossamerStorm(Vector3 pos, float clock) {
        BeginFrame();
        float pulse = 0.88f + 0.12f * Sin(clock * 28f);
        Glow(pos, 2.85f * pulse, Ink, 0.26f);
        Halo(pos, 2.75f * pulse, Pearl, 0.88f);
        Halo(pos, 2.15f * pulse, Blue, 0.62f, 1.04f, clock * 3.2f);
        Halo(pos, 1.45f * pulse, Pearl, 0.75f, 0.94f, -clock * 4.5f);

        // Crisscrossing whipping gossamer silk strands across the sphere.
        for (int i = 0; i < 10; i++) {
            float a = i * (PI / 5f) + clock * (i % 2 == 0 ? 5.2f : -4.4f);
            var start = pos + Dir(a + PI) * 2.55f;
            Streak(start, a, 5.10f * pulse, i % 2 == 0 ? 0.042f : 0.026f,
                i % 3 == 0 ? Blue : Pearl, 0.82f);
        }
        Glow(pos, 0.95f, Pearl, 0.52f);
        Submit();
    }

    // Local 1.5s Groggy fracture aura after Boss Armor breaks.
    internal void DrawGroggyAura(Vector3 pos, float clock) {
        BeginFrame();
        float pulse = 0.7f + 0.3f * Sin(clock * 14f);
        Glow(pos, 1.15f, Ink, 0.45f);
        for (int i = 0; i < 6; i++) {
            float a = i * (PI / 3f) + clock * 1.1f;
            Streak(pos + Dir(a) * 0.2f, a, 0.95f * pulse, 0.04f, Pearl, 0.72f * pulse);
        }
        Submit();
    }

    // Hall-of-Gods style Rule Stone Tablet + Iron Nail Lever:
    // - isStocks == true:  3 or 5 luminous Soul diamonds (◆◆◆ ↔ ◆◆◆◆◆)
    // - isStocks == false: 1, 2, or 3 Boss Soul Jar silhouettes (dims when all bosses are OFF)
    internal void DrawRuleTablet(Vector3 pos, float clock, bool isStocks, int value, bool dimmed,
        float leverAngleDeg, float hitFlash) {
        BeginFrame();
        float pulse = 0.85f + 0.15f * Sin(clock * 2.8f);
        var tabletCenter = pos + new Vector3(0f, 1.45f, 0f);
        float alpha = dimmed ? 0.24f : 0.92f;

        // Carved dark stone monolith backing + soft Soul border.
        Glow(pos + Vector3.up * 0.08f, 1.25f, Ink, 0.46f, 0.30f);
        Glow(tabletCenter, 1.05f, Ink, 0.78f, 1.22f);
        Halo(tabletCenter, 0.92f, Blue, (dimmed ? 0.14f : 0.42f) * pulse, 1.25f);

        if (isStocks) {
            int count = value >= 5 ? 5 : 3;
            float span = count == 5 ? 1.12f : 0.74f;
            for (int i = 0; i < count; i++) {
                float u = count > 1 ? (i / (float)(count - 1) - 0.5f) : 0f;
                var dPos = tabletCenter + new Vector3(u * span, 0.06f, 0f);
                Glow(dPos, 0.24f, Blue, 0.48f * pulse);
                Glow(dPos, 0.13f, Pearl, 0.95f);
                Streak(dPos + Vector3.down * 0.14f, PI * 0.5f, 0.28f, 0.065f, Pearl, 0.92f);
            }
        } else {
            int jars = Clamp(value, 1, 3);
            if (!_jarIconsInitialized) {
                _jarIconsInitialized = true;
                _jarIcons = new SpriteRenderer[3];
                // Place icons at _light.sortingOrder - 1 (refBody + 5), strictly IN FRONT of the dark stone slab (_ink, refBody + 4).
                for (int i = 0; i < _jarIcons.Length; i++) {
                    _jarIcons[i] = TrialOfRivals.CollectorGlass.Make(_light.Renderer, 0.14f, orderOffset: -1);
                }
            }
            for (int i = 0; i < _jarIcons.Length; i++) {
                if (_jarIcons[i]) _jarIcons[i].enabled = i < jars;
            }
            float span = jars == 1 ? 0f : (jars == 2 ? 0.48f : 0.84f);
            for (int i = 0; i < jars; i++) {
                float u = jars > 1 ? (i / (float)(jars - 1) - 0.5f) : 0f;
                var jPos = tabletCenter + new Vector3(u * span, 0.04f, 0f);
                var icon = _jarIcons[i];
                if (icon) {
                    icon.transform.localPosition = jPos;
                    icon.color = dimmed ? new Color(0.55f, 0.62f, 0.72f, alpha) : new Color(1f, 1f, 1f, alpha);
                } else {
                    // Procedural fallback when Collector preload is unavailable.
                    Halo(jPos, 0.22f, dimmed ? Ink : Blue, alpha * 0.72f, 1.28f);
                    Glow(jPos, 0.14f, dimmed ? Blue : Pearl, alpha * 0.88f * pulse);
                }
            }
        }

        DrawIronLever(pos + new Vector3(0f, 0.36f, 0f), leverAngleDeg, hitFlash, !dimmed);
        Submit();
    }

    // Hall-of-Gods style Boss Pool Tablet + bottom lantern + Iron Nail Lever.
    internal void DrawBossTablet(Vector3 pos, float clock, bool enabled, float leverAngleDeg,
        float hitFlash, bool drawFallbackCrest) {
        BeginFrame();
        float pulse = 0.86f + 0.14f * Sin(clock * 3.1f);
        var tabletCenter = pos + new Vector3(0f, 1.55f, 0f);
        var lanternPos = pos + new Vector3(0f, 0.78f, 0f);

        Glow(pos + Vector3.up * 0.08f, 1.15f, Ink, 0.48f, 0.28f);
        Glow(tabletCenter, 1.02f, Ink, 0.82f, 1.32f);
        Halo(tabletCenter, 0.90f, enabled ? Pearl : Blue, enabled ? 0.52f * pulse : 0.14f, 1.34f);

        if (drawFallbackCrest) {
            Glow(tabletCenter, enabled ? 0.46f * pulse : 0.28f, enabled ? Blue : Ink, enabled ? 0.58f : 0.32f);
            Glow(tabletCenter, enabled ? 0.22f : 0.14f, Pearl, enabled ? 0.92f : 0.20f);
            for (int i = 0; i < 4; i++) {
                Streak(tabletCenter, i * PI * 0.5f, enabled ? 0.42f : 0.24f, 0.036f,
                    Pearl, enabled ? 0.82f : 0.18f);
            }
        }

        // Bottom Soul lantern (lit when ON, dark when OFF).
        Glow(lanternPos, enabled ? 0.34f * pulse : 0.18f, enabled ? Blue : Ink, enabled ? 0.65f : 0.45f);
        Glow(lanternPos, 0.12f, Pearl, enabled ? 0.95f : 0.16f);

        DrawIronLever(pos + new Vector3(0f, 0.28f, 0f), leverAngleDeg, hitFlash, enabled);
        Submit();
    }

    // Rotating Stone Dial page lever (◀ / ▶) shown only when > 6 bosses are registered.
    internal void DrawDialPageLever(Vector3 pos, float clock, bool isNext, float hitFlash) {
        BeginFrame();
        float dir = isNext ? 1f : -1f;
        var arrowPos = pos + new Vector3(0f, 1.35f, 0f);
        Glow(arrowPos, 0.62f, Ink, 0.65f);
        Halo(arrowPos, 0.54f, Blue, 0.48f);
        // Pointed chevron (◀ or ▶).
        var tip = arrowPos + new Vector3(dir * 0.24f, 0f, 0f);
        Streak(tip, isNext ? 2.45f : 0.69f, 0.42f, 0.055f, Pearl, 0.92f);
        Streak(tip, isNext ? -2.45f : -0.69f, 0.42f, 0.055f, Pearl, 0.92f);

        DrawIronLever(pos + new Vector3(0f, 0.35f, 0f), isNext ? 24f : -24f, hitFlash, true);
        Submit();
    }

    // Stone bead page indicator (● ○ ○) below the Boss Pool dial.
    internal void DrawDialDots(Vector3 pos, float clock, int pageCount, int currentPage, uint pageHasEnabledMask) {
        BeginFrame();
        if (pageCount <= 1) {
            Submit();
            return;
        }
        float spacing = 0.48f;
        float startX = -(pageCount - 1) * spacing * 0.5f;
        for (int p = 0; p < pageCount; p++) {
            bool active = p == currentPage;
            bool hasOn = (pageHasEnabledMask & (1u << p)) != 0u;
            var dot = pos + new Vector3(startX + p * spacing, 0f, 0f);
            float r = active ? 0.16f : 0.11f;
            Glow(dot, r * 2.1f, Ink, 0.55f);
            if (active) Halo(dot, r * 1.65f, Pearl, 0.90f);
            Glow(dot, r, hasOn ? Pearl : Blue, hasOn ? (active ? 0.96f : 0.62f) : 0.20f);
        }
        Submit();
    }

    // Right-side Ready Statue: two Soul flames (left = local ready, right = partner ready).
    internal void DrawReadyStatue(Vector3 pos, float clock, bool localReady, bool remoteReady, float hitFlash) {
        BeginFrame();
        float pulse = 0.85f + 0.15f * Sin(clock * 3.6f);
        var statueCenter = pos + new Vector3(0f, 1.55f, 0f);

        Glow(pos + Vector3.up * 0.1f, 1.45f, Ink, 0.52f, 0.32f);
        Streak(pos, PI * 0.5f, 2.25f, 0.26f, Ink, 0.84f);
        Halo(statueCenter, 1.05f, (localReady && remoteReady) ? Pearl : Blue,
            (localReady || remoteReady ? 0.62f : 0.28f) * pulse, 1.15f);

        // Two twin rival flames atop the statue (left: local, right: opponent).
        var leftFlame = statueCenter + new Vector3(-0.42f, 0.35f, 0f);
        var rightFlame = statueCenter + new Vector3(0.42f, 0.35f, 0f);
        Glow(leftFlame, localReady ? 0.42f * pulse : 0.20f, localReady ? Blue : Ink, localReady ? 0.72f : 0.35f);
        Glow(leftFlame, localReady ? 0.20f : 0.09f, Pearl, localReady ? 0.96f : 0.22f);
        Glow(rightFlame, remoteReady ? 0.42f * pulse : 0.20f, remoteReady ? Blue : Ink, remoteReady ? 0.72f : 0.35f);
        Glow(rightFlame, remoteReady ? 0.20f : 0.09f, Pearl, remoteReady ? 0.96f : 0.22f);

        DrawIronLever(pos + new Vector3(0f, 0.32f, 0f), localReady ? 30f : -30f, hitFlash, localReady);
        Submit();
    }

    // Hall-of-Gods style temporary Prep Bench for swapping charms (including Overcharming).
    internal void DrawPrepBench(Vector3 pos, float clock, bool seated, bool nearby) {
        BeginFrame();
        float pulse = 0.84f + 0.16f * Sin(clock * (seated ? 4.2f : 2.6f));
        Glow(pos + Vector3.up * 0.08f, 1.55f, Ink, 0.50f, 0.28f);

        // Wrought-iron bench seat & backrest.
        Streak(pos + new Vector3(-0.78f, 0.56f, 0f), 0f, 1.56f, 0.10f, Ink, 0.90f);
        Streak(pos + new Vector3(-0.74f, 0.58f, 0f), 0f, 1.48f, 0.042f, Pearl, seated ? 0.92f : (nearby ? 0.72f : 0.44f));
        Streak(pos + new Vector3(-0.68f, 1.02f, 0f), 0f, 1.36f, 0.08f, Ink, 0.85f);
        Streak(pos + new Vector3(-0.65f, 0.06f, 0f), PI * 0.5f, 0.98f, 0.06f, Ink, 0.88f);
        Streak(pos + new Vector3(0.65f, 0.06f, 0f), PI * 0.5f, 0.98f, 0.06f, Ink, 0.88f);

        if (seated || nearby) {
            var glowPos = pos + Vector3.up * 0.95f;
            Glow(glowPos, (seated ? 0.95f : 0.65f) * pulse, Blue, seated ? 0.46f : 0.28f);
            Halo(glowPos, (seated ? 0.72f : 0.50f) * pulse, Pearl, seated ? 0.65f : 0.36f, 0.55f);
        }
        Submit();
    }

    // Far-right Exit Tablet + Iron Nail Lever to leave the rematch loop and return to the origin scene.
    internal void DrawExitTablet(Vector3 pos, float clock, float leverAngleDeg, float hitFlash) {
        BeginFrame();
        float pulse = 0.85f + 0.15f * Sin(clock * 2.4f);
        var arch = pos + new Vector3(0f, 1.48f, 0f);
        Glow(pos + Vector3.up * 0.08f, 1.15f, Ink, 0.48f, 0.28f);
        Glow(arch, 0.92f, Ink, 0.78f, 1.30f);
        Halo(arch, 0.76f, Blue, 0.44f * pulse, 1.35f);
        // Outward exit chevron pointing right (matching its safe right-side arena placement).
        var tip = arch + new Vector3(0.26f, 0f, 0f);
        Streak(tip, PI - 0.65f, 0.40f, 0.048f, Pearl, 0.88f);
        Streak(tip, -(PI - 0.65f), 0.40f, 0.048f, Pearl, 0.88f);
        DrawIronLever(pos + new Vector3(0f, 0.32f, 0f), leverAngleDeg, hitFlash, true);
        Submit();
    }

    private void DrawIronLever(Vector3 pivot, float angleDeg, float hitFlash, bool lit) {
        // Base iron mount
        Glow(pivot, 0.28f, Ink, 0.85f, 0.65f);
        float rad = (90f - angleDeg) * Deg2Rad;
        Streak(pivot, rad, 0.62f, 0.068f, Ink, 0.90f);
        Streak(pivot, rad, 0.58f, 0.036f, lit ? Pearl : Blue, lit ? 0.88f : 0.42f);
        var knob = pivot + Dir(rad) * 0.58f;
        Glow(knob, 0.12f, Pearl, lit ? 0.92f : 0.45f);

        if (hitFlash > 0.02f) {
            Glow(pivot + Vector3.up * 0.45f, 1.15f, Pearl, hitFlash * 0.72f);
            Halo(pivot + Vector3.up * 0.45f, 0.45f + (1f - hitFlash) * 0.95f, Pearl, hitFlash * 0.82f);
        }
    }

    // 4th Soul Signpost in Room_Colosseum_01 ("Trial of Rivals").
    internal void DrawTrialSignpost(Vector3 pos, float clock, bool nearby) {
        BeginFrame();
        float pulse = 0.5f + 0.5f * Sin(clock * (nearby ? 4.2f : 2.4f));
        var crest = pos + Vector3.up * 1.35f;

        Glow(pos + Vector3.up * 0.1f, 1.4f, Ink, 0.36f, 0.35f);
        Halo(pos + Vector3.up * 0.08f, nearby ? 1.05f : 0.82f, Blue, (nearby ? 0.55f : 0.32f) + 0.15f * pulse, 0.26f, clock * 0.4f);

        // Tall Soul monolith silhouette + glowing rival diamond emblem.
        Streak(pos, PI * 0.5f, 1.85f, 0.22f, Ink, 0.78f);
        Glow(crest, (nearby ? 0.62f : 0.44f) * (0.88f + 0.12f * pulse), Blue, nearby ? 0.65f : 0.42f);
        Glow(crest, nearby ? 0.28f : 0.20f, Pearl, 0.92f);
        for (int i = 0; i < 4; i++) {
            Streak(crest, i * PI * 0.5f, (nearby ? 0.48f : 0.32f) * (0.85f + 0.15f * pulse), 0.045f, Pearl, 0.85f);
        }
        Submit();
    }

    // ---- Phase 2 Prep Room: Series Rule Tablet, Victory Pillars, Award Ribbon, Champion Halo, Skin Mirror ----

    // Series Rule Tablet: ∞ (free rematch) -> ○ ○ (First-to-2) -> ○ ○ ○ (First-to-3)
    internal void DrawSeriesTablet(Vector3 pos, float clock, byte winsTarget, float leverAngleDeg, float hitFlash) {
        BeginFrame();
        float pulse = 0.86f + 0.14f * Sin(clock * 2.9f);
        var center = pos + new Vector3(0f, 1.45f, 0f);
        Glow(pos + Vector3.up * 0.08f, 1.18f, Ink, 0.46f, 0.30f);
        Glow(center, 1.02f, Ink, 0.80f, 1.22f);
        Halo(center, 0.88f, Blue, 0.42f * pulse, 1.25f);

        if (winsTarget == 0) {
            // Intertwined Soul infinity loop (∞)
            var left = center + new Vector3(-0.21f, 0.05f, 0f);
            var right = center + new Vector3(0.21f, 0.05f, 0f);
            Halo(left, 0.22f, Pearl, 0.92f * pulse);
            Halo(right, 0.22f, Pearl, 0.92f * pulse);
            Glow(center + new Vector3(0f, 0.05f, 0f), 0.20f, Blue, 0.52f * pulse);
        } else {
            int count = winsTarget >= 3 ? 3 : 2;
            float span = count == 3 ? 0.72f : 0.46f;
            for (int i = 0; i < count; i++) {
                float u = count > 1 ? (i / (float)(count - 1) - 0.5f) : 0f;
                var orb = center + new Vector3(u * span, 0.05f, 0f);
                Glow(orb, 0.22f, Ink, 0.72f);
                Halo(orb, 0.18f, Pearl, 0.94f * pulse);
                Glow(orb, 0.09f, Blue, 0.58f * pulse);
            }
        }
        DrawIronLever(pos + new Vector3(0f, 0.36f, 0f), leverAngleDeg, hitFlash, true);
        Submit();
    }

    // Pantheon-style Filling Soul Vessel Victory Pillar (left = Host, right = Guest).
    // Hidden when winsTarget == 0.
    internal void DrawVictoryPillar(Vector3 pos, float clock, byte winsTarget, int litWins,
        bool matchPoint, bool champion, bool isHost) {
        BeginFrame();
        if (winsTarget == 0) {
            Submit();
            return;
        }
        int total = Clamp((int)winsTarget, 2, 3);
        float pulse = 0.84f + 0.16f * Sin(clock * (champion ? 5.8f : 3.2f));
        float pillarH = total == 3 ? 4.25f : 3.45f;

        // Carved dark stone monolith column.
        Glow(pos + Vector3.up * 0.08f, 1.35f, Ink, 0.55f, 0.28f);
        Streak(pos, PI * 0.5f, pillarH, 0.44f, Ink, 0.88f);
        Streak(pos + Vector3.up * 0.12f, PI * 0.5f, pillarH - 0.2f, 0.12f,
            champion ? Pearl : Blue, champion ? 0.62f * pulse : 0.20f);

        // Connected Soul beam between lit orbs when champion completes the set.
        if (champion) {
            Streak(pos + Vector3.up * 1.15f, PI * 0.5f, pillarH + 2.4f, 0.28f, Blue, 0.52f * pulse);
            Streak(pos + Vector3.up * 1.15f, PI * 0.5f, pillarH + 2.8f, 0.12f, Pearl, 0.90f * pulse);
            var crown = pos + Vector3.up * (pillarH + 0.45f);
            Glow(crown, 1.35f * pulse, Blue, 0.62f);
            Glow(crown, 0.65f * pulse, Pearl, 0.94f);
            Halo(crown, 0.95f + 0.25f * pulse, Pearl, 0.75f);
        }

        for (int i = 0; i < total; i++) {
            var socket = pos + Vector3.up * (1.20f + i * 1.05f);
            bool lit = i < litWins;
            bool isMatchPointSocket = !lit && matchPoint && i == total - 1;

            // Stone socket bezel
            Glow(socket, 0.46f, Ink, 0.88f);
            Halo(socket, 0.34f, lit ? Pearl : Blue, lit ? 0.92f : (isMatchPointSocket ? 0.68f : 0.36f));

            if (lit) {
                Glow(socket, 0.48f * pulse, Blue, 0.62f);
                Glow(socket, 0.24f * pulse, Pearl, 0.98f);
                if (champion) {
                    Halo(socket, 0.54f * pulse, Pearl, 0.82f);
                }
            } else if (isMatchPointSocket) {
                // Match point: top empty socket breathes with luminous white Soul invitation.
                float mpBeat = 0.5f + 0.5f * Sin(clock * 6.5f);
                Halo(socket, 0.38f + 0.22f * mpBeat, Pearl, 0.55f + 0.40f * mpBeat);
                Glow(socket, 0.24f + 0.12f * mpBeat, Pearl, 0.28f + 0.36f * mpBeat);
            }
        }
        Submit();
    }

    // Pure-white SoulReturn-style silk ribbon arching from the winning knight to their pillar socket.
    internal void DrawSeriesAwardRibbon(Vector3 startLocal, Vector3 endLocal, float t, float clock) {
        BeginFrame();
        float u = Clamp01(t);
        Vector3 mid = (startLocal + endLocal) * 0.5f + Vector3.up * 2.65f;
        Vector3 Bez(float s) {
            float inv = 1f - s;
            return inv * inv * startLocal + 2f * inv * s * mid + s * s * endLocal;
        }
        const int segs = 12;
        float tailStart = Max(0f, u - 0.38f);
        Vector3 prev = Bez(tailStart);
        for (int i = 1; i <= segs; i++) {
            float s = Lerp(tailStart, u, i / (float)segs);
            var cur = Bez(s);
            var d = cur - prev;
            float len = d.magnitude;
            if (len > 0.005f) {
                float fade = i / (float)segs;
                float ang = Atan2(d.y, d.x);
                Streak(prev, ang, len * 1.15f, 0.11f * fade, Blue, 0.55f * fade);
                Streak(prev, ang, len * 1.15f, 0.052f * fade, Pearl, 0.96f * fade);
            }
            prev = cur;
        }
        var head = Bez(u);
        Glow(head, 0.62f, Blue, 0.72f);
        Glow(head, 0.28f, Pearl, 0.98f);
        Halo(head, 0.42f + 0.08f * Sin(clock * 20f), Pearl, 0.84f);
        Submit();
    }

    // Subtle pure-white Champion Crown Halo hovering above the set winner in the Prep Room.
    internal void DrawChampionHalo(Vector3 pos, float clock) {
        BeginFrame();
        float bob = 0.07f * Sin(clock * 3.2f);
        float pulse = 0.84f + 0.16f * Sin(clock * 4.8f);
        var center = pos + new Vector3(0f, 1.42f + bob, 0f);
        Glow(center, 0.58f * pulse, Blue, 0.36f);
        Halo(center, 0.50f * pulse, Pearl, 0.86f, 0.34f);
        Glow(center, 0.18f, Pearl, 0.92f * pulse);
        for (int i = 0; i < 3; i++) {
            float a = PI * 0.5f + (i - 1) * 0.45f;
            Streak(center + Vector3.up * 0.06f, a, (i == 1 ? 0.34f : 0.22f) * pulse, 0.036f, Pearl, 0.78f);
        }
        Submit();
    }

    // Ornate Hall-of-Gods Skin Mirror Statue beside the Prep Bench (press Up to open SkinPicker).
    internal void DrawMirrorStatue(Vector3 pos, float clock, bool nearby, bool open) {
        BeginFrame();
        float pulse = 0.85f + 0.15f * Sin(clock * (open ? 5.2f : (nearby ? 3.8f : 2.2f)));
        var frame = pos + new Vector3(0f, 1.38f, 0f);

        Glow(pos + Vector3.up * 0.08f, 1.15f, Ink, 0.48f, 0.26f);
        // Tall carved dark stone mirror pedestal + silver oval glass.
        Streak(pos, PI * 0.5f, 2.20f, 0.28f, Ink, 0.86f);
        Glow(frame, 0.82f, Ink, 0.82f, 1.42f);
        Halo(frame, 0.68f, (open || nearby) ? Pearl : Blue, (open ? 0.92f : (nearby ? 0.72f : 0.40f)) * pulse, 1.48f);

        // Reflective silver sheen diagonal streaks across the mirror surface.
        float sheen = (open || nearby) ? 0.86f : 0.42f;
        Glow(frame, 0.46f * pulse, Blue, sheen * 0.46f, 1.40f);
        Streak(frame + new Vector3(-0.22f, -0.30f, 0f), 0.92f, 0.72f, 0.044f, Pearl, sheen * pulse);
        Streak(frame + new Vector3(-0.04f, -0.34f, 0f), 0.92f, 0.52f, 0.028f, Pearl, sheen * 0.72f);
        if (nearby || open) {
            Halo(frame, 0.86f * pulse, Blue, 0.42f, 1.45f);
        }
        Submit();
    }

    // ---- Phase 2 Boss VFX (False Knight & Grimm) ----

    internal void DrawFalseKnightShockwave(Vector3 pos, float facing, float clock) {
        BeginFrame();
        float pulse = 0.88f + 0.12f * Sin(clock * 26f);
        Glow(pos + Vector3.up * 0.12f, 1.15f, Ink, 0.56f, 0.36f);
        Glow(pos + Vector3.up * 0.62f, 0.95f * pulse, Blue, 0.68f, 1.25f);
        Glow(pos + Vector3.up * 0.58f, 0.52f * pulse, Pearl, 0.94f, 1.35f);
        Halo(pos + Vector3.up * 0.55f, 0.86f * pulse, Pearl, 0.82f, 1.18f, -facing * 0.25f);
        float backAng = facing >= 0f ? PI : 0f;
        for (int i = 0; i < 4; i++) {
            float y = 0.18f + i * 0.30f;
            Streak(pos + new Vector3(-facing * 0.15f, y, 0f), backAng + (i - 1.5f) * 0.12f,
                1.35f - i * 0.14f, 0.075f, i % 2 == 0 ? Pearl : Blue, 0.85f);
        }
        Submit();
    }

    internal void DrawFallingRock(Vector3 pos, float clock, bool telegraph, float telegraphProgress) {
        BeginFrame();
        if (telegraph) {
            float u = Clamp01(telegraphProgress);
            Glow(pos, 0.48f + 0.35f * u, Ink, 0.42f);
            Streak(pos, -PI * 0.5f, 1.4f + 1.8f * u, 0.048f, Blue, 0.45f + 0.35f * u);
            Halo(pos, 0.42f + 0.24f * u, Pearl, 0.55f * (1f - 0.3f * u));
        } else {
            Glow(pos, 0.72f, Ink, 0.92f);
            Halo(pos, 0.52f, Blue, 0.78f, 0.95f, clock * 7f);
            Glow(pos, 0.26f, Pearl, 0.86f);
            Streak(pos + Vector3.up * 0.25f, PI * 0.5f, 1.15f, 0.085f, Blue, 0.52f);
        }
        Submit();
    }

    internal void DrawMaceSlamArc(Vector3 pos, float facing, float t) {
        BeginFrame();
        float u = Clamp01(t);
        float fade = 1f - u;
        float radius = Lerp(0.8f, 2.7f, u);
        Halo(pos, radius, Pearl, 0.88f * fade, 0.75f);
        Halo(pos, radius * 0.78f, Blue, 0.65f * fade, 0.70f);
        Glow(pos, 1.4f * fade, Pearl, 0.55f * fade);
        for (int i = 0; i < 6; i++) {
            float a = (facing >= 0f ? -0.4f : PI - 1.1f) + i * 0.32f;
            Streak(pos + Dir(a) * (radius * 0.45f), a, 1.15f * fade, 0.07f, Pearl, 0.85f * fade);
        }
        Submit();
    }

    internal void DrawGrimmFirebat(Vector3 pos, float facing, float clock) {
        BeginFrame();
        float flap = Sin(clock * 32f);
        float dir = facing >= 0f ? 0f : PI;
        float back = facing >= 0f ? PI : 0f;
        Glow(pos, 0.66f, Ink, 0.72f);
        Glow(pos, 0.54f, Ember, 0.88f);
        Glow(pos, 0.22f, Pearl, 0.96f);
        // Swept crimson-ink wings + trailing ember tail.
        Streak(pos, back + 0.55f + flap * 0.38f, 0.85f, 0.12f, Ember, 0.92f);
        Streak(pos, back - 0.55f - flap * 0.38f, 0.85f, 0.12f, Ember, 0.92f);
        Streak(pos, back, 1.25f, 0.075f, Ink, 0.72f);
        Streak(pos, dir, 0.42f, 0.055f, Pearl, 0.90f);
        Submit();
    }

    internal void DrawGrimmFlameOrb(Vector3 pos, float clock) {
        BeginFrame();
        float pulse = 0.86f + 0.14f * Sin(clock * 24f);
        Glow(pos, 0.62f * pulse, Ink, 0.65f);
        Glow(pos, 0.52f * pulse, Ember, 0.92f);
        Glow(pos, 0.22f * pulse, Pearl, 0.98f);
        Halo(pos, 0.46f * pulse, Ember, 0.78f);
        Submit();
    }

    internal void DrawFlamePillar(Vector3 pos, float clock, bool erupting, float progress) {
        BeginFrame();
        if (!erupting) {
            // 0.48s ground telegraph warning before eruption.
            float u = Clamp01(progress);
            float beat = 0.5f + 0.5f * Sin(clock * 22f);
            Glow(pos + Vector3.up * 0.1f, 1.25f, Ink, 0.55f, 0.28f);
            Glow(pos + Vector3.up * 0.12f, Lerp(0.55f, 1.35f, u), Ember, 0.48f + 0.42f * u, 0.34f);
            Halo(pos + Vector3.up * 0.12f, Lerp(1.25f, 0.62f, u), Ember, 0.82f, 0.32f);
            Streak(pos, PI * 0.5f, Lerp(0.6f, 2.2f, u), 0.065f, Ember, (0.35f + 0.55f * beat) * u);
        } else {
            // Tall roaring crimson-white vertical flame column.
            float fade = 1f - VfxMath.SmoothEdge(0.72f, 1f, progress);
            float flicker = 0.90f + 0.10f * Sin(clock * 38f);
            Glow(pos + Vector3.up * 0.2f, 1.55f * flicker, Ink, 0.62f * fade, 0.35f);
            Streak(pos, PI * 0.5f, 9.6f, 0.92f * flicker, Ink, 0.56f * fade);
            Streak(pos, PI * 0.5f, 9.6f, 0.68f * flicker, Ember, 0.92f * fade);
            Streak(pos, PI * 0.5f, 9.4f, 0.28f * flicker, Pearl, 0.96f * fade);
            Glow(pos + Vector3.up * 0.35f, 1.35f * flicker, Ember, 0.85f * fade);
            Halo(pos + Vector3.up * 0.25f, 1.15f * flicker, Pearl, 0.72f * fade, 0.34f);
        }
        Submit();
    }

    internal void DrawGrimmTeleportPlume(Vector3 pos, float t) {
        BeginFrame();
        float u = Clamp01(t);
        float fade = 1f - u;
        Glow(pos, Lerp(0.7f, 1.85f, u), Ink, 0.78f * fade, 1.45f);
        Glow(pos, Lerp(0.55f, 1.45f, u), Ember, 0.88f * fade, 1.50f);
        Halo(pos, Lerp(0.35f, 1.65f, u), Ember, 0.82f * fade);
        for (int i = 0; i < 6; i++) {
            float a = i * (PI / 3f) + u * 2.2f;
            Streak(pos + Dir(a) * (0.25f + u * 0.7f), a, 0.85f * fade, 0.068f, i % 2 == 0 ? Ember : Pearl, 0.88f * fade);
        }
        Submit();
    }

    // Fallback boss silhouette overlay when a boss's tk2dSprite preload is unavailable
    // (preserves host renderer visibility while visually signaling the active boss role and expiry blink).
    internal void DrawBossArmorOverlay(Vector3 pos, float clock, float armorRatio, float hitFlash, float roarElapsed,
        bool isFallbackSilhouette, TrialOfRivals.BrawlBossKind fallbackKind, float remainingSeconds = 15f) {
        if (!isFallbackSilhouette) {
            DrawBossArmorOverlay(pos, clock, armorRatio, hitFlash, roarElapsed);
            return;
        }
        BeginFrame();
        // B06: Match tk2dSprite expiry blink cadence (4.2 Hz <= 3.5s, 11 Hz <= 1.5s) on fallback silhouettes.
        float expiryAlpha = 1f;
        if (remainingSeconds <= 3.5f && remainingSeconds > 0f) {
            float freq = remainingSeconds <= 1.5f ? 11f : 4.2f;
            expiryAlpha = 0.45f + 0.55f * (0.5f + 0.5f * Sin(Time.unscaledTime * freq * PI * 2f));
        }
        Color accent = fallbackKind == TrialOfRivals.BrawlBossKind.Grimm ? Ember : Blue;
        float pulse = 0.88f + 0.12f * Sin(clock * 5.2f);
        Glow(pos, 1.45f * pulse, Ink, 0.52f * expiryAlpha, 1.25f);
        Halo(pos, 1.18f * pulse, accent, 0.72f * expiryAlpha, 1.28f);
        if (fallbackKind == TrialOfRivals.BrawlBossKind.Grimm) {
            Streak(pos + new Vector3(-0.32f, 0.55f, 0f), 1.95f, 0.78f, 0.10f, Ember, 0.92f * expiryAlpha);
            Streak(pos + new Vector3(0.32f, 0.55f, 0f), 1.19f, 0.78f, 0.10f, Ember, 0.92f * expiryAlpha);
        } else if (fallbackKind == TrialOfRivals.BrawlBossKind.FalseKnight) {
            Halo(pos, 1.45f * pulse, Pearl, 0.52f * expiryAlpha, 0.88f);
        }
        if (roarElapsed >= 0f && roarElapsed <= 0.75f) {
            for (int r = 0; r < 4; r++) {
                float age = roarElapsed - r * 0.14f;
                if (age < 0f || age > 0.42f) continue;
                float u = Clamp01(age / 0.42f);
                Halo(pos, Lerp(0.65f, 8.6f, 1f - (1f - u) * (1f - u)), r % 2 == 0 ? Pearl : accent, (1f - u) * 0.82f);
            }
        }
        if (armorRatio < 0.60f && armorRatio > 0f) {
            bool critical = armorRatio < 0.25f;
            int rays = critical ? 8 : 4;
            for (int i = 0; i < rays; i++) {
                float a = i * (2f * PI / rays) + clock * (critical ? 1.4f : 0.6f);
                Streak(pos + Dir(a) * 0.25f, a, critical ? 1.15f : 0.65f, critical ? 0.052f : 0.032f,
                    critical ? Pearl : accent, 0.72f * expiryAlpha);
            }
        }
        if (hitFlash > 0.02f) {
            Glow(pos, 1.25f, Pearl, hitFlash * 0.62f);
            Halo(pos, 0.5f + (1f - hitFlash) * 1.05f, Pearl, hitFlash * 0.75f);
        }
        Submit();
    }
}
