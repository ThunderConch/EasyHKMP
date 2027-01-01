using System;
using System.Collections.Generic;

namespace EasyHKMP.HybridCoop.TrialOfRivals;

public enum TrialEvent : byte {
    OfferEntry = 1,
    AcceptEntry = 2,
    ReadyState = 3,
    MatchStart = 4,
    StockSync = 5,
    JarSpawn = 6,
    JarHitRequest = 7,
    JarState = 8,
    BossTransform = 9,
    BossAction = 10,
    BossDamageRequest = 11,
    BossArmorSync = 12,
    BossBreak = 13,
    BossExpire = 14,
    GroggyBonusHit = 15,
    MatchEnd = 16,
    LeaveTrial = 17,
    ConfigToggleRequest = 18,
    ConfigSync = 19,
    MatchAbort = 20,
    GroggyBonusConfirm = 21,
    DeclineEntry = 22,
    CharmsChanged = 23,
    BossActionEnd = 24,
    BossApexOrbs = 25,
    PrepArrived = 26,
    MatchStartAck = 27,
    BossLandImpact = 28,
    MatchStartCommit = 29,
    MatchStartCancel = 30,
    MatchEndAck = 31,
    MatchStartReject = 32,
    MatchStartReceipt = 33,
    MatchStartActivate = 34,
    CountdownDone = 35,
    CountdownReady = 44,
    CountdownProbe = 45,
    CountdownSample = 46,
    CountdownSchedule = 47,
    BossTransformStarted = 39,
    EntryConfirmed = 40,
    BossViewerReady = 49
}

public enum TrialConfigTarget : byte {
    Stocks = 1,
    JarFrequency = 2,
    BossBit = 3,
    WinsTarget = 4
}

public enum BrawlBossKind : byte {
    None = 0,
    Hornet = 1,
    FalseKnight = 2,
    Grimm = 3
}

public enum BossAttackSlot : byte {
    GroundAttack = 1,
    AirAttack = 2,
    GroundSpell = 3,
    AirSpell = 4,
    Backstep = 5
}

// Host-authoritative diegetic match rules configured via arena stone tablets & nail levers.
// Pure C# so it is deterministically unit-testable in HybridSmoke without Unity.
public sealed class TrialMatchConfig {
    public byte MaxStocks { get; private set; } = 3;
    public byte JarFrequencyTier { get; private set; } = 1; // 0: Rare (35-40s), 1: Default (20-25s), 2: Mayhem (10-12s)
    public ulong EnabledBossMask { get; private set; }
    public byte WinsTarget { get; private set; } // 0: Infinite free rematch, 2: First-to-2 (Bo3), 3: First-to-3 (Bo5)
    public uint SessionId { get; private set; }
    public uint Revision { get; private set; }

    public bool IsPureKnightMode => EnabledBossMask == 0UL;

    public static ulong BitFor(BrawlBossKind kind) =>
        kind == BrawlBossKind.None || (int)kind >= 64 ? 0UL : (1UL << (int)kind);

    public static byte NormalizeWinsTarget(byte raw) => raw == 2 ? (byte)2 : (raw >= 3 ? (byte)3 : (byte)0);

    public static byte CycleWinsTarget(byte current) => current switch {
        0 => 2,
        2 => 3,
        _ => 0
    };

    public void Reset(ulong registeredBossMask) {
        ResetForSession(SessionId + 1u, registeredBossMask, isHost: true);
    }

    // PR-06: Session-scoped reset so a prior aborted entry can never leave Guest with a higher Revision
    // than Host's next session baseline.
    public void ResetForSession(uint sessionId, ulong registeredBossMask, bool isHost) {
        SessionId = sessionId;
        MaxStocks = 3;
        JarFrequencyTier = 1;
        EnabledBossMask = registeredBossMask;
        WinsTarget = 0;
        Revision = isHost ? 1u : 0u;
    }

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

    public bool IsBossEnabled(BrawlBossKind kind) {
        ulong bit = BitFor(kind);
        return bit != 0UL && (EnabledBossMask & bit) != 0UL;
    }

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

    public (float minSeconds, float maxSeconds) GetJarInterval() => JarFrequencyTier switch {
        0 => (35f, 40f),
        2 => (10f, 12f),
        _ => (20f, 25f)
    };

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
public sealed class TrialCastBurstTracker {
    public const float SpellBurstWindowSeconds = 0.22f;

    private uint _nextBurstId = 1;
    private uint _activeSpellBurstId;
    private float _lastSpellHitAt = float.NegativeInfinity;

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

    public void Reset() {
        _activeSpellBurstId = 0;
        _lastSpellHitAt = float.NegativeInfinity;
    }
}

// 2-float leaky bucket (0.14s hold) + per-cast burstId cap enforcing a strict 40% single-cast burst
// damage cap on Boss Armor even under arbitrary network arrival jitter.
// Drains at cap / 0.14s after the hold window so Quick Slash + Unbreakable Strength (32 dmg / 0.25s)
// never gets clipped, while multi-hit spell bursts (Abyss Shriek / Flukenest) stay strictly capped at 40%.
public sealed class TrialArmorBucket {
    public const float HoldSeconds = 0.14f;
    public const float DrainWindowSeconds = 0.14f;
    public const float BurstCapFraction = 0.40f;

    public int MaxHp { get; private set; }
    public int CurrentHp { get; private set; }
    private float _recentBurst;
    private float _lastHitAt = float.NegativeInfinity;
    private readonly List<(uint BurstId, float SenderAt)> _recentNailHits = new(16);
    private readonly Dictionary<uint, int> _castDamageByBurstId = new();
    private readonly Queue<uint> _castOrder = new();

    public float Ratio => MaxHp > 0 ? Math.Max(0f, Math.Min(1f, CurrentHp / (float)MaxHp)) : 0f;
    public bool IsBroken => CurrentHp <= 0;

    public void Reset(int maxHp) {
        MaxHp = Math.Max(1, maxHp);
        CurrentHp = MaxHp;
        _recentBurst = 0f;
        _lastHitAt = float.NegativeInfinity;
        _recentNailHits.Clear();
        _castDamageByBurstId.Clear();
        _castOrder.Clear();
    }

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
public sealed class TrialJarState {
    public const int MaxHits = 4;
    public const float HitCooldown = 0.25f;
    public const float LandingDelaySeconds = 0.67f; // 0.55s drop + 0.12s glass micro-bounce
    public const float DespawnSeconds = 15f;
    public const float MinSpawnInterval = 20f;
    public const float MaxSpawnInterval = 25f;

    // A host-accepted hit proves both the drop and the bounce have already finished.
    public static bool HasLandedFromHitCount(int remaining) => remaining > 0 && remaining < MaxHits;

    public int JarId { get; private set; }
    public bool Active { get; private set; }
    public int HitsRemaining { get; private set; }
    public float SpawnedAt { get; private set; }
    public float NextSpawnAt { get; private set; }
    public float SpawnX { get; private set; }
    private readonly Dictionary<ushort, float> _lastHitByPlayer = new();
    private readonly Dictionary<ushort, List<(uint Seq, float SenderAt)>> _senderHitsByPlayer = new();

    public void ScheduleNext(float now, float offsetSeconds) {
        Active = false;
        HitsRemaining = 0;
        _lastHitByPlayer.Clear();
        _senderHitsByPlayer.Clear();
        NextSpawnAt = now + Math.Max(1f, offsetSeconds);
    }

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

    public bool CheckExpired(float now, float nextInterval) {
        if (!Active || now - SpawnedAt < LandingDelaySeconds + DespawnSeconds) return false;
        ScheduleNext(now, nextInterval);
        return true;
    }

    // Returns true if this hit broke the jar (caller becomes the single authoritative boss winner).
    // TC-09: Allows legitimate >= 0.25s sender hits even when earlier hits were delayed and later hits arrive
    // out of order (e.g. [10.00, 10.52, 10.26] within a jar's valid active lifetime), while still blocking
    // duplicate hitSeq, < 0.25s double-taps, and forged spans exceeding the jar's elapsed active lifetime + 0.35s drift.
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
public sealed class TrialStockState {
    public int MaxStocks { get; private set; } = 3;
    public int LocalStocks { get; private set; } = 3;
    public int RemoteStocks { get; private set; } = 3;

    public void Reset(int stocks = 3) {
        MaxStocks = stocks >= 5 ? 5 : 3;
        LocalStocks = MaxStocks;
        RemoteStocks = MaxStocks;
    }

    // Returns true if stocks remain (trigger 1.5s refill); false if final stock depleted (match over).
    public bool ConsumeLocalStock() {
        if (LocalStocks <= 1) {
            LocalStocks = 0;
            return false;
        }
        LocalStocks--;
        return true;
    }

    public void SetRemoteStocks(int stocks) {
        RemoteStocks = Math.Max(0, Math.Min(MaxStocks, stocks));
    }
}

// Pure C# GLSL-style edge ramp for TrialStockHud diamond icons (replaces broken Unity Mathf.SmoothStep(edge0, edge1, x)).
public static class TrialDiamondMask {
    public static float SmoothEdge(float edge0, float edge1, float x) {
        float denom = edge1 - edge0;
        if (Math.Abs(denom) < 1e-6f) return x >= edge1 ? 1f : 0f;
        float t = Math.Max(0f, Math.Min(1f, (x - edge0) / denom));
        return t * t * (3f - 2f * t);
    }

    // dx, dy in [0, 1] (normalized distance from center along each axis).
    public static float EvaluateAlpha(float dx, float dy, bool filled) {
        float d = Math.Abs(dx) + Math.Abs(dy);
        if (filled) {
            return 1f - SmoothEdge(0.78f, 0.95f, d);
        }
        return (1f - SmoothEdge(0.82f, 0.95f, d)) * SmoothEdge(0.56f, 0.68f, d);
    }
}

// Host-authoritative "Filling Soul Vessel" series state machine (∞ free rematch / First-to-2 / First-to-3).
public sealed class TrialSeriesState {
    public byte WinsTarget { get; private set; }
    public byte HostWins { get; private set; }
    public byte GuestWins { get; private set; }
    public bool HasLastWinner { get; private set; }
    public bool LastWinnerIsHost { get; private set; }
    public bool PendingAwardAnimation { get; private set; }
    public uint ScoreSeq { get; private set; }
    public uint LastScoredMatchGen { get; private set; }
    public uint PendingOutcomeGen { get; private set; }
    public uint SettledMatchGen { get; private set; }
    public bool AwaitingOutcomeReceipt => PendingOutcomeGen != 0u;
    private float _receiptDeadline;

    public bool IsSeriesComplete => WinsTarget > 0 && (HostWins >= WinsTarget || GuestWins >= WinsTarget);
    public bool IsHostMatchPoint => WinsTarget > 0 && !IsSeriesComplete && HostWins == WinsTarget - 1;
    public bool IsGuestMatchPoint => WinsTarget > 0 && !IsSeriesComplete && GuestWins == WinsTarget - 1;
    public bool IsHostChampion => IsSeriesComplete && HostWins >= WinsTarget;
    public bool IsGuestChampion => IsSeriesComplete && GuestWins >= WinsTarget;

    // The wire snapshot includes an unconfirmed round. Only light the sockets that cannot be voided.
    public bool CanShowChampion => IsSeriesComplete && !AwaitingOutcomeReceipt;
    public bool CanPlayAward => PendingAwardAnimation && HasLastWinner && WinsTarget > 0 && !AwaitingOutcomeReceipt;

    public int VisibleWins(bool host) {
        int count = host ? HostWins : GuestWins;
        bool provisional = AwaitingOutcomeReceipt && LastScoredMatchGen == PendingOutcomeGen &&
            HasLastWinner && LastWinnerIsHost == host;
        return provisional ? Math.Max(0, count - 1) : count;
    }

    private readonly Dictionary<uint, bool> _scoredMatchWinners = new();
    private readonly HashSet<uint> _voidedMatchGens = new();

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

    public void SetTarget(byte winsTarget) {
        if (AwaitingOutcomeReceipt) return;
        WinsTarget = TrialMatchConfig.NormalizeWinsTarget(winsTarget);
        ResetScores();
    }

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
    public static void ObserveMatchEnd(float now, ref bool waiting, ref float deadline) {
        if (waiting) return;
        waiting = true;
        deadline = now + 3f;
    }

    // Host waits for the guest's decision. Guest waits for that decision to appear in a host snapshot.
    public void AwaitOutcomeReceipt(uint matchGen, float now) {
        if (matchGen == 0u || matchGen == PendingOutcomeGen || matchGen == SettledMatchGen) return;
        PendingOutcomeGen = matchGen;
        _receiptDeadline = now + 12f;
    }

    public bool OutcomeReceiptExpired(float now) => AwaitingOutcomeReceipt && now >= _receiptDeadline;

    public bool CanApplyOutcomeSnapshot(uint settledMatchGen) =>
        AwaitingOutcomeReceipt ? settledMatchGen == PendingOutcomeGen : settledMatchGen >= SettledMatchGen;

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

    public void ResetMatchGuards() {
        PendingOutcomeGen = SettledMatchGen = 0u;
        _receiptDeadline = 0f;
        LastScoredMatchGen = 0u;
        _scoredMatchWinners.Clear();
        _voidedMatchGens.Clear();
    }

    public void ConsumeAwardAnimation() => PendingAwardAnimation = false;

    // Called when both rivals Ready up for the next round: clears completed series sockets for a fresh set.
    public bool ResetIfCompletedForNewMatch() {
        if (AwaitingOutcomeReceipt || !IsSeriesComplete) return false;
        ResetScores();
        return true;
    }
}

// PR-02: Collision-free charm loadout comparison replacing integer polynomial hashing.
public static class TrialCharmSnapshot {
    public static List<int> Capture(IList<int> equippedCharms) {
        var copy = new List<int>();
        if (equippedCharms != null) {
            for (int i = 0; i < equippedCharms.Count; i++) copy.Add(equippedCharms[i]);
            copy.Sort();
        }
        return copy;
    }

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
    internal float EndsAt { get; private set; }
    private float _latestEnd;
    private float _duration;
    private bool _active;
    internal bool WaitingForViewer { get; private set; }
    private bool _notifyOwner;

    internal void Start(float now, float duration, bool waitingForGuest,
        bool waitForViewer = false, bool notifyOwner = false) {
        _active = true;
        WaitingForViewer = waitForViewer;
        _notifyOwner = notifyOwner;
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
        if (!_active || !_notifyOwner || roaring || now >= EndsAt) return false;
        _notifyOwner = false;
        return true;
    }

    internal void ConfirmViewer(float now) {
        if (_active && now < EndsAt) WaitingForViewer = false;
    }

    internal void Stop() {
        _active = false;
        WaitingForViewer = _notifyOwner = false;
    }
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

// Relative positions at the ends of one frame. Clip the segment before testing
// it so a target behind a wall or below the floor cannot be hit.
internal static class TrialProjectileSweep {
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
               Clip(y, endY - y, -0.4f, 1.35f, ref start, ref limit);
    }

    private static bool Clip(float p, float delta, float min, float max, ref float start, ref float end) {
        if (delta == 0f) return p >= min && p <= max;
        float a = (min - p) / delta, b = (max - p) / delta;
        start = Math.Max(start, Math.Min(a, b));
        end = Math.Min(end, Math.Max(a, b));
        return start <= end;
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
public sealed class TrialActionOrderTracker {
    private readonly HashSet<uint> _endedIds = new();
    private readonly HashSet<uint> _landedIds = new();

    public void Reset() {
        _endedIds.Clear();
        _landedIds.Clear();
    }

    public bool TryStart(uint actionId) {
        if (actionId == 0) return true;
        return !_endedIds.Contains(actionId) && !_landedIds.Contains(actionId);
    }

    public bool TryConsumeLandImpact(uint actionId) {
        if (actionId == 0) return true;
        return _landedIds.Add(actionId);
    }

    public void MarkEnded(uint actionId) {
        if (actionId != 0) _endedIds.Add(actionId);
    }
}

// A Ready update can precede ConfigSync or even arena load. Bind it to the rules it describes.
public sealed class TrialReadySequence {
    private uint _next;
    private uint _last;
    private uint _prep;
    private uint _revision;
    private bool _ready;

    public uint Next() => ++_next;

    public bool Receive(uint session, uint currentSession, uint prep, uint revision, uint sequence, bool ready) {
        if (session == 0 || session != currentSession || prep == 0 || sequence <= _last || prep < _prep)
            return false;
        _last = sequence;
        _prep = prep;
        _revision = revision;
        _ready = ready;
        return true;
    }

    public bool Matches(uint prep, uint revision) => _ready && _prep == prep && _revision == revision;
    public void Invalidate() => _ready = false;
}

// Both clocks use elapsed local time. The guest timestamps the probe locally;
// the host returns its measured RTT, never an absolute timestamp from another PC.
internal sealed class TrialCountdown {
    private const float MaxSample = 0.4f;
    private const float Lead = 2.4f;
    private uint _proposal;
    private uint _sample;
    private float _stamp;
    private float _deadline;
    private float _start;
    private bool _confirmed;

    internal void Begin(uint proposal, float now) {
        _proposal = proposal;
        _deadline = now + 12f;
        _sample = 0;
        _start = 0;
        _confirmed = false;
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
        if (rtt > MaxSample) {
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

    internal bool Confirm(uint id, float now) {
        if (!Valid(id, now) || _start == 0 || _confirmed) return false;
        _confirmed = true;
        return true;
    }

    // Never reopen a missed release on a delayed packet or after an extended frame stall.
    internal bool Expired(float now) => now >= _deadline ||
        (_start > 0 && now >= _start && (!_confirmed || now - _start >= 0.25f));
    internal bool CanFight(float now) => _confirmed && now >= _start && !Expired(now);
}

// A proposal is reversible until the guest has acknowledged the exact commit.
// Only the final activation starts the countdown or clears a completed series.
public sealed class TrialPrepHandshake {
    internal TrialCountdown Countdown { get; } = new();

    private uint _nextProposalId;
    private uint _lastClosedProposal;
    private readonly Dictionary<uint, (TrialConfigTarget Target, byte Arg)> _toggles = new();
    private const int ToggleWindow = 64;
    public uint AppliedToggleSeq { get; private set; }
    public bool HostAwaitingReceipt { get; private set; }
    public bool GuestAwaitingActivation { get; private set; }
    public bool GuestInputLocked => GuestLockedProposalId != 0;
    public bool GuestActivationExpired(float now) => GuestAwaitingActivation && now >= GuestCommitDeadline;


    // Host-side pending proposal lock
    public uint ActiveProposalId { get; private set; }
    public uint PendingMatchGen { get; private set; }
    public uint PendingPrepGen { get; private set; }
    public uint PendingRev { get; private set; }
    public float HostAckDeadline { get; private set; }
    public bool IsHostProposalPending => ActiveProposalId != 0u;

    // Guest-side commit lock & initial-config / toggle-seq tracking (PR-07)
    public uint GuestLockedProposalId { get; private set; }
    public uint GuestLockedMatchGen { get; private set; }
    public uint GuestLockedPrepGen { get; private set; }
    public uint GuestLockedRev { get; private set; }
    public float GuestCommitDeadline { get; private set; }
    public bool IsGuestAwaitingCommit => GuestInputLocked && !GuestAwaitingActivation;

    public bool HasInitialConfig { get; private set; }
    public uint LastSentToggleSeq { get; private set; }
    public uint LastAckedToggleSeq { get; private set; }
    public bool IsGuestAwaitingToggleSync => LastSentToggleSeq > LastAckedToggleSeq;
    public bool CanGuestToggleConfig => HasInitialConfig && !GuestInputLocked && LastSentToggleSeq - LastAckedToggleSeq < ToggleWindow;
    public bool CanGuestReady => HasInitialConfig && !IsGuestAwaitingToggleSync && !GuestInputLocked;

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

    public bool HostCheckTimeout(float now, out uint cancelledProposalId) {
        if (ActiveProposalId != 0u && now >= HostAckDeadline) {
            return HostCancelProposal(out cancelledProposalId);
        }
        cancelledProposalId = 0u;
        return false;
    }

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

    public bool HostTryActivate(uint proposalId, uint matchGen, float now) {
        if (!HostAwaitingReceipt || proposalId != ActiveProposalId || matchGen != PendingMatchGen ||
            now >= HostAckDeadline) return false;
        HostCancelProposal(out _);
        return true;
    }

    // Never acknowledge a gap: each toggle changes the state, so even two requests for
    // the same tablet must be applied exactly once, in the order the guest sent them.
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

    public uint GuestRecordToggle() {
        unchecked { LastSentToggleSeq++; }
        if (LastSentToggleSeq == 0u) LastSentToggleSeq = 1u;
        return LastSentToggleSeq;
    }

    public void GuestOnConfigSync(uint ackedToggleSeq, bool configChanged) {
        HasInitialConfig = true;
        if (ackedToggleSeq <= LastSentToggleSeq && ackedToggleSeq > LastAckedToggleSeq) LastAckedToggleSeq = ackedToggleSeq;
        if (configChanged && GuestLockedProposalId != 0u) {
            GuestUnlock();
        }
    }

    public bool GuestTryAckProposal(
        uint proposalId, uint matchGen, uint prepGen, uint rev,
        uint currentPrepGen, uint currentRev,
        bool guestReadyAndFree, float now, float timeoutSeconds = 4.0f
    ) {
        if (proposalId == 0u || proposalId <= _lastClosedProposal || !CanGuestReady || !guestReadyAndFree ||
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

    public bool GuestTryCommit(uint proposalId, uint matchGen, float now) {
        if (!IsGuestAwaitingCommit || proposalId != GuestLockedProposalId ||
            matchGen != GuestLockedMatchGen || now >= GuestCommitDeadline) return false;
        GuestAwaitingActivation = true;
        GuestCommitDeadline = now + 12f;
        return true;
    }

    public bool GuestTryActivate(uint proposalId, uint matchGen) {
        if (!GuestAwaitingActivation || proposalId != GuestLockedProposalId || matchGen != GuestLockedMatchGen)
            return false;
        GuestUnlock();
        return true;
    }

    public bool GuestCancelProposal(uint proposalId) {
        // A cancellation can arrive before the proposal, or after a later one.
        if (proposalId == 0u) return false;
        _lastClosedProposal = Math.Max(_lastClosedProposal, proposalId);
        if (!GuestInputLocked || GuestLockedProposalId != proposalId) return false;
        GuestUnlock();
        return true;
    }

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
public static class BrawlBossSpecs {
    public const float HornetArmorMultiplier = 6.5f;
    public const float FalseKnightArmorMultiplier = 9.5f;
    public const float GrimmArmorMultiplier = 7.0f;

    public static float GetArmorMultiplier(BrawlBossKind kind) => kind switch {
        BrawlBossKind.FalseKnight => FalseKnightArmorMultiplier,
        BrawlBossKind.Grimm => GrimmArmorMultiplier,
        _ => HornetArmorMultiplier
    };

    // Uses banker's rounding (MidpointRounding.ToEven) matching Unity Mathf.RoundToInt:
    // Pure Nail 21 -> Hornet 136 (cap 54), False Knight 200 (cap 80), Grimm 147 (cap 58).
    public static int ComputeArmorHp(BrawlBossKind kind, int nailDamage) {
        int nail = Math.Max(5, nailDamage);
        return Math.Max(1, (int)Math.Round(nail * (double)GetArmorMultiplier(kind), MidpointRounding.ToEven));
    }
}

// Deterministic horizontal layout for the Colosseum Prep Room ensuring zero hitbox/interact overlap
// for any registered boss count (1, 3, 6, 7+ rotating stone dial).
public sealed class TrialPrepLayout {
    public const int SlotsPerPage = 6;
    public const float TabletColliderWidth = 1.12f;

    public float HostPillarX { get; }
    public float GuestPillarX { get; }
    public float MirrorX { get; }
    public float BenchX { get; }
    public float StocksX { get; }
    public float JarX { get; }
    public float SeriesX { get; }
    public bool UseDial { get; }
    public float PrevLeverX { get; }
    public float NextLeverX { get; }
    public float DotsCenterX { get; }
    public float[] BossSlotXs { get; }
    public float ReadyX { get; }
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
public static class TrialCleanupGuard {
    public static int Run(Action[] uiSteps, Action[] coreSteps, Action<string, Exception> onError = null) {
        int errors = 0;
        try {
            if (uiSteps != null) {
                for (int i = 0; i < uiSteps.Length; i++) {
                    try {
                        uiSteps[i]?.Invoke();
                    } catch (Exception ex) {
                        errors++;
                        onError?.Invoke($"ui[{i}]", ex);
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
                        onError?.Invoke($"core[{i}]", ex);
                    }
                }
            }
        }
        return errors;
    }
}
