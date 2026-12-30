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
    LeaveTrial = 17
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

    public bool TrySpawn(float now, bool bossActive, float spawnX) {
        if (bossActive || Active || now < NextSpawnAt) return false;
        JarId++;
        Active = true;
        HitsRemaining = MaxHits;
        SpawnedAt = now;
        _lastHitByPlayer.Clear();
        SpawnX = spawnX;
        return true;
    }

    public bool CheckExpired(float now, float nextInterval) {
        if (!Active || now - SpawnedAt < DespawnSeconds) return false;
        ScheduleNext(now, nextInterval);
        return true;
    }

    // Returns true if this hit broke the jar (caller becomes the single authoritative boss winner).
    public bool TryRegisterHit(int jarId, ushort playerId, float now, out bool accepted) {
        accepted = false;
        if (!Active || jarId != JarId || HitsRemaining <= 0) return false;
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
