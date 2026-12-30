using System;

namespace EasyHKMP.HybridCoop.Core;

// Pure C# policies shared between production Unity components and HybridSmoke regression tests.
public static class FallenMaskPolicy {
    public static bool ShouldResetPose(bool visible, bool targetMatches, bool down, bool arriving, bool rising) =>
        !visible || !targetMatches || (down && !arriving && rising);
}

public struct HitHeadroomState {
    public const float Headroom = 0.54f;

    public bool Active { get; private set; }
    public float OriginalGain { get; private set; }

    public bool TryAttenuate(bool isConnected, bool sameVoice, float currentVolume, out float newVolume) {
        newVolume = currentVolume;
        if (!isConnected) return false;
        if (Active && sameVoice) return false;
        OriginalGain = currentVolume;
        Active = true;
        newVolume = currentVolume * Headroom;
        return true;
    }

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

    public void Reset() => Active = false;
}

public static class CollectorGlassPolicy {
    public const string PreferredBreakClipName = "globe_break_larger";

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
