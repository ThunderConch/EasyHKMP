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
        Action<BossAttackSlot, Vector2, float, uint> onLocalAction,
        Action<int, uint, bool, float> onRemoteHitReceived,
        Action<int, Vector2> onRemoteAttackHitLocal,
        Func<bool> isRoarLocked = null,
        Action<BossAttackSlot, uint, bool, Vector2, float> onLocalActionEnd = null,
        Action<Vector2, uint> onLocalApexOrbs = null,
        Action<Vector2, float, uint> onLocalLandImpact = null);

    void Tick(float dt, float remainingSeconds, float armorRatio, float roarElapsed);
    void PlayRemoteAction(BossAttackSlot slot, Vector2 pos, float facing, uint actionId, float ownerRemainingSeconds = 15f, float age = 0f);
    void OnRemoteActionEnd(BossAttackSlot slot, uint actionId, bool landed = false, Vector2 landPos = default, float landFacing = 1f);
    void OnRemoteApexOrbs(Vector2 apexPos, uint actionId);
    void OnRemoteLandImpact(Vector2 landPos, float facing, uint actionId);
    void TriggerHitFlash();
    void End(bool broken);
}
