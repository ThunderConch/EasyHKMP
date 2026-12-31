using System;
using UnityEngine;

namespace EasyHKMP.HybridCoop.TrialOfRivals;

// Extensible adapter for playable Trial of Rivals bosses (Phase 1: Hornet; Phase 2+: False Knight, Grimm).
internal interface IBrawlBoss {
    BrawlBossKind Kind { get; }
    float ArmorMultiplier { get; }
    float MaxDuration { get; }
    bool IsActive { get; }
    bool IsInAttackAction { get; }

    void Begin(
        Transform host,
        Renderer refBody,
        bool isLocal,
        Action<BossAttackSlot, Vector2, float> onLocalAction,
        Action<int, uint, float> onRemoteHitReceived,
        Action<int, Vector2> onRemoteAttackHitLocal);

    void Tick(float dt, float remainingSeconds, float armorRatio, float roarElapsed);
    void PlayRemoteAction(BossAttackSlot slot, Vector2 pos, float facing);
    void TriggerHitFlash();
    void End(bool broken);
}
