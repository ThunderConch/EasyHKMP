using System;

namespace EasyHKMP.HybridCoop.Core;

// Pure C# GLSL-style VFX math helpers (unit-testable in HybridSmoke without Unity).
// Replaces Unity Mathf.SmoothStep(from, to, t) misuse where GLSL smoothstep(edge0, edge1, x) was intended.
/// <summary>Samples opacity curves for procedural brushes, summoning and revival effects.</summary>
public static class VfxMath {
    /// <summary>Returns a clamped cubic transition between two thresholds, allowing descending edges.</summary>
    public static float SmoothEdge(float edge0, float edge1, float x) {
        float denom = edge1 - edge0;
        if (Math.Abs(denom) < 1e-6f) return x >= edge1 ? 1f : 0f;
        float t = Math.Max(0f, Math.Min(1f, (x - edge0) / denom));
        return t * t * (3f - 2f * t);
    }

    // Tile (0,0): Soft radial Soul/Ink glow with subtle hand-painted edge grain.
    /// <summary>Samples the soft radial glow at normalized texture coordinates.</summary>
    public static float GlowBrushAlpha(float u, float v) {
        float dx = u * 2f - 1f, dy = v * 2f - 1f;
        float r = (float)Math.Sqrt(dx * dx + dy * dy);
        if (r >= 1f) return 0f;
        float ang = (float)Math.Atan2(dy, dx);
        float grain = 0.91f + 0.09f * (float)Math.Sin(ang * 3f + r * 4.5f) * (float)Math.Cos(ang * 5f - r * 3f);
        return (1f - SmoothEdge(0.02f, 1f, r)) * (float)Math.Exp(-2.65f * r * r) * grain;
    }

    // Tile (0,1): Painterly tapered brush flick along U (rounded head, wispy tail).
    /// <summary>Samples a tapered brush stroke running along the horizontal texture axis.</summary>
    public static float StreakBrushAlpha(float u, float v) {
        float width = u < 0.22f
            ? SmoothEdge(0f, 0.22f, u)
            : (float)Math.Pow(Math.Max(0f, Math.Min(1f, 1f - (u - 0.22f) / 0.78f)), 1.35f);
        if (width <= 0.002f) return 0f;
        float d = Math.Abs(v - 0.5f) * 2f / width;
        if (d >= 1f) return 0f;
        return (float)Math.Pow(1f - d * d, 1.55f)
            * SmoothEdge(0f, 0.14f, u)
            * (1f - SmoothEdge(0.96f, 1f, u));
    }

    // Tile (1,1): Delicate hand-painted halo ring with subtle brush thickness variation.
    /// <summary>Samples a ring with varying thickness at normalized texture coordinates.</summary>
    public static float HaloBrushAlpha(float u, float v) {
        float dx = u * 2f - 1f, dy = v * 2f - 1f;
        float r = (float)Math.Sqrt(dx * dx + dy * dy);
        if (r >= 0.98f) return 0f;
        float ang = (float)Math.Atan2(dy, dx);
        float thickness = 0.095f + 0.026f * (float)Math.Sin(ang * 3f + 0.7f);
        float diff = (r - 0.74f) / thickness;
        float band = (float)Math.Exp(-(diff * diff));
        float brush = 0.78f + 0.22f * (float)Math.Cos(ang * 2f - 0.4f);
        return band * brush * (1f - SmoothEdge(0.88f, 0.98f, r));
    }

    // SummonLight rising silk wisp vertical envelope (0 at floor -> peak near u=0.12 -> tapered top).
    /// <summary>Returns the wisp intensity at a normalized height above the floor.</summary>
    public static float SummonWispEnv(float u) =>
        SmoothEdge(0f, 0.12f, u) * (float)Math.Pow(Math.Max(0f, 1f - u), 1.35f);

    // SummonLight vertical Soul pillar envelope (soft base 0..0.08 -> full body -> soft fade 0.85..1.0).
    /// <summary>Returns the pillar intensity with soft fades at the base and tip.</summary>
    public static float SummonPillarEnv(float u) =>
        SmoothEdge(0f, 0.08f, u) * (1f - SmoothEdge(0.85f, 1f, u));

    // AwakeningOverlay edge vignette (0.0 clear center for r <= 0.38 -> dark edges near r >= 1.28).
    /// <summary>Converts radial distance from the center into awakening vignette opacity.</summary>
    public static float AwakeningVignetteAlpha(float r) =>
        SmoothEdge(0.38f, 1.28f, r);

    // SoulAscend fade envelope (1.0 opaque for t <= 0.55 -> smooth fade to 0.0 at t = 1.0).
    /// <summary>Keeps the soul opaque through 55% of the ascent, then fades it to zero.</summary>
    public static float SoulAscendFade(float t) =>
        1f - SmoothEdge(0.55f, 1f, t);
}
