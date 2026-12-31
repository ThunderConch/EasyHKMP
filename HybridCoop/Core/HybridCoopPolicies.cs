using System;
using System.Collections.Generic;

namespace EasyHKMP.HybridCoop.Core;

// Single-source-of-truth pure C# policies compiled into both HKMP.dll and tests/HybridSmoke
// so every critical regression (adapter filtering, Grimm Carefree Melody preservation,
// pickup reward restoration, host-config sequence ordering, and same-scene shade re-death)
// is directly exercised by automated tests.

public static class HybridTransportRelay {
    public static bool ShouldAcceptPacketType(byte rawType) =>
        HybridPacketRouter.IsAllowedPacketType(rawType);
}

public static class GrimmBanishPolicy {
    // grimmChildLevel == 5 means the player already received Carefree Melody from Nymm after banishment.
    // Re-applying GrimmBanish on save load MUST NOT clear gotCharm_40 in that state.
    public static bool ShouldRemoveGrimmchild(int grimmChildLevel) => grimmChildLevel < 5;
}

public static class PickupRewardResolver {
    public static int Resolve(string pickupKey, IDictionary<string, int> storedRewards, int rewardCount, Func<int, bool> isKnown) {
        if (storedRewards != null && storedRewards.TryGetValue(pickupKey, out int stored) &&
            stored >= 0 && stored < rewardCount && isKnown(stored)) {
            return stored;
        }
        // Only fall back on legacy saves when the scene/id uniquely identifies a single reward kind.
        // Ambiguous multi-candidate keys (e.g. generic "Shiny Item" matching both Key and Charm Notch) return -1.
        int match = -1;
        int matchCount = 0;
        for (int reward = 0; reward < rewardCount; reward++) {
            if (!isKnown(reward)) continue;
            match = reward;
            matchCount++;
        }
        return matchCount == 1 ? match : -1;
    }
}

public static class RoyalCharmPolicy {
    // Reconciles White Fragment / Kingsoul / Void Heart state, cost, and equipped slot count cleanly.
    public static void Reconcile(bool gotQueen, bool gotKing, ref int royalCharmState, ref bool gotCharm36,
        ref int charmCost36, bool equippedCharm36, ref int charmSlotsFilled) {
        if (!gotQueen && !gotKing && royalCharmState <= 0) return;

        if (royalCharmState >= 4) {
            if (equippedCharm36 && charmCost36 > 0) {
                charmSlotsFilled = Math.Max(0, charmSlotsFilled - charmCost36);
            }
            charmCost36 = 0;
            gotCharm36 = true;
            return;
        }

        int desired = gotQueen && gotKing ? 3 : gotQueen ? 1 : gotKing ? 2 : royalCharmState;
        if (desired > royalCharmState) royalCharmState = desired;
        if (royalCharmState == 3) charmCost36 = 5;
        if (royalCharmState >= 1) gotCharm36 = true;
    }
}

public static class GivenAwayItemPolicy {
    public static bool ShouldSkipRegrant(string flagName, IDictionary<string, string> givenAwayMap, Func<string, bool> getBool) {
        if (string.IsNullOrEmpty(flagName) || givenAwayMap == null || getBool == null) return false;
        return givenAwayMap.TryGetValue(flagName, out string givenFlag) && getBool(givenFlag);
    }
}

public struct MonotonicSequenceGate {
    private uint _lastAccepted;

    public bool TryAccept(uint sequence) {
        if (sequence == 0) return true; // Legacy/unnumbered fallback
        if (sequence <= _lastAccepted) return false;
        _lastAccepted = sequence;
        return true;
    }

    public void Reset() => _lastAccepted = 0;
}

public sealed class ShadeEpisodeTracker {
    public uint CurrentShadeId { get; private set; }
    public string ActiveScene { get; private set; } = string.Empty;
    private float _lastX;
    private float _lastY;

    // Bumps CurrentShadeId whenever the player spawns a new Shade (including dying again in the same scene).
    public uint Observe(string shadeScene, float x, float y, bool forceNewDeath = false) {
        string normalized = string.IsNullOrEmpty(shadeScene) || shadeScene == "None" ? string.Empty : shadeScene;
        if (normalized.Length == 0) {
            ActiveScene = string.Empty;
            return CurrentShadeId;
        }
        bool moved = Math.Abs(x - _lastX) > 0.05f || Math.Abs(y - _lastY) > 0.05f;
        if (forceNewDeath || ActiveScene != normalized || moved || CurrentShadeId == 0) {
            unchecked { CurrentShadeId++; }
            if (CurrentShadeId == 0) CurrentShadeId = 1;
            ActiveScene = normalized;
            _lastX = x;
            _lastY = y;
        }
        return CurrentShadeId;
    }

    public void NotifyLocalDeath() {
        unchecked { CurrentShadeId++; }
        if (CurrentShadeId == 0) CurrentShadeId = 1;
    }

    public bool MatchesActiveShade(string clearedScene, uint clearedShadeId) {
        if (string.IsNullOrEmpty(clearedScene) || clearedScene != ActiveScene) return false;
        return clearedShadeId == 0 || clearedShadeId == CurrentShadeId;
    }

    public void Clear() {
        ActiveScene = string.Empty;
    }
}
