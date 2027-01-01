using System;
using System.Collections.Generic;
using System.IO;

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

    // After GrimmBanish (destroyedNightmareLantern == true), late gotCharm_40 syncs from an earlier
    // history MUST NOT re-grant Grimmchild before Nymm awards Carefree Melody (grimmChildLevel == 5).
    public static bool ShouldSkipCharm40Grant(bool destroyedNightmareLantern, int grimmChildLevel) =>
        destroyedNightmareLantern && grimmChildLevel < 5;
}

public static class CoopBenchMergePolicy {
    // Merges ONLY newly discovered benches for a single player into an already-committed snapshot,
    // keeping SharedBoolFlags / CollectedUniquePickups / SharedIntFlags / SharedSceneFlags untouched
    // until the native .dat save actually returns saved == true (prevents N13 pickup lockout).
    public static void ApplyBenchOnly<TBench>(IList<TBench> targetBenches, IEnumerable<TBench> latestBenches) {
        if (targetBenches == null) return;
        targetBenches.Clear();
        if (latestBenches == null) return;
        foreach (var b in latestBenches) {
            if (b != null) targetBenches.Add(b);
        }
    }

    // Re-merges any benches discovered while an async native .dat save was in flight (prevents N16).
    public static void MergeMissingBenches<TBench>(
        IList<TBench> targetBenches,
        IEnumerable<TBench> latestBenches,
        Func<TBench, string> keySelector
    ) {
        if (targetBenches == null || latestBenches == null || keySelector == null) return;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < targetBenches.Count; i++) {
            var existing = targetBenches[i];
            if (existing == null) continue;
            string key = keySelector(existing);
            if (!string.IsNullOrEmpty(key)) seen.Add(key);
        }
        foreach (var b in latestBenches) {
            if (b == null) continue;
            string key = keySelector(b);
            if (!string.IsNullOrEmpty(key) && seen.Add(key)) {
                targetBenches.Add(b);
            }
        }
    }
}

public static class CoopSlotMetadataStore {
    // Retry one transient I/O error without sleeping on the Unity thread. A missing
    // profile directory, a persistent lock and denied access must still stop saving.
    public static string ReadOptionalText(string path) {
        for (int attempt = 0; ; attempt++) {
            try { return File.ReadAllText(path); }
            catch (FileNotFoundException) { return null; }
            catch (IOException) when (attempt == 0) { }
        }
    }

    // An orphan left by an older build is not proof that the player meant to delete it.
    // Keep the displaced file available for recovery, outside the active slot name.
    public static bool TryPrepareFreshProfile(string metaPath) =>
        TryMoveAside(metaPath, "orphan", out _);

    // Phase 1 of N14 atomic slot clear: quarantine the JSON BEFORE calling native ClearSaveFile.
    // If the JSON is read-locked or unmovable, returns false so the caller aborts native .dat deletion.
    public static bool TryQuarantineBeforeClear(string metaPath, out string quarantinedPath) =>
        TryMoveAside(metaPath, "clearing", out quarantinedPath);

    private static bool TryMoveAside(string metaPath, string reason, out string quarantinedPath) {
        quarantinedPath = null;
        if (string.IsNullOrEmpty(metaPath)) return false;
        string candidate = $"{metaPath}.{reason}.{Guid.NewGuid():N}";
        try {
            // File.Exists also returns false on access errors. Only a missing file is safe to skip.
            using (File.Open(metaPath, FileMode.Open, FileAccess.Read, FileShare.None)) { }
            File.Move(metaPath, candidate);
            quarantinedPath = candidate;
            return true;
        } catch (FileNotFoundException) {
            return true;
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return false;
        }
    }

    // Native save must never start with an inaccessible or incomplete metadata snapshot.
    // Only the failure path owns completion here. Success passes it on to the native callback.
    public static bool TryCaptureForSave<T>(Func<T> capture, Action<bool> completion,
        Action<Exception> onError, out T snapshot) where T : class {
        Exception failure = null;
        try {
            snapshot = capture();
            if (snapshot != null) return true;
        } catch (Exception ex) {
            snapshot = null;
            failure = ex;
        }
        try {
            if (failure != null) onError?.Invoke(failure);
        } finally {
            completion?.Invoke(false);
        }
        return false;
    }

    // Phase 2 of N14 atomic slot clear: delete quarantined JSON on native success, or restore on failure.
    public static bool CompleteClear(string metaPath, string quarantinedPath, bool nativeCleared) {
        if (string.IsNullOrEmpty(quarantinedPath)) return nativeCleared;
        if (nativeCleared) {
            try {
                if (File.Exists(quarantinedPath)) File.Delete(quarantinedPath);
            } catch {
                // Best-effort cleanup; metaPath itself is already moved aside so a fresh profile cannot load it.
            }
            return true;
        }
        try {
            if (File.Exists(quarantinedPath) && !File.Exists(metaPath)) {
                File.Move(quarantinedPath, metaPath);
            }
        } catch {
            // Best-effort restore on failed native clear.
        }
        return false;
    }
}

public static class CoopProgressPolicy {
    private static readonly string[] Spells = { "fireballLevel", "quakeLevel", "screamLevel" };

    public static void MergeDedicatedSpells(IDictionary<string, int> shared, Func<string, int> readPlayerInt) {
        foreach (string key in Spells) {
            int level = readPlayerInt(key);
            if (level is >= 1 and <= 2 && (!shared.TryGetValue(key, out int known) || known < level))
                shared[key] = level;
        }
    }

    // Rebuild only durable acquisitions from a dedicated DAT. Inventory counters
    // cannot identify unique pickups and must not be replayed as rewards.
    internal static void MergeDedicatedAcquisitions(ISet<string> shared, IDictionary<string, int> levels,
        IEnumerable<string> oneTime, IDictionary<string, string> givenAway, Func<string, bool> readBool,
        int royalCharmState, bool banished, int grimmLevel) {
        foreach (string flag in oneTime) {
            if (flag == "gotCharm_40" && GrimmBanishPolicy.ShouldSkipCharm40Grant(banished, grimmLevel)) {
                shared.Remove(flag);
                continue;
            }
            // Charm 36 follows the two fragments and void-heart state, never a direct grant.
            if (flag == "gotCharm_36") continue;
            if (flag.StartsWith("gotCharm_", StringComparison.Ordinal) ||
                flag is "gotQueenFragment" or "gotKingFragment" or "hasDash" or "hasWalljump" or
                    "hasSuperDash" or "hasShadowDash" or "hasAcidArmour" or "hasDoubleJump" or
                    "hasDreamNail" or "hasDreamGate" or "dreamNailUpgraded" or "hasCyclone" or
                    "hasDashSlash" or "hasUpwardSlash" or "hasLantern" or "hasTramPass" or "hasKingsBrand" ||
                givenAway.ContainsKey(flag)) {
                if (readBool(flag) || (givenAway.TryGetValue(flag, out string donated) && readBool(donated)))
                    shared.Add(flag);
            }
        }
        if (royalCharmState == 4) levels["royalCharmState"] = 4;
    }

    public static bool RecordAcquisition(ISet<string> shared, string flag,
        IDictionary<string, string> givenAway, Func<string, bool> readPlayerBool) {
        shared.Add(flag);
        return !GivenAwayItemPolicy.ShouldSkipRegrant(flag, givenAway, readPlayerBool);
    }
}

// A reservation can still represent a paid purchase after the guest's response
// deadline. Ask the same buyer again instead of transferring the slot on timeout.
internal sealed class ShopReservationBook {
    private const float RetrySeconds = 8f;
    private readonly Dictionary<string, (ushort Owner, int Request, float RetryAt)> _held =
        new(StringComparer.Ordinal);

    public bool TryReserve(string key, ushort owner, int request, float now,
        out (ushort Owner, int Request) query) {
        query = default;
        if (!_held.TryGetValue(key, out var existing)) {
            _held.Add(key, (owner, request, now + RetrySeconds));
            return true;
        }
        if (existing.Owner == owner && existing.Request == request) return true;
        if (now >= existing.RetryAt) {
            query = (existing.Owner, existing.Request);
            _held[key] = (existing.Owner, existing.Request, now + RetrySeconds);
        }
        return false;
    }

    public bool Release(string key, ushort owner, int request) =>
        _held.TryGetValue(key, out var existing) && existing.Owner == owner &&
        existing.Request == request && _held.Remove(key);

    public void Clear() => _held.Clear();
}

public sealed class RescueHitTracker {
    private uint _episode;
    private uint _nextSeq;
    private uint _graceArmedEpisode;
    private uint _graceExpiredEpisode;
    private float _graceDeadline;
    private readonly List<(uint Seq, int Damage)> _unacked = new();

    public uint RecordHit(uint episode, int damage, out int totalUnacked) {
        if (episode != _episode) {
            _episode = episode;
            _unacked.Clear();
        }
        unchecked { _nextSeq++; }
        if (_nextSeq == 0) _nextSeq = 1;
        int clamped = Math.Max(1, damage);
        _unacked.Add((_nextSeq, clamped));
        totalUnacked = SumUnacked();
        return _nextSeq;
    }

    // DownedProgress echoes the individual hit, not a cumulative delivery watermark.
    public int AcknowledgeHit(uint episode, uint ackedSeq) {
        if (episode != _episode) return 0;
        for (int i = 0; i < _unacked.Count; i++) {
            if (_unacked[i].Seq != ackedSeq) continue;
            _unacked.RemoveAt(i);
            break;
        }
        return SumUnacked();
    }

    public bool ReachesLethal(uint episode, int knownRemainingHits) =>
        episode == _episode && knownRemainingHits > 0 && SumUnacked() >= knownRemainingHits;

    // Finite one-shot wipe grace per partner down episode (S2): arms at most ONCE per episode and
    // permanently expires at _graceDeadline (clearing unacked hits) so wipe grace can never loop forever.
    public void ArmGraceOnce(uint episode, float now, float graceSeconds = 1.5f) {
        if (episode == 0 || _graceArmedEpisode == episode || _graceExpiredEpisode == episode) return;
        _graceArmedEpisode = episode;
        _graceDeadline = now + graceSeconds;
    }

    public bool IsWipeGraceActive(uint episode, int knownRemainingHits, float now, float graceSeconds = 1.5f) {
        if (episode == 0) return false;
        if (_graceExpiredEpisode == episode) return false;
        if (_graceArmedEpisode == episode) {
            if (now < _graceDeadline) return true;
            _graceExpiredEpisode = episode;
            if (_episode == episode) _unacked.Clear();
            return false;
        }
        if (ReachesLethal(episode, knownRemainingHits)) {
            _graceArmedEpisode = episode;
            _graceDeadline = now + graceSeconds;
            return true;
        }
        return false;
    }

    public bool HasExpiredGrace(uint episode, float now) =>
        episode != 0 && _graceArmedEpisode == episode && _graceExpiredEpisode != episode && now >= _graceDeadline;

    public int SumUnacked() {
        int sum = 0;
        for (int i = 0; i < _unacked.Count; i++) sum += _unacked[i].Damage;
        return sum;
    }

    public void Reset() {
        _episode = 0;
        _graceArmedEpisode = 0;
        _graceExpiredEpisode = 0;
        _graceDeadline = 0f;
        _unacked.Clear();
    }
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
