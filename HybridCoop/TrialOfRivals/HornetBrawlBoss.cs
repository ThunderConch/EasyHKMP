using System;
using EasyHKMP.HybridCoop.Core;
using EasyHKMP.HybridCoop.Revive;
using Hkmp;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EasyHKMP.HybridCoop.TrialOfRivals;

// Phase 1 pilot playable boss: Hornet.
// Clones vanilla Hornet's tk2dSprite/tk2dSpriteAnimator from GG_Hornet_1 preload (with clean
// Ink & Soul fallback) and drives a responsive 2-button PvP moveset:
//   - Attack (ground/air): Needle Lunge / Air Diagonal Dive (1.0s cd, 1 mask)
//   - Spell (ground):      Needle Throw boomerang (1.6s cd, 1 mask)
//   - Spell (air):         Gossamer Storm thread sphere (2.8s cd, 2 masks, gravity frozen)
//   - Dash:                Quick Backstep (0.75s cd)
internal sealed class HornetBrawlBoss : IBrawlBoss {
    private const string PreloadScene = "GG_Hornet_1";
    private const string PreloadPath = "Boss Holder/Hornet Boss 1";
    private const int EnemiesLayer = 11;

    private const float WalkSpeed = 10.8f;
    private const float LungeCooldown = 1.0f;
    private const float ThrowCooldown = 1.6f;
    private const float StormCooldown = 2.8f;
    private const float BackstepCooldown = 0.75f;

    public BrawlBossKind Kind => BrawlBossKind.Hornet;
    public float ArmorMultiplier => 6.5f; // Pure Nail 21 * 6.5 = 136 Armor HP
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

    private GameObject _visualRoot;
    private GameObject _overlayGo;
    private tk2dSprite _bossSprite;
    private tk2dSpriteAnimator _bossAnim;
    private SoulFlare _overlayFlare;
    private GameObject _remoteHitbox;
    private GameObject _localStormFx;

    private bool _hidHostRenderer;
    private bool _gravityFrozen;
    private float _savedGravityScale = 0.79f;
    private float _facing = 1f;
    private float _hitFlash;
    private float _lungeCd;
    private float _throwCd;
    private float _stormCd;
    private float _backstepCd;
    private string _currentAnim;

    // Active local action state (non-blocking lightweight state machine).
    private BossAttackSlot _activeAction;
    private uint _nextActionId;
    private uint _activeActionId;
    private float _actionTimer;
    private float _actionDuration;
    private float _actionFacing = 1f;
    private bool _stormBurstFired;
    private Vector3 _remotePrevPos;
    private float _remoteActionLockUntil;
    private uint _remoteLockActionId;
    private readonly TrialActionOrderTracker _remoteActionOrder = new();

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
        _facing = host.localScale.x < 0f ? 1f : -1f;
        _hitFlash = 0.9f;
        _lungeCd = _throwCd = _stormCd = _backstepCd = 0f;
        _activeAction = 0;
        _nextActionId = 0u;
        _activeActionId = 0u;
        _stormBurstFired = false;
        _currentAnim = null;
        _remotePrevPos = host.position;
        _remoteActionLockUntil = 0f;
        _remoteLockActionId = 0u;
        _remoteActionOrder.Reset();

        BuildVisual();

        // Safety: only hide host renderer if Hornet's tk2dSprite actually preloaded.
        if (_bossSprite != null && _refBody && _refBody.enabled) {
            _refBody.enabled = false;
            _hidHostRenderer = true;
        }

        if (!_isLocal) {
            _remoteHitbox = BrawlBossCommon.CreateBossHurtbox(
                _host, new Vector2(1.45f, 2.25f), Vector2.zero, 1.0f,
                isInvulnerable: () => _isRoarLocked != null && _isRoarLocked(),
                onHit: (dmg, burstId, isSpell, sentAt) => {
                    _onRemoteHitReceived?.Invoke(dmg, burstId, isSpell, sentAt);
                });
        }

        PlayAnim("Flourish", "Taunt", "Sphere Antic A", "Roar", "Idle");
        NativeFx.SpawnFocusBurst(_host.position, 1.35f, 1.4f);
        PlayHornetRoarSfx();
        try {
            GameCameras.instance?.cameraShakeFSM?.SendEvent("AverageShake");
        } catch {
            // Optional camera shake if GameCameras is not initialized.
        }
    }

    public void Tick(float dt, float remainingSeconds, float armorRatio, float roarElapsed) {
        if (!IsActive || !_host) return;
        bool roarLocked = roarElapsed >= 0f && roarElapsed < 0.70f;

        _hitFlash = Max(0f, _hitFlash - dt * 4.5f);
        _lungeCd = Max(0f, _lungeCd - dt);
        _throwCd = Max(0f, _throwCd - dt);
        _stormCd = Max(0f, _stormCd - dt);
        _backstepCd = Max(0f, _backstepCd - dt);

        if (_isLocal) {
            TickLocalControl(dt, roarLocked || (_isRoarLocked?.Invoke() ?? false));
        } else {
            // B08: Only track host scale facing when not locked in a remote attack animation.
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
                    if (vy > 0.5f) PlayAnimIfChanged("Jump", "Airborne", "Idle");
                    else PlayAnimIfChanged("Fall", "Airborne", "Idle");
                } else if (vx > 0.8f) {
                    PlayAnimIfChanged("Run", "Idle");
                } else {
                    PlayAnimIfChanged("Idle");
                }
            }
            _remotePrevPos = curPos;
        }

        UpdateVisualOrientation();
        UpdateExpiryBlink(remainingSeconds);
        _overlayFlare?.DrawBossArmorOverlay(Vector3.zero, Time.time, armorRatio, _hitFlash, roarElapsed,
            isFallbackSilhouette: _bossSprite == null, fallbackKind: BrawlBossKind.Hornet, remainingSeconds: remainingSeconds);
    }

    public void OnRemoteActionEnd(BossAttackSlot slot, uint actionId, bool landed = false, Vector2 landPos = default, float landFacing = 1f) {
        if (!IsActive || _isLocal) return;
        _remoteActionOrder.MarkEnded(actionId);
        RemoteBossStrikeZone.EndAction(actionId, slot);
        if (actionId == 0 || actionId == _remoteLockActionId) {
            _remoteActionLockUntil = Min(_remoteActionLockUntil, Time.time);
        }
    }

    public void OnRemoteApexOrbs(Vector2 apexPos, uint actionId) { }
    public void OnRemoteLandImpact(Vector2 landPos, float facing, uint actionId) { }

    public void PlayRemoteAction(BossAttackSlot slot, Vector2 pos, float facing, uint actionId, float ownerRemainingSeconds = 15f, float age = 0f) {
        if (!IsActive || !_host || !_remoteActionOrder.TryStart(actionId)) return;
        _facing = facing >= 0f ? 1f : -1f;
        _remoteLockActionId = actionId;
        UpdateVisualOrientation();

        switch (slot) {
            case BossAttackSlot.GroundAttack:
                _remoteActionLockUntil = Time.time + Max(0f, Min(0.38f, ownerRemainingSeconds) - age);
                PlayAnim("G Dash", "G Dash Antic", "Dash", "Idle");
                NativeFx.PlaySfx(NativeFx.TryGetDashClip(), 0.65f, 1.18f);
                // B09: Never spawn strike hitbox if owner's remaining boss time cannot clear the windup.
                var lunge = new TrialStrikeTiming(ownerRemainingSeconds, age, 0.14f, 0.36f);
                if (lunge.CanStart) {
                    SpawnRemoteStrikeZone(_host, new Vector2(_facing * 0.75f, 0.1f), new Vector2(2.6f, 1.5f),
                        lunge.Duration, lunge.Windup, 1, false, BossAttackSlot.GroundAttack, actionId);
                }
                break;

            case BossAttackSlot.AirAttack:
                _remoteActionLockUntil = Time.time + Max(0f, Min(0.42f, ownerRemainingSeconds) - age);
                PlayAnim("A Dash", "A Dash Antic", "Dash", "Idle");
                NativeFx.PlaySfx(NativeFx.TryGetDashClip(), 0.65f, 1.28f);
                var dive = new TrialStrikeTiming(ownerRemainingSeconds, age, 0.12f, 0.40f);
                if (dive.CanStart) {
                    SpawnRemoteStrikeZone(_host, new Vector2(_facing * 0.6f, -0.45f), new Vector2(2.4f, 2.2f),
                        dive.Duration, dive.Windup, 1, false, BossAttackSlot.AirAttack, actionId);
                }
                break;

            case BossAttackSlot.GroundSpell:
                _remoteActionLockUntil = Time.time + Max(0f, Min(0.32f, ownerRemainingSeconds) - age);
                PlayAnim("Throw", "Throw Antic", "Attack", "Idle");
                NativeFx.PlaySfx(NativeFx.TryGetShadowDashClip(), 0.58f, 1.32f);
                if (ownerRemainingSeconds > 0.05f && age < TrialNeedlePath.Lifetime) {
                    HornetNeedleProjectile.Spawn(pos + new Vector2(_facing * 0.8f, 0.1f), _facing, _refBody,
                        harmLocalHero: true, onHitHero: p => _onRemoteAttackHitLocal?.Invoke(1, p), age: age);
                }
                break;

            case BossAttackSlot.AirSpell:
                _remoteActionLockUntil = Time.time + Max(0f, Min(0.70f, ownerRemainingSeconds) - age);
                PlayAnim("Sphere Antic A", "Sphere Attack", "Sphere", "Idle");
                NativeFx.PlayChargeCue(NativeFx.TryGetFocusChargeClip(), 0.45f, 1.18f);
                // B09: 0.18s visual telegraph before Gossamer Storm activates; skip hitbox if owner expires first!
                var storm = new TrialStrikeTiming(ownerRemainingSeconds, age, 0.18f, 0.70f);
                if (storm.CanStart) {
                    SpawnRemoteStrikeZone(_host, Vector2.zero, new Vector2(5.7f, 5.7f),
                        storm.Duration, storm.Windup, 2, true, BossAttackSlot.AirSpell, actionId);
                }
                break;

            case BossAttackSlot.Backstep:
                _remoteActionLockUntil = Time.time + Max(0f, Min(0.24f, ownerRemainingSeconds) - age);
                PlayAnim("Evade", "Jump", "Idle");
                NativeFx.PlaySfx(NativeFx.TryGetWallJumpClip(), 0.45f, 1.15f);
                break;
        }
    }

    public void TriggerHitFlash() => _hitFlash = 1f;

    public void End(bool broken) {
        if (!IsActive) return;
        IsActive = false;

        RestoreLocalGravity();
        RemoteBossStrikeZone.ClearAll();
        HornetNeedleProjectile.ClearAll();
        if (_localStormFx) {
            UnityEngine.Object.Destroy(_localStormFx);
            _localStormFx = null;
        }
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
            if (body) SetVelocity(body, new Vector2(0f, Min(GetVelocity(body).y, 0f)));
            return;
        }

        // B07: Always advance ongoing boss actions (and restore gravity on AirSpell) even while pause/chat blocks input.
        if (_activeAction != 0) {
            _actionTimer += dt;
            bool endedEarly = false;
            if (body) {
                if (_activeAction == BossAttackSlot.GroundAttack) {
                    float vx = _actionTimer < 0.14f ? 0f : _actionFacing * 21.5f;
                    SetVelocity(body, new Vector2(vx, 0f));
                } else if (_activeAction == BossAttackSlot.AirAttack) {
                    Vector2 v = _actionTimer < 0.12f ? Vector2.zero : new Vector2(_actionFacing * 17.5f, -16.5f);
                    SetVelocity(body, v);
                    if (hero.cState.onGround && _actionTimer > 0.16f) {
                        endedEarly = _actionTimer < _actionDuration - 0.04f;
                        _actionTimer = _actionDuration;
                    }
                } else if (_activeAction == BossAttackSlot.AirSpell) {
                    SetVelocity(body, Vector2.zero);
                    if (!_stormBurstFired && _actionTimer >= 0.18f) {
                        _stormBurstFired = true;
                        PlayAnim("Sphere Attack", "Sphere", "Idle");
                        NativeFx.SpawnFocusBurst(_host.position, 1.55f, 0.9f);
                        NativeFx.PlaySfx(NativeFx.TryGetFocusHealClip(), 0.72f, 1.18f);
                        SpawnLocalStormVisual();
                    }
                } else if (_activeAction == BossAttackSlot.Backstep) {
                    SetVelocity(body, new Vector2(-_actionFacing * 13.5f, _actionTimer < 0.12f ? 4.5f : GetVelocity(body).y));
                }
            }

            if (_actionTimer >= _actionDuration) {
                var finished = _activeAction;
                uint finishedId = _activeActionId;
                if (finished == BossAttackSlot.AirSpell) {
                    RestoreLocalGravity();
                    if (_localStormFx) {
                        UnityEngine.Object.Destroy(_localStormFx);
                        _localStormFx = null;
                    }
                }
                _activeAction = 0;
                _activeActionId = 0u;
                _stormBurstFired = false;
                if (endedEarly) _onLocalActionEnd?.Invoke(finished, finishedId, false, Vector2.zero, 1f);
                UpdateLocomotionAnim(hero, body, 0f);
            }
            return;
        }

        var input = GameManager.UnsafeInstance?.inputHandler?.inputActions;
        if (input == null || BrawlBossCommon.IsBossLocalInputBlocked()) {
            if (body) SetVelocity(body, new Vector2(0f, GetVelocity(body).y));
            UpdateLocomotionAnim(hero, body, 0f);
            return;
        }

        // Responsive Hornet locomotion (vanilla HeroController.Move is blocked while IsLocalBoss).
        float moveX = 0f;
        if (input.left.IsPressed) moveX -= 1f;
        if (input.right.IsPressed) moveX += 1f;
        if (Abs(moveX) > 0.1f) _facing = moveX > 0f ? 1f : -1f;
        if (body) {
            SetVelocity(body, new Vector2(moveX * WalkSpeed, GetVelocity(body).y));
        }
        UpdateLocomotionAnim(hero, body, moveX);

        bool grounded = hero.cState.onGround;
        Vector2 origin = _host.position;

        // 1) Attack button -> Ground Needle Lunge / Air Diagonal Dive (1 mask)
        if (input.attack.WasPressed && _lungeCd <= 0f) {
            _lungeCd = LungeCooldown;
            _activeAction = grounded ? BossAttackSlot.GroundAttack : BossAttackSlot.AirAttack;
            _activeActionId = ++_nextActionId;
            _actionTimer = 0f;
            _actionDuration = grounded ? 0.38f : 0.42f;
            _actionFacing = _facing;
            PlayAnim(grounded ? "G Dash" : "A Dash", "Dash", "Idle");
            NativeFx.PlaySfx(NativeFx.TryGetDashClip(), 0.68f, grounded ? 1.18f : 1.28f);
            _onLocalAction?.Invoke(_activeAction, origin, _facing, _activeActionId);
            return;
        }

        // 2) Spell button -> Ground Needle Throw (1 mask) / Air Gossamer Storm (2 masks)
        if (input.cast.WasPressed || input.quickCast.WasPressed) {
            if (grounded && _throwCd <= 0f) {
                _throwCd = ThrowCooldown;
                _activeAction = BossAttackSlot.GroundSpell;
                _activeActionId = ++_nextActionId;
                _actionTimer = 0f;
                _actionDuration = 0.32f;
                _actionFacing = _facing;
                PlayAnim("Throw", "Attack", "Idle");
                NativeFx.PlaySfx(NativeFx.TryGetShadowDashClip(), 0.62f, 1.32f);
                HornetNeedleProjectile.Spawn(origin + new Vector2(_facing * 0.8f, 0.1f), _facing, _refBody,
                    harmLocalHero: false, onHitHero: null);
                _onLocalAction?.Invoke(BossAttackSlot.GroundSpell, origin, _facing, _activeActionId);
                return;
            }
            if (!grounded && _stormCd <= 0f) {
                _stormCd = StormCooldown;
                _activeAction = BossAttackSlot.AirSpell;
                _activeActionId = ++_nextActionId;
                _actionTimer = 0f;
                _actionDuration = 0.70f; // 0.18s anticipation telegraph + 0.52s silk storm
                _actionFacing = _facing;
                _stormBurstFired = false;
                FreezeLocalGravity(body);
                PlayAnim("Sphere Antic A", "Sphere Attack", "Sphere", "Idle");
                NativeFx.PlayChargeCue(NativeFx.TryGetFocusChargeClip(), 0.45f, 1.18f);
                _onLocalAction?.Invoke(BossAttackSlot.AirSpell, origin, _facing, _activeActionId);
                return;
            }
        }

        // 3) Dash button -> Backstep
        if (input.dash.WasPressed && _backstepCd <= 0f) {
            _backstepCd = BackstepCooldown;
            _activeAction = BossAttackSlot.Backstep;
            _activeActionId = ++_nextActionId;
            _actionTimer = 0f;
            _actionDuration = 0.24f;
            _actionFacing = _facing;
            PlayAnim("Evade", "Jump", "Idle");
            NativeFx.PlaySfx(NativeFx.TryGetWallJumpClip(), 0.48f, 1.16f);
            _onLocalAction?.Invoke(BossAttackSlot.Backstep, origin, _facing, _activeActionId);
        }
    }

    private void UpdateLocomotionAnim(HeroController hero, Rigidbody2D body, float moveX) {
        if (!hero.cState.onGround) {
            float vy = body ? GetVelocity(body).y : 0f;
            if (vy > 0.5f) PlayAnimIfChanged("Jump", "Airborne", "Idle");
            else PlayAnimIfChanged("Fall", "Airborne", "Idle");
        } else if (Abs(moveX) > 0.1f) {
            PlayAnimIfChanged("Run", "Idle");
        } else {
            PlayAnimIfChanged("Idle");
        }
    }

    private void FreezeLocalGravity(Rigidbody2D body) {
        if (!body || _gravityFrozen) return;
        _savedGravityScale = body.gravityScale > 0.01f ? body.gravityScale : 0.79f;
        body.gravityScale = 0f;
        SetVelocity(body, Vector2.zero);
        _gravityFrozen = true;
    }

    private void RestoreLocalGravity() {
        if (!_gravityFrozen) return;
        _gravityFrozen = false;
        var body = HeroController.SilentInstance?.GetComponent<Rigidbody2D>();
        if (body) body.gravityScale = _savedGravityScale;
    }

    private void SpawnLocalStormVisual() {
        if (_localStormFx) UnityEngine.Object.Destroy(_localStormFx);
        if (!_host || !_refBody) return;
        _localStormFx = new GameObject("TrialOfRivals LocalGossamerStorm");
        _localStormFx.transform.SetParent(_host, false);
        _localStormFx.transform.localPosition = Vector3.zero;
        var fx = _localStormFx.AddComponent<GossamerStormFx>();
        fx.Initialize(_refBody, 0.55f);
    }

    private void BuildVisual() {
        _visualRoot = new GameObject("TrialOfRivals HornetVisual");
        _visualRoot.transform.SetParent(_host, false);
        _visualRoot.transform.localPosition = new Vector3(0f, 0.12f, 0f);

        GameObject prefab = null;
        if (HkmpMod.PreloadedObjects != null &&
            HkmpMod.PreloadedObjects.TryGetValue(PreloadScene, out var sceneDict)) {
            sceneDict?.TryGetValue(PreloadPath, out prefab);
        }

        if (prefab) {
            var srcSprite = prefab.GetComponent<tk2dSprite>();
            if (srcSprite && srcSprite.Collection) {
                _bossSprite = tk2dSprite.AddComponent(_visualRoot, srcSprite.Collection, srcSprite.spriteId);
                NativeFx.DisableSpriteColliders(_bossSprite);
                if (_bossSprite.TryGetComponent<Renderer>(out var rend) && _refBody) {
                    rend.sortingLayerID = _refBody.sortingLayerID;
                    rend.sortingOrder = _refBody.sortingOrder + 5;
                }
            }
            var srcAnim = prefab.GetComponent<tk2dSpriteAnimator>();
            if (srcAnim && srcAnim.Library) {
                _bossAnim = _visualRoot.AddComponent<tk2dSpriteAnimator>();
                _bossAnim.Library = srcAnim.Library;
                _bossAnim.DefaultClipId = srcAnim.DefaultClipId;
            }
        }

        // Dedicated child GameObject so SoulFlare never collides with tk2dSprite's MeshRenderer on _visualRoot.
        if (_refBody) {
            _overlayGo = new GameObject("Boss Overlay Flare");
            _overlayGo.transform.SetParent(_visualRoot.transform, false);
            _overlayGo.transform.localPosition = Vector3.zero;
            _overlayFlare = new SoulFlare(_overlayGo, _refBody);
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
        _visualRoot.transform.localScale = new Vector3(desired * 0.92f, 0.92f, 1f);
    }

    private void UpdateExpiryBlink(float remainingSeconds) {
        if (!_bossSprite) return;
        float alpha = 1f;
        if (remainingSeconds <= 3.5f && remainingSeconds > 0f) {
            float freq = remainingSeconds <= 1.5f ? 11f : 4.2f;
            alpha = 0.68f + 0.32f * Sin(Time.unscaledTime * freq * PI * 2f);
        }
        var c = _bossSprite.color;
        c.r = 1f;
        c.g = 1f;
        c.b = 1f;
        c.a = alpha;
        _bossSprite.color = c;
    }

    private void SpawnRemoteStrikeZone(Transform followTarget, Vector2 localOffset, Vector2 size,
        float duration, float windupDelay, int damage, bool silkSphere, BossAttackSlot slot = 0, uint actionId = 0) {
        var go = new GameObject("TrialOfRivals BossStrikeZone");
        go.transform.position = followTarget ? followTarget.position + (Vector3)localOffset : Vector3.zero;
        var zone = go.AddComponent<RemoteBossStrikeZone>();
        zone.Initialize(followTarget, localOffset, size, duration, windupDelay, silkSphere, slot, actionId, _refBody,
            p => _onRemoteAttackHitLocal?.Invoke(damage, p));
    }

    private static Vector2 GetVelocity(Rigidbody2D body) {
#if GAME_12620
        return body.linearVelocity;
#else
        return body.velocity;
#endif
    }

    private static void SetVelocity(Rigidbody2D body, Vector2 vel) {
#if GAME_12620
        body.linearVelocity = vel;
#else
        body.velocity = vel;
#endif
    }

    private static AudioClip _cachedRoarClip;

    private static void PlayHornetRoarSfx() {
        if (!_cachedRoarClip) {
            try {
                if (HkmpMod.PreloadedObjects != null &&
                    HkmpMod.PreloadedObjects.TryGetValue(PreloadScene, out var sceneDict) &&
                    sceneDict != null && sceneDict.TryGetValue(PreloadPath, out var prefab) && prefab) {
                    foreach (var src in prefab.GetComponentsInChildren<AudioSource>(true)) {
                        if (src && src.clip && !src.loop &&
                            (src.clip.name.IndexOf("roar", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             src.clip.name.IndexOf("yell", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             src.clip.name.IndexOf("shout", StringComparison.OrdinalIgnoreCase) >= 0)) {
                            _cachedRoarClip = src.clip;
                            break;
                        }
                    }
                    if (!_cachedRoarClip) {
                        foreach (var fsm in prefab.GetComponentsInChildren<PlayMakerFSM>(true)) {
                            if (!fsm || fsm.FsmStates == null) continue;
                            foreach (var st in fsm.FsmStates) {
                                if (st?.Actions == null) continue;
                                foreach (var act in st.Actions) {
                                    if (act is HutongGames.PlayMaker.Actions.AudioPlayerOneShotSingle one &&
                                        one.audioClip?.Value is AudioClip c1 &&
                                        (c1.name.IndexOf("roar", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                         c1.name.IndexOf("yell", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                         c1.name.IndexOf("shout", StringComparison.OrdinalIgnoreCase) >= 0)) {
                                        _cachedRoarClip = c1;
                                        break;
                                    }
                                    if (act is HutongGames.PlayMaker.Actions.AudioPlaySimple simple &&
                                        simple.oneShotClip?.Value is AudioClip c2 &&
                                        (c2.name.IndexOf("roar", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                         c2.name.IndexOf("yell", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                         c2.name.IndexOf("shout", StringComparison.OrdinalIgnoreCase) >= 0)) {
                                        _cachedRoarClip = c2;
                                        break;
                                    }
                                }
                                if (_cachedRoarClip) break;
                            }
                            if (_cachedRoarClip) break;
                        }
                    }
                }
            } catch {
                // Fall back to layered native SFX below.
            }
        }

        if (_cachedRoarClip) {
            NativeFx.PlaySfx(_cachedRoarClip, 0.85f, 1.0f);
        } else {
            NativeFx.PlaySfx(NativeFx.TryGetFocusHealClip(), 0.38f, 0.78f);
            NativeFx.PlaySfx(NativeFx.TryGetShadowDashClip(), 0.42f, 0.84f);
        }
    }

    private sealed class GossamerStormFx : MonoBehaviour {
        private SoulFlare _flare;
        private float _endAt;

        internal void Initialize(Renderer refBody, float duration) {
            _endAt = Time.time + duration;
            if (refBody) _flare = new SoulFlare(gameObject, refBody);
        }

        private void Update() {
            if (Time.time >= _endAt) {
                Destroy(gameObject);
                return;
            }
            _flare?.DrawGossamerStorm(Vector3.zero, Time.time);
        }

        private void OnDestroy() => _flare?.Dispose();
    }

    private sealed class RemoteBossStrikeZone : MonoBehaviour {
        private static readonly System.Collections.Generic.List<RemoteBossStrikeZone> Active = new();
        private Transform _followTarget;
        private Vector2 _localOffset;
        private Vector2 _size;
        private float _activeAt;
        private float _endAt;
        private bool _hitOnce;
        private bool _silkSphere;
        private TrialStrikeSweep _sweep;
        private bool _stormBurstFired;
        private BossAttackSlot _slot;
        private uint _actionId;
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

        internal static void EndAction(uint actionId, BossAttackSlot slot) {
            for (int i = Active.Count - 1; i >= 0; i--) {
                var z = Active[i];
                if (!z) continue;
                bool match = actionId != 0 ? z._actionId == actionId : z._slot == slot;
                if (match) {
                    z.enabled = false;
                    UnityEngine.Object.Destroy(z.gameObject);
                }
            }
        }

        internal void Initialize(Transform followTarget, Vector2 localOffset, Vector2 size, float duration,
            float windupDelay, bool silkSphere, BossAttackSlot slot, uint actionId, Renderer refBody, Action<Vector2> onHitHero) {
            Active.Add(this);
            _followTarget = followTarget;
            _localOffset = localOffset;
            _size = size;
            _activeAt = Time.time + Max(0f, windupDelay);
            _endAt = Time.time + duration;
            _silkSphere = silkSphere;
            _slot = slot;
            _actionId = actionId;
            _onHitHero = onHitHero;
            if (silkSphere && refBody) _flare = new SoulFlare(gameObject, refBody);
            SampleHit();
        }

        private void Update() {
            if (_followTarget) {
                transform.position = _followTarget.position + new Vector3(_localOffset.x, _localOffset.y, 0f);
            }
            SampleHit();
            if (Time.time >= _endAt) {
                Destroy(gameObject);
                return;
            }
            if (Time.time < _activeAt) return;
            if (_silkSphere) {
                if (!_stormBurstFired) {
                    _stormBurstFired = true;
                    NativeFx.SpawnFocusBurst(transform.position, 1.55f, 0.9f);
                    NativeFx.PlaySfx(NativeFx.TryGetFocusHealClip(), 0.72f, 1.18f);
                }
                _flare?.DrawGossamerStorm(Vector3.zero, Time.time);
            }
        }

        private void SampleHit() {
            if (_hitOnce) return;

            var hero = HeroController.SilentInstance;
            if (!hero) return;
            Vector2 delta = (Vector2)hero.transform.position - (Vector2)transform.position;
            // B03: Circular Gossamer Storm hitbox matches SoulFlare visual radius (2.85u) instead of inflated corners.
            bool inside = _sweep.Step(Time.time, delta.x, delta.y, _activeAt, _endAt,
                _size.x * 0.5f, _size.y * 0.5f, _silkSphere);
            if (inside) {
                _hitOnce = true;
                _onHitHero?.Invoke(transform.position);
            }
        }

        private void OnDestroy() {
            Active.Remove(this);
            _flare?.Dispose();
        }
    }

    private sealed class HornetNeedleProjectile : MonoBehaviour {
        private static readonly System.Collections.Generic.List<HornetNeedleProjectile> Active = new();
        private Vector3 _origin;
        private float _facing;
        private float _spawnTime;
        private float _lastAge;
        private Vector2? _lastHeroOffset;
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

        internal static void Spawn(Vector2 origin, float facing, Renderer refBody,
            bool harmLocalHero, Action<Vector2> onHitHero, float age = 0f) {
            var go = new GameObject("TrialOfRivals HornetNeedle");
            go.transform.position = new Vector3(origin.x, origin.y, 0f);
            var proj = go.AddComponent<HornetNeedleProjectile>();
            Active.Add(proj);
            proj._origin = go.transform.position;
            proj._facing = facing >= 0f ? 1f : -1f;
            proj._spawnTime = Time.time - age;
            proj._lastAge = age;
            proj._harmLocalHero = harmLocalHero;
            if (harmLocalHero) proj._lastHeroOffset = proj.HeroOffset();
            proj._onHitHero = onHitHero;
            if (refBody) proj._flare = new SoulFlare(go, refBody);
        }

        private Vector2? HeroOffset() {
            var hero = HeroController.SilentInstance;
            if (!hero) return null;
            var offset = hero.transform.position - _origin;
            return new Vector2(_facing * offset.x, offset.y);
        }

        private void Update() {
            float age = Time.time - _spawnTime;
            if (_harmLocalHero && !_hitOnce) {
                var current = HeroOffset();
                if (current.HasValue) {
                    var previous = _lastHeroOffset ?? current.Value;
                    if (TrialNeedlePath.SweptHit(_lastHeroOffset.HasValue ? _lastAge : age, age,
                            previous.x, previous.y, current.Value.x, current.Value.y, out float hitDistance)) {
                        _hitOnce = true;
                        _onHitHero?.Invoke(new Vector2(_origin.x + _facing * hitDistance, _origin.y));
                    }
                }
                _lastHeroOffset = current;
                _lastAge = age;
            }
            if (age >= TrialNeedlePath.Lifetime) {
                Destroy(gameObject);
                return;
            }

            float dist = TrialNeedlePath.Distance(age);
            transform.position = _origin + new Vector3(_facing * dist, 0f, 0f);
            Vector3 originLocal = transform.InverseTransformPoint(_origin);
            _flare?.DrawHornetNeedle(Vector3.zero, originLocal, _facing, Time.time);
        }

        private void OnDestroy() {
            Active.Remove(this);
            _flare?.Dispose();
        }
    }
}
