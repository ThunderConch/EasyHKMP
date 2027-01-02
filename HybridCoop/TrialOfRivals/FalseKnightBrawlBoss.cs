using System;
using System.Collections.Generic;
using EasyHKMP.HybridCoop.Core;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EasyHKMP.HybridCoop.TrialOfRivals;

// Phase 2 Tank playable boss: False Knight.
// Heavy slow stride + towering leap, massive 9.5x Armor HP (200 HP on Pure Nail 21, 80 HP burst cap):
//   - Attack (ground): Mace Slam (1.7s cd, forward arc, 2 masks)
//   - Attack (air):    Leap Slam (2.0s cd, fast plunge + landing shockwave, 2 masks)
//   - Spell (ground):  Ground Shockwave projectile (2.6s cd, jumpable floor wave, 2 masks)
//   - Spell (air):     Falling Rocks Tantrum (3.2s cd, 4 ceiling-telegraphed boulders, 1 mask)
//   - Dash:            Heavy Step (1.1s cd)
internal sealed class FalseKnightBrawlBoss : IBrawlBoss {
    internal const string PreloadScene = "GG_False_Knight";
    internal const string PreloadPath = "Battle Scene/False Knight New";

    private const float WalkSpeed = 6.2f;
    private const float MaceSlamCd = 1.7f;
    private const float LeapSlamCd = 2.0f;
    private const float ShockwaveCd = 2.6f;
    private const float FallingRocksCd = 3.2f;
    private const float HeavyStepCd = 1.1f;

    public BrawlBossKind Kind => BrawlBossKind.FalseKnight;
    public float ArmorMultiplier => BrawlBossSpecs.FalseKnightArmorMultiplier; // 9.5x -> 200 HP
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
    private Action<Vector2, float, uint> _onLocalLandImpact;

    private GameObject _visualRoot;
    private GameObject _overlayGo;
    private tk2dSprite _bossSprite;
    private tk2dSpriteAnimator _bossAnim;
    private SoulFlare _overlayFlare;
    private GameObject _remoteHitbox;

    private bool _hidHostRenderer;
    private bool _wasGrounded = true;
    private bool _leaping;
    private float _facing = 1f;
    private float _hitFlash;
    private float _maceCd;
    private float _leapCd;
    private float _waveCd;
    private float _rocksCd;
    private float _stepCd;
    private string _currentAnim;

    private BossAttackSlot _activeAction;
    private uint _nextActionId;
    private uint _activeActionId;
    private float _actionTimer;
    private float _actionDuration;
    private float _actionFacing = 1f;
    private bool _actionImpactFired;
    private Vector2 _lastLandPos;
    private Vector3 _remotePrevPos;
    private float _remoteActionLockUntil;
    private uint _remoteLockActionId;
    private readonly TrialActionOrderTracker _remoteActionOrder = new();

    private static AudioClip _cachedRoarClip;
    private static AudioClip _cachedSlamClip;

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
        _onLocalLandImpact = onLocalLandImpact;
        _facing = host.localScale.x < 0f ? 1f : -1f;
        _hitFlash = 0.9f;
        _maceCd = _leapCd = _waveCd = _rocksCd = _stepCd = 0f;
        _activeAction = 0;
        _nextActionId = 0u;
        _activeActionId = 0u;
        _currentAnim = null;
        _wasGrounded = true;
        _leaping = false;
        _remotePrevPos = host.position;
        _remoteActionLockUntil = 0f;
        _remoteLockActionId = 0u;
        _remoteActionOrder.Reset();

        bool hasSprite = BrawlBossCommon.TryAttachPreloadVisual(
            PreloadScene, PreloadPath, _host, _refBody, new Vector3(0f, 1.05f, 0f),
            out _visualRoot, out _overlayGo, out _bossSprite, out _bossAnim, out _overlayFlare);

        // Safety: NEVER hide the host Knight renderer if False Knight's sprite failed to preload.
        if (hasSprite && _refBody && _refBody.enabled) {
            _refBody.enabled = false;
            _hidHostRenderer = true;
        }

        if (!_isLocal) {
            _remoteHitbox = BrawlBossCommon.CreateBossHurtbox(
                _host, new Vector2(2.35f, 2.85f), new Vector2(0f, 0.45f), 0.78f,
                isInvulnerable: () => _isRoarLocked != null && _isRoarLocked(),
                onHit: (dmg, burstId, isSpell, sentAt) => {
                    _onRemoteHitReceived?.Invoke(dmg, burstId, isSpell, sentAt);
                });
        }

        PlayAnim("Rage", "Attack Antic", "Idle");
        NativeFx.SpawnVoidBurst(_host.position, 1.35f, 1.1f);
        NativeFx.SpawnFocusBurst(_host.position, 1.25f, 1.2f);
        PlayRoarSfx();
        BrawlBossCommon.ShakeCamera("BigShake");
    }

    public void Tick(float dt, float remainingSeconds, float armorRatio, float roarElapsed) {
        if (!IsActive || !_host) return;
        bool roarLocked = roarElapsed >= 0f && roarElapsed < 0.70f;

        _hitFlash = Max(0f, _hitFlash - dt * 4.5f);
        _maceCd = Max(0f, _maceCd - dt);
        _leapCd = Max(0f, _leapCd - dt);
        _waveCd = Max(0f, _waveCd - dt);
        _rocksCd = Max(0f, _rocksCd - dt);
        _stepCd = Max(0f, _stepCd - dt);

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
                    if (vy > 0.5f) PlayAnimIfChanged("Jump", "Jump Antic", "Idle");
                    else PlayAnimIfChanged("Fall", "Jump", "Idle");
                } else if (vx > 0.6f) {
                    PlayAnimIfChanged("Run", "Run Antic", "Idle");
                } else {
                    PlayAnimIfChanged("Idle");
                }
            }
            _remotePrevPos = curPos;
        }

        UpdateVisualOrientation();
        BrawlBossCommon.UpdateExpiryBlink(_bossSprite, remainingSeconds);
        _overlayFlare?.DrawBossArmorOverlay(Vector3.zero, Time.time, armorRatio, _hitFlash, roarElapsed,
            isFallbackSilhouette: _bossSprite == null, fallbackKind: BrawlBossKind.FalseKnight, remainingSeconds: remainingSeconds);
    }

    public void OnRemoteActionEnd(BossAttackSlot slot, uint actionId, bool landed = false, Vector2 landPos = default, float landFacing = 1f) {
        if (!IsActive || _isLocal) return;
        _remoteActionOrder.MarkEnded(actionId);
        BrawlBossCommon.SharedRemoteStrikeZone.EndAction(actionId, slot);
        if (actionId == 0 || actionId == _remoteLockActionId) {
            _remoteActionLockUntil = Min(_remoteActionLockUntil, Time.time);
        }
        // B02: If BossActionEnd arrived ahead of BossLandImpact carrying the touchdown payload, trigger the shockwave once!
        if (slot == BossAttackSlot.AirAttack && landed) {
            OnRemoteLandImpact(landPos, landFacing, actionId);
        }
    }

    public void OnRemoteApexOrbs(Vector2 apexPos, uint actionId) { }

    // B02: Synchronize False Knight's Leap Slam impact VFX & shockwave hitbox to exact touchdown position/time.
    // Uses TryConsumeLandImpact(actionId) independently of MarkEnded so out-of-order BossActionEnd never drops the shockwave!
    public void OnRemoteLandImpact(Vector2 landPos, float facing, uint actionId) {
        if (!IsActive || _isLocal || !_remoteActionOrder.TryConsumeLandImpact(actionId)) return;
        // Touchdown ends the moving plunge even when its recovery/end packet is late.
        BrawlBossCommon.SharedRemoteStrikeZone.EndAction(actionId, BossAttackSlot.AirAttack);
        float f = facing >= 0f ? 1f : -1f;
        PlayAnim("Land", "Rage", "Idle");
        MaceSlamArcFx.Spawn(new Vector2(landPos.x + f * 0.8f, landPos.y + 0.3f), f, 0f, _refBody, PlaySlamSfx, shakeCamera: true);
        NativeFx.SpawnVoidBurst(new Vector3(landPos.x, landPos.y - 0.1f, 0f), 1.35f, 0.9f);
        BrawlBossCommon.SharedRemoteStrikeZone.Spawn(
            // landPos is the floor itself, not the host's centre.
            followTarget: null, worldOrLocalPos: new Vector2(landPos.x, landPos.y + TrialBossMotion.FloorShockTop - 1.05f),
            size: new Vector2(4.8f, 2.1f),
            duration: 0.18f, windupDelay: 0f,
            onHitHero: p => _onRemoteAttackHitLocal?.Invoke(2, p));
    }

    public void PlayRemoteAction(BossAttackSlot slot, Vector2 pos, float facing, uint actionId, float ownerRemainingSeconds = 15f, float age = 0f) {
        if (!IsActive || !_host || !_remoteActionOrder.TryStart(actionId)) return;
        _facing = facing >= 0f ? 1f : -1f;
        _remoteLockActionId = actionId;
        UpdateVisualOrientation();

        switch (slot) {
            case BossAttackSlot.GroundAttack:
                _remoteActionLockUntil = Time.time + Max(0f, Min(0.56f, ownerRemainingSeconds) - age);
                PlayAnim("Attack Antic", "Attack", "Rage", "Idle");
                var mace = new TrialStrikeTiming(ownerRemainingSeconds, age, 0.24f, 0.46f);
                if (mace.CanStart) {
                    MaceSlamArcFx.Spawn(pos + new Vector2(_facing * 1.9f, 0.2f), _facing, mace.Windup, _refBody, PlaySlamSfx, shakeCamera: true);
                    BrawlBossCommon.SharedRemoteStrikeZone.Spawn(
                        _host, new Vector2(_facing * 1.9f, 0.2f), new Vector2(3.6f, 2.6f),
                        duration: mace.Duration, windupDelay: mace.Windup,
                        onHitHero: p => _onRemoteAttackHitLocal?.Invoke(2, p), slot: BossAttackSlot.GroundAttack, actionId: actionId);
                }
                break;

            case BossAttackSlot.AirAttack:
                _remoteActionLockUntil = Time.time + Max(0f, Min(0.85f, ownerRemainingSeconds) - age);
                PlayAnim("Jump Attack Hit 1", "Jump Attack Up", "Fall", "Idle");
                // Plunge body hitbox during descent; landing slam VFX/shockwave arrive via OnRemoteLandImpact / BossActionEnd (B02).
                var plunge = new TrialStrikeTiming(ownerRemainingSeconds, age, 0.14f, 0.70f);
                if (plunge.CanStart) {
                    BrawlBossCommon.SharedRemoteStrikeZone.Spawn(
                        _host, new Vector2(0f, -0.35f), new Vector2(2.6f, 2.2f),
                        duration: plunge.Duration, windupDelay: plunge.Windup,
                        onHitHero: p => _onRemoteAttackHitLocal?.Invoke(2, p), slot: BossAttackSlot.AirAttack, actionId: actionId);
                }
                break;

            case BossAttackSlot.GroundSpell:
                _remoteActionLockUntil = Time.time + Max(0f, Min(0.48f, ownerRemainingSeconds) - age);
                PlayAnim("Attack Antic", "Rage", "Idle");
                var wave = new TrialStrikeTiming(ownerRemainingSeconds, age, 0.20f, 1.50f);
                if (wave.CanStart) {
                    float waveY = BrawlBossCommon.SampleFloorY(pos.x, pos.y);
                    FalseKnightShockwaveProjectile.Spawn(
                        new Vector2(pos.x + _facing * 1.4f, waveY), _facing, delay: wave.Windup, _refBody,
                        harmLocalHero: true,
                        onLaunch: () => {
                            if (!IsActive) return;
                            PlayAnim("Attack", "Rage", "Idle");
                            PlaySlamSfx();
                            BrawlBossCommon.ShakeCamera("AverageShake");
                        },
                        onHitHero: p => _onRemoteAttackHitLocal?.Invoke(2, p));
                }
                break;

            case BossAttackSlot.AirSpell:
                _remoteActionLockUntil = Time.time + Max(0f, Min(0.42f, ownerRemainingSeconds) - age);
                PlayAnim("Rage", "Attack", "Idle");
                PlaySlamSfx();
                BrawlBossCommon.ShakeCamera("BigShake");
                if (ownerRemainingSeconds > 0.10f) {
                    SpawnFallingRocksVolley(pos, _facing, harmLocalHero: true);
                }
                break;

            case BossAttackSlot.Backstep:
                _remoteActionLockUntil = Time.time + Max(0f, Min(0.24f, ownerRemainingSeconds) - age);
                PlayAnim("Run", "Jump", "Idle");
                NativeFx.PlaySfx(NativeFx.TryGetImpactTapClip(), 0.42f, 0.72f);
                break;
        }
    }

    public void TriggerHitFlash() => _hitFlash = 1f;

    public void End(bool broken) {
        if (!IsActive) return;
        IsActive = false;

        BrawlBossCommon.SharedRemoteStrikeZone.ClearAll();
        FalseKnightShockwaveProjectile.ClearAll();
        FalseKnightFallingRock.ClearAll();
        MaceSlamArcFx.ClearAll();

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

        // B07: Advance active action timers even while pause/chat blocks new input.
        if (_activeAction != 0) {
            _actionTimer += dt;
            if (body) {
                if (_activeAction == BossAttackSlot.GroundAttack) {
                    BrawlBossCommon.SetVelocity(body, new Vector2(0f, BrawlBossCommon.GetVelocity(body).y));
                    if (!_actionImpactFired && _actionTimer >= 0.24f) {
                        _actionImpactFired = true;
                        PlayAnim("Attack", "Rage", "Idle");
                        PlaySlamSfx();
                        BrawlBossCommon.ShakeCamera("AverageShake");
                        NativeFx.SpawnVoidBurst(_host.position + new Vector3(_actionFacing * 1.9f, -0.3f, 0f), 1.05f, 0.7f);
                    }
                } else if (_activeAction == BossAttackSlot.AirAttack) {
                    if (_actionTimer < 0.14f) {
                        BrawlBossCommon.SetVelocity(body, Vector2.zero);
                    } else if (_actionImpactFired) {
                        BrawlBossCommon.SetVelocity(body, new Vector2(0f, Min(0f, BrawlBossCommon.GetVelocity(body).y)));
                    } else {
                        BrawlBossCommon.SetVelocity(body, new Vector2(_actionFacing * 6.5f, -24.0f));
                        // B02: Only fire touchdown shockwave when genuinely grounded (never midair at a timer cutoff).
                        if (hero.cState.onGround) {
                            _actionImpactFired = true;
                            PlayAnim("Land", "Rage", "Idle");
                            PlaySlamSfx();
                            BrawlBossCommon.ShakeCamera("BigShake");
                            _lastLandPos = new Vector2(_host.position.x, BrawlBossCommon.SampleFloorY(_host.position.x, _host.position.y));
                            MaceSlamArcFx.Spawn(new Vector2(_lastLandPos.x + _actionFacing * 0.8f, _lastLandPos.y + 0.3f), _actionFacing, 0f, _refBody, null, shakeCamera: false);
                            NativeFx.SpawnVoidBurst(new Vector3(_lastLandPos.x, _lastLandPos.y - 0.1f, 0f), 1.35f, 0.9f);
                            _onLocalLandImpact?.Invoke(_lastLandPos, _actionFacing, _activeActionId);
                            _actionTimer = Max(_actionTimer, _actionDuration - 0.16f);
                        }
                    }
                } else if (_activeAction == BossAttackSlot.GroundSpell) {
                    BrawlBossCommon.SetVelocity(body, new Vector2(0f, BrawlBossCommon.GetVelocity(body).y));
                    if (!_actionImpactFired && _actionTimer >= 0.20f) {
                        _actionImpactFired = true;
                        PlayAnim("Attack", "Rage", "Idle");
                        PlaySlamSfx();
                        BrawlBossCommon.ShakeCamera("AverageShake");
                        float waveY = BrawlBossCommon.SampleFloorY(_host.position.x, _host.position.y);
                        FalseKnightShockwaveProjectile.Spawn(
                            new Vector2(_host.position.x + _actionFacing * 1.4f, waveY), _actionFacing, delay: 0f, _refBody,
                            harmLocalHero: false, onLaunch: null, onHitHero: null);
                    }
                } else if (_activeAction == BossAttackSlot.Backstep) {
                    BrawlBossCommon.SetVelocity(body, new Vector2(_actionFacing * 11.5f, BrawlBossCommon.GetVelocity(body).y));
                }
            }

            if (_actionTimer >= _actionDuration) {
                var finished = _activeAction;
                uint finishedId = _activeActionId;
                bool landed = _actionImpactFired;
                Vector2 landPos = _lastLandPos;
                float landFacing = _actionFacing;
                _activeAction = 0;
                _activeActionId = 0u;
                _actionImpactFired = false;
                if (finished == BossAttackSlot.AirAttack) {
                    _onLocalActionEnd?.Invoke(finished, finishedId, landed, landPos, landFacing);
                }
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

        // Heavy stride + dedicated towering False Knight leap.
        float moveX = 0f;
        if (input.left.IsPressed) moveX -= 1f;
        if (input.right.IsPressed) moveX += 1f;
        if (Abs(moveX) > 0.1f) _facing = moveX > 0f ? 1f : -1f;
        bool grounded = hero.cState.onGround;
        if (body) {
            float vy = BrawlBossCommon.GetVelocity(body).y;
            bool leaps = (grounded && input.jump.WasPressed) || (_wasGrounded && !grounded && vy > 2f);
            if (leaps) _leaping = true;
            else if (grounded) _leaping = false;
            float vx = moveX * (_leaping ? WalkSpeed + 3.2f : WalkSpeed);
            if (leaps) {
                vy = TrialBossMotion.LeapSpeed(vy); // Towering False Knight leap, kept up by OnJump
                PlayAnim("Jump Antic", "Jump", "Idle");
                NativeFx.PlaySfx(NativeFx.TryGetWallJumpClip(), 0.52f, 0.66f);
            }
            BrawlBossCommon.SetVelocity(body, new Vector2(vx, vy));
        }
        _wasGrounded = grounded;
        UpdateLocomotionAnim(hero, body, moveX);

        Vector2 origin = _host.position;

        // 1) Attack -> Mace Slam (ground, 2 masks) / Leap Slam (air, 2 masks)
        if (input.attack.WasPressed) {
            if (grounded && _maceCd <= 0f) {
                _maceCd = MaceSlamCd;
                _activeAction = BossAttackSlot.GroundAttack;
                _activeActionId = ++_nextActionId;
                _actionTimer = 0f;
                _actionDuration = 0.56f;
                _actionFacing = _facing;
                _actionImpactFired = false;
                PlayAnim("Attack Antic", "Idle");
                MaceSlamArcFx.Spawn(origin + new Vector2(_facing * 1.9f, 0.2f), _facing, 0.24f, _refBody, null, shakeCamera: false);
                _onLocalAction?.Invoke(BossAttackSlot.GroundAttack, origin, _facing, _activeActionId);
                return;
            }
            if (!grounded && _leapCd <= 0f) {
                _leapCd = LeapSlamCd;
                _activeAction = BossAttackSlot.AirAttack;
                _activeActionId = ++_nextActionId;
                _actionTimer = 0f;
                _actionDuration = 0.85f;
                _actionFacing = _facing;
                _actionImpactFired = false;
                _lastLandPos = Vector2.zero;
                PlayAnim("Jump Attack Up", "Jump Attack Hit 1", "Fall", "Idle");
                _onLocalAction?.Invoke(BossAttackSlot.AirAttack, origin, _facing, _activeActionId);
                return;
            }
        }

        // 2) Spell -> Ground Shockwave (ground, 2 masks) / Falling Rocks Tantrum (air, 1 mask x4)
        if (input.cast.WasPressed || input.quickCast.WasPressed) {
            if (grounded && _waveCd <= 0f) {
                _waveCd = ShockwaveCd;
                _activeAction = BossAttackSlot.GroundSpell;
                _activeActionId = ++_nextActionId;
                _actionTimer = 0f;
                _actionDuration = 0.48f;
                _actionFacing = _facing;
                _actionImpactFired = false;
                PlayAnim("Attack Antic", "Rage", "Idle");
                _onLocalAction?.Invoke(BossAttackSlot.GroundSpell, origin, _facing, _activeActionId);
                return;
            }
            if (!grounded && _rocksCd <= 0f) {
                _rocksCd = FallingRocksCd;
                _activeAction = BossAttackSlot.AirSpell;
                _activeActionId = ++_nextActionId;
                _actionTimer = 0f;
                _actionDuration = 0.42f;
                _actionFacing = _facing;
                _actionImpactFired = true;
                PlayAnim("Rage", "Attack", "Idle");
                PlaySlamSfx();
                BrawlBossCommon.ShakeCamera("BigShake");
                SpawnFallingRocksVolley(origin, _facing, harmLocalHero: false);
                _onLocalAction?.Invoke(BossAttackSlot.AirSpell, origin, _facing, _activeActionId);
                return;
            }
        }

        // 3) Dash -> Short Heavy Step
        if (input.dash.WasPressed && _stepCd <= 0f) {
            _stepCd = HeavyStepCd;
            _activeAction = BossAttackSlot.Backstep;
            _activeActionId = ++_nextActionId;
            _actionTimer = 0f;
            _actionDuration = 0.22f;
            _actionFacing = Abs(moveX) > 0.1f ? (moveX > 0f ? 1f : -1f) : _facing;
            _actionImpactFired = true;
            PlayAnim("Run", "Jump", "Idle");
            NativeFx.PlaySfx(NativeFx.TryGetImpactTapClip(), 0.45f, 0.72f);
            _onLocalAction?.Invoke(BossAttackSlot.Backstep, origin, _actionFacing, _activeActionId);
        }
    }

    private void SpawnFallingRocksVolley(Vector2 origin, float facing, bool harmLocalHero) {
        float floorY = BrawlBossCommon.SampleFloorY(origin.x, origin.y);
        float[] offsets = { -3.2f, -0.6f, 2.0f, 4.4f };
        for (int i = 0; i < offsets.Length; i++) {
            float rawX = origin.x + facing * offsets[i];
            float clampedX = BrawlBossCommon.ClampArenaX(new Vector2(origin.x, floorY + 1.0f), rawX, 1.1f);
            float rockFloorY = BrawlBossCommon.SampleFloorY(clampedX, floorY);
            FalseKnightFallingRock.Spawn(
                clampedX, rockFloorY, delay: i * 0.18f, _refBody, harmLocalHero,
                harmLocalHero ? p => _onRemoteAttackHitLocal?.Invoke(1, p) : null);
        }
    }

    private void UpdateLocomotionAnim(HeroController hero, Rigidbody2D body, float moveX) {
        if (!hero.cState.onGround) {
            float vy = body ? BrawlBossCommon.GetVelocity(body).y : 0f;
            if (vy > 0.5f) PlayAnimIfChanged("Jump", "Jump Antic", "Idle");
            else PlayAnimIfChanged("Fall", "Jump", "Idle");
        } else if (Abs(moveX) > 0.1f) {
            PlayAnimIfChanged("Run", "Run Antic", "Idle");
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
        // Vanilla False Knight sprite faces RIGHT by default (opposite of Hornet/Grimm), so use +_facing * hostSign.
        float desired = _facing * hostSign;
        _visualRoot.transform.localScale = new Vector3(desired * 0.56f, 0.56f, 1f);
    }

    private static void PlayRoarSfx() {
        if (!_cachedRoarClip) {
            _cachedRoarClip = BrawlBossCommon.FindPrefabSfxClip(PreloadScene, PreloadPath, "roar", "yell", "shout", "voice");
        }
        if (_cachedRoarClip) {
            NativeFx.PlaySfx(_cachedRoarClip, 0.78f, 0.94f);
        } else {
            NativeFx.PlaySfx(NativeFx.TryGetTakeHitClip(), 0.52f, 0.62f);
            NativeFx.PlaySfx(NativeFx.TryGetShadowDashClip(), 0.48f, 0.68f);
        }
    }

    private static void PlaySlamSfx() {
        if (!_cachedSlamClip) {
            _cachedSlamClip = BrawlBossCommon.FindPrefabSfxClip(PreloadScene, PreloadPath, "slam", "smash", "land", "quake");
        }
        if (_cachedSlamClip) {
            NativeFx.PlaySfx(_cachedSlamClip, 0.74f, 0.96f);
        } else {
            NativeFx.PlaySfx(NativeFx.TryGetImpactTapClip(), 0.62f, 0.65f);
            NativeFx.PlaySfx(NativeFx.TryGetTakeHitClip(), 0.42f, 0.74f);
        }
    }

    private sealed class MaceSlamArcFx : MonoBehaviour {
        private static readonly List<MaceSlamArcFx> Active = new();
        private SoulFlare _flare;
        private float _facing;
        private float _triggerAt;
        private float _endAt;
        private bool _triggered;
        private bool _shakeCamera;
        private Action _onTrigger;

        internal static void ClearAll() {
            for (int i = Active.Count - 1; i >= 0; i--) {
                if (!Active[i]) continue;
                Active[i].enabled = false;
                UnityEngine.Object.Destroy(Active[i].gameObject);
            }
            Active.Clear();
        }

        internal static void Spawn(Vector2 pos, float facing, float delay, Renderer refBody, Action onTrigger, bool shakeCamera) {
            var go = new GameObject("TrialOfRivals MaceSlamFx");
            go.transform.position = new Vector3(pos.x, pos.y, 0f);
            var fx = go.AddComponent<MaceSlamArcFx>();
            Active.Add(fx);
            fx._facing = facing;
            fx._triggerAt = Time.time + Max(0f, delay);
            fx._endAt = fx._triggerAt + 0.34f;
            fx._onTrigger = onTrigger;
            fx._shakeCamera = shakeCamera;
            if (refBody) fx._flare = new SoulFlare(go, refBody);
        }

        private void Update() {
            float now = Time.time;
            if (now >= _endAt) {
                Destroy(gameObject);
                return;
            }
            if (now < _triggerAt) return;
            if (!_triggered) {
                _triggered = true;
                _onTrigger?.Invoke();
                if (_shakeCamera) BrawlBossCommon.ShakeCamera("AverageShake");
            }
            float t = Clamp01((now - _triggerAt) / 0.34f);
            _flare?.DrawMaceSlamArc(Vector3.zero, _facing, t);
        }

        private void OnDestroy() {
            Active.Remove(this);
            _flare?.Dispose();
        }
    }

    private sealed class FalseKnightShockwaveProjectile : MonoBehaviour {
        private static readonly List<FalseKnightShockwaveProjectile> Active = new();
        private const float Speed = 13.5f;
        private const float Lifetime = 1.30f;

        private float _facing;
        private float _startAt;
        private bool _launched;
        private BrawlBossCommon.ProjectileMotion _motion;
        private bool _harmLocalHero;
        private bool _hitOnce;
        private Action _onLaunch;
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

        internal static void Spawn(Vector2 floorPos, float facing, float delay, Renderer refBody,
            bool harmLocalHero, Action onLaunch, Action<Vector2> onHitHero) {
            var go = new GameObject("TrialOfRivals FalseKnightShockwave");
            go.transform.position = new Vector3(floorPos.x, floorPos.y, 0f);
            var proj = go.AddComponent<FalseKnightShockwaveProjectile>();
            Active.Add(proj);
            proj._facing = facing >= 0f ? 1f : -1f;
            proj._startAt = Time.time + Max(0f, delay);
            proj._harmLocalHero = harmLocalHero;
            if (harmLocalHero) proj._motion.Sample();
            proj._onLaunch = onLaunch;
            proj._onHitHero = onHitHero;
            if (refBody) proj._flare = new SoulFlare(go, refBody);
        }

        private void Update() {
            float now = Time.time;
            if (now < _startAt) {
                if (_harmLocalHero) _motion.Sample();
                return;
            }
            if (!_launched) {
                _launched = true;
                _onLaunch?.Invoke();
            }
            float age = now - _startAt;
            float dt = Min(Time.deltaTime, age);
            float step = Speed * dt;
            float end = dt > 0f ? Clamp01(1f - (age - Lifetime) / dt) : 1f;
            Vector2 from = transform.position;
            Vector2 dir = _facing >= 0f ? Vector2.right : Vector2.left;
            Vector2 to = from + dir * step;
            var hit = Physics2D.Raycast(from + Vector2.up * 0.6f, dir, step + 0.55f, BrawlBossCommon.TerrainMask);
            if (hit.collider && step > 0f) end = Min(end, Clamp01((hit.distance - 0.55f) / step));
            Vector2 pos = Vector2.Lerp(from, to, end);
            if (_harmLocalHero && !_hitOnce && _motion.Crosses(from, to, end, 0f, _startAt, wave: true)) {
                _hitOnce = true;
                _onHitHero?.Invoke(pos);
            }
            if (hit.collider || age >= Lifetime) {
                if (hit.collider) NativeFx.SpawnVoidBurst(pos + Vector2.up * 0.5f, 0.7f, 0.5f);
                Destroy(gameObject);
                return;
            }
            transform.position = pos;
            _flare?.DrawFalseKnightShockwave(Vector3.zero, _facing, now);
        }

        private void OnDestroy() {
            Active.Remove(this);
            _flare?.Dispose();
        }
    }

    private sealed class FalseKnightFallingRock : MonoBehaviour {
        private static readonly List<FalseKnightFallingRock> Active = new();
        private const float CeilingHeight = 9.4f;
        private const float TelegraphDuration = 0.38f;
        private const float DropSpeed = 22.0f;

        private float _x;
        private float _floorY;
        private float _startAt;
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

        internal static void Spawn(float x, float floorY, float delay, Renderer refBody,
            bool harmLocalHero, Action<Vector2> onHitHero) {
            var go = new GameObject("TrialOfRivals FallingRock");
            go.transform.position = new Vector3(x, floorY + CeilingHeight, 0f);
            var rock = go.AddComponent<FalseKnightFallingRock>();
            Active.Add(rock);
            rock._x = x;
            rock._floorY = floorY;
            rock._startAt = Time.time + Max(0f, delay);
            rock._harmLocalHero = harmLocalHero;
            if (harmLocalHero) rock._motion.Sample();
            rock._onHitHero = onHitHero;
            if (refBody) rock._flare = new SoulFlare(go, refBody);
        }

        private void Update() {
            float now = Time.time;
            if (now < _startAt) {
                if (_harmLocalHero) _motion.Sample();
                return;
            }
            float elapsed = now - _startAt;
            if (elapsed < TelegraphDuration) {
                if (_harmLocalHero) _motion.Sample();
                transform.position = new Vector3(_x, _floorY + CeilingHeight, 0f);
                _flare?.DrawFallingRock(Vector3.zero, now, telegraph: true, elapsed / TelegraphDuration);
                return;
            }

            Vector2 from = transform.position;
            float y = _floorY + CeilingHeight - (elapsed - TelegraphDuration) * DropSpeed;
            float floor = _floorY + 0.3f;
            float limit = y <= floor && from.y > y ? Clamp01((from.y - floor) / (from.y - y)) : 1f;
            Vector2 to = new Vector2(_x, y);
            if (_harmLocalHero && !_hitOnce && _motion.Crosses(from, to, limit, 1.05f, _startAt + TelegraphDuration)) {
                _hitOnce = true;
                _onHitHero?.Invoke(Vector2.Lerp(from, to, limit));
            }
            if (y <= floor) {
                NativeFx.SpawnVoidBurst(new Vector3(_x, _floorY + 0.25f, 0f), 0.65f, 0.55f);
                NativeFx.PlaySfx(NativeFx.TryGetImpactTapClip(), 0.28f, 0.85f);
                Destroy(gameObject);
                return;
            }
            transform.position = to;
            _flare?.DrawFallingRock(Vector3.zero, now, telegraph: false, 1f);
        }

        private void OnDestroy() {
            Active.Remove(this);
            _flare?.Dispose();
        }
    }
}
