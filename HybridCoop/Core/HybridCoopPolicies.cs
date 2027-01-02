using System;
using System.Collections.Generic;
using System.IO;

namespace EasyHKMP.HybridCoop.Core;

// Single-source-of-truth pure C# policies compiled into both HKMP.dll and tests/HybridSmoke
// so every critical regression (adapter filtering, Grimm Carefree Melody preservation,
// pickup reward restoration, host-config sequence ordering, and same-scene shade re-death)
// is directly exercised by automated tests.

/// <summary>Applies the router's packet allowlist at the transport boundary.</summary>
public static class HybridTransportRelay {
    /// <summary>Returns whether this build defines a co-op packet for the raw byte.</summary>
    public static bool ShouldAcceptPacketType(byte rawType) =>
        HybridPacketRouter.IsAllowedPacketType(rawType);
}

/// <summary>Distinguishes Grimmchild from Carefree Melody when shared progress reuses charm slot 40.</summary>
public static class GrimmBanishPolicy {
    // grimmChildLevel == 5 means the player already received Carefree Melody from Nymm after banishment.
    // Re-applying GrimmBanish on save load MUST NOT clear gotCharm_40 in that state.
    /// <summary>Permits removal on banishment until Nymm has awarded Carefree Melody.</summary>
    public static bool ShouldRemoveGrimmchild(int grimmChildLevel) => grimmChildLevel < 5;

    // After GrimmBanish (destroyedNightmareLantern == true), late gotCharm_40 syncs from an earlier
    // history MUST NOT re-grant Grimmchild before Nymm awards Carefree Melody (grimmChildLevel == 5).
    /// <summary>Blocks a delayed Grimmchild grant between banishment and the award of Carefree Melody.</summary>
    public static bool ShouldSkipCharm40Grant(bool destroyedNightmareLantern, int grimmChildLevel) =>
        destroyedNightmareLantern && grimmChildLevel < 5;
}

/// <summary>Updates bench history independently of uncommitted rewards and progression.</summary>
public static class CoopBenchMergePolicy {
    // Merges ONLY newly discovered benches for a single player into an already-committed snapshot,
    // keeping SharedBoolFlags / CollectedUniquePickups / SharedIntFlags / SharedSceneFlags untouched
    // until the native .dat save actually returns saved == true (prevents N13 pickup lockout).
    /// <summary>Replaces the destination list with the non-null benches from the latest snapshot.</summary>
    public static void ApplyBenchOnly<TBench>(IList<TBench> targetBenches, IEnumerable<TBench> latestBenches) {
        if (targetBenches == null) return;
        targetBenches.Clear();
        if (latestBenches == null) return;
        foreach (var b in latestBenches) {
            if (b != null) targetBenches.Add(b);
        }
    }

    // Re-merges any benches discovered while an async native .dat save was in flight (prevents N16).
    /// <summary>Appends previously unseen nonempty bench keys discovered during an asynchronous save.</summary>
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

/// <summary>Handles co-op metadata around native slot creation, saving and removal.</summary>
public static class CoopSlotMetadataStore {
    // Retry one transient I/O error without sleeping on the Unity thread. A missing
    // profile directory, a persistent lock and denied access must still stop saving.
    /// <summary>Returns null for a missing file, retries one I/O failure and propagates persistent read errors.</summary>
    public static string ReadOptionalText(string path) {
        for (int attempt = 0; ; attempt++) {
            try { return File.ReadAllText(path); }
            catch (FileNotFoundException) { return null; }
            catch (IOException) when (attempt == 0) { }
        }
    }

    // The DAT holds the knight's own progress, so a damaged JSON must not take the whole profile away.
    // A file that cannot be read or moved may still be intact and keeps failing the load.
    /// <summary>Parses optional metadata, or keeps unreadable content under another name and returns null.</summary>
    public static T ReadOrSetAside<T>(string path, Func<string, T> parse, Action<string> onSetAside) where T : class {
        string text = ReadOptionalText(path);
        if (text == null) return null;
        try { return parse(text); }
        catch (Exception ex) when (ex is not IOException) {
            if (!TryMoveAside(path, "damaged", out string kept)) throw;
            onSetAside?.Invoke(kept);
            return null;
        }
    }

    // An orphan left by an older build is not proof that the player meant to delete it.
    // Keep the displaced file available for recovery, outside the active slot name.
    /// <summary>Preserves orphaned metadata under a separate name before reusing the slot.</summary>
    public static bool TryPrepareFreshProfile(string metaPath) =>
        TryMoveAside(metaPath, "orphan", out _);

    // Phase 1 of N14 atomic slot clear: quarantine the JSON BEFORE calling native ClearSaveFile.
    // If the JSON is read-locked or unmovable, returns false so the caller aborts native .dat deletion.
    /// <summary>Moves existing metadata aside before native deletion and fails if the move is unsafe.</summary>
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
    /// <summary>Captures a non-null snapshot or reports failure through the completion callback.</summary>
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
    /// <summary>Returns the native clear result and attempts to discard or restore the quarantined metadata accordingly.</summary>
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

/// <summary>Reconciles permanent progress from a dedicated save with the shared acquisition history.</summary>
public static class CoopProgressPolicy {
    private static readonly string[] Spells = { "fireballLevel", "quakeLevel", "screamLevel" };

    /// <summary>Raises shared spell levels to valid higher values found in the dedicated save.</summary>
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

    /// <summary>Records the shared acquisition and returns whether the local player may receive the item again.</summary>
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

    // Aborts may outrun requests. Keep one closed sequence per item and buyer,
    // including buyer 0. Request IDs cycle from int.MaxValue back to one.
    private readonly Dictionary<(string, ushort), int> _closed = new();

    private bool IsClosed(string key, ushort owner, int request) {
        if (!_closed.TryGetValue((key, owner), out int last)) return false;
        int delta = request - last;
        if (delta < 0) delta += int.MaxValue;
        return delta == 0 || delta > int.MaxValue / 2;
    }

    public bool TryReserve(string key, ushort owner, int request, float now,
        out (ushort Owner, int Request) query) {
        query = default;
        if (request <= 0 || IsClosed(key, owner, request)) return false;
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

    public bool Release(string key, ushort owner, int request) {
        if (!_held.TryGetValue(key, out var existing) || existing.Owner != owner ||
            existing.Request != request) return false;
        if (!IsClosed(key, owner, request)) _closed[(key, owner)] = request;
        return _held.Remove(key);
    }

    public void Abort(string key, ushort owner, int request) {
        if (request <= 0 || Release(key, owner, request) || IsClosed(key, owner, request)) return;
        _closed[(key, owner)] = request;
    }

    public static bool CanCheckout(int request, int pending, string reservedItem, string selectedItem,
        float now, float deadline) =>
        request > 0 && request == pending && reservedItem == selectedItem && now < deadline;

    public void Clear() {
        _held.Clear();
        _closed.Clear();
    }
}

/// <summary>Tracks outstanding rescue damage and limits how long a pending rescue can delay a wipe.</summary>
public sealed class RescueHitTracker {
    private uint _episode;
    private uint _nextSeq;
    private uint _graceArmedEpisode;
    private uint _graceExpiredEpisode;
    private float _graceDeadline;
    private readonly List<(uint Seq, int Damage)> _unacked = new();

    /// <summary>Assigns a nonzero sequence to a hit and reports total unacknowledged damage for its episode.</summary>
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
    /// <summary>Removes only the echoed hit and returns remaining damage, or zero for another episode.</summary>
    public int AcknowledgeHit(uint episode, uint ackedSeq) {
        if (episode != _episode) return 0;
        for (int i = 0; i < _unacked.Count; i++) {
            if (_unacked[i].Seq != ackedSeq) continue;
            _unacked.RemoveAt(i);
            break;
        }
        return SumUnacked();
    }

    /// <summary>Checks whether pending damage in this episode covers the last known positive rescue requirement.</summary>
    public bool ReachesLethal(uint episode, int knownRemainingHits) =>
        episode == _episode && knownRemainingHits > 0 && SumUnacked() >= knownRemainingHits;

    // Finite one-shot wipe grace per partner down episode (S2): arms at most ONCE per episode and
    // permanently expires at _graceDeadline (clearing unacked hits) so wipe grace can never loop forever.
    /// <summary>Starts a single grace interval in seconds without extending an earlier deadline for the same episode.</summary>
    public void ArmGraceOnce(uint episode, float now, float graceSeconds = 1.5f) {
        if (episode == 0 || _graceArmedEpisode == episode || _graceExpiredEpisode == episode) return;
        _graceArmedEpisode = episode;
        _graceDeadline = now + graceSeconds;
    }

    /// <summary>Starts grace for a potentially decisive hit and clears outstanding hits when the interval expires.</summary>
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

    /// <summary>Checks whether an armed deadline has passed but its expiry has not yet been processed.</summary>
    public bool HasExpiredGrace(uint episode, float now) =>
        episode != 0 && _graceArmedEpisode == episode && _graceExpiredEpisode != episode && now >= _graceDeadline;

    /// <summary>Returns outstanding rescue damage, counting the full damage of each unconfirmed hit.</summary>
    public int SumUnacked() {
        int sum = 0;
        for (int i = 0; i < _unacked.Count; i++) sum += _unacked[i].Damage;
        return sum;
    }

    /// <summary>Clears episode and grace state while retaining the hit sequence counter.</summary>
    public void Reset() {
        _episode = 0;
        _graceArmedEpisode = 0;
        _graceExpiredEpisode = 0;
        _graceDeadline = 0f;
        _unacked.Clear();
    }
}

/// <summary>Resolves persisted pickup rewards while avoiding ambiguous grants from older saves.</summary>
public static class PickupRewardResolver {
    /// <summary>Returns a valid recorded reward, a unique legacy match, or -1 when no safe choice exists.</summary>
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

/// <summary>Reconciles White Fragments, Kingsoul and Void Heart in charm slot 36.</summary>
public static class RoyalCharmPolicy {
    // Reconciles White Fragment / Kingsoul / Void Heart state, cost, and equipped slot count cleanly.
    /// <summary>Updates ownership and cost without downgrading progress and frees equipped notches for Void Heart.</summary>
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

/// <summary>Protects completed item handoffs when shared inventory is replayed.</summary>
public static class GivenAwayItemPolicy {
    /// <summary>Checks whether the acquisition maps to a handoff already recorded in local progress.</summary>
    public static bool ShouldSkipRegrant(string flagName, IDictionary<string, string> givenAwayMap, Func<string, bool> getBool) {
        if (string.IsNullOrEmpty(flagName) || givenAwayMap == null || getBool == null) return false;
        return givenAwayMap.TryGetValue(flagName, out string givenFlag) && getBool(givenFlag);
    }
}

/// <summary>Rejects stale numbered updates while allowing unnumbered legacy messages.</summary>
public struct MonotonicSequenceGate {
    private uint _lastAccepted;

    /// <summary>Advances only on a higher sequence and accepts zero without changing the last number.</summary>
    public bool TryAccept(uint sequence) {
        if (sequence == 0) return true; // Legacy/unnumbered fallback
        if (sequence <= _lastAccepted) return false;
        _lastAccepted = sequence;
        return true;
    }

    /// <summary>Allows numbering to restart in a new session.</summary>
    public void Reset() => _lastAccepted = 0;
}

/// <summary>Associates a Shade with a death so delayed recovery does not clear a replacement in the same room.</summary>
public sealed class ShadeEpisodeTracker {
    /// <summary>Most recently assigned death identifier, initially zero.</summary>
    public uint CurrentShadeId { get; private set; }
    /// <summary>Scene of the observed Shade, or an empty string when no Shade is active.</summary>
    public string ActiveScene { get; private set; } = string.Empty;
    private float _lastX;
    private float _lastY;

    // Bumps CurrentShadeId whenever the player spawns a new Shade (including dying again in the same scene).
    /// <summary>Returns the episode identifier, advancing it for a new death, scene or changed spawn position.</summary>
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

    /// <summary>Advances the identifier immediately, even if the new Shade appears at the same position.</summary>
    public void NotifyLocalDeath() {
        unchecked { CurrentShadeId++; }
        if (CurrentShadeId == 0) CurrentShadeId = 1;
    }

    /// <summary>Requires the active scene and a matching identifier, accepting zero for legacy messages.</summary>
    public bool MatchesActiveShade(string clearedScene, uint clearedShadeId) {
        if (string.IsNullOrEmpty(clearedScene) || clearedScene != ActiveScene) return false;
        return clearedShadeId == 0 || clearedShadeId == CurrentShadeId;
    }

    /// <summary>Forgets the active scene while preserving the episode counter.</summary>
    public void Clear() {
        ActiveScene = string.Empty;
    }
}
