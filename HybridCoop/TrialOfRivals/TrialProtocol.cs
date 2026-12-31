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
    BossApexOrbs = 25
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
        MaxStocks = 3;
        JarFrequencyTier = 1;
        EnabledBossMask = registeredBossMask;
        WinsTarget = 0;
        Revision++;
    }

    public bool ApplySync(byte maxStocks, byte jarFrequencyTier, ulong enabledBossMask, byte winsTarget = 0, uint? revision = null) {
        // PR-06: Reject stale out-of-order ConfigSync packets whose revision is older than our current revision.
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
    private float _lastNailSenderAt = float.NegativeInfinity;
    private readonly Dictionary<uint, int> _castDamageByBurstId = new();
    private readonly Queue<uint> _castOrder = new();

    public float Ratio => MaxHp > 0 ? Math.Max(0f, Math.Min(1f, CurrentHp / (float)MaxHp)) : 0f;
    public bool IsBroken => CurrentHp <= 0;

    public void Reset(int maxHp) {
        MaxHp = Math.Max(1, maxHp);
        CurrentHp = MaxHp;
        _recentBurst = 0f;
        _lastHitAt = float.NegativeInfinity;
        _lastNailSenderAt = float.NegativeInfinity;
        _castDamageByBurstId.Clear();
        _castOrder.Clear();
    }

    public int ApplyDamage(int rawDamage, float now, uint burstId = 0, bool isSpell = true, float? senderNow = null) {
        if (rawDamage <= 0 || CurrentHp <= 0) return 0;

        float cap = Math.Max(1f, MaxHp * BurstCapFraction);
        int intCap = Math.Max(1, (int)Math.Floor(cap + 0.0001f));

        // 1) Strict per-cast cap (jitter-immune): all hits from the same attacker castId share one 40% cap.
        int castRemaining = rawDamage;
        if (burstId != 0) {
            _castDamageByBurstId.TryGetValue(burstId, out int already);
            castRemaining = Math.Max(0, intCap - already);
            if (castRemaining <= 0) return 0;
        }

        // TC-03: Distinct nail swings with valid sender spacing (>= 0.14s) are never clipped by network
        // arrival bunching, while still respecting the per-swing 40% cap.
        if (!isSpell && burstId != 0) {
            if (senderNow.HasValue && !float.IsNegativeInfinity(_lastNailSenderAt) &&
                senderNow.Value - _lastNailSenderAt < 0.14f) {
                return 0;
            }
            int nailApplied = Math.Min(Math.Min(rawDamage, castRemaining), CurrentHp);
            if (nailApplied <= 0) return 0;
            if (senderNow.HasValue) _lastNailSenderAt = senderNow.Value;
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

    public int JarId { get; private set; }
    public bool Active { get; private set; }
    public int HitsRemaining { get; private set; }
    public float SpawnedAt { get; private set; }
    public float NextSpawnAt { get; private set; }
    public float SpawnX { get; private set; }
    private readonly Dictionary<ushort, float> _lastHitByPlayer = new();
    private readonly Dictionary<ushort, float> _lastSenderClockByPlayer = new();
    private readonly Dictionary<ushort, (float hostStart, float senderStart)> _clockAnchorByPlayer = new();

    public void ScheduleNext(float now, float offsetSeconds) {
        Active = false;
        HitsRemaining = 0;
        _lastHitByPlayer.Clear();
        _lastSenderClockByPlayer.Clear();
        _clockAnchorByPlayer.Clear();
        NextSpawnAt = now + Math.Max(1f, offsetSeconds);
    }

    public bool TrySpawn(float now, bool bossActive, float spawnX, bool pureKnightMode = false) {
        if (pureKnightMode || bossActive || Active || now < NextSpawnAt) return false;
        JarId++;
        Active = true;
        HitsRemaining = MaxHits;
        SpawnedAt = now;
        _lastHitByPlayer.Clear();
        _lastSenderClockByPlayer.Clear();
        _clockAnchorByPlayer.Clear();
        SpawnX = spawnX;
        return true;
    }

    public bool CheckExpired(float now, float nextInterval) {
        if (!Active || now - SpawnedAt < LandingDelaySeconds + DespawnSeconds) return false;
        ScheduleNext(now, nextInterval);
        return true;
    }

    // Returns true if this hit broke the jar (caller becomes the single authoritative boss winner).
    // TC-09: Allows legitimate >= 0.25s sender hits even when bunched into <80ms host arrival gaps,
    // while bounding cumulative sender clock drift to 0.35s against spoofed speed hacks.
    public bool TryRegisterHit(int jarId, ushort playerId, float now, out bool accepted, float? senderNow = null) {
        accepted = false;
        if (!Active || jarId != JarId || HitsRemaining <= 0) return false;
        float age = now - SpawnedAt;
        if (age < LandingDelaySeconds || age >= LandingDelaySeconds + DespawnSeconds) return false;

        bool hasPrevHost = _lastHitByPlayer.TryGetValue(playerId, out float lastHostAt);
        if (senderNow.HasValue) {
            if (_lastSenderClockByPlayer.TryGetValue(playerId, out float lastSenderAt)) {
                float senderDelta = senderNow.Value - lastSenderAt;
                if (senderDelta < HitCooldown) return false;
            }
            if (_clockAnchorByPlayer.TryGetValue(playerId, out var anchor)) {
                float senderElapsed = senderNow.Value - anchor.senderStart;
                float hostElapsed = now - anchor.hostStart;
                if (senderElapsed > hostElapsed + 0.35f) return false;
            }
        } else if (hasPrevHost && now - lastHostAt < HitCooldown) {
            return false;
        }

        accepted = true;
        _lastHitByPlayer[playerId] = now;
        if (senderNow.HasValue) {
            _lastSenderClockByPlayer[playerId] = senderNow.Value;
            if (!_clockAnchorByPlayer.ContainsKey(playerId)) {
                _clockAnchorByPlayer[playerId] = (now, senderNow.Value);
            }
        }
        HitsRemaining--;
        if (HitsRemaining == 0) {
            Active = false;
            return true;
        }
        return false;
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

    public bool IsSeriesComplete => WinsTarget > 0 && (HostWins >= WinsTarget || GuestWins >= WinsTarget);
    public bool IsHostMatchPoint => WinsTarget > 0 && !IsSeriesComplete && HostWins == WinsTarget - 1;
    public bool IsGuestMatchPoint => WinsTarget > 0 && !IsSeriesComplete && GuestWins == WinsTarget - 1;
    public bool IsHostChampion => IsSeriesComplete && HostWins >= WinsTarget;
    public bool IsGuestChampion => IsSeriesComplete && GuestWins >= WinsTarget;

    public void SetTarget(byte winsTarget) {
        WinsTarget = TrialMatchConfig.NormalizeWinsTarget(winsTarget);
        ResetScores();
    }

    public void ResetScores() {
        HostWins = 0;
        GuestWins = 0;
        HasLastWinner = false;
        LastWinnerIsHost = false;
        PendingAwardAnimation = false;
    }

    public void SyncFromHost(byte winsTarget, byte hostWins, byte guestWins,
        bool hasLastWinner, bool lastWinnerIsHost, bool pendingAward) {
        WinsTarget = TrialMatchConfig.NormalizeWinsTarget(winsTarget);
        if (WinsTarget == 0) {
            HostWins = 0;
            GuestWins = 0;
            HasLastWinner = hasLastWinner;
            LastWinnerIsHost = lastWinnerIsHost;
            PendingAwardAnimation = false;
            return;
        }
        HostWins = Math.Min(hostWins, WinsTarget);
        GuestWins = Math.Min(guestWins, WinsTarget);
        HasLastWinner = hasLastWinner;
        LastWinnerIsHost = lastWinnerIsHost;
        PendingAwardAnimation = pendingAward && hasLastWinner && (lastWinnerIsHost ? HostWins > 0 : GuestWins > 0);
    }

    // Records a round victory. Returns true when this win completes the series.
    // Guarded by matchGen so a single round can NEVER be scored twice and repeated VoidMatch calls are idempotent.
    private uint _lastScoredMatchGen;
    private readonly HashSet<uint> _voidedMatchGens = new();

    public void VoidMatch(uint matchGen) {
        if (matchGen == 0 || !_voidedMatchGens.Add(matchGen)) return;
        if (_lastScoredMatchGen == matchGen) {
            // Roll back tentative host win once if the match was aborted/timed out.
            if (LastWinnerIsHost && HostWins > 0) HostWins--;
            else if (!LastWinnerIsHost && GuestWins > 0) GuestWins--;
            _lastScoredMatchGen = 0;
            PendingAwardAnimation = false;
            HasLastWinner = false;
        }
    }

    public bool RecordRoundWin(bool hostWon, uint matchGen = 0) {
        if (matchGen != 0 && (_voidedMatchGens.Contains(matchGen) || matchGen == _lastScoredMatchGen)) {
            return false;
        }
        if (matchGen != 0) _lastScoredMatchGen = matchGen;
        if (WinsTarget == 0) {
            HasLastWinner = true;
            LastWinnerIsHost = hostWon;
            PendingAwardAnimation = false;
            return false;
        }
        if (IsSeriesComplete) {
            ResetScores();
        }
        if (hostWon) HostWins = (byte)Math.Min(WinsTarget, HostWins + 1);
        else GuestWins = (byte)Math.Min(WinsTarget, GuestWins + 1);
        HasLastWinner = true;
        LastWinnerIsHost = hostWon;
        PendingAwardAnimation = true;
        return IsSeriesComplete;
    }

    public void ResetMatchGuards() {
        _lastScoredMatchGen = 0;
        _voidedMatchGens.Clear();
    }

    public void ConsumeAwardAnimation() => PendingAwardAnimation = false;

    // Called when both rivals Ready up for the next round: clears completed series sockets for a fresh set.
    public bool ResetIfCompletedForNewMatch() {
        if (!IsSeriesComplete) return false;
        ResetScores();
        return true;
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
