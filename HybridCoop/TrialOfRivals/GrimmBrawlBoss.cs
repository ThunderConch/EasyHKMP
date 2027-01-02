using System;
using System.Collections.Generic;
using EasyHKMP.HybridCoop.Core;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EasyHKMP.HybridCoop.TrialOfRivals;

// Phase 2 Trickster playable boss: Troupe Master Grimm.
// Swift theatrical stride + terrain-clamped blink evade, 7.0x Armor HP (147 HP on Pure Nail 21, 58 HP cap):
//   - Attack (ground): Dash Uppercut + 3 arcing flame orbs (1.5s cd, 2 masks uppercut / 1 mask orbs)
//   - Attack (air):    Dive Kick + short slide (1.2s cd, 1 mask)
//   - Spell (ground):  Firebats 3-volley at 0.18s stagger (1.8s cd, 1 mask)
//   - Spell (air):     Flame Pillars x3 with 0.48s ground telegraph & recovery lock (3.0s cd, 2 masks)
//   - Dash:            Short Teleport Evade with wall-clamp raycast & brief i-frame (0.9s cd)
internal sealed class GrimmBrawlBoss : IBrawlBoss {
    internal const string PreloadScene = "GG_Grimm";
    internal const string PreloadPath = "Grimm Scene/Grimm Boss";

    private const float WalkSpeed = 11.4f;
    private const float UppercutCd = 1.5f;
    private const float DiveKickCd = 1.2f;
    private const float FirebatsCd = 1.8f;
    private const float FlamePillarsCd = 3.0f;
    private const float TeleportCd = 0.9f;
    private const float TeleportDistance = 5.2f;
    private const float TeleportInvulnSeconds = 0.18f;

    public BrawlBossKind Kind => BrawlBossKind.Grimm;
    public float ArmorMultiplier => BrawlBossSpecs.GrimmArmorMultiplier; // 7.0x -> 147 HP
    public float MaxDuration => 15f;
    public bool IsActive { get; private set; }
    public bool IsInAttackAction => _activeAction != 0;

    private Transform _host;
    private Renderer _refBody;
    private bool _isLocal;
    private Action<BossAttackSlot, Vector2, float, uint> _onLocalAction;
    private Action<int, uint, bool, float> _onRemoteHitReceived;
    private Action<int, Vector2> _onRemoteAttackHitLocal;
    private Func<bool> _isRoarLocked;
    private Action<BossAttackSlot, uint, bool, Vector2, float> _onLocalActionEnd;
    private Action<Vector2, uint> _onLocalApexOrbs;

    private GameObject _visualRoot;
    private GameObject _overlayGo;
    private tk2dSprite _bossSprite;
    private tk2dSpriteAnimator _bossAnim;
    private SoulFlare _overlayFlare;
    private GameObject _remoteHitbox;

    private bool _hidHostRenderer;
    private bool _gravityFrozen;
    private float _savedGravityScale = 0.79f;
    private float _facing = 1f;
    private float _hitFlash;
    private float _uppercutCd;
    private float _diveCd;
    private float _batsCd;
    private float _pillarsCd;
    private float _teleportCd;
    private float _remoteTeleportInvulnUntil;
    private string _currentAnim;

    private BossAttackSlot _activeAction;
    private uint _nextActionId;
    private uint _activeActionId;
    private float _actionTimer;
    private float _actionDuration;
    private float _actionFacing = 1f;
    private bool _actionPhaseFired;
    private bool _uppercutAscentStarted;
    private bool _uppercutRose;
    private bool _diveLanded;
    private Vector3 _remotePrevPos;
    private float _remoteActionLockUntil;
    private uint _remoteLockActionId;
    private readonly TrialActionOrderTracker _remoteActionOrder = new();

    private static AudioClip _cachedRoarClip;
    private static AudioClip _cachedFlameClip;

    public void Begin(
        Transform host,
        Renderer refBody,
        bool isLocal,
        Action<BossAttackSlot, Vector2, float, uint> onLocalAction,
        Action<int, uint, bool, float> onRemoteHitReceived,
        Action<int, Vector2> onRemoteAttackHitLocal,
        Func<bool> isRoarLocked = null,
        Action<BossAttackSlot, uint, bool, Vector2, float> onLocalActionEnd = null,
        Action<Vector2, uint> onLocalApexOrbs = null,
        Action<Vector2, float, uint> onLocalLandImpact = null) {
        End(false);
        if (!host) return;

        IsActive = true;
        _host = host;
        _refBody = refBody;
        _isLocal = isLocal;
        _onLocalAction = onLocalAction;
        _onRemoteHitReceived = onRemoteHitReceived;
        _onRemoteAttackHitLocal = onRemoteAttackHitLocal;
        _isRoarLocked = isRoarLocked;
        _onLocalActionEnd = onLocalActionEnd;
        _onLocalApexOrbs = onLocalApexOrbs;
        _facing = host.localScale.x < 0f ? 1f : -1f;
        _hitFlash = 0.9f;
        _uppercutCd = _diveCd = _batsCd = _pillarsCd = _teleportCd = 0f;
        _remoteTeleportInvulnUntil = 0f;
        _activeAction = 0;
        _nextActionId = 0u;
        _activeActionId = 0u;
        _currentAnim = null;
        _remotePrevPos = host.position;
        _remoteActionLockUntil = 0f;
        _remoteLockActionId = 0u;
        _remoteActionOrder.Reset();

        bool hasSprite = BrawlBossCommon.TryAttachPreloadVisual(
            PreloadScene, PreloadPath, _host, _refBody, new Vector3(0f, 0.88f, 0f),
            out _visualRoot, out _overlayGo, out _bossSprite, out _bossAnim, out _overlayFlare);

        // Safety: NEVER hide the host Knight renderer if Grimm's sprite failed to preload.
        if (hasSprite && _refBody && _refBody.enabled) {
            _refBody.enabled = false;
            _hidHostRenderer = true;
        }

        if (!_isLocal) {
            _remoteHitbox = BrawlBossCommon.CreateBossHurtbox(
                _host, new Vector2(1.45f, 2.45f), new Vector2(0f, 0.25f), 1.08f,
                isInvulnerable: () => Time.unscaledTime < _remoteTeleportInvulnUntil || (_isRoarLocked != null && _isRoarLocked()),
                onHit: (dmg, burstId, isSpell, sentAt) => {
                    _onRemoteHitReceived?.Invoke(dmg, burstId, isSpell, sentAt);
                });
        }

        PlayAnim("Roar", "Bow", "Balloon", "Idle");
        GrimmTeleportPlumeFx.Spawn(_host.position, _refBody);
        NativeFx.SpawnFocusBurst(_host.position, 1.25f, 1.2f);
        PlayRoarSfx();
        BrawlBossCommon.ShakeCamera("AverageShake");
    }

    public void Tick(float dt, float remainingSeconds, float armorRatio, float roarElapsed) {
        if (!IsActive || !_host) return;
        bool roarLocked = roarElapsed >= 0f && roarElapsed < 0.70f;

        _hitFlash = Max(0f, _hitFlash - dt * 4.5f);
        _uppercutCd = Max(0f, _uppercutCd - dt);
        _diveCd = Max(0f, _diveCd - dt);
        _batsCd = Max(0f, _batsCd - dt);
        _pillarsCd = Max(0f, _pillarsCd - dt);
        _teleportCd = Max(0f, _teleportCd - dt);

        if (_isLocal) {
            TickLocalControl(dt, roarLocked || (_isRoarLocked?.Invoke() ?? false));
        } else {
            // B08: Only update facing from host scale when not locked in a remote attack animation.
            if (Time.time >= _remoteActionLockUntil) {
                float sx = _host.localScale.x;
                if (Abs(sx) > 0.01f) _facing = sx < 0f ? 1f : -1f;
            }
            Vector3 curPos = _host.position;
            if (!roarLocked && Time.time >= _remoteActionLockUntil && dt > 0.0001f) {
                float vx = Abs(curPos.x - _remotePrevPos.x) / dt;
                float vy = (curPos.y - _remotePrevPos.y) / dt;
                bool grounded = BrawlBossCommon.IsNearFloor(curPos, 1.45f) && Abs(vy) < 1.5f;
                if (!grounded) {
                    PlayAnimIfChanged("Evade", "Tele In", "Idle");
                } else if (vx > 0.8f) {
                    PlayAnimIfChanged("Evade", "Slash", "Idle");
                } else {
                    PlayAnimIfChanged("Idle");
                }
            }
            _remotePrevPos = curPos;
        }

        UpdateVisualOrientation();
        BrawlBossCommon.UpdateExpiryBlink(_bossSprite, remainingSeconds);
        _overlayFlare?.DrawBossArmorOverlay(Vector3.zero, Time.time, armorRatio, _hitFlash, roarElapsed,
            isFallbackSilhouette: _bossSprite == null, fallbackKind: BrawlBossKind.Grimm, remainingSeconds: remainingSeconds);
    }

    public void OnRemoteActionEnd(BossAttackSlot slot, uint actionId, bool landed = false, Vector2 landPos = default, float landFacing = 1f) {
        if (!IsActive || _isLocal) return;
        _remoteActionOrder.MarkEnded(actionId);
        BrawlBossCommon.SharedRemoteStrikeZone.EndAction(actionId, slot);
        if (actionId == 0 || actionId == _remoteLockActionId) {
            _remoteActionLockUntil = Min(_remoteActionLockUntil, Time.time);
        }
    }

    public void OnRemoteApexOrbs(Vector2 apexPos, uint actionId) {
        // B05: Spawn the 3 remote arcing flame orbs at the exact authoritative apex coordinates sent by local Grimm.
        if (!IsActive || _isLocal || !_remoteActionOrder.TryConsumeApex(actionId)) return;
        PlayFlameSfx();
        SpawnUppercutOrbs(apexPos, followOrigin: null, delay: 0f, harmLocalHero: true);
    }

    public void OnRemoteLandImpact(Vector2 landPos, float facing, uint actionId) { }

    public void PlayRemoteAction(BossAttackSlot slot, Vector2 pos, float facing, uint actionId, float ownerRemainingSeconds = 15f, float age = 0f) {
        if (!IsActive || !_host || !_remoteActionOrder.TryStart(actionId)) return;
        _facing = facing >= 0f ? 1f : -1f;
        _remoteLockActionId = actionId;
        UpdateVisualOrientation();

        switch (slot) {
            case BossAttackSlot.GroundAttack:
                _remoteActionLockUntil = Time.time + Max(0f, Min(0.72f, ownerRemainingSeconds) - age);
                PlayAnim("Uppercut Antic", "Uppercut", "Slash Antic", "Slash", "Idle");
                NativeFx.PlaySfx(NativeFx.TryGetShadowDashClip(), 0.62f, 1.22f);
                var uppercut = new TrialStrikeTiming(ownerRemainingSeconds, age, 0.14f, 0.56f);
                if (uppercut.CanStart) {
                    BrawlBossCommon.SharedRemoteStrikeZone.Spawn(
                        _host, new Vector2(_facing * 0.85f, 0.35f), new Vector2(2.5f, 2.7f),
                        duration: uppercut.Duration, windupDelay: uppercut.Windup,
                        onHitHero: p => _onRemoteAttackHitLocal?.Invoke(2, p), slot: BossAttackSlot.GroundAttack, actionId: actionId);
                }
                // B05: Orbs spawn on exact authoritative BossApexOrbs arrival (no blind position guess).
                break;

            case BossAttackSlot.AirAttack:
                _remoteActionLockUntil = Time.time + Max(0f, Min(0.52f, ownerRemainingSeconds) - age);
                PlayAnim("Air Dash", "Slash", "Evade", "Idle");
                NativeFx.PlaySfx(NativeFx.TryGetDashClip(), 0.65f, 1.32f);
                var kick = new TrialStrikeTiming(ownerRemainingSeconds, age, 0.10f, 0.48f);
                if (kick.CanStart) {
                    BrawlBossCommon.SharedRemoteStrikeZone.Spawn(
                        _host, new Vector2(_facing * 0.55f, -0.30f), new Vector2(2.4f, 2.1f),
                        duration: kick.Duration, windupDelay: kick.Windup,
                        onHitHero: p => _onRemoteAttackHitLocal?.Invoke(1, p), slot: BossAttackSlot.AirAttack, actionId: actionId);
                }
                break;

            case BossAttackSlot.GroundSpell:
                _remoteActionLockUntil = Time.time + Max(0f, Min(0.42f, ownerRemainingSeconds) - age);
                PlayAnim("Cast", "Cast Antic", "Spike Attack", "Idle");
                PlayFlameSfx();
                if (ownerRemainingSeconds > 0.05f) {
                    SpawnFirebatsVolley(pos, _facing, harmLocalHero: true);
                }
                break;

            case BossAttackSlot.AirSpell:
                _remoteActionLockUntil = Time.time + Max(0f, Min(0.60f, ownerRemainingSeconds) - age);
                PlayAnim("Balloon", "Spike Attack", "Cast", "Roar", "Idle");
                PlayFlameSfx();
                if (ownerRemainingSeconds > 0.10f) {
                    SpawnFlamePillarsVolley(pos, _facing, harmLocalHero: true);
                }
                break;

            case BossAttackSlot.Backstep:
                _remoteActionLockUntil = Time.time + Max(0f, Min(0.24f, ownerRemainingSeconds) - age);
                _remoteTeleportInvulnUntil = Time.unscaledTime + Max(0f, TeleportInvulnSeconds - age);
                PlayAnim("Tele Out", "Tele In", "Evade", "Bow", "Idle");
                GrimmTeleportPlumeFx.Spawn(_host.position, _refBody);
                GrimmTeleportPlumeFx.Spawn(pos, _refBody);
                NativeFx.PlaySfx(NativeFx.TryGetShadowDashClip(), 0.52f, 1.38f);
                break;
        }
    }

    public void TriggerHitFlash() => _hitFlash = 1f;

    public void End(bool broken) {
        if (!IsActive) return;
        IsActive = false;

        RestoreLocalGravity();
        BrawlBossCommon.SharedRemoteStrikeZone.ClearAll();
        GrimmFirebatProjectile.ClearAll();
        GrimmFlameOrb.ClearAll();
        GrimmFlamePillar.ClearAll();
        GrimmTeleportPlumeFx.ClearAll();

        if (_hidHostRenderer && _refBody) {
            _refBody.enabled = true;
            _hidHostRenderer = false;
        }
        if (_remoteHitbox) UnityEngine.Object.Destroy(_remoteHitbox);
        _remoteHitbox = null;

        _overlayFlare?.Dispose();
        _overlayFlare = null;
        if (_overlayGo) UnityEngine.Object.Destroy(_overlayGo);
        _overlayGo = null;

        if (_visualRoot) UnityEngine.Object.Destroy(_visualRoot);
        _visualRoot = null;
        _bossSprite = null;
        _bossAnim = null;
        _host = null;
    }

    private void TickLocalControl(float dt, bool roarLocked) {
        var hero = HeroController.SilentInstance;
        if (!hero) return;

        var body = hero.GetComponent<Rigidbody2D>();
        if (roarLocked) {
            if (body) BrawlBossCommon.SetVelocity(body, new Vector2(0f, Min(BrawlBossCommon.GetVelocity(body).y, 0f)));
            return;
        }

        // B07: Always advance active actions (including AirSpell gravity restore) even when pause/chat blocks input.
        if (_activeAction != 0) {
            _actionTimer += dt;
            if (body) {
                if (_activeAction == BossAttackSlot.GroundAttack) {
                    // B05: 0.14s windup -> 0.22s forward dash -> guaranteed upward drive (even across a large dt spike)
                    // -> natural gravity deceleration emitting the 3 flame orbs ONLY on genuine post-ascent apex
                    // (vy <= 0.1f) or ceiling contact (<= 0.85u), NEVER from timeout recovery on the floor!
                    if (_actionTimer < 0.14f) {
                        BrawlBossCommon.SetVelocity(body, Vector2.zero);
                    } else if (_actionTimer < 0.36f) {
                        BrawlBossCommon.SetVelocity(body, new Vector2(_actionFacing * 22.0f, 0f));
                    } else if (!_actionPhaseFired && (!_uppercutAscentStarted || _actionTimer < 0.48f)) {
                        if (!_uppercutAscentStarted) {
                            _uppercutAscentStarted = true;
                            _uppercutRose = true;
                            // Guarantee enough remaining duration to reach true apex even if dt skipped 0.36..0.48s.
                            _actionDuration = Max(_actionDuration, _actionTimer + 0.28f);
                        }
                        BrawlBossCommon.SetVelocity(body, new Vector2(_actionFacing * 4.5f, 15.5f));
                        bool hitCeiling = Physics2D.Raycast(_host.position, Vector2.up, 0.85f, BrawlBossCommon.TerrainMask).collider != null;
                        if (hitCeiling) {
                            _actionPhaseFired = true;
                            BrawlBossCommon.SetVelocity(body, new Vector2(_actionFacing * 2.0f, 0f));
                            Vector2 apex = _host.position;
                            PlayFlameSfx();
                            SpawnUppercutOrbs(apex, followOrigin: null, delay: 0f, harmLocalHero: false);
                            _onLocalApexOrbs?.Invoke(apex, _activeActionId);
                        }
                    } else {
                        // Let gravity naturally bring vy from positive down to <= 0 for true apex emission.
                        float curVy = BrawlBossCommon.GetVelocity(body).y;
                        _actionDuration = TrialBossMotion.UppercutEnd(_actionDuration, _actionTimer, curVy, _actionPhaseFired);
                        BrawlBossCommon.SetVelocity(body, new Vector2(_actionFacing * 3.0f, curVy));
                        bool hitCeiling = Physics2D.Raycast(_host.position, Vector2.up, 0.85f, BrawlBossCommon.TerrainMask).collider != null;
                        if (!_actionPhaseFired && _uppercutRose && (curVy <= 0.1f || hitCeiling)) {
                            _actionPhaseFired = true;
                            Vector2 apex = _host.position;
                            PlayFlameSfx();
                            SpawnUppercutOrbs(apex, followOrigin: null, delay: 0f, harmLocalHero: false);
                            _onLocalApexOrbs?.Invoke(apex, _activeActionId);
                        }
                    }
                } else if (_activeAction == BossAttackSlot.AirAttack) {
                    if (_actionTimer < 0.10f) {
                        BrawlBossCommon.SetVelocity(body, Vector2.zero);
                    } else if (!_diveLanded) {
                        BrawlBossCommon.SetVelocity(body, new Vector2(_actionFacing * 19.5f, -21.0f));
                        if (hero.cState.onGround && _actionTimer > 0.15f) {
                            _diveLanded = true;
                            _actionDuration = Min(_actionDuration, _actionTimer + 0.18f);
                            NativeFx.SpawnVoidBurst(_host.position + Vector3.down * 0.3f, 0.72f, 0.5f);
                        }
                    } else {
                        // Short theatrical floor slide after dive-kick touchdown.
                        BrawlBossCommon.SetVelocity(body, new Vector2(_actionFacing * 14.5f, 0f));
                    }
                } else if (_activeAction == BossAttackSlot.AirSpell) {
                    // Freeze gravity with clear startup + recovery so Flame Pillars cannot be spammed while fleeing.
                    BrawlBossCommon.SetVelocity(body, Vector2.zero);
                } else if (_activeAction == BossAttackSlot.GroundSpell) {
                    BrawlBossCommon.SetVelocity(body, new Vector2(0f, BrawlBossCommon.GetVelocity(body).y));
                }
            }

            if (_actionTimer >= _actionDuration) {
                var finished = _activeAction;
                uint finishedId = _activeActionId;
                if (finished == BossAttackSlot.AirSpell) {
                    RestoreLocalGravity();
                }
                _activeAction = 0;
                _activeActionId = 0u;
                _actionPhaseFired = false;
                _uppercutAscentStarted = false;
                _uppercutRose = false;
                bool wasDive = finished == BossAttackSlot.AirAttack && _diveLanded;
                _diveLanded = false;
                if (wasDive) _onLocalActionEnd?.Invoke(finished, finishedId, false, Vector2.zero, 1f);
                UpdateLocomotionAnim(hero, body, 0f);
            }
            return;
        }

        var input = GameManager.UnsafeInstance?.inputHandler?.inputActions;
        if (input == null || BrawlBossCommon.IsBossLocalInputBlocked()) {
            if (body) BrawlBossCommon.SetVelocity(body, new Vector2(0f, BrawlBossCommon.GetVelocity(body).y));
            UpdateLocomotionAnim(hero, body, 0f);
            return;
        }

        float moveX = 0f;
        if (input.left.IsPressed) moveX -= 1f;
        if (input.right.IsPressed) moveX += 1f;
        if (Abs(moveX) > 0.1f) _facing = moveX > 0f ? 1f : -1f;
        if (body) {
            BrawlBossCommon.SetVelocity(body, new Vector2(moveX * WalkSpeed, BrawlBossCommon.GetVelocity(body).y));
        }
        UpdateLocomotionAnim(hero, body, moveX);

        bool grounded = hero.cState.onGround;
        Vector2 origin = _host.position;

        // 1) Attack -> Dash Uppercut (ground, 2 masks + 3 flame orbs at true apex) / Dive Kick (air, 1 mask)
        if (input.attack.WasPressed) {
            if (grounded && _uppercutCd <= 0f) {
                _uppercutCd = UppercutCd;
                _activeAction = BossAttackSlot.GroundAttack;
                _activeActionId = ++_nextActionId;
                _actionTimer = 0f;
                _actionDuration = 0.72f;
                _actionFacing = _facing;
                _actionPhaseFired = false;
                _uppercutAscentStarted = false;
                _uppercutRose = false;
                PlayAnim("Uppercut Antic", "Uppercut", "Slash Antic", "Slash", "Idle");
                NativeFx.PlaySfx(NativeFx.TryGetShadowDashClip(), 0.65f, 1.22f);
                _onLocalAction?.Invoke(BossAttackSlot.GroundAttack, origin, _facing, _activeActionId);
                return;
            }
            if (!grounded && _diveCd <= 0f) {
                _diveCd = DiveKickCd;
                _activeAction = BossAttackSlot.AirAttack;
                _activeActionId = ++_nextActionId;
                _actionTimer = 0f;
                _actionDuration = 0.52f;
                _actionFacing = _facing;
                _diveLanded = false;
                PlayAnim("Air Dash", "Slash", "Evade", "Idle");
                NativeFx.PlaySfx(NativeFx.TryGetDashClip(), 0.65f, 1.32f);
                _onLocalAction?.Invoke(BossAttackSlot.AirAttack, origin, _facing, _activeActionId);
                return;
            }
        }

        // 2) Spell -> Firebats 3-Volley (ground, 1 mask) / Flame Pillars (air, 2 masks)
        if (input.cast.WasPressed || input.quickCast.WasPressed) {
            if (grounded && _batsCd <= 0f) {
                _batsCd = FirebatsCd;
                _activeAction = BossAttackSlot.GroundSpell;
                _activeActionId = ++_nextActionId;
                _actionTimer = 0f;
                _actionDuration = 0.42f;
                _actionFacing = _facing;
                PlayAnim("Cast Antic", "Cast", "Spike Attack", "Idle");
                PlayFlameSfx();
                SpawnFirebatsVolley(origin, _facing, harmLocalHero: false);
                _onLocalAction?.Invoke(BossAttackSlot.GroundSpell, origin, _facing, _activeActionId);
                return;
            }
            if (!grounded && _pillarsCd <= 0f) {
                _pillarsCd = FlamePillarsCd;
                _activeAction = BossAttackSlot.AirSpell;
                _activeActionId = ++_nextActionId;
                _actionTimer = 0f;
                _actionDuration = 0.60f; // Clear startup + recovery lock prevents hit-and-run cheese.
                _actionFacing = _facing;
                FreezeLocalGravity(body);
                PlayAnim("Balloon", "Spike Attack", "Cast", "Roar", "Idle");
                PlayFlameSfx();

                Transform opponent = BrawlBossCommon.FindRemotePartnerTransform();
                float rawTargetX = opponent ? opponent.position.x : origin.x + _facing * 4.5f;
                float clampedX = BrawlBossCommon.ClampArenaX(origin, rawTargetX, 1.2f);
                float floorY = BrawlBossCommon.SampleFloorY(clampedX, origin.y);
                var target = new Vector2(clampedX, floorY);
                SpawnFlamePillarsVolley(target, _facing, harmLocalHero: false);
                _onLocalAction?.Invoke(BossAttackSlot.AirSpell, target, _facing, _activeActionId);
                return;
            }
        }

        // 3) Dash -> Short Teleport Evade (raycast-clamped against arena walls, zero wall-clipping)
        if (input.dash.WasPressed && _teleportCd <= 0f) {
            _teleportCd = TeleportCd;
            uint tpId = ++_nextActionId;
            float dir = Abs(moveX) > 0.1f ? (moveX > 0f ? 1f : -1f) : -_facing;
            Vector2 dest = BrawlBossCommon.ClampHorizontalTeleport(origin, dir * TeleportDistance, margin: 0.90f);
            GrimmTeleportPlumeFx.Spawn(origin, _refBody);
            _host.position = new Vector3(dest.x, dest.y, _host.position.z);
            if (body) {
                body.position = dest;
                BrawlBossCommon.SetVelocity(body, new Vector2(0f, Max(0f, BrawlBossCommon.GetVelocity(body).y)));
            }
            GrimmTeleportPlumeFx.Spawn(dest, _refBody);
            PlayAnim("Tele Out", "Tele In", "Evade", "Bow", "Idle");
            NativeFx.PlaySfx(NativeFx.TryGetShadowDashClip(), 0.56f, 1.38f);
            _onLocalAction?.Invoke(BossAttackSlot.Backstep, dest, _facing, tpId);
        }
    }

    private void SpawnUppercutOrbs(Vector2 fallbackApex, Transform followOrigin, float delay, bool harmLocalHero) {
        Vector2[] vels = {
            new(-5.4f, 5.2f),
            new(0.0f, 6.8f),
            new(5.4f, 5.2f)
        };
        for (int i = 0; i < vels.Length; i++) {
            GrimmFlameOrb.Spawn(fallbackApex, followOrigin, vels[i], delay, _refBody, harmLocalHero,
                harmLocalHero ? p => _onRemoteAttackHitLocal?.Invoke(1, p) : null);
        }
    }

    private void SpawnFirebatsVolley(Vector2 origin, float facing, bool harmLocalHero) {
        float[] yOffsets = { 0.15f, 0.95f, 0.35f };
        for (int i = 0; i < 3; i++) {
            GrimmFirebatProjectile.Spawn(
                origin + new Vector2(facing * 0.9f, yOffsets[i]), facing, delay: i * 0.18f, i,
                _refBody, harmLocalHero, harmLocalHero ? p => _onRemoteAttackHitLocal?.Invoke(1, p) : null);
        }
    }

    private void SpawnFlamePillarsVolley(Vector2 baseFloorPos, float facing, bool harmLocalHero) {
        float[] offsets = { 0f, facing * 2.55f, -facing * 2.35f };
        for (int i = 0; i < offsets.Length; i++) {
            float rawX = baseFloorPos.x + offsets[i];
            float clampedX = BrawlBossCommon.ClampArenaX(baseFloorPos + Vector2.up * 1.0f, rawX, 1.15f);
            float floorY = BrawlBossCommon.SampleFloorY(clampedX, baseFloorPos.y);
            GrimmFlamePillar.Spawn(
                new Vector2(clampedX, floorY), delay: i * 0.36f, _refBody, harmLocalHero,
                harmLocalHero ? p => _onRemoteAttackHitLocal?.Invoke(2, p) : null);
        }
    }

    private void FreezeLocalGravity(Rigidbody2D body) {
        if (!body || _gravityFrozen) return;
        _savedGravityScale = body.gravityScale > 0.01f ? body.gravityScale : 0.79f;
        body.gravityScale = 0f;
        BrawlBossCommon.SetVelocity(body, Vector2.zero);
        _gravityFrozen = true;
    }

    private void RestoreLocalGravity() {
        if (!_gravityFrozen) return;
        _gravityFrozen = false;
        var body = HeroController.SilentInstance?.GetComponent<Rigidbody2D>();
        if (body) body.gravityScale = _savedGravityScale;
    }

    private void UpdateLocomotionAnim(HeroController hero, Rigidbody2D body, float moveX) {
        if (!hero.cState.onGround) {
            PlayAnimIfChanged("Evade", "Tele In", "Idle");
        } else if (Abs(moveX) > 0.1f) {
            PlayAnimIfChanged("Evade", "Slash", "Idle");
        } else {
            PlayAnimIfChanged("Idle");
        }
    }

    private void PlayAnimIfChanged(params string[] names) {
        if (!_bossAnim) return;
        foreach (string n in names) {
            if (_currentAnim == n) return;
            var clip = _bossAnim.GetClipByName(n);
            if (clip != null) {
                _currentAnim = n;
                _bossAnim.Play(clip);
                return;
            }
        }
    }

    private void PlayAnim(params string[] names) {
        if (!_bossAnim) return;
        foreach (string n in names) {
            var clip = _bossAnim.GetClipByName(n);
            if (clip != null) {
                _currentAnim = n;
                _bossAnim.Play(clip);
                return;
            }
        }
    }

    private void UpdateVisualOrientation() {
        if (!_visualRoot) return;
        float hostSign = _host && _host.localScale.x < 0f ? -1f : 1f;
        float desired = -_facing * hostSign;
        _visualRoot.transform.localScale = new Vector3(desired * 0.78f, 0.78f, 1f);
    }

    private static void PlayRoarSfx() {
        if (!_cachedRoarClip) {
            _cachedRoarClip = BrawlBossCommon.FindPrefabSfxClip(PreloadScene, PreloadPath, "roar", "scream", "yell", "voice");
        }
        if (_cachedRoarClip) {
            NativeFx.PlaySfx(_cachedRoarClip, 0.78f, 1.0f);
        } else {
            NativeFx.PlaySfx(NativeFx.TryGetShadowDashClip(), 0.56f, 0.92f);
            NativeFx.PlaySfx(NativeFx.TryGetFocusHealClip(), 0.36f, 0.84f);
        }
    }

    private static void PlayFlameSfx() {
        if (!_cachedFlameClip) {
            _cachedFlameClip = BrawlBossCommon.FindPrefabSfxClip(PreloadScene, PreloadPath, "flame", "fire", "bat", "cast");
        }
        if (_cachedFlameClip) {
            NativeFx.PlaySfx(_cachedFlameClip, 0.62f, 1.02f);
        } else {
            NativeFx.PlaySfx(NativeFx.TryGetShadowDashClip(), 0.48f, 1.24f);
        }
    }

    private sealed class GrimmFirebatProjectile : MonoBehaviour {
        private static readonly List<GrimmFirebatProjectile> Active = new();
        private const float Speed = 14.5f;
        private const float Lifetime = 1.45f;

        private Vector3 _origin;
        private float _facing;
        private float _startAt;
        private int _index;
        private BrawlBossCommon.ProjectileMotion _motion;
        private bool _harmLocalHero;
        private bool _hitOnce;
        private Action<Vector2> _onHitHero;
        private SoulFlare _flare;

        internal static void ClearAll() {
            for (int i = Active.Count - 1; i >= 0; i--) {
                if (!Active[i]) continue;
                Active[i].enabled = false;
                UnityEngine.Object.Destroy(Active[i].gameObject);
            }
            Active.Clear();
        }

        internal static void Spawn(Vector2 origin, float facing, float delay, int index, Renderer refBody,
            bool harmLocalHero, Action<Vector2> onHitHero) {
            var go = new GameObject("TrialOfRivals GrimmFirebat");
            go.transform.position = new Vector3(origin.x, origin.y, 0f);
            var proj = go.AddComponent<GrimmFirebatProjectile>();
            Active.Add(proj);
            proj._origin = go.transform.position;
            proj._facing = facing >= 0f ? 1f : -1f;
            proj._startAt = Time.time + Max(0f, delay);
            proj._index = index;
            proj._harmLocalHero = harmLocalHero;
            if (harmLocalHero) proj._motion.Sample();
            proj._onHitHero = onHitHero;
            if (refBody) proj._flare = new SoulFlare(go, refBody);
        }

        private void Update() {
            float now = Time.time;
            if (now < _startAt) {
                if (_harmLocalHero) _motion.Sample();
                return;
            }
            float age = now - _startAt;
            float dt = Min(Time.deltaTime, age);
            float limit = dt > 0f ? Clamp01(1f - (age - Lifetime) / dt) : 1f;
            Vector2 from = transform.position;
            Vector2 to = new Vector2(_origin.x + _facing * Speed * age,
                _origin.y + Sin(age * 9.5f + _index * 1.4f) * 0.42f);
            Vector2 step = to - from;
            var hit = Physics2D.Raycast(from, step.normalized, step.magnitude + 0.45f, BrawlBossCommon.TerrainMask);
            if (hit.collider && step.sqrMagnitude > 0f)
                limit = Min(limit, Clamp01((hit.distance - 0.45f) / step.magnitude));
            if (_harmLocalHero && !_hitOnce && _motion.Crosses(from, to, limit, 1.05f, _startAt) &&
                !HeroController.SilentInstance.cState.shadowDashing) {
                _hitOnce = true;
                _onHitHero?.Invoke(Vector2.Lerp(from, to, limit));
            }
            if (_hitOnce || hit.collider || age >= Lifetime) {
                Destroy(gameObject);
                return;
            }
            transform.position = to;
            _flare?.DrawGrimmFirebat(Vector3.zero, _facing, now);
        }

        private void OnDestroy() {
            Active.Remove(this);
            _flare?.Dispose();
        }
    }

    private sealed class GrimmFlameOrb : MonoBehaviour {
        private static readonly List<GrimmFlameOrb> Active = new();
        private const float Gravity = 18.0f;
        private const float Lifetime = 1.55f;

        private Transform _followOrigin;
        private Vector2 _vel;
        private Vector2 _origin;
        private float _startAt;
        private bool _launched;
        private BrawlBossCommon.ProjectileMotion _motion;
        private bool _harmLocalHero;
        private bool _hitOnce;
        private Action<Vector2> _onHitHero;
        private SoulFlare _flare;

        internal static void ClearAll() {
            for (int i = Active.Count - 1; i >= 0; i--) {
                if (!Active[i]) continue;
                Active[i].enabled = false;
                UnityEngine.Object.Destroy(Active[i].gameObject);
            }
            Active.Clear();
        }

        internal static void Spawn(Vector2 fallbackOrigin, Transform followOrigin, Vector2 vel, float delay, Renderer refBody,
            bool harmLocalHero, Action<Vector2> onHitHero) {
            var go = new GameObject("TrialOfRivals GrimmFlameOrb");
            go.transform.position = new Vector3(fallbackOrigin.x, fallbackOrigin.y, 0f);
            var orb = go.AddComponent<GrimmFlameOrb>();
            Active.Add(orb);
            orb._followOrigin = followOrigin;
            orb._vel = vel;
            orb._startAt = Time.time + Max(0f, delay);
            orb._harmLocalHero = harmLocalHero;
            if (harmLocalHero) orb._motion.Sample();
            orb._onHitHero = onHitHero;
            if (refBody) orb._flare = new SoulFlare(go, refBody);
        }

        private void Update() {
            float now = Time.time;
            if (now < _startAt) {
                if (_harmLocalHero) _motion.Sample();
                return;
            }
            if (!_launched) {
                _launched = true;
                if (_followOrigin) transform.position = new Vector3(_followOrigin.position.x, _followOrigin.position.y, 0f);
                _origin = transform.position;
            }
            float age = now - _startAt;
            float dt = Min(Time.deltaTime, age);
            float limit = dt > 0f ? Clamp01(1f - (age - Lifetime) / dt) : 1f;
            Vector2 from = transform.position;
            Vector2 to = _origin + new Vector2(_vel.x * age, TrialProjectileSweep.BallisticHeight(_vel.y, Gravity, age));
            Vector2 step = to - from;
            bool blocked = false;
            if (step.sqrMagnitude > 0.0001f) {
                var hit = Physics2D.Raycast(from, step.normalized, step.magnitude + 0.35f, BrawlBossCommon.TerrainMask);
                if (hit.collider) {
                    blocked = true;
                    limit = Min(limit, Clamp01((hit.distance - 0.35f) / step.magnitude));
                }
            }
            if (_harmLocalHero && !_hitOnce && _motion.Crosses(from, to, limit, 0.95f, _startAt) &&
                !HeroController.SilentInstance.cState.shadowDashing) {
                _hitOnce = true;
                _onHitHero?.Invoke(Vector2.Lerp(from, to, limit));
            }
            if (_hitOnce || blocked || age >= Lifetime) {
                Destroy(gameObject);
                return;
            }
            transform.position = to;
            _flare?.DrawGrimmFlameOrb(Vector3.zero, now);
        }

        private void OnDestroy() {
            Active.Remove(this);
            _flare?.Dispose();
        }
    }

    private sealed class GrimmFlamePillar : MonoBehaviour {
        private static readonly List<GrimmFlamePillar> Active = new();
        private const float TelegraphSeconds = 0.48f;
        private const float EruptSeconds = 0.34f;

        private float _startAt;
        private bool _eruptSoundPlayed;
        private TrialStrikeSweep _sweep;
        private bool _harmLocalHero;
        private bool _hitOnce;
        private Action<Vector2> _onHitHero;
        private SoulFlare _flare;

        internal static void ClearAll() {
            for (int i = Active.Count - 1; i >= 0; i--) {
                if (!Active[i]) continue;
                Active[i].enabled = false;
                UnityEngine.Object.Destroy(Active[i].gameObject);
            }
            Active.Clear();
        }

        internal static void Spawn(Vector2 floorPos, float delay, Renderer refBody,
            bool harmLocalHero, Action<Vector2> onHitHero) {
            var go = new GameObject("TrialOfRivals GrimmFlamePillar");
            go.transform.position = new Vector3(floorPos.x, floorPos.y, 0f);
            var pillar = go.AddComponent<GrimmFlamePillar>();
            Active.Add(pillar);
            pillar._startAt = Time.time + Max(0f, delay);
            pillar._harmLocalHero = harmLocalHero;
            pillar._onHitHero = onHitHero;
            if (refBody) pillar._flare = new SoulFlare(go, refBody);
            pillar.SampleHit();
        }

        private void Update() {
            float now = Time.time;
            SampleHit();
            if (now < _startAt) return;
            float elapsed = now - _startAt;
            if (elapsed < TelegraphSeconds) {
                _flare?.DrawFlamePillar(Vector3.zero, now, erupting: false, elapsed / TelegraphSeconds);
                return;
            }
            float eruptAge = elapsed - TelegraphSeconds;
            if (eruptAge >= EruptSeconds) {
                Destroy(gameObject);
                return;
            }
            if (!_eruptSoundPlayed) {
                _eruptSoundPlayed = true;
                PlayFlameSfx();
                BrawlBossCommon.ShakeCamera("SmallShake");
            }
            _flare?.DrawFlamePillar(Vector3.zero, now, erupting: true, eruptAge / EruptSeconds);
        }

        private void SampleHit() {
            if (_harmLocalHero && !_hitOnce) {
                var hero = HeroController.SilentInstance;
                if (hero) {
                    Vector2 d = (Vector2)hero.transform.position - (Vector2)transform.position;
                    float start = _startAt + TelegraphSeconds;
                    if (_sweep.Step(Time.time, d.x, d.y - 4.55f, start, start + EruptSeconds * 0.85f, 0.85f, 4.85f)) {
                        _hitOnce = true;
                        _onHitHero?.Invoke(transform.position);
                    }
                }
            }
        }

        private void OnDestroy() {
            Active.Remove(this);
            _flare?.Dispose();
        }
    }

    private sealed class GrimmTeleportPlumeFx : MonoBehaviour {
        private static readonly List<GrimmTeleportPlumeFx> Active = new();
        private SoulFlare _flare;
        private float _startAt;

        internal static void ClearAll() {
            for (int i = Active.Count - 1; i >= 0; i--) {
                if (!Active[i]) continue;
                Active[i].enabled = false;
                UnityEngine.Object.Destroy(Active[i].gameObject);
            }
            Active.Clear();
        }

        internal static void Spawn(Vector2 pos, Renderer refBody) {
            var go = new GameObject("TrialOfRivals GrimmPlume");
            go.transform.position = new Vector3(pos.x, pos.y, 0f);
            var fx = go.AddComponent<GrimmTeleportPlumeFx>();
            Active.Add(fx);
            fx._startAt = Time.time;
            if (refBody) fx._flare = new SoulFlare(go, refBody);
        }

        private void Update() {
            float t = (Time.time - _startAt) / 0.30f;
            if (t >= 1f) {
                Destroy(gameObject);
                return;
            }
            _flare?.DrawGrimmTeleportPlume(Vector3.zero, t);
        }

        private void OnDestroy() {
            Active.Remove(this);
            _flare?.Dispose();
        }
    }
}
