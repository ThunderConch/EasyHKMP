using System;
using System.Collections.Generic;

namespace EasyHKMP.HybridCoop.TrialOfRivals;

/// <summary>Identifies the payload inside a Trial of Rivals network packet.</summary>
public enum TrialEvent : byte {
    /// <summary>Invites a peer to the arena under a new invitation ID.</summary>
    OfferEntry = 1,
    /// <summary>Accepts a specific invitation and requests confirmation from its sender.</summary>
    AcceptEntry = 2,
    /// <summary>Reports readiness for a specific preparation round and rules revision.</summary>
    ReadyState = 3,
    /// <summary>Proposes a round using the host's selected rules.</summary>
    MatchStart = 4,
    /// <summary>Reports remaining stocks, current and maximum masks, and any stock-loss shockwave.</summary>
    StockSync = 5,
    /// <summary>Announces the host's jar placement, floor height and chosen transformation.</summary>
    JarSpawn = 6,
    /// <summary>Asks the host to validate a strike against a particular jar.</summary>
    JarHitRequest = 7,
    /// <summary>Reports remaining jar hits or the removal marker 255.</summary>
    JarState = 8,
    /// <summary>Assigns a transformation to the winner of the final jar hit.</summary>
    BossTransform = 9,
    /// <summary>Starts a boss move at the owner's reported position and facing.</summary>
    BossAction = 10,
    /// <summary>Sends a hit to the boss owner for armor and timing checks.</summary>
    BossDamageRequest = 11,
    /// <summary>Confirms damage with the owner's remaining armor fraction.</summary>
    BossArmorSync = 12,
    /// <summary>Announces depleted armor and authorizes the opponent's 33 Soul reward.</summary>
    BossBreak = 13,
    /// <summary>Ends a transformation without awarding an armor break.</summary>
    BossExpire = 14,
    /// <summary>Requests the extra strike against a staggered former boss.</summary>
    GroggyBonusHit = 15,
    /// <summary>Sends the host's round result and series score to the guest.</summary>
    MatchEnd = 16,
    /// <summary>Requests cleanup of the matching Trial session on the peer.</summary>
    LeaveTrial = 17,
    /// <summary>Asks the host to apply a sequenced change to a preparation tablet.</summary>
    ConfigToggleRequest = 18,
    /// <summary>Publishes the host's rules, series score and acknowledged toggle sequence.</summary>
    ConfigSync = 19,
    /// <summary>Reports an unresolved round so the host can void its result.</summary>
    MatchAbort = 20,
    /// <summary>Confirms a valid stagger strike for the attacker's 11 Soul reward.</summary>
    GroggyBonusConfirm = 21,
    /// <summary>Rejects or withdraws the invitation with the supplied ID.</summary>
    DeclineEntry = 22,
    /// <summary>Revokes the recipient's readiness for the sender's previous charm setup.</summary>
    CharmsChanged = 23,
    /// <summary>Closes a move and may include its landing impact.</summary>
    BossActionEnd = 24,
    /// <summary>Reports the origin of Grimm's projectiles at the apex of his move.</summary>
    BossApexOrbs = 25,
    /// <summary>Signals that the sender has reached the arena for preparation.</summary>
    PrepArrived = 26,
    /// <summary>Accepts a start proposal while locking guest preparation inputs.</summary>
    MatchStartAck = 27,
    /// <summary>Reports the position of a False Knight landing for a specific move.</summary>
    BossLandImpact = 28,
    /// <summary>Confirms the host still accepts the acknowledged proposal.</summary>
    MatchStartCommit = 29,
    /// <summary>Withdraws a proposal and releases its guest input lock.</summary>
    MatchStartCancel = 30,
    /// <summary>Acknowledges the round result for settlement by the host.</summary>
    MatchEndAck = 31,
    /// <summary>Tells the host the guest cannot honor a start proposal.</summary>
    MatchStartReject = 32,
    /// <summary>Confirms the guest received the commit for the proposed round.</summary>
    MatchStartReceipt = 33,
    /// <summary>Authorizes the guest to enter the countdown for a committed round.</summary>
    MatchStartActivate = 34,
    /// <summary>Confirms receipt of the proposed combat start schedule.</summary>
    CountdownDone = 35,
    /// <summary>Signals that the guest has initialized its local countdown.</summary>
    CountdownReady = 44,
    /// <summary>Requests a timing sample under the current start proposal.</summary>
    CountdownProbe = 45,
    /// <summary>Echoes the probe ID for the host's round-trip measurement.</summary>
    CountdownSample = 46,
    /// <summary>Supplies the measured delay for scheduling combat on the guest's local clock.</summary>
    CountdownSchedule = 47,
    /// <summary>Reports the guest owner's remaining transformation time to the host.</summary>
    BossTransformStarted = 39,
    /// <summary>Authorizes the accepting peer to enter the agreed arena session.</summary>
    EntryConfirmed = 40,
    /// <summary>Signals that the guest has finished the host boss's opening roar lock.</summary>
    BossViewerReady = 49
}

/// <summary>Identifies which preparation rule a tablet strike should change.</summary>
public enum TrialConfigTarget : byte {
    /// <summary>Switches each player's stock limit between three and five.</summary>
    Stocks = 1,
    /// <summary>Cycles the interval between Soul Jar drops.</summary>
    JarFrequency = 2,
    /// <summary>Toggles the boss identified by the request's argument.</summary>
    BossBit = 3,
    /// <summary>Cycles free rematches and first-to-two or first-to-three series.</summary>
    WinsTarget = 4
}

/// <summary>Identifies a transformation and its bit position in the enabled boss mask.</summary>
public enum BrawlBossKind : byte {
    /// <summary>Indicates that no boss transformation is selected.</summary>
    None = 0,
    /// <summary>Selects Hornet and her needle attacks.</summary>
    Hornet = 1,
    /// <summary>Selects the False Knight and his landing shockwaves.</summary>
    FalseKnight = 2,
    /// <summary>Selects Grimm and his flame attacks.</summary>
    Grimm = 3
}

/// <summary>Maps a player's input and movement state to a boss-specific move.</summary>
public enum BossAttackSlot : byte {
    /// <summary>Uses the grounded nail attack mapping.</summary>
    GroundAttack = 1,
    /// <summary>Uses the airborne nail attack mapping.</summary>
    AirAttack = 2,
    /// <summary>Uses the grounded spell mapping.</summary>
    GroundSpell = 3,
    /// <summary>Uses the airborne spell mapping.</summary>
    AirSpell = 4,
    /// <summary>Selects the boss's evasive move.</summary>
    Backstep = 5
}

// Host-authoritative diegetic match rules configured via arena stone tablets & nail levers.
// Pure C# so it is deterministically unit-testable in HybridSmoke without Unity.
/// <summary>Holds the host's preparation rules and their session-scoped revision.</summary>
public sealed class TrialMatchConfig {
    /// <summary>Starting lives per player, either three or five.</summary>
    public byte MaxStocks { get; private set; } = 3;
    /// <summary>Drop interval preset, from rare (0) through standard (1) to frequent (2).</summary>
    public byte JarFrequencyTier { get; private set; } = 1; // 0: Rare (35-40s), 1: Default (20-25s), 2: Mayhem (10-12s)
    /// <summary>Bit set of transformations available to newly spawned jars.</summary>
    public ulong EnabledBossMask { get; private set; }
    /// <summary>Wins needed to finish the series, or zero for free rematches.</summary>
    public byte WinsTarget { get; private set; } // 0: Infinite free rematch, 2: First-to-2 (Bo3), 3: First-to-3 (Bo5)
    /// <summary>Identifies the arena visit that owns these rules.</summary>
    public uint SessionId { get; private set; }
    /// <summary>Orders rule updates within the current visit.</summary>
    public uint Revision { get; private set; }

    /// <summary>Whether disabling all bosses has also disabled jar spawns.</summary>
    public bool IsPureKnightMode => EnabledBossMask == 0UL;

    /// <summary>Returns the boss's mask bit, or zero for no boss or an out-of-range index.</summary>
    public static ulong BitFor(BrawlBossKind kind) =>
        kind == BrawlBossKind.None || (int)kind >= 64 ? 0UL : (1UL << (int)kind);

    /// <summary>Maps values below two to free play and caps larger targets at three wins.</summary>
    public static byte NormalizeWinsTarget(byte raw) => raw == 2 ? (byte)2 : (raw >= 3 ? (byte)3 : (byte)0);

    /// <summary>Advances from free play to two wins, then three wins, then free play.</summary>
    public static byte CycleWinsTarget(byte current) => current switch {
        0 => 2,
        2 => 3,
        _ => 0
    };

    /// <summary>Advances to the next host session with every registered boss enabled.</summary>
    public void Reset(ulong registeredBossMask) {
        ResetForSession(SessionId + 1u, registeredBossMask, isHost: true);
    }

    // PR-06: Session-scoped reset so a prior aborted entry can never leave Guest with a higher Revision
    // than Host's next session baseline.
    /// <summary>Restores default rules and initializes the revision to one for hosts and zero for guests.</summary>
    public void ResetForSession(uint sessionId, ulong registeredBossMask, bool isHost) {
        SessionId = sessionId;
        MaxStocks = 3;
        JarFrequencyTier = 1;
        EnabledBossMask = registeredBossMask;
        WinsTarget = 0;
        Revision = isHost ? 1u : 0u;
    }

    /// <summary>Applies normalized host rules unless the supplied session or revision is stale.</summary>
    public bool ApplySync(byte maxStocks, byte jarFrequencyTier, ulong enabledBossMask, byte winsTarget = 0,
        uint? revision = null, uint? sessionId = null) {
        // PR-06 / P1-1: Within a bound session, reject mismatched older sessions; when SessionId == 0
        // (fresh/reconnected peer) or a strictly newer session arrives, adopt it and reset Revision baseline.
        if (sessionId.HasValue && sessionId.Value != 0) {
            if (SessionId == 0) {
                SessionId = sessionId.Value;
                Revision = 0u;
            } else if (sessionId.Value < SessionId) {
                return false;
            } else if (sessionId.Value > SessionId) {
                SessionId = sessionId.Value;
                Revision = 0u;
            }
        }
        // Within the same session, reject stale out-of-order ConfigSync packets with an older revision.
        if (revision.HasValue && revision.Value != 0 && revision.Value < Revision) {
            return false;
        }
        byte nextStocks = maxStocks >= 5 ? (byte)5 : (byte)3;
        byte nextTier = (byte)(jarFrequencyTier % 3);
        byte nextWins = NormalizeWinsTarget(winsTarget);
        bool changed = nextStocks != MaxStocks || nextTier != JarFrequencyTier ||
            enabledBossMask != EnabledBossMask || nextWins != WinsTarget;
        MaxStocks = nextStocks;
        JarFrequencyTier = nextTier;
        EnabledBossMask = enabledBossMask;
        WinsTarget = nextWins;
        if (revision.HasValue && revision.Value != 0) Revision = revision.Value;
        else if (changed) Revision++;
        return true;
    }

    /// <summary>Checks whether a valid transformation is in the current pool.</summary>
    public bool IsBossEnabled(BrawlBossKind kind) {
        ulong bit = BitFor(kind);
        return bit != 0UL && (EnabledBossMask & bit) != 0UL;
    }

    /// <summary>Applies one tablet strike, ignoring boss bits outside the registered pool.</summary>
    public void ApplyToggle(TrialConfigTarget target, byte arg, ulong registeredBossMask) {
        switch (target) {
            case TrialConfigTarget.Stocks:
                MaxStocks = MaxStocks == 3 ? (byte)5 : (byte)3;
                Revision++;
                break;

            case TrialConfigTarget.JarFrequency:
                JarFrequencyTier = (byte)((JarFrequencyTier + 1) % 3);
                Revision++;
                break;

            case TrialConfigTarget.BossBit: {
                var kind = (BrawlBossKind)arg;
                ulong bit = BitFor(kind);
                if (bit != 0UL && (registeredBossMask & bit) != 0UL) {
                    EnabledBossMask ^= bit;
                    Revision++;
                }
                break;
            }

            case TrialConfigTarget.WinsTarget:
                WinsTarget = CycleWinsTarget(WinsTarget);
                Revision++;
                break;
        }
    }

    /// <summary>Returns the minimum and maximum delay in seconds for the selected drop preset.</summary>
    public (float minSeconds, float maxSeconds) GetJarInterval() => JarFrequencyTier switch {
        0 => (35f, 40f),
        2 => (10f, 12f),
        _ => (20f, 25f)
    };

    /// <summary>Wraps an index over enabled bosses in bit order, returning None for an empty pool.</summary>
    public BrawlBossKind PickRandomEnabledBoss(int randomIndex) {
        if (EnabledBossMask == 0UL) return BrawlBossKind.None;

        var enabled = new List<BrawlBossKind>(16);
        for (int i = 1; i < 64; i++) {
            if ((EnabledBossMask & (1UL << i)) != 0UL) {
                enabled.Add((BrawlBossKind)i);
            }
        }
        if (enabled.Count == 0) return BrawlBossKind.None;
        int idx = ((randomIndex % enabled.Count) + enabled.Count) % enabled.Count;
        return enabled[idx];
    }
}

// Groups local multi-hit spell bursts (e.g. Abyss Shriek 4 hits, Flukenest volley) into a single
// attacker-stamped burstId so network arrival jitter can never let one cast bypass the 40% cap.
/// <summary>Groups nearby spell hits under one sender-assigned ID for armor accounting.</summary>
public sealed class TrialCastBurstTracker {
    /// <summary>Maximum gap in seconds between hits sharing the same spell burst.</summary>
    public const float SpellBurstWindowSeconds = 0.22f;

    private uint _nextBurstId = 1;
    private uint _activeSpellBurstId;
    private float _lastSpellHitAt = float.NegativeInfinity;

    /// <summary>Returns a nonzero ID for a nail swing or the current spell burst using local time in seconds.</summary>
    public uint StampHit(bool isSpell, float localNow) {
        if (!isSpell) {
            uint id = _nextBurstId++;
            if (_nextBurstId == 0) _nextBurstId = 1;
            return id;
        }
        if (_activeSpellBurstId == 0 || localNow - _lastSpellHitAt > SpellBurstWindowSeconds) {
            _activeSpellBurstId = _nextBurstId++;
            if (_nextBurstId == 0) _nextBurstId = 1;
        }
        _lastSpellHitAt = localNow;
        return _activeSpellBurstId;
    }

    /// <summary>Forgets the active spell burst without reusing the previous ID counter.</summary>
    public void Reset() {
        _activeSpellBurstId = 0;
        _lastSpellHitAt = float.NegativeInfinity;
    }
}

// 2-float leaky bucket (0.14s hold) + per-cast burstId cap enforcing a strict 40% single-cast burst
// damage cap on Boss Armor even under arbitrary network arrival jitter.
// Drains at cap / 0.14s after the hold window so Quick Slash + Unbreakable Strength (32 dmg / 0.25s)
// never gets clipped, while multi-hit spell bursts (Abyss Shriek / Flukenest) stay strictly capped at 40%.
/// <summary>Tracks remaining boss armor and limits the damage from closely spaced or repeated hits.</summary>
public sealed class TrialArmorBucket {
    /// <summary>Time in seconds before recent spell damage begins to drain from the bucket.</summary>
    public const float HoldSeconds = 0.14f;
    /// <summary>Time in seconds to drain a full bucket after the hold ends.</summary>
    public const float DrainWindowSeconds = 0.14f;
    /// <summary>Fraction of maximum armor allowed per burst before rounding down.</summary>
    public const float BurstCapFraction = 0.40f;

    /// <summary>Armor points granted at the start of the transformation.</summary>
    public int MaxHp { get; private set; }
    /// <summary>Armor points left after accepted hits.</summary>
    public int CurrentHp { get; private set; }
    private float _recentBurst;
    private float _lastHitAt = float.NegativeInfinity;
    private readonly List<(uint BurstId, float SenderAt)> _recentNailHits = new(16);
    private readonly Dictionary<uint, int> _castDamageByBurstId = new();
    private readonly Queue<uint> _castOrder = new();

    /// <summary>Remaining armor as a fraction between zero and one.</summary>
    public float Ratio => MaxHp > 0 ? Math.Max(0f, Math.Min(1f, CurrentHp / (float)MaxHp)) : 0f;
    /// <summary>Whether the armor has no hit points left.</summary>
    public bool IsBroken => CurrentHp <= 0;

    /// <summary>Refills armor to at least one point and clears swing and burst histories.</summary>
    public void Reset(int maxHp) {
        MaxHp = Math.Max(1, maxHp);
        CurrentHp = MaxHp;
        _recentBurst = 0f;
        _lastHitAt = float.NegativeInfinity;
        _recentNailHits.Clear();
        _castDamageByBurstId.Clear();
        _castOrder.Clear();
    }

    /// <summary>Returns the armor points actually removed after timing, burst and remaining health limits.</summary>
    public int ApplyDamage(int rawDamage, float now, uint burstId = 0, bool isSpell = true, float? senderNow = null,
        float expiresAt = float.PositiveInfinity) {
        // The network queue can run before the owner updates the expired transformation this frame.
        if (now >= expiresAt || rawDamage <= 0 || CurrentHp <= 0) return 0;

        float cap = Math.Max(1f, MaxHp * BurstCapFraction);
        int intCap = Math.Max(1, (int)Math.Floor(cap + 0.0001f));

        // 1) Strict per-cast cap (jitter-immune): all hits from the same attacker castId share one 40% cap.
        int castRemaining = rawDamage;
        if (burstId != 0) {
            _castDamageByBurstId.TryGetValue(burstId, out int already);
            castRemaining = Math.Max(0, intCap - already);
            if (castRemaining <= 0) return 0;
        }

        // TC-03: Distinct nail swings with valid bidirectional sender spacing (>= 0.14s) are never
        // dropped by out-of-order arrival or packet bunching, while still enforcing duplicates & 40% cap.
        if (!isSpell && burstId != 0) {
            if (senderNow.HasValue) {
                for (int i = 0; i < _recentNailHits.Count; i++) {
                    var prev = _recentNailHits[i];
                    if (prev.BurstId == burstId || Math.Abs(senderNow.Value - prev.SenderAt) < 0.14f) {
                        return 0;
                    }
                }
            }
            int nailApplied = Math.Min(Math.Min(rawDamage, castRemaining), CurrentHp);
            if (nailApplied <= 0) return 0;
            if (senderNow.HasValue) {
                _recentNailHits.Add((burstId, senderNow.Value));
                if (_recentNailHits.Count > 16) _recentNailHits.RemoveAt(0);
            }
            CurrentHp -= nailApplied;
            RecordBurstDamage(burstId, nailApplied);
            return nailApplied;
        }

        // 2) Time-based leaky bucket for spells and untagged bursts (defends multi-hit spells while preserving Quick Slash).
        if (float.IsNegativeInfinity(_lastHitAt)) {
            _recentBurst = 0f;
        } else {
            float dt = Math.Max(0f, now - _lastHitAt);
            if (dt > HoldSeconds) {
                float drain = (dt - HoldSeconds) * (cap / DrainWindowSeconds);
                _recentBurst = Math.Max(0f, _recentBurst - drain);
            }
        }
        _lastHitAt = now;

        float room = Math.Max(0f, cap - _recentBurst);
        int applied = (int)Math.Floor(Math.Min(Math.Min(rawDamage, castRemaining), room) + 0.0001f);
        if (applied <= 0) return 0;

        applied = Math.Min(applied, CurrentHp);
        _recentBurst += applied;
        CurrentHp -= applied;

        if (burstId != 0) RecordBurstDamage(burstId, applied);
        return applied;
    }

    private void RecordBurstDamage(uint burstId, int applied) {
        if (!_castDamageByBurstId.ContainsKey(burstId)) {
            _castOrder.Enqueue(burstId);
            while (_castOrder.Count > 16) {
                _castDamageByBurstId.Remove(_castOrder.Dequeue());
            }
        }
        _castDamageByBurstId.TryGetValue(burstId, out int prev);
        _castDamageByBurstId[burstId] = prev + applied;
    }
}

// Host-authoritative 4-hit Boss Soul Jar state machine with per-player 0.25s hit cooldown
// so Player B can legitimately steal the 4th hit immediately after Player A's 3rd hit.
/// <summary>Tracks one host-controlled Soul Jar and independent strike timing for each player.</summary>
public sealed class TrialJarState {
    /// <summary>Number of accepted strikes required to shatter a new jar.</summary>
    public const int MaxHits = 4;
    /// <summary>Minimum time in seconds between strikes by the same player.</summary>
    public const float HitCooldown = 0.25f;
    /// <summary>Duration of the drop and bounce before strikes count, in seconds.</summary>
    public const float LandingDelaySeconds = 0.67f; // 0.55s drop + 0.12s glass micro-bounce
    /// <summary>Time a landed jar remains available before automatic removal, in seconds.</summary>
    public const float DespawnSeconds = 15f;
    /// <summary>Shortest wait in seconds for the standard drop preset.</summary>
    public const float MinSpawnInterval = 20f;
    /// <summary>Longest wait in seconds for the standard drop preset.</summary>
    public const float MaxSpawnInterval = 25f;

    // A host-accepted hit proves both the drop and the bounce have already finished.
    /// <summary>Checks whether a remaining-hit report proves that a surviving jar has been struck.</summary>
    public static bool HasLandedFromHitCount(int remaining) => remaining > 0 && remaining < MaxHits;

    /// <summary>Identifies the latest spawn so delayed hits cannot affect the next jar.</summary>
    public int JarId { get; private set; }
    /// <summary>Whether a jar is falling or available for strikes.</summary>
    public bool Active { get; private set; }
    /// <summary>Number of additional accepted strikes needed to claim the transformation.</summary>
    public int HitsRemaining { get; private set; }
    /// <summary>Host clock time in seconds when the current drop began.</summary>
    public float SpawnedAt { get; private set; }
    /// <summary>Earliest host clock time in seconds for another drop.</summary>
    public float NextSpawnAt { get; private set; }
    /// <summary>Horizontal world coordinate of the most recent spawn.</summary>
    public float SpawnX { get; private set; }
    private readonly Dictionary<ushort, float> _lastHitByPlayer = new();
    private readonly Dictionary<ushort, List<(uint Seq, float SenderAt)>> _senderHitsByPlayer = new();

    /// <summary>Retires the current jar and schedules a new one at least one second later.</summary>
    public void ScheduleNext(float now, float offsetSeconds) {
        Active = false;
        HitsRemaining = 0;
        _lastHitByPlayer.Clear();
        _senderHitsByPlayer.Clear();
        NextSpawnAt = now + Math.Max(1f, offsetSeconds);
    }

    /// <summary>Starts a due drop if transformations are enabled and neither a jar nor a boss is active.</summary>
    public bool TrySpawn(float now, bool bossActive, float spawnX, bool pureKnightMode = false) {
        if (pureKnightMode || bossActive || Active || now < NextSpawnAt) return false;
        JarId++;
        Active = true;
        HitsRemaining = MaxHits;
        SpawnedAt = now;
        _lastHitByPlayer.Clear();
        _senderHitsByPlayer.Clear();
        SpawnX = spawnX;
        return true;
    }

    /// <summary>Retires a jar past its landed lifetime and schedules the next drop.</summary>
    public bool CheckExpired(float now, float nextInterval) {
        if (!Active || now - SpawnedAt < LandingDelaySeconds + DespawnSeconds) return false;
        ScheduleNext(now, nextInterval);
        return true;
    }

    // Returns true if this hit broke the jar (caller becomes the single authoritative boss winner).
    // TC-09: Allows legitimate >= 0.25s sender hits even when earlier hits were delayed and later hits arrive
    // out of order (e.g. [10.00, 10.52, 10.26] within a jar's valid active lifetime), while still blocking
    // duplicate hitSeq, < 0.25s double-taps, and forged spans exceeding the jar's elapsed active lifetime + 0.35s drift.
    /// <summary>Reports hit acceptance separately and returns true only for the shattering strike.</summary>
    public bool TryRegisterHit(int jarId, ushort playerId, float now, out bool accepted,
        float? senderNow = null, uint hitSeq = 0) {
        accepted = false;
        if (!Active || jarId != JarId || HitsRemaining <= 0) return false;
        float age = now - SpawnedAt;
        if (age < LandingDelaySeconds || age >= LandingDelaySeconds + DespawnSeconds) return false;

        bool hasPrevHost = _lastHitByPlayer.TryGetValue(playerId, out float lastHostAt);
        if (senderNow.HasValue) {
            float minSender = senderNow.Value;
            float maxSender = senderNow.Value;
            if (_senderHitsByPlayer.TryGetValue(playerId, out var priorHits)) {
                for (int i = 0; i < priorHits.Count; i++) {
                    var prev = priorHits[i];
                    if ((hitSeq != 0 && prev.Seq == hitSeq) ||
                        Math.Abs(senderNow.Value - prev.SenderAt) < HitCooldown) {
                        return false;
                    }
                    if (prev.SenderAt < minSender) minSender = prev.SenderAt;
                    if (prev.SenderAt > maxSender) maxSender = prev.SenderAt;
                }
            }
            float activeLifetime = age - LandingDelaySeconds;
            if (maxSender - minSender > activeLifetime + 0.35f) {
                return false;
            }
        } else if (hasPrevHost && now - lastHostAt < HitCooldown) {
            return false;
        }

        accepted = true;
        _lastHitByPlayer[playerId] = now;
        if (senderNow.HasValue) {
            if (!_senderHitsByPlayer.TryGetValue(playerId, out var list)) {
                list = new List<(uint, float)>(8);
                _senderHitsByPlayer[playerId] = list;
            }
            list.Add((hitSeq, senderNow.Value));
        }
        HitsRemaining--;
        if (HitsRemaining == 0) {
            Active = false;
            return true;
        }
        return false;
    }
}

// One clock for the launch, every mask and the descent. Never round an interval per mask.
internal static class TrialStockRefill {
    internal const float LaunchSeconds = 0.35f;
    internal const float RefillSeconds = 1.15f;
    internal const float TotalSeconds = LaunchSeconds + RefillSeconds;

    internal static int MasksDue(float elapsed, int total) {
        if (elapsed >= TotalSeconds) return total;
        if (elapsed < LaunchSeconds || total <= 1) return 0;
        int steps = (int)((elapsed - LaunchSeconds) * (total - 1) / RefillSeconds);
        return Math.Min(total - 1, 1 + steps);
    }

    internal static float Descent(float elapsed, int total) {
        int intervals = Math.Max(1, total - 1);
        float duration = RefillSeconds * Math.Min(3, intervals) / intervals;
        return Math.Max(0f, Math.Min(1f, 1f - (TotalSeconds - elapsed) / duration));
    }
}

// Pure C# stock tracker (default 3 stocks, configurable 3 or 5).
/// <summary>Tracks the local and remote lives remaining in a round.</summary>
public sealed class TrialStockState {
    /// <summary>Initial stock count and upper bound for remote updates.</summary>
    public int MaxStocks { get; private set; } = 3;
    /// <summary>Lives the local player has left, including the current life.</summary>
    public int LocalStocks { get; private set; } = 3;
    /// <summary>Last accepted stock count for the opponent.</summary>
    public int RemoteStocks { get; private set; } = 3;

    /// <summary>Starts both players with five stocks for inputs of five or more, otherwise three.</summary>
    public void Reset(int stocks = 3) {
        MaxStocks = stocks >= 5 ? 5 : 3;
        LocalStocks = MaxStocks;
        RemoteStocks = MaxStocks;
    }

    // Returns true if stocks remain (trigger 1.5s refill); false if final stock depleted (match over).
    /// <summary>Spends a life and returns whether the local player can refill for another one.</summary>
    public bool ConsumeLocalStock() {
        if (LocalStocks <= 1) {
            LocalStocks = 0;
            return false;
        }
        LocalStocks--;
        return true;
    }

    /// <summary>Clamps the opponent's reported lives to the round's allowed range.</summary>
    public void SetRemoteStocks(int stocks) {
        RemoteStocks = Math.Max(0, Math.Min(MaxStocks, stocks));
    }
}

// Pure C# GLSL-style edge ramp for TrialStockHud diamond icons (replaces broken Unity Mathf.SmoothStep(edge0, edge1, x)).
/// <summary>Computes coverage for stock diamonds independently of Unity rendering.</summary>
public static class TrialDiamondMask {
    /// <summary>Returns a smooth ramp between the two edges, using a step when the edges coincide.</summary>
    public static float SmoothEdge(float edge0, float edge1, float x) {
        float denom = edge1 - edge0;
        if (Math.Abs(denom) < 1e-6f) return x >= edge1 ? 1f : 0f;
        float t = Math.Max(0f, Math.Min(1f, (x - edge0) / denom));
        return t * t * (3f - 2f * t);
    }

    // dx, dy in [0, 1] (normalized distance from center along each axis).
    /// <summary>Returns filled or outlined diamond opacity from normalized distances to its center.</summary>
    public static float EvaluateAlpha(float dx, float dy, bool filled) {
        float d = Math.Abs(dx) + Math.Abs(dy);
        if (filled) {
            return 1f - SmoothEdge(0.78f, 0.95f, d);
        }
        return (1f - SmoothEdge(0.82f, 0.95f, d)) * SmoothEdge(0.56f, 0.68f, d);
    }
}

// Host-authoritative "Filling Soul Vessel" series state machine (∞ free rematch / First-to-2 / First-to-3).
/// <summary>Tracks host-issued scores, provisional results and award eligibility across rematches.</summary>
public sealed class TrialSeriesState {
    /// <summary>Number of victories required to end the series, or zero in free play.</summary>
    public byte WinsTarget { get; private set; }
    /// <summary>Host victories in the current score snapshot, including any provisional result.</summary>
    public byte HostWins { get; private set; }
    /// <summary>Guest victories in the current score snapshot, including any provisional result.</summary>
    public byte GuestWins { get; private set; }
    /// <summary>Whether a winner is known for the latest recorded round.</summary>
    public bool HasLastWinner { get; private set; }
    /// <summary>Whether the most recently recorded winner was the host, when known.</summary>
    public bool LastWinnerIsHost { get; private set; }
    /// <summary>Whether a victory effect is queued for the preparation room.</summary>
    public bool PendingAwardAnimation { get; private set; }
    /// <summary>Orders host score snapshots, including corrections and resets.</summary>
    public uint ScoreSeq { get; private set; }
    /// <summary>Round that last contributed a recorded result, or zero if none is tracked.</summary>
    public uint LastScoredMatchGen { get; private set; }
    /// <summary>Round awaiting settlement, or zero when no receipt is pending.</summary>
    public uint PendingOutcomeGen { get; private set; }
    /// <summary>Last round whose result or cancellation was settled.</summary>
    public uint SettledMatchGen { get; private set; }
    /// <summary>Whether the current result is still subject to confirmation or cancellation.</summary>
    public bool AwaitingOutcomeReceipt => PendingOutcomeGen != 0u;
    private float _receiptDeadline;

    /// <summary>Whether the recorded scores reach the target, even if the last win is provisional.</summary>
    public bool IsSeriesComplete => WinsTarget > 0 && (HostWins >= WinsTarget || GuestWins >= WinsTarget);
    /// <summary>Whether the host needs one more win in an unfinished series.</summary>
    public bool IsHostMatchPoint => WinsTarget > 0 && !IsSeriesComplete && HostWins == WinsTarget - 1;
    /// <summary>Whether the guest needs one more win in an unfinished series.</summary>
    public bool IsGuestMatchPoint => WinsTarget > 0 && !IsSeriesComplete && GuestWins == WinsTarget - 1;
    /// <summary>Whether the host has reached the target in the recorded score.</summary>
    public bool IsHostChampion => IsSeriesComplete && HostWins >= WinsTarget;
    /// <summary>Whether the guest has reached the target in the recorded score.</summary>
    public bool IsGuestChampion => IsSeriesComplete && GuestWins >= WinsTarget;

    // The wire snapshot includes an unconfirmed round. Only light the sockets that cannot be voided.
    /// <summary>Whether the series winner can be shown after settlement.</summary>
    public bool CanShowChampion => IsSeriesComplete && !AwaitingOutcomeReceipt;
    /// <summary>Whether a queued win can now be animated for a known winner.</summary>
    public bool CanPlayAward => PendingAwardAnimation && HasLastWinner && WinsTarget > 0 && !AwaitingOutcomeReceipt;

    /// <summary>Returns the requested player's display count after withholding an unconfirmed point.</summary>
    public int VisibleWins(bool host) {
        int count = host ? HostWins : GuestWins;
        bool provisional = AwaitingOutcomeReceipt && LastScoredMatchGen == PendingOutcomeGen &&
            HasLastWinner && LastWinnerIsHost == host;
        return provisional ? Math.Max(0, count - 1) : count;
    }

    private readonly Dictionary<uint, bool> _scoredMatchWinners = new();
    private readonly HashSet<uint> _voidedMatchGens = new();

    /// <summary>Clears scores, rule target, sequence and cancellation history for a new arena visit.</summary>
    public void ResetForSession() {
        ScoreSeq = 0u;
        WinsTarget = 0;
        HostWins = 0;
        GuestWins = 0;
        HasLastWinner = false;
        LastWinnerIsHost = false;
        PendingAwardAnimation = false;
        ResetMatchGuards();
    }

    /// <summary>Changes the series format and clears scores only when no outcome is awaiting settlement.</summary>
    public void SetTarget(byte winsTarget) {
        if (AwaitingOutcomeReceipt) return;
        WinsTarget = TrialMatchConfig.NormalizeWinsTarget(winsTarget);
        ResetScores();
    }

    /// <summary>Clears points and award state while advancing the host score sequence.</summary>
    public void ResetScores() {
        HostWins = 0;
        GuestWins = 0;
        HasLastWinner = false;
        LastWinnerIsHost = false;
        PendingAwardAnimation = false;
        _scoredMatchWinners.Clear();
        LastScoredMatchGen = 0u;
        ScoreSeq++;
    }

    // TC-01 & TC-12: Host is the SOLE issuer of ScoreSeq & round scoring. Guest ONLY calls SyncFromHost()
    // with the authoritative snapshot carried by MatchEnd / ConfigSync so first-round wins can NEVER be
    // double-counted or outrun Host's ScoreSeq.
    /// <summary>Adopts a host score snapshot and rejects older numbered snapshots in the same session.</summary>
    public bool SyncFromHost(byte winsTarget, byte hostWins, byte guestWins,
        bool hasLastWinner, bool lastWinnerIsHost, bool pendingAward,
        uint? scoreSeq = null, bool newSession = false, uint? lastScoredMatchGen = null) {
        if (newSession) {
            ScoreSeq = 0u;
            ResetMatchGuards();
        }
        if (scoreSeq.HasValue && scoreSeq.Value != 0 && scoreSeq.Value < ScoreSeq) {
            return false;
        }
        if (scoreSeq.HasValue && scoreSeq.Value != 0) ScoreSeq = scoreSeq.Value;
        if (lastScoredMatchGen.HasValue) LastScoredMatchGen = lastScoredMatchGen.Value;

        WinsTarget = TrialMatchConfig.NormalizeWinsTarget(winsTarget);
        if (WinsTarget == 0) {
            HostWins = 0;
            GuestWins = 0;
            HasLastWinner = hasLastWinner;
            LastWinnerIsHost = lastWinnerIsHost;
            PendingAwardAnimation = false;
            return true;
        }
        HostWins = Math.Min(hostWins, WinsTarget);
        GuestWins = Math.Min(guestWins, WinsTarget);
        HasLastWinner = hasLastWinner;
        LastWinnerIsHost = lastWinnerIsHost;
        PendingAwardAnimation = pendingAward && hasLastWinner && (lastWinnerIsHost ? HostWins > 0 : GuestWins > 0);
        return true;
    }

    // A surviving guest also observes the end through a zero-stock report or the next prep snapshot.
    // Repeated packets must never extend this deadline.
    /// <summary>Starts the guest's three-second result wait without extending an existing deadline.</summary>
    public static void ObserveMatchEnd(float now, ref bool waiting, ref float deadline) {
        if (waiting) return;
        waiting = true;
        deadline = now + 3f;
    }

    // Host waits for the guest's decision. Guest waits for that decision to appear in a host snapshot.
    /// <summary>Starts the settlement deadline for a new nonzero round.</summary>
    public void AwaitOutcomeReceipt(uint matchGen, float now) {
        if (matchGen == 0u || matchGen == PendingOutcomeGen || matchGen == SettledMatchGen) return;
        PendingOutcomeGen = matchGen;
        _receiptDeadline = now + 12f;
    }

    /// <summary>Whether local time in seconds has reached the pending result's deadline.</summary>
    public bool OutcomeReceiptExpired(float now) => AwaitingOutcomeReceipt && now >= _receiptDeadline;

    /// <summary>Checks that a host snapshot settles the expected round or advances the settled state.</summary>
    public bool CanApplyOutcomeSnapshot(uint settledMatchGen) =>
        AwaitingOutcomeReceipt ? settledMatchGen == PendingOutcomeGen : settledMatchGen >= SettledMatchGen;

    /// <summary>Settles a matching pending round only before its receipt deadline.</summary>
    public bool ConfirmOutcome(uint matchGen, float now) {
        if (OutcomeReceiptExpired(now)) return false;
        return SettleOutcome(matchGen);
    }

    private bool SettleOutcome(uint matchGen) {
        if (!AwaitingOutcomeReceipt || PendingOutcomeGen != matchGen) return false;
        SettledMatchGen = matchGen;
        PendingOutcomeGen = 0u;
        return true;
    }

    // A timeout can arrive before the host has received the final stock update. The currently
    // playing round may be cancelled then, but a rejected proposal must never reserve a future ID.
    /// <summary>Voids the current active or pending round without reserving an unplayed round ID.</summary>
    public bool TryAbortPlayedMatch(uint matchGen, uint currentGen, bool playing, float now) {
        if (OutcomeReceiptExpired(now) || matchGen == 0u || matchGen != currentGen || matchGen == SettledMatchGen ||
            (!playing && matchGen != PendingOutcomeGen)) return false;
        if (_scoredMatchWinners.ContainsKey(matchGen)) return VoidMatch(matchGen);
        if (!playing || !_voidedMatchGens.Add(matchGen)) return false;
        SettledMatchGen = matchGen;
        PendingOutcomeGen = 0u;
        ScoreSeq++;
        return true;
    }

    /// <summary>Retracts a recorded round once and publishes a corrected score sequence.</summary>
    public bool VoidMatch(uint matchGen) {
        if (matchGen == SettledMatchGen) return false;
        if (!_scoredMatchWinners.TryGetValue(matchGen, out bool scoredHostWon)) return false;
        if (matchGen == 0 || !_voidedMatchGens.Add(matchGen)) return false;
        _scoredMatchWinners.Remove(matchGen);
        if (scoredHostWon && HostWins > 0) HostWins--;
        else if (!scoredHostWon && GuestWins > 0) GuestWins--;
        if (LastScoredMatchGen == matchGen) {
            LastScoredMatchGen = 0u;
            PendingAwardAnimation = false;
            HasLastWinner = false;
        }
        SettleOutcome(matchGen);
        ScoreSeq++;
        return true;
    }

    /// <summary>Records a victory and returns whether it completed a finite series.</summary>
    public bool RecordRoundWin(bool hostWon, uint matchGen = 0, float now = 0f) {
        if (IsSeriesComplete && AwaitingOutcomeReceipt) return false;
        if (matchGen != 0 && (_voidedMatchGens.Contains(matchGen) || _scoredMatchWinners.ContainsKey(matchGen))) {
            return false;
        }
        AwaitOutcomeReceipt(matchGen, now);
        if (WinsTarget == 0) {
            if (matchGen != 0) {
                _scoredMatchWinners[matchGen] = hostWon;
                LastScoredMatchGen = matchGen;
            }
            HasLastWinner = true;
            LastWinnerIsHost = hostWon;
            PendingAwardAnimation = false;
            ScoreSeq++;
            return false;
        }
        if (IsSeriesComplete) {
            ResetScores();
        }
        if (matchGen != 0) {
            _scoredMatchWinners[matchGen] = hostWon;
            LastScoredMatchGen = matchGen;
        }
        if (hostWon) HostWins = (byte)Math.Min(WinsTarget, HostWins + 1);
        else GuestWins = (byte)Math.Min(WinsTarget, GuestWins + 1);
        HasLastWinner = true;
        LastWinnerIsHost = hostWon;
        PendingAwardAnimation = true;
        ScoreSeq++;
        return IsSeriesComplete;
    }

    /// <summary>Clears receipt deadlines and per-round scoring history without resetting point totals.</summary>
    public void ResetMatchGuards() {
        PendingOutcomeGen = SettledMatchGen = 0u;
        _receiptDeadline = 0f;
        LastScoredMatchGen = 0u;
        _scoredMatchWinners.Clear();
        _voidedMatchGens.Clear();
    }

    /// <summary>Clears the queued effect once it is played or skipped.</summary>
    public void ConsumeAwardAnimation() => PendingAwardAnimation = false;

    // Called when both rivals Ready up for the next round: clears completed series sockets for a fresh set.
    /// <summary>Opens a fresh series only after the previous championship is settled.</summary>
    public bool ResetIfCompletedForNewMatch() {
        if (AwaitingOutcomeReceipt || !IsSeriesComplete) return false;
        ResetScores();
        return true;
    }
}

// PR-02: Collision-free charm loadout comparison replacing integer polynomial hashing.
/// <summary>Compares complete equipped charm lists together with their overcharm state.</summary>
public static class TrialCharmSnapshot {
    /// <summary>Copies and sorts equipped charm IDs without changing the live equipment order.</summary>
    public static List<int> Capture(IList<int> equippedCharms) {
        var copy = new List<int>();
        if (equippedCharms != null) {
            for (int i = 0; i < equippedCharms.Count; i++) copy.Add(equippedCharms[i]);
            copy.Sort();
        }
        return copy;
    }

    /// <summary>Compares two ordered charm snapshots and their overcharm flags, treating null lists as empty.</summary>
    public static bool Equals(IReadOnlyList<int> a, bool overA, IReadOnlyList<int> b, bool overB) {
        if (overA != overB) return false;
        int ca = a?.Count ?? 0;
        int cb = b?.Count ?? 0;
        if (ca != cb) return false;
        for (int i = 0; i < ca; i++) {
            if (a[i] != b[i]) return false;
        }
        return true;
    }
}

// Host starts the guest's transformation before the guest receives it. The first
// owner sample may correct this provisional deadline. Subsequent samples can only
// shorten it, so delayed actions and retransmitted acknowledgements cannot renew it.
internal sealed class TrialBossClock {
    internal const float MaxStartSkew = 1.5f;
    private const float ViewerTimeout = 3f;
    private const float ViewerRetry = 0.25f;
    internal float EndsAt { get; private set; }
    private float _latestEnd;
    private float _duration;
    private bool _active;
    internal bool WaitingForViewer { get; private set; }
    private float _viewerDeadline;
    private float _nextReady;
    private int _readyAttempts;

    internal void Start(float now, float duration, bool waitingForGuest,
        bool waitForViewer = false, bool notifyOwner = false) {
        _active = true;
        WaitingForViewer = waitForViewer;
        _viewerDeadline = now + Math.Min(duration, ViewerTimeout);
        _nextReady = now;
        _readyAttempts = notifyOwner ? 4 : 0;
        _duration = duration;
        EndsAt = now + duration;
        _latestEnd = EndsAt + (waitingForGuest ? MaxStartSkew : 0f);
    }

    internal bool ObserveOwner(float now, float remaining) {
        if (!_active || now >= EndsAt || !(remaining >= 0f && remaining <= _duration)) return false;
        EndsAt = _latestEnd = Math.Min(_latestEnd, now + remaining);
        return now < EndsAt;
    }

    // A host-controlled boss must not spend its opening move on a peer still in roar immunity.
    // No receipt may restart a transformation or extend its absolute deadline.
    internal bool TakeViewerReady(float now, bool roaring) {
        if (!_active || _readyAttempts == 0 || roaring || now < _nextReady ||
            now >= _viewerDeadline || now >= EndsAt) return false;
        _readyAttempts--;
        _nextReady = now + ViewerRetry;
        return true;
    }

    internal bool ViewerTimedOut(float now) => _active && WaitingForViewer && now >= _viewerDeadline;

    internal void ConfirmViewer(float now) {
        if (_active && now < _viewerDeadline && now < EndsAt) WaitingForViewer = false;
    }

    internal void Stop() {
        _active = false;
        WaitingForViewer = false;
        _readyAttempts = 0;
    }
}

internal static class TrialBossTransition {
    // A UI event may be ignored (e.g. the corresponding FSM was torn down).
    // Never spin on a mask count that the recipient cannot advance.
    internal static bool FillMasks(int target, Func<int> count, Action add) {
        int available = count();
        while (available < target) {
            add();
            int updated = count();
            if (updated <= available) return false;
            available = updated;
        }
        return true;
    }

    internal static bool AcceptTransform(bool fighting, bool finishing, bool countdown, uint current,
        uint incoming, bool alreadyExpired, bool validOwner, bool enabled) =>
        fighting && !finishing && !countdown && incoming > current &&
        !alreadyExpired && validOwner && enabled;
}

// The owner samples its time left when pressing the button. If the viewer's
// monotonic deadline is closer, advance BOTH the telegraph and the active window.
internal readonly struct TrialStrikeTiming {
    internal readonly float Windup;
    internal readonly float Duration;
    internal bool CanStart => Duration > Windup;

    internal TrialStrikeTiming(float remaining, float age, float windup, float duration) {
        Windup = Math.Max(0f, windup - age);
        Duration = Math.Max(0f, Math.Min(remaining, duration) - age);
    }
}

// Hero vertical motion that the game would otherwise overwrite or cut short.
internal static class TrialBossMotion {
    private const float FalseKnightLeap = 19.8f;
    // The standing hero's position is 1.39 above the floor. Ground shocks reach a little over it, so that
    // standing still is hit and a small hop already clears them.
    internal const float FloorShockTop = 1.95f;

    internal static float LeapSpeed(float vy) => Math.Max(vy, FalseKnightLeap);

    internal static bool KeepsRise(float vy, bool bossAttacking, bool knockedBack) =>
        vy > 0f && (bossAttacking || knockedBack);

    // The flame orbs belong to the top of the uppercut. Recovery starts after them, with an upper limit in case
    // the rise never ends.
    internal static float UppercutEnd(float end, float elapsed, float vy, bool orbsFired) =>
        orbsFired || vy <= 0.1f || elapsed >= 1.2f ? end : Math.Max(end, elapsed + 0.08f);
}

// Relative positions at the ends of one frame. Clip the segment before testing
// it so a target behind a wall or below the floor cannot be hit.
internal static class TrialProjectileSweep {
    internal static float BallisticHeight(float speed, float gravity, float age) =>
        age * (speed - 0.5f * gravity * age);

    internal static float StartFraction(float previous, float now, float activeAt) {
        if (now <= previous) return 1f;
        return Math.Min(1f, Math.Max(0f, (activeAt - previous) / (now - previous)));
    }

    internal static bool Circle(float x, float y, float endX, float endY, float radius, float limit) {
        float dx = endX - x, dy = endY - y;
        float length = dx * dx + dy * dy;
        float t = length > 0f ? Math.Max(0f, Math.Min(limit, -(x * dx + y * dy) / length)) : 0f;
        x += t * dx;
        y += t * dy;
        return x * x + y * y <= radius * radius;
    }

    internal static bool Wave(float x, float y, float endX, float endY, float limit) {
        float start = 0f;
        return Clip(x, endX - x, -0.95f, 0.95f, ref start, ref limit) &&
               Clip(y, endY - y, -0.4f, TrialBossMotion.FloorShockTop, ref start, ref limit);
    }

    internal static bool Box(float x, float y, float endX, float endY, float w, float h) {
        float start = 0f, end = 1f;
        return Clip(x, endX - x, -w, w, ref start, ref end) &&
               Clip(y, endY - y, -h, h, ref start, ref end);
    }

    private static bool Clip(float p, float delta, float min, float max, ref float start, ref float end) {
        if (delta == 0f) return p >= min && p <= max;
        float a = (min - p) / delta, b = (max - p) / delta;
        start = Math.Max(start, Math.Min(a, b));
        end = Math.Min(end, Math.Max(a, b));
        return start <= end;
    }
}

// Sample the moving target relative to the moving strike. Only the part of each
// frame inside the active interval can deal damage, even if both endpoints miss.
internal struct TrialStrikeSweep {
    private float _x, _y, _time;
    private bool _sampled;

    internal bool Step(float now, float x, float y, float start, float end, float halfWidth, float halfHeight,
        bool circle = false) {
        float previous = _sampled ? _time : now;
        float x0 = _sampled ? _x : x, y0 = _sampled ? _y : y;
        _time = now;
        _x = x;
        _y = y;
        _sampled = true;
        if (start >= end || previous >= end || now < start || now < previous) return false;

        float a = TrialProjectileSweep.StartFraction(previous, now, start);
        float b = TrialProjectileSweep.StartFraction(previous, now, end);
        float dx = x - x0, dy = y - y0;
        float ax = x0 + dx * a, ay = y0 + dy * a, bx = x0 + dx * b, by = y0 + dy * b;
        return circle
            ? TrialProjectileSweep.Circle(ax, ay, bx, by, halfWidth, 1f)
            : TrialProjectileSweep.Box(ax, ay, bx, by, halfWidth, halfHeight);
    }
}

// Needle-space X is positive along the throw direction. Test relative motion
// separately on the way out and back, including the last frame before despawn.
internal static class TrialNeedlePath {
    internal const float Lifetime = 0.72f;
    private const float Peak = Lifetime * 0.5f;
    private const float Radius = 1.25f;

    internal static float Distance(float age) =>
        age <= 0f || age >= Lifetime ? 0f : 11.5f * (float)Math.Sin(age / Lifetime * Math.PI);

    internal static bool SweptHit(float from, float to, float x0, float y0, float x1, float y1,
        out float hitDistance) {
        hitDistance = 0f;
        if (from >= Lifetime || to < from) return false;
        if (to > Lifetime) {
            float fraction = (Lifetime - from) / (to - from);
            x1 = x0 + (x1 - x0) * fraction;
            y1 = y0 + (y1 - y0) * fraction;
            to = Lifetime;
        }
        if (from < Peak && to > Peak) {
            float fraction = (Peak - from) / (to - from);
            float midX = x0 + (x1 - x0) * fraction;
            float midY = y0 + (y1 - y0) * fraction;
            return SegmentHit(Distance(from), Distance(Peak), x0, y0, midX, midY, out hitDistance) ||
                   SegmentHit(Distance(Peak), Distance(to), midX, midY, x1, y1, out hitDistance);
        }
        return SegmentHit(Distance(from), Distance(to), x0, y0, x1, y1, out hitDistance);
    }

    private static bool SegmentHit(float start, float end, float x0, float y0, float x1, float y1,
        out float hitDistance) {
        float x = x0 - start;
        float dx = x1 - end - x;
        float dy = y1 - y0;
        float lengthSquared = dx * dx + dy * dy;
        float t = lengthSquared > 0f ? Math.Max(0f, Math.Min(1f, -(x * dx + y0 * dy) / lengthSquared)) : 0f;
        float nearX = x + dx * t;
        float nearY = y0 + dy * t;
        hitDistance = start + (end - start) * t;
        return nearX * nearX + nearY * nearY <= Radius * Radius;
    }
}

// B02: Per-transform action ordering tracker so:
//   1) Out-of-order BossActionEnd arriving BEFORE BossAction discards the late BossAction start.
//   2) False Knight landing impact (BossLandImpact OR landed payload on BossActionEnd) fires EXACTLY ONCE
//      regardless of packet arrival order relative to BossActionEnd.
/// <summary>Keeps landing effects and move completion consistent when action packets arrive out of order.</summary>
public sealed class TrialActionOrderTracker {
    private readonly HashSet<uint> _startedIds = new();
    private readonly HashSet<uint> _apexIds = new();
    private readonly HashSet<uint> _endedIds = new();
    private readonly HashSet<uint> _landedIds = new();

    /// <summary>Clears ended and landed move IDs for a new transformation.</summary>
    public void Reset() {
        _startedIds.Clear();
        _apexIds.Clear();
        _endedIds.Clear();
        _landedIds.Clear();
    }

    /// <summary>Checks whether a move can begin without reviving an already ended or landed action.</summary>
    public bool TryStart(uint actionId) {
        return actionId != 0 && !_endedIds.Contains(actionId) && !_landedIds.Contains(actionId) &&
               !_apexIds.Contains(actionId) && _startedIds.Add(actionId);
    }

    internal bool TryConsumeApex(uint actionId) => actionId != 0 && _apexIds.Add(actionId);

    /// <summary>Accepts the first landing for each nonzero action ID, independently of move completion.</summary>
    public bool TryConsumeLandImpact(uint actionId) {
        return actionId != 0 && _landedIds.Add(actionId);
    }

    /// <summary>Prevents a delayed start from replaying a completed nonzero action.</summary>
    public void MarkEnded(uint actionId) {
        if (actionId != 0) _endedIds.Add(actionId);
    }
}

// A Ready update can precede ConfigSync or even arena load. Bind it to the rules it describes.
/// <summary>Binds the latest readiness decision to its arena session, preparation round and rule revision.</summary>
public sealed class TrialReadySequence {
    private uint _next;
    private uint _last;
    private uint _prep;
    private uint _revision;
    private bool _ready;

    /// <summary>Allocates the next outgoing readiness sequence number.</summary>
    public uint Next() => ++_next;

    /// <summary>Stores a newer decision for this session unless its preparation round has already passed.</summary>
    public bool Receive(uint session, uint currentSession, uint prep, uint revision, uint sequence, bool ready) {
        if (session == 0 || session != currentSession || prep == 0 || sequence <= _last || prep < _prep)
            return false;
        _last = sequence;
        _prep = prep;
        _revision = revision;
        _ready = ready;
        return true;
    }

    /// <summary>Whether the peer is ready for exactly the supplied round and rules.</summary>
    public bool Matches(uint prep, uint revision) => _ready && _prep == prep && _revision == revision;
    /// <summary>Revokes consent while retaining the sequence that guards against stale updates.</summary>
    public void Invalidate() => _ready = false;
}

// Both clocks use elapsed local time. The guest timestamps the probe locally;
// the host returns its measured RTT, never an absolute timestamp from another PC.
internal sealed class TrialCountdown {
    private const float MaxSample = 0.4f;
    private const float Lead = 2.4f;
    private const float PulseInterval = 0.2f;
    // A full 400ms round trip plus two send intervals and frame jitter.
    private const float EchoWindow = 0.9f;
    private readonly float[] _sentAt = new float[16];
    private byte _sent;
    private byte _received;
    private byte _echoed;
    private float _nextPulse;
    private uint _proposal;
    private uint _sample;
    private float _stamp;
    private float _deadline;
    private float _start;

    internal void Begin(uint proposal, float now) {
        _proposal = proposal;
        _deadline = now + 12f;
        _sample = 0;
        _start = 0;
        _sent = _received = _echoed = 0;
        _nextPulse = now;
    }

    private bool Valid(uint id, float now) =>
        id != 0 && id == _proposal && now < _deadline && (_start == 0 || now < _start);

    internal uint Probe(uint id, float now) {
        if (!Valid(id, now) || _start != 0 || now + Lead >= _deadline) return 0;
        _stamp = now;
        return ++_sample;
    }

    internal bool Stamp(uint id, uint sample, float now) {
        if (!Valid(id, now) || _start != 0 || sample <= _sample) return false;
        _sample = sample;
        _stamp = now;
        return true;
    }

    internal bool Measure(uint id, uint sample, float now, out float rtt, out bool retry) {
        rtt = now - _stamp;
        retry = false;
        if (!Valid(id, now) || _start != 0 || sample == 0 || sample != _sample || now + Lead >= _deadline)
            return false;
        if (!(rtt >= 0f && rtt <= MaxSample)) {
            retry = true;
            return false;
        }
        _start = now + Lead;
        return true;
    }

    internal bool Schedule(uint id, uint sample, float rtt, float now) {
        if (!Valid(id, now) || _start != 0 || sample == 0 || sample != _sample ||
            !(rtt >= 0f && rtt <= MaxSample)) return false;
        float target = _stamp + 0.5f * rtt + Lead;
        if (target <= now || target >= _deadline) return false;
        _start = target;
        return true;
    }

    // Both sides must hear a recent echo of their own pulse. A one-way stream,
    // even with a delayed copy of an earlier receipt, cannot satisfy this check.
    internal bool TryPulse(float now, out uint id, out byte sequence, out byte echo) {
        id = _proposal;
        sequence = 0;
        echo = _received;
        if (_start == 0 || !Valid(id, now) || now < _nextPulse || _sent >= _sentAt.Length) return false;
        _nextPulse = now + PulseInterval;
        _sentAt[_sent] = now;
        sequence = ++_sent;
        return true;
    }

    internal bool ReceivePulse(uint id, byte sequence, byte echo, float now) {
        if (!Valid(id, now) || _start == 0 || sequence <= _received || sequence > _sentAt.Length ||
            echo > _sent || echo < _echoed) return false;
        if (_received == 0) _nextPulse = now;
        _received = sequence;
        _echoed = echo;
        return true;
    }

    private bool HasPeerProof => _echoed > 0 && _start - _sentAt[_echoed - 1] <= EchoWindow;

    // Never reopen a missed release on a delayed packet or after an extended frame stall.
    internal bool Expired(float now) => now >= _deadline ||
        (_start > 0 && now >= _start && (!HasPeerProof || now - _start >= 0.25f));
    internal bool CanFight(float now) => HasPeerProof && now >= _start && !Expired(now);
}

// A proposal is reversible until the guest has acknowledged the exact commit.
// Only the final activation starts the countdown or clears a completed series.
/// <summary>Tracks both sides of the rule-change and match-start handshakes for one preparation round.</summary>
public sealed class TrialPrepHandshake {
    internal TrialCountdown Countdown { get; } = new();

    internal bool PrepTimedOut(bool partnerArrived, float deadline, float now) =>
        (!partnerArrived || !HasInitialConfig) && now >= deadline;

    private uint _nextProposalId;
    private uint _lastClosedProposal;
    private readonly Dictionary<uint, (TrialConfigTarget Target, byte Arg)> _toggles = new();
    private const int ToggleWindow = 64;
    /// <summary>Highest contiguous guest toggle sequence applied by the host.</summary>
    public uint AppliedToggleSeq { get; private set; }
    /// <summary>Whether the host has committed a proposal and still needs the guest's receipt.</summary>
    public bool HostAwaitingReceipt { get; private set; }
    /// <summary>Whether the guest has accepted a commit and is waiting for host activation.</summary>
    public bool GuestAwaitingActivation { get; private set; }
    /// <summary>Whether an acknowledged proposal currently blocks guest preparation controls.</summary>
    public bool GuestInputLocked => GuestLockedProposalId != 0;
    /// <summary>Checks whether host activation has missed the guest's local deadline in seconds.</summary>
    public bool GuestActivationExpired(float now) => GuestAwaitingActivation && now >= GuestCommitDeadline;


    // Host-side pending proposal lock
    /// <summary>Host proposal currently awaiting a response, or zero when idle.</summary>
    public uint ActiveProposalId { get; private set; }
    /// <summary>Round number the host proposes to start.</summary>
    public uint PendingMatchGen { get; private set; }
    /// <summary>Preparation round in which the host made the proposal.</summary>
    public uint PendingPrepGen { get; private set; }
    /// <summary>Rules revision attached to the pending host proposal.</summary>
    public uint PendingRev { get; private set; }
    /// <summary>Host clock time in seconds when the current reply window closes.</summary>
    public float HostAckDeadline { get; private set; }
    /// <summary>Whether the host still has an open start proposal.</summary>
    public bool IsHostProposalPending => ActiveProposalId != 0u;

    // Guest-side commit lock & initial-config / toggle-seq tracking (PR-07)
    /// <summary>Proposal the guest agreed to, or zero when preparation controls are free.</summary>
    public uint GuestLockedProposalId { get; private set; }
    /// <summary>Round number the guest agreed to start.</summary>
    public uint GuestLockedMatchGen { get; private set; }
    /// <summary>Preparation round locked by the guest's acknowledgment.</summary>
    public uint GuestLockedPrepGen { get; private set; }
    /// <summary>Rules revision accepted by the guest for the locked proposal.</summary>
    public uint GuestLockedRev { get; private set; }
    /// <summary>Guest clock time in seconds when the current commit or activation wait ends.</summary>
    public float GuestCommitDeadline { get; private set; }
    /// <summary>Whether the guest has acknowledged a proposal but has yet to accept its commit.</summary>
    public bool IsGuestAwaitingCommit => GuestInputLocked && !GuestAwaitingActivation;

    /// <summary>Whether the peer has its first authoritative rules for this preparation round.</summary>
    public bool HasInitialConfig { get; private set; }
    /// <summary>Sequence number of the guest's most recently requested rule change.</summary>
    public uint LastSentToggleSeq { get; private set; }
    /// <summary>Highest guest request confirmed by the host for this preparation round.</summary>
    public uint LastAckedToggleSeq { get; private set; }
    /// <summary>Whether any requested rule changes still lack host confirmation.</summary>
    public bool IsGuestAwaitingToggleSync => LastSentToggleSeq > LastAckedToggleSeq;
    /// <summary>Whether a guest with synchronized initial rules may queue another tablet strike.</summary>
    public bool CanGuestToggleConfig => HasInitialConfig && !GuestInputLocked && LastSentToggleSeq - LastAckedToggleSeq < ToggleWindow;
    /// <summary>Whether the guest may consent with no outstanding changes or proposal lock.</summary>
    public bool CanGuestReady => HasInitialConfig && !IsGuestAwaitingToggleSync && !GuestInputLocked;

    /// <summary>Clears proposal locks, countdown and queued changes for a fresh preparation round.</summary>
    public void Reset(bool isHost) {
        Countdown.Begin(0, 0f);
        _toggles.Clear();
        AppliedToggleSeq = 0;
        HostAwaitingReceipt = GuestAwaitingActivation = false;
        _lastClosedProposal = 0;
        ActiveProposalId = 0u;
        PendingMatchGen = 0u;
        PendingPrepGen = 0u;
        PendingRev = 0u;
        HostAckDeadline = 0f;
        GuestLockedProposalId = 0u;
        GuestLockedMatchGen = 0u;
        GuestLockedPrepGen = 0u;
        GuestLockedRev = 0u;
        GuestCommitDeadline = 0f;
        HasInitialConfig = isHost;
        LastSentToggleSeq = 0u;
        LastAckedToggleSeq = 0u;
    }

    /// <summary>Allocates a nonzero proposal ID and starts the host's acknowledgment window.</summary>
    public uint HostBeginProposal(uint matchGen, uint prepGen, uint rev, float now, float timeoutSeconds = 4.0f) {
        unchecked { _nextProposalId++; }
        if (_nextProposalId == 0u) _nextProposalId = 1u;
        HostAwaitingReceipt = false;
        ActiveProposalId = _nextProposalId;
        PendingMatchGen = matchGen;
        PendingPrepGen = prepGen;
        PendingRev = rev;
        HostAckDeadline = now + timeoutSeconds;
        return ActiveProposalId;
    }

    /// <summary>Releases a pending host proposal and reports its ID for cancellation on the guest.</summary>
    public bool HostCancelProposal(out uint cancelledProposalId) {
        HostAwaitingReceipt = false;
        cancelledProposalId = ActiveProposalId;
        if (ActiveProposalId == 0u) return false;
        ActiveProposalId = 0u;
        PendingMatchGen = 0u;
        PendingPrepGen = 0u;
        PendingRev = 0u;
        HostAckDeadline = 0f;
        return true;
    }

    /// <summary>Cancels the outstanding proposal if the host's reply deadline has passed.</summary>
    public bool HostCheckTimeout(float now, out uint cancelledProposalId) {
        if (ActiveProposalId != 0u && now >= HostAckDeadline) {
            return HostCancelProposal(out cancelledProposalId);
        }
        cancelledProposalId = 0u;
        return false;
    }

    /// <summary>Commits a timely acknowledgment only while both rivals and the proposed rules still agree.</summary>
    public bool HostTryCommitOnAck(
        uint proposalId, uint matchGen, uint prepGen,
        uint currentPrepGen, uint currentRev,
        bool hostReadyAndFree, bool remoteStillReady,
        out uint commitMatchGen, float now
    ) {
        commitMatchGen = 0u;
        if (!IsHostProposalPending || HostAwaitingReceipt || proposalId != ActiveProposalId ||
            matchGen != PendingMatchGen || prepGen != PendingPrepGen ||
            currentPrepGen != PendingPrepGen || currentRev != PendingRev ||
            !hostReadyAndFree || !remoteStillReady || now >= HostAckDeadline) return false;
        commitMatchGen = PendingMatchGen;
        HostAwaitingReceipt = true;
        HostAckDeadline = now + 4f;
        return true;
    }

    /// <summary>Accepts a matching receipt before the deadline and closes the host proposal.</summary>
    public bool HostTryActivate(uint proposalId, uint matchGen, float now) {
        if (!HostAwaitingReceipt || proposalId != ActiveProposalId || matchGen != PendingMatchGen ||
            now >= HostAckDeadline) return false;
        HostCancelProposal(out _);
        return true;
    }

    // Never acknowledge a gap: each toggle changes the state, so even two requests for
    // the same tablet must be applied exactly once, in the order the guest sent them.
    /// <summary>Buffers gaps and returns whether at least one toggle was applied in sequence.</summary>
    public bool HostApplyToggles(uint seq, TrialConfigTarget target, byte arg, Action<TrialConfigTarget, byte> apply) {
        if (seq <= AppliedToggleSeq || seq - AppliedToggleSeq > ToggleWindow || _toggles.ContainsKey(seq)) return false;
        _toggles.Add(seq, (target, arg));
        uint previous = AppliedToggleSeq;
        while (_toggles.TryGetValue(AppliedToggleSeq + 1u, out var request)) {
            apply(request.Target, request.Arg);
            _toggles.Remove(++AppliedToggleSeq);
        }
        return AppliedToggleSeq != previous;
    }

    /// <summary>Assigns a nonzero sequence number to the next guest tablet strike.</summary>
    public uint GuestRecordToggle() {
        unchecked { LastSentToggleSeq++; }
        if (LastSentToggleSeq == 0u) LastSentToggleSeq = 1u;
        return LastSentToggleSeq;
    }

    /// <summary>Records acknowledgments for sent changes and releases locks on superseded rules.</summary>
    public void GuestOnConfigSync(uint ackedToggleSeq, bool configChanged) {
        HasInitialConfig = true;
        if (ackedToggleSeq <= LastSentToggleSeq && ackedToggleSeq > LastAckedToggleSeq) LastAckedToggleSeq = ackedToggleSeq;
        if (configChanged && GuestLockedProposalId != 0u) {
            GuestUnlock();
        }
    }

    /// <summary>Locks guest controls for a fresh proposal matching the guest's readiness and rules.</summary>
    public bool GuestTryAckProposal(
        uint proposalId, uint matchGen, uint prepGen, uint rev,
        uint currentPrepGen, uint currentRev,
        bool guestReadyAndFree, float now, float timeoutSeconds = 4.0f
    ) {
        if (proposalId == 0u || matchGen == 0u || prepGen == 0u || proposalId <= _lastClosedProposal ||
            !CanGuestReady || !guestReadyAndFree ||
            prepGen != currentPrepGen || rev != currentRev) {
            return false;
        }
        GuestLockedProposalId = proposalId;
        GuestLockedMatchGen = matchGen;
        GuestLockedPrepGen = prepGen;
        GuestLockedRev = rev;
        GuestCommitDeadline = now + timeoutSeconds;
        return true;
    }

    /// <summary>Accepts a timely commit for the locked round and begins waiting for activation.</summary>
    public bool GuestTryCommit(uint proposalId, uint matchGen, float now) {
        if (!IsGuestAwaitingCommit || proposalId != GuestLockedProposalId ||
            matchGen != GuestLockedMatchGen || now >= GuestCommitDeadline) return false;
        GuestAwaitingActivation = true;
        GuestCommitDeadline = now + 12f;
        return true;
    }

    /// <summary>Releases guest controls for countdown when the activation matches the accepted commit.</summary>
    public bool GuestTryActivate(uint proposalId, uint matchGen) {
        if (!GuestAwaitingActivation || proposalId != GuestLockedProposalId || matchGen != GuestLockedMatchGen)
            return false;
        GuestUnlock();
        return true;
    }

    /// <summary>Records a closed proposal ID and returns whether the current guest lock was released.</summary>
    public bool GuestCancelProposal(uint proposalId) {
        // A cancellation can arrive before the proposal, or after a later one.
        if (proposalId == 0u) return false;
        _lastClosedProposal = Math.Max(_lastClosedProposal, proposalId);
        if (!GuestInputLocked || GuestLockedProposalId != proposalId) return false;
        GuestUnlock();
        return true;
    }

    /// <summary>Releases the guest's proposal lock if no commit arrived in time.</summary>
    public bool GuestCheckCommitTimeout(float now) {
        if (!IsGuestAwaitingCommit || now < GuestCommitDeadline) return false;
        GuestUnlock();
        return true;
    }

    private void GuestUnlock() {
        _lastClosedProposal = Math.Max(_lastClosedProposal, GuestLockedProposalId);
        GuestAwaitingActivation = false;
        GuestLockedProposalId = 0u;
        GuestLockedMatchGen = 0u;
        GuestLockedPrepGen = 0u;
        GuestLockedRev = 0u;
        GuestCommitDeadline = 0f;
    }
}

// Pure C# boss spec table shared between gameplay and HybridSmoke unit tests.
/// <summary>Converts nail damage into an armor budget for each transformation.</summary>
public static class BrawlBossSpecs {
    /// <summary>Nail damage multiplier for Hornet's armor.</summary>
    public const float HornetArmorMultiplier = 6.5f;
    /// <summary>Nail damage multiplier for False Knight's armor.</summary>
    public const float FalseKnightArmorMultiplier = 9.5f;
    /// <summary>Nail damage multiplier for Grimm's armor.</summary>
    public const float GrimmArmorMultiplier = 7.0f;

    /// <summary>Returns the selected boss's scaling factor, defaulting to Hornet for unknown kinds.</summary>
    public static float GetArmorMultiplier(BrawlBossKind kind) => kind switch {
        BrawlBossKind.FalseKnight => FalseKnightArmorMultiplier,
        BrawlBossKind.Grimm => GrimmArmorMultiplier,
        _ => HornetArmorMultiplier
    };

    // Uses banker's rounding (MidpointRounding.ToEven) matching Unity Mathf.RoundToInt:
    // Pure Nail 21 -> Hornet 136 (cap 54), False Knight 200 (cap 80), Grimm 147 (cap 58).
    /// <summary>Scales at least five points of nail damage and rounds midpoint armor values to even.</summary>
    public static int ComputeArmorHp(BrawlBossKind kind, int nailDamage) {
        int nail = Math.Max(5, nailDamage);
        return Math.Max(1, (int)Math.Round(nail * (double)GetArmorMultiplier(kind), MidpointRounding.ToEven));
    }
}

// Deterministic horizontal layout for the Colosseum Prep Room ensuring zero hitbox/interact overlap
// for any registered boss count (1, 3, 6, 7+ rotating stone dial).
/// <summary>Horizontal offsets from the preparation room anchor, measured in world units.</summary>
public sealed class TrialPrepLayout {
    /// <summary>Maximum number of boss tablets visible between page changes.</summary>
    public const int SlotsPerPage = 6;
    /// <summary>Horizontal width of a tablet's interaction region in world units.</summary>
    public const float TabletColliderWidth = 1.12f;

    /// <summary>Offset of the host's score column to the left of the mirror.</summary>
    public float HostPillarX { get; }
    /// <summary>Offset of the guest's score column beyond the exit.</summary>
    public float GuestPillarX { get; }
    /// <summary>Offset of the skin selection mirror.</summary>
    public float MirrorX { get; }
    /// <summary>Offset of the charm setup bench.</summary>
    public float BenchX { get; }
    /// <summary>Offset of the tablet that changes the number of lives.</summary>
    public float StocksX { get; }
    /// <summary>Offset of the Soul Jar frequency tablet.</summary>
    public float JarX { get; }
    /// <summary>Offset of the series win target tablet.</summary>
    public float SeriesX { get; }
    /// <summary>Whether more bosses are registered than fit on a single page.</summary>
    public bool UseDial { get; }
    /// <summary>Offset of the previous-page lever, zero for a single page.</summary>
    public float PrevLeverX { get; }
    /// <summary>Offset of the next-page lever, zero for a single page.</summary>
    public float NextLeverX { get; }
    /// <summary>Midpoint of the visible boss slots used to center page indicators.</summary>
    public float DotsCenterX { get; }
    /// <summary>Left-to-right offsets for the visible boss tablets, reused on each page.</summary>
    public float[] BossSlotXs { get; }
    /// <summary>Offset of the ready lever beyond the boss selectors.</summary>
    public float ReadyX { get; }
    /// <summary>Offset of the exit lever to the right of the ready lever.</summary>
    public float ExitX { get; }

    private TrialPrepLayout(
        float hostPillarX, float guestPillarX, float mirrorX, float benchX,
        float stocksX, float jarX, float seriesX,
        bool useDial, float prevLeverX, float nextLeverX, float dotsCenterX,
        float[] bossSlotXs, float readyX, float exitX) {
        HostPillarX = hostPillarX;
        GuestPillarX = guestPillarX;
        MirrorX = mirrorX;
        BenchX = benchX;
        StocksX = stocksX;
        JarX = jarX;
        SeriesX = seriesX;
        UseDial = useDial;
        PrevLeverX = prevLeverX;
        NextLeverX = nextLeverX;
        DotsCenterX = dotsCenterX;
        BossSlotXs = bossSlotXs;
        ReadyX = readyX;
        ExitX = exitX;
    }

    /// <summary>Chooses the single-page or paginated layout from the number of registered bosses.</summary>
    public static TrialPrepLayout Compute(int registeredBossCount) {
        int visibleSlots = Math.Max(1, Math.Min(SlotsPerPage, registeredBossCount));
        bool useDial = registeredBossCount > SlotsPerPage;
        var slots = new float[visibleSlots];

        if (!useDial) {
            float mirrorX = -10.2f;
            float benchX = -8.0f;
            float stocksX = -5.9f;
            float jarX = -4.3f;
            float seriesX = -2.7f;

            float slotSpacing = visibleSlots <= 3 ? 1.65f : 1.48f;
            float startX = visibleSlots <= 3 ? -0.3f : -0.9f;
            for (int i = 0; i < visibleSlots; i++) {
                slots[i] = startX + i * slotSpacing;
            }
            float lastBossX = slots[visibleSlots - 1];
            float readyX = Math.Max(5.6f, lastBossX + 2.0f);
            float exitX = readyX + 2.0f;
            float dotsCenter = (slots[0] + lastBossX) * 0.5f;
            return new TrialPrepLayout(
                mirrorX - 1.5f, exitX + 1.5f, mirrorX, benchX,
                stocksX, jarX, seriesX,
                false, 0f, 0f, dotsCenter, slots, readyX, exitX);
        } else {
            float mirrorX = -11.4f;
            float benchX = -9.4f;
            float stocksX = -7.5f;
            float jarX = -6.0f;
            float seriesX = -4.5f;
            float prevX = -2.8f;
            float slotSpacing = 1.42f;
            float startX = -1.35f;
            for (int i = 0; i < visibleSlots; i++) {
                slots[i] = startX + i * slotSpacing;
            }
            float lastBossX = slots[visibleSlots - 1];
            float nextX = lastBossX + 1.45f;
            float readyX = nextX + 1.65f;
            float exitX = readyX + 1.60f;
            float dotsCenter = (slots[0] + lastBossX) * 0.5f;
            return new TrialPrepLayout(
                mirrorX - 1.4f, exitX + 1.4f, mirrorX, benchX,
                stocksX, jarX, seriesX,
                true, prevX, nextX, dotsCenter, slots, readyX, exitX);
        }
    }

    /// <summary>Lists interactable station offsets from left to right, omitting unused page levers.</summary>
    public float[] GetOrderedInteractiveXs() {
        var list = new List<float>(16) { MirrorX, BenchX, StocksX, JarX, SeriesX };
        if (UseDial) list.Add(PrevLeverX);
        for (int i = 0; i < BossSlotXs.Length; i++) list.Add(BossSlotXs[i]);
        if (UseDial) list.Add(NextLeverX);
        list.Add(ReadyX);
        list.Add(ExitX);
        return list.ToArray();
    }
}

// TE-07: Failure-isolated cleanup runner guaranteeing that UI/VFX disposal exceptions
// can NEVER skip critical core state restoration (TimeScale, Gravity, PvP, Loadout, SaveLock).
/// <summary>Separates disposable presentation work from mandatory restoration during Trial cleanup.</summary>
public static class TrialCleanupGuard {
    /// <summary>Runs core steps in a finally block and returns the number of failed cleanup actions.</summary>
    public static int Run(Action[] uiSteps, Action[] coreSteps, Action<string, Exception> onError = null) {
        // An unavailable logger must not cancel the remaining restore steps.
        void ReportFailure(string phase, Exception failure) {
            try { onError?.Invoke(phase, failure); }
            catch (Exception) { }
        }
        int errors = 0;
        try {
            if (uiSteps != null) {
                for (int i = 0; i < uiSteps.Length; i++) {
                    try {
                        uiSteps[i]?.Invoke();
                    } catch (Exception ex) {
                        errors++;
                        ReportFailure($"ui[{i}]", ex);
                    }
                }
            }
        } finally {
            if (coreSteps != null) {
                for (int i = 0; i < coreSteps.Length; i++) {
                    try {
                        coreSteps[i]?.Invoke();
                    } catch (Exception ex) {
                        errors++;
                        ReportFailure($"core[{i}]", ex);
                    }
                }
            }
        }
        return errors;
    }
}
