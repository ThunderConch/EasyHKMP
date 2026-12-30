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
    GroggyBonusConfirm = 21
}

public enum TrialConfigTarget : byte {
    Stocks = 1,
    JarFrequency = 2,
    BossBit = 3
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

    public bool IsPureKnightMode => EnabledBossMask == 0UL;

    public static ulong BitFor(BrawlBossKind kind) =>
        kind == BrawlBossKind.None || (int)kind >= 64 ? 0UL : (1UL << (int)kind);

    public void Reset(ulong registeredBossMask) {
        MaxStocks = 3;
        JarFrequencyTier = 1;
        EnabledBossMask = registeredBossMask;
    }

    public void ApplySync(byte maxStocks, byte jarFrequencyTier, ulong enabledBossMask) {
        MaxStocks = maxStocks >= 5 ? (byte)5 : (byte)3;
        JarFrequencyTier = (byte)(jarFrequencyTier % 3);
        EnabledBossMask = enabledBossMask;
    }

    public bool IsBossEnabled(BrawlBossKind kind) {
        ulong bit = BitFor(kind);
        return bit != 0UL && (EnabledBossMask & bit) != 0UL;
    }

    public void ApplyToggle(TrialConfigTarget target, byte arg, ulong registeredBossMask) {
        switch (target) {
            case TrialConfigTarget.Stocks:
                MaxStocks = MaxStocks == 3 ? (byte)5 : (byte)3;
                break;

            case TrialConfigTarget.JarFrequency:
                JarFrequencyTier = (byte)((JarFrequencyTier + 1) % 3);
                break;

            case TrialConfigTarget.BossBit: {
                var kind = (BrawlBossKind)arg;
                ulong bit = BitFor(kind);
                if (bit != 0UL && (registeredBossMask & bit) != 0UL) {
                    EnabledBossMask ^= bit;
                }
                break;
            }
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

// 2-float leaky bucket (0.14s hold) enforcing a 40% single-cast burst damage cap on Boss Armor.
// Drains at cap / 0.14s after the hold window so Quick Slash + Unbreakable Strength (32 dmg / 0.25s)
// never gets clipped, while multi-hit spell bursts (Abyss Shriek / Flukenest) stay capped at 40%.
public sealed class TrialArmorBucket {
    public const float HoldSeconds = 0.14f;
    public const float DrainWindowSeconds = 0.14f;
    public const float BurstCapFraction = 0.40f;

    public int MaxHp { get; private set; }
    public int CurrentHp { get; private set; }
    private float _recentBurst;
    private float _lastHitAt = float.NegativeInfinity;

    public float Ratio => MaxHp > 0 ? Math.Max(0f, Math.Min(1f, CurrentHp / (float)MaxHp)) : 0f;
    public bool IsBroken => CurrentHp <= 0;

    public void Reset(int maxHp) {
        MaxHp = Math.Max(1, maxHp);
        CurrentHp = MaxHp;
        _recentBurst = 0f;
        _lastHitAt = float.NegativeInfinity;
    }

    public int ApplyDamage(int rawDamage, float now) {
        if (rawDamage <= 0 || CurrentHp <= 0) return 0;

        float cap = Math.Max(1f, MaxHp * BurstCapFraction);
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
        int applied = (int)Math.Floor(Math.Min(rawDamage, room) + 0.0001f);
        if (applied <= 0) return 0;

        applied = Math.Min(applied, CurrentHp);
        _recentBurst += applied;
        CurrentHp -= applied;
        return applied;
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

    public void ScheduleNext(float now, float offsetSeconds) {
        Active = false;
        HitsRemaining = 0;
        _lastHitByPlayer.Clear();
        NextSpawnAt = now + Math.Max(1f, offsetSeconds);
    }

    public bool TrySpawn(float now, bool bossActive, float spawnX, bool pureKnightMode = false) {
        if (pureKnightMode || bossActive || Active || now < NextSpawnAt) return false;
        JarId++;
        Active = true;
        HitsRemaining = MaxHits;
        SpawnedAt = now;
        _lastHitByPlayer.Clear();
        SpawnX = spawnX;
        return true;
    }

    public bool CheckExpired(float now, float nextInterval) {
        if (!Active || now - SpawnedAt < LandingDelaySeconds + DespawnSeconds) return false;
        ScheduleNext(now, nextInterval);
        return true;
    }

    // Returns true if this hit broke the jar (caller becomes the single authoritative boss winner).
    public bool TryRegisterHit(int jarId, ushort playerId, float now, out bool accepted) {
        accepted = false;
        if (!Active || jarId != JarId || HitsRemaining <= 0) return false;
        float age = now - SpawnedAt;
        if (age < LandingDelaySeconds || age >= LandingDelaySeconds + DespawnSeconds) return false;
        if (_lastHitByPlayer.TryGetValue(playerId, out float lastAt) && now - lastAt < HitCooldown) {
            return false;
        }

        accepted = true;
        _lastHitByPlayer[playerId] = now;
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
