#nullable enable annotations
using System;

namespace EasyHKMP.HybridCoop.Core;

// Pure C# policies shared between production Unity components and HybridSmoke regression tests.
/// <summary>Decides when a fallen mask animation can no longer reuse its previous pose.</summary>
public static class FallenMaskPolicy {
    /// <summary>Resets a hidden or retargeted mask, or a rising mask whose player fell again before arrival.</summary>
    public static bool ShouldResetPose(bool visible, bool targetMatches, bool down, bool arriving, bool rising) =>
        !visible || !targetMatches || (down && !arriving && rising);
}

/// <summary>Tracks one attenuated hit sound so restoration respects subsequent volume changes.</summary>
public struct HitHeadroomState {
    /// <summary>Fraction of the original volume applied to the hit sound.</summary>
    public const float Headroom = 0.54f;

    /// <summary>Whether an attenuated voice is still tracked for restoration.</summary>
    public bool Active { get; private set; }
    /// <summary>Volume captured just before the most recent attenuation.</summary>
    public float OriginalGain { get; private set; }

    /// <summary>Returns a lower gain once per connected voice, avoiding repeated attenuation of the same sound.</summary>
    public bool TryAttenuate(bool isConnected, bool sameVoice, float currentVolume, out float newVolume) {
        newVolume = currentVolume;
        if (!isConnected) return false;
        if (Active && sameVoice) return false;
        OriginalGain = currentVolume;
        Active = true;
        newVolume = currentVolume * Headroom;
        return true;
    }

    /// <summary>Ends tracking and returns the original volume only if the attenuated gain is still in place.</summary>
    public bool TryRestore(float currentVolume, out float restoredVolume) {
        restoredVolume = currentVolume;
        if (!Active) return false;
        float expected = OriginalGain * Headroom;
        bool matches = Math.Abs(currentVolume - expected) <= 1e-4f * Math.Max(1f, Math.Abs(expected));
        Active = false;
        if (!matches) return false;
        restoredVolume = OriginalGain;
        return true;
    }

    /// <summary>Forgets the voice without changing its volume.</summary>
    public void Reset() => Active = false;
}

/// <summary>Selects a glass-breaking sound from the Collector's available audio clips.</summary>
public static class CollectorGlassPolicy {
    /// <summary>Exact clip name preferred over the first available fallback.</summary>
    public const string PreferredBreakClipName = "globe_break_larger";

    /// <summary>Returns the preferred clip index, the first named clip, or -1 if neither exists.</summary>
    public static int SelectBreakClipIndex(int count, Func<int, string?> getName) {
        if (count <= 0 || getName == null) return -1;
        int firstValid = -1;
        for (int i = 0; i < count; i++) {
            var name = getName(i);
            if (name == null) continue;
            if (firstValid < 0) firstValid = i;
            if (name == PreferredBreakClipName) return i;
        }
        return firstValid;
    }
}
