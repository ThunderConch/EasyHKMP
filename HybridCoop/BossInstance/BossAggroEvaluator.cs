using System;
using System.Collections.Generic;

namespace EasyHKMP.HybridCoop.BossInstance;

public readonly struct AggroCandidate {
    public readonly int PlayerKey;
    public readonly float Distance;
    public readonly bool IsDowned;
    public readonly bool IsReviveProtected;
    public readonly bool IsFocusing;

    public AggroCandidate(int playerKey, float distance, bool isDowned, bool isReviveProtected, bool isFocusing) {
        PlayerKey = playerKey;
        Distance = distance;
        IsDowned = isDowned;
        IsReviveProtected = isReviveProtected;
        IsFocusing = isFocusing;
    }
}

// Pure C# 4-stage Boss Aggro evaluator (unit-testable in HybridSmoke without Unity):
//   1) Minimum Hold (2.0s): avoids unfair mid-telegraph boss snapping unless current target goes down.
//   2) Proximity + Recent 3s Burst Damage Threat: punishes uncontested backstab / spell bursts.
//   3) Continuous Target Fatigue (6~8s): gradually shifts aggro to the other alive partner for natural pacing.
//   4) Heal Pressure (+14) & Post-Revive Protection (-1000): pressures distant solo heals while protecting
//      just-revived players during their 2-second invulnerability window.
public sealed class BossAggroEvaluator {
    public const float MinLockSeconds = 2.0f;
    public const float ThreatWindowSeconds = 3.0f;
    public const float FatigueStartSeconds = 6.0f;
    public const float FatigueRatePerSecond = 14.0f;
    public const float FatigueMaxPenalty = 36.0f;
    public const float ThreatCap = 28.0f;
    public const float FocusHealBonus = 14.0f;
    public const float ReviveProtectionPenalty = 1000.0f;
    public const float SwitchMargin = 4.5f;

    private readonly struct DamageSample {
        public readonly int PlayerKey;
        public readonly int Damage;
        public readonly float Time;

        public DamageSample(int playerKey, int damage, float time) {
            PlayerKey = playerKey;
            Damage = damage;
            Time = time;
        }
    }

    private readonly List<DamageSample> _samples = new();
    private int _prevAliveCount;
    public int? CurrentTarget { get; private set; }
    public float LockedUntil { get; private set; } = float.NegativeInfinity;
    public float TrackingSince { get; private set; } = float.NegativeInfinity;

    public void RecordDamage(int playerKey, int damage, float now) {
        if (damage <= 0) return;
        _samples.Add(new DamageSample(playerKey, damage, now));
        PruneSamples(now);
    }

    public float GetRecentThreatDamage(int playerKey, float now) {
        PruneSamples(now);
        float total = 0f;
        for (int i = 0; i < _samples.Count; i++) {
            var s = _samples[i];
            if (s.PlayerKey != playerKey) continue;
            float age = Math.Max(0f, now - s.Time);
            // Smooth linear decay across the 3-second threat window.
            float weight = Math.Max(0f, 1f - age / ThreatWindowSeconds);
            total += s.Damage * weight;
        }
        return total;
    }

    public int? SelectTarget(float now, IReadOnlyList<AggroCandidate> candidates) {
        if (candidates == null || candidates.Count == 0) {
            ClearTarget();
            return null;
        }

        PruneSamples(now);

        // Locate current target if still present and not downed.
        bool hasCurrent = false;
        AggroCandidate currentCand = default;
        int aliveCount = 0;
        for (int i = 0; i < candidates.Count; i++) {
            var c = candidates[i];
            if (c.IsDowned) continue;
            aliveCount++;
            if (CurrentTarget.HasValue && c.PlayerKey == CurrentTarget.Value) {
                hasCurrent = true;
                currentCand = c;
            }
        }

        if (aliveCount == 0) {
            ClearTarget();
            return null;
        }

        // When a partner revives (alive count rises 1 -> 2+), reset continuous tracking start
        // so solo survival time does not instantly max out fatigue on the survivor.
        if (hasCurrent && aliveCount >= 2 && _prevAliveCount == 1) {
            TrackingSince = now;
        }
        _prevAliveCount = aliveCount;

        // Stage 1: Minimum 2.0s hold (unless current target became downed/absent or just revived).
        if (hasCurrent && !currentCand.IsReviveProtected && now < LockedUntil) {
            return currentCand.PlayerKey;
        }

        float trackedSeconds = hasCurrent ? Math.Max(0f, now - TrackingSince) : 0f;
        bool applyFatigue = hasCurrent && aliveCount >= 2 && trackedSeconds > FatigueStartSeconds;

        int? bestKey = null;
        float bestScore = float.NegativeInfinity;
        float currentScore = float.NegativeInfinity;

        for (int i = 0; i < candidates.Count; i++) {
            var c = candidates[i];
            if (c.IsDowned) continue;

            float score = ScoreCandidate(c, now, applyFatigue && c.PlayerKey == currentCand.PlayerKey ? trackedSeconds : 0f);
            if (hasCurrent && c.PlayerKey == currentCand.PlayerKey) {
                currentScore = score;
            }
            if (score > bestScore) {
                bestScore = score;
                bestKey = c.PlayerKey;
            }
        }

        if (!bestKey.HasValue) {
            ClearTarget();
            return null;
        }

        // Small hysteresis margin when switching between two valid targets without fatigue forcing it.
        if (hasCurrent && bestKey.Value != currentCand.PlayerKey && !currentCand.IsReviveProtected &&
            bestScore < currentScore + SwitchMargin) {
            return currentCand.PlayerKey;
        }

        if (!CurrentTarget.HasValue || CurrentTarget.Value != bestKey.Value) {
            CurrentTarget = bestKey.Value;
            TrackingSince = now;
            LockedUntil = now + MinLockSeconds;
        }

        return CurrentTarget;
    }

    private float ScoreCandidate(AggroCandidate c, float now, float continuousTrackedSeconds) {
        // Stage 2: Proximity + Recent 3s Burst Damage Threat (capped below FatigueMaxPenalty so rotation still works late-game)
        float proximity = 100f / (Math.Max(0f, c.Distance) + 2.5f);
        float threat = Math.Min(ThreatCap, GetRecentThreatDamage(c.PlayerKey, now) * 0.45f);

        // Stage 3: Continuous Target Fatigue after 6s (reaches strong shift by 7.5~8.5s)
        float fatiguePenalty = continuousTrackedSeconds > FatigueStartSeconds
            ? Math.Min(FatigueMaxPenalty, (continuousTrackedSeconds - FatigueStartSeconds) * FatigueRatePerSecond)
            : 0f;

        // Stage 4: Heal Pressure & Post-Revive 2s Protection
        float focusBonus = c.IsFocusing ? FocusHealBonus : 0f;
        float revivePenalty = c.IsReviveProtected ? ReviveProtectionPenalty : 0f;

        return proximity + threat + focusBonus - fatiguePenalty - revivePenalty;
    }

    private void PruneSamples(float now) {
        for (int i = _samples.Count - 1; i >= 0; i--) {
            if (now - _samples[i].Time > ThreatWindowSeconds) {
                _samples.RemoveAt(i);
            }
        }
    }

    public void ClearTarget() {
        CurrentTarget = null;
        LockedUntil = float.NegativeInfinity;
        TrackingSince = float.NegativeInfinity;
        _prevAliveCount = 0;
    }
}
