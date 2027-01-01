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
    MatchStartCancel = 30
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

    public bool IsSeriesComplete => WinsTarget > 0 && (HostWins >= WinsTarget || GuestWins >= WinsTarget);
    public bool IsHostMatchPoint => WinsTarget > 0 && !IsSeriesComplete && HostWins == WinsTarget - 1;
    public bool IsGuestMatchPoint => WinsTarget > 0 && !IsSeriesComplete && GuestWins == WinsTarget - 1;
    public bool IsHostChampion => IsSeriesComplete && HostWins >= WinsTarget;
    public bool IsGuestChampion => IsSeriesComplete && GuestWins >= WinsTarget;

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
            LastScoredMatchGen = 0u;
            _scoredMatchWinners.Clear();
            _voidedMatchGens.Clear();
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

    // Host-authoritative void: tracks every scored round in the active set so even if Host already advanced
    // to a subsequent round before Guest's 3s MatchAbort arrived, the voided round's win is still rolled back (TC-01).
    public bool VoidMatch(uint matchGen) {
        if (matchGen == 0 || !_voidedMatchGens.Add(matchGen)) return false;
        if (_scoredMatchWinners.TryGetValue(matchGen, out bool scoredHostWon)) {
            _scoredMatchWinners.Remove(matchGen);
            if (scoredHostWon && HostWins > 0) HostWins--;
            else if (!scoredHostWon && GuestWins > 0) GuestWins--;
            if (LastScoredMatchGen == matchGen) {
                LastScoredMatchGen = 0u;
                PendingAwardAnimation = false;
                HasLastWinner = false;
            }
            ScoreSeq++;
            return true;
        }
        return false;
    }

    public bool RecordRoundWin(bool hostWon, uint matchGen = 0) {
        if (matchGen != 0 && (_voidedMatchGens.Contains(matchGen) || _scoredMatchWinners.ContainsKey(matchGen))) {
            return false;
        }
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
        LastScoredMatchGen = 0u;
        _scoredMatchWinners.Clear();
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
        return !_endedIds.Contains(actionId);
    }

    public bool TryConsumeLandImpact(uint actionId) {
        if (actionId == 0) return true;
        return _landedIds.Add(actionId);
    }

    public void MarkEnded(uint actionId) {
        if (actionId != 0) _endedIds.Add(actionId);
    }
}

// PR-01 & PR-07: Pure C# 3-step Prep Room start handshake (MatchStart -> MatchStartAck -> MatchStartCommit/Cancel)
// plus Guest initial-config & toggle-sequence gating. Compiled into BOTH HKMP.dll and HybridSmoke!
public sealed class TrialPrepHandshake {
    private uint _nextProposalId;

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
    public bool IsGuestAwaitingCommit => GuestLockedProposalId != 0u;

    public bool HasInitialConfig { get; private set; }
    public uint LastSentToggleSeq { get; private set; }
    public uint LastAckedToggleSeq { get; private set; }
    public bool IsGuestAwaitingToggleSync => LastSentToggleSeq > LastAckedToggleSeq;
    public bool CanGuestToggleConfig => HasInitialConfig && !IsGuestAwaitingCommit;
    public bool CanGuestReady => HasInitialConfig && !IsGuestAwaitingToggleSync && !IsGuestAwaitingCommit;

    public void Reset(bool isHost) {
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
        ActiveProposalId = _nextProposalId;
        PendingMatchGen = matchGen;
        PendingPrepGen = prepGen;
        PendingRev = rev;
        HostAckDeadline = now + timeoutSeconds;
        return ActiveProposalId;
    }

    public bool HostCancelProposal(out uint cancelledProposalId) {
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

    // Host re-verifies ALL guards (same proposalId, matchGen, prepGen, rev, both still ready & free)
    // before committing; returns true to emit MatchStartCommit, or false to emit MatchStartCancel.
    public bool HostTryCommitOnAck(
        uint proposalId, uint matchGen, uint prepGen,
        uint currentPrepGen, uint currentRev,
        bool hostReadyAndFree, bool remoteStillReady,
        out uint commitMatchGen
    ) {
        commitMatchGen = 0u;
        bool valid = ActiveProposalId != 0u &&
            proposalId == ActiveProposalId &&
            matchGen == PendingMatchGen &&
            prepGen == PendingPrepGen &&
            currentPrepGen == PendingPrepGen &&
            currentRev == PendingRev &&
            hostReadyAndFree && remoteStillReady;
        if (valid) {
            commitMatchGen = PendingMatchGen;
            ActiveProposalId = 0u;
            PendingMatchGen = 0u;
            PendingPrepGen = 0u;
            PendingRev = 0u;
            HostAckDeadline = 0f;
            return true;
        }
        if (ActiveProposalId != 0u && (proposalId == ActiveProposalId || !hostReadyAndFree || !remoteStillReady)) {
            HostCancelProposal(out _);
        }
        return false;
    }

    public uint GuestRecordToggle() {
        unchecked { LastSentToggleSeq++; }
        if (LastSentToggleSeq == 0u) LastSentToggleSeq = 1u;
        return LastSentToggleSeq;
    }

    public void GuestOnConfigSync(uint ackedToggleSeq, bool configChanged) {
        HasInitialConfig = true;
        if (ackedToggleSeq > LastAckedToggleSeq) LastAckedToggleSeq = ackedToggleSeq;
        if (configChanged && GuestLockedProposalId != 0u) {
            GuestUnlock();
        }
    }

    public bool GuestTryAckProposal(
        uint proposalId, uint matchGen, uint prepGen, uint rev,
        uint currentPrepGen, uint currentRev,
        bool guestReadyAndFree, float now, float timeoutSeconds = 4.0f
    ) {
        if (proposalId == 0u || !CanGuestReady || !guestReadyAndFree ||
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

    public bool GuestTryCommit(uint proposalId, uint matchGen, out uint committedMatchGen) {
        committedMatchGen = 0u;
        if (GuestLockedProposalId == 0u || proposalId != GuestLockedProposalId || matchGen != GuestLockedMatchGen) {
            return false;
        }
        committedMatchGen = GuestLockedMatchGen;
        GuestUnlock();
        return true;
    }

    public bool GuestCancelProposal(uint proposalId) {
        if (GuestLockedProposalId == 0u) return false;
        if (proposalId != 0u && proposalId != GuestLockedProposalId) return false;
        GuestUnlock();
        return true;
    }

    public bool GuestCheckCommitTimeout(float now) {
        if (GuestLockedProposalId != 0u && now >= GuestCommitDeadline) {
            GuestUnlock();
            return true;
        }
        return false;
    }

    public void GuestUnlock() {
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
