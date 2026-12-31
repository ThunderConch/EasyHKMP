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

    private Transform _host;
    private Renderer _refBody;
    private bool _isLocal;
    private Action<BossAttackSlot, Vector2, float> _onLocalAction;
    private Action<int> _onRemoteHitReceived;
    private Action<int, Vector2> _onRemoteAttackHitLocal;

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
    private float _actionTimer;
    private float _actionDuration;
    private float _actionFacing = 1f;

    public void Begin(
        Transform host,
        Renderer refBody,
        bool isLocal,
        Action<BossAttackSlot, Vector2, float> onLocalAction,
        Action<int> onRemoteHitReceived,
        Action<int, Vector2> onRemoteAttackHitLocal) {
        End(false);
        if (!host) return;

        IsActive = true;
        _host = host;
        _refBody = refBody;
        _isLocal = isLocal;
        _onLocalAction = onLocalAction;
        _onRemoteHitReceived = onRemoteHitReceived;
        _onRemoteAttackHitLocal = onRemoteAttackHitLocal;
        _facing = host.localScale.x < 0f ? 1f : -1f;
        _hitFlash = 0.9f;
        _lungeCd = _throwCd = _stormCd = _backstepCd = 0f;
        _activeAction = 0;
        _currentAnim = null;

        BuildVisual();

        // Safety: only hide host renderer if Hornet's tk2dSprite actually preloaded.
        if (_bossSprite != null && _refBody && _refBody.enabled) {
            _refBody.enabled = false;
            _hidHostRenderer = true;
        }

        if (!_isLocal) {
            _remoteHitbox = new GameObject("TrialOfRivals BossHurtbox");
            _remoteHitbox.transform.SetParent(_host, false);
            _remoteHitbox.transform.localPosition = Vector3.zero;
            _remoteHitbox.layer = EnemiesLayer;
            var col = _remoteHitbox.AddComponent<BoxCollider2D>();
            col.isTrigger = true;
            col.size = new Vector2(1.45f, 2.25f);
            var responder = _remoteHitbox.AddComponent<BossHurtboxResponder>();
            responder.OnHit = dmg => {
                _hitFlash = 1f;
                _onRemoteHitReceived?.Invoke(dmg);
            };
        }

        PlayAnim("Roar", "Sphere", "Idle");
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
            TickLocalControl(dt, roarLocked);
        } else {
            float sx = _host.localScale.x;
            if (Abs(sx) > 0.01f) _facing = sx < 0f ? 1f : -1f;
        }

        UpdateVisualOrientation();
        UpdateExpiryBlink(remainingSeconds);
        _overlayFlare?.DrawBossArmorOverlay(Vector3.zero, Time.time, armorRatio, _hitFlash, roarElapsed,
            isFallbackSilhouette: _bossSprite == null, fallbackKind: BrawlBossKind.Hornet);
    }

    public void PlayRemoteAction(BossAttackSlot slot, Vector2 pos, float facing) {
        if (!IsActive || !_host) return;
        _facing = facing >= 0f ? 1f : -1f;
        UpdateVisualOrientation();

        switch (slot) {
            case BossAttackSlot.GroundAttack:
                PlayAnim("G Dash", "Dash", "Idle");
                NativeFx.PlaySfx(NativeFx.TryGetDashClip(), 0.65f, 1.18f);
                // Follow Hornet's moving Transform and match local 0.14s windup before damage activates.
                SpawnRemoteStrikeZone(_host, new Vector2(_facing * 0.75f, 0.1f), new Vector2(2.6f, 1.5f), 0.36f, 0.14f, 1, false);
                break;

            case BossAttackSlot.AirAttack:
                PlayAnim("A Dash", "Dash", "Idle");
                NativeFx.PlaySfx(NativeFx.TryGetDashClip(), 0.65f, 1.28f);
                // Match local 0.12s dive anticipation before damage activates.
                SpawnRemoteStrikeZone(_host, new Vector2(_facing * 0.6f, -0.45f), new Vector2(2.4f, 2.2f), 0.40f, 0.12f, 1, false);
                break;

            case BossAttackSlot.GroundSpell:
                PlayAnim("Throw", "Attack", "Idle");
                NativeFx.PlaySfx(NativeFx.TryGetShadowDashClip(), 0.58f, 1.32f);
                HornetNeedleProjectile.Spawn(pos + new Vector2(_facing * 0.8f, 0.1f), _facing, _refBody,
                    harmLocalHero: true, onHitHero: p => _onRemoteAttackHitLocal?.Invoke(1, p));
                break;

            case BossAttackSlot.AirSpell:
                PlayAnim("Sphere", "Sphere Antic", "Idle");
                NativeFx.SpawnFocusBurst(pos, 1.55f, 0.9f);
                NativeFx.PlaySfx(NativeFx.TryGetFocusHealClip(), 0.72f, 1.18f);
                SpawnRemoteStrikeZone(_host, Vector2.zero, new Vector2(5.6f, 5.6f), 0.55f, 0f, 2, true);
                break;

            case BossAttackSlot.Backstep:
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
        var input = GameManager.UnsafeInstance?.inputHandler?.inputActions;
        if (!hero || input == null) return;

        var body = hero.GetComponent<Rigidbody2D>();
        if (roarLocked) {
            if (body) SetVelocity(body, new Vector2(0f, Min(GetVelocity(body).y, 0f)));
            return;
        }

        // Update ongoing boss move (lunge / dive / gossamer storm / backstep).
        if (_activeAction != 0) {
            _actionTimer += dt;
            if (body) {
                if (_activeAction == BossAttackSlot.GroundAttack) {
                    float vx = _actionTimer < 0.14f ? 0f : _actionFacing * 21.5f;
                    SetVelocity(body, new Vector2(vx, 0f));
                } else if (_activeAction == BossAttackSlot.AirAttack) {
                    Vector2 v = _actionTimer < 0.12f ? Vector2.zero : new Vector2(_actionFacing * 17.5f, -16.5f);
                    SetVelocity(body, v);
                    if (hero.cState.onGround && _actionTimer > 0.16f) _actionTimer = _actionDuration;
                } else if (_activeAction == BossAttackSlot.AirSpell) {
                    SetVelocity(body, Vector2.zero);
                } else if (_activeAction == BossAttackSlot.Backstep) {
                    SetVelocity(body, new Vector2(-_actionFacing * 13.5f, _actionTimer < 0.12f ? 4.5f : GetVelocity(body).y));
                }
            }

            if (_actionTimer >= _actionDuration) {
                if (_activeAction == BossAttackSlot.AirSpell) {
                    RestoreLocalGravity();
                    if (_localStormFx) {
                        UnityEngine.Object.Destroy(_localStormFx);
                        _localStormFx = null;
                    }
                }
                _activeAction = 0;
                UpdateLocomotionAnim(hero, body, 0f);
            }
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
            _actionTimer = 0f;
            _actionDuration = grounded ? 0.38f : 0.42f;
            _actionFacing = _facing;
            PlayAnim(grounded ? "G Dash" : "A Dash", "Dash", "Idle");
            NativeFx.PlaySfx(NativeFx.TryGetDashClip(), 0.68f, grounded ? 1.18f : 1.28f);
            _onLocalAction?.Invoke(_activeAction, origin, _facing);
            return;
        }

        // 2) Spell button -> Ground Needle Throw (1 mask) / Air Gossamer Storm (2 masks)
        if (input.cast.WasPressed || input.quickCast.WasPressed) {
            if (grounded && _throwCd <= 0f) {
                _throwCd = ThrowCooldown;
                _activeAction = BossAttackSlot.GroundSpell;
                _actionTimer = 0f;
                _actionDuration = 0.32f;
                _actionFacing = _facing;
                PlayAnim("Throw", "Attack", "Idle");
                NativeFx.PlaySfx(NativeFx.TryGetShadowDashClip(), 0.62f, 1.32f);
                HornetNeedleProjectile.Spawn(origin + new Vector2(_facing * 0.8f, 0.1f), _facing, _refBody,
                    harmLocalHero: false, onHitHero: null);
                _onLocalAction?.Invoke(BossAttackSlot.GroundSpell, origin, _facing);
                return;
            }
            if (!grounded && _stormCd <= 0f) {
                _stormCd = StormCooldown;
                _activeAction = BossAttackSlot.AirSpell;
                _actionTimer = 0f;
                _actionDuration = 0.55f;
                _actionFacing = _facing;
                FreezeLocalGravity(body);
                PlayAnim("Sphere", "Sphere Antic", "Idle");
                NativeFx.SpawnFocusBurst(origin, 1.55f, 0.9f);
                NativeFx.PlaySfx(NativeFx.TryGetFocusHealClip(), 0.72f, 1.18f);
                SpawnLocalStormVisual();
                _onLocalAction?.Invoke(BossAttackSlot.AirSpell, origin, _facing);
                return;
            }
        }

        // 3) Dash button -> Backstep
        if (input.dash.WasPressed && _backstepCd <= 0f) {
            _backstepCd = BackstepCooldown;
            _activeAction = BossAttackSlot.Backstep;
            _actionTimer = 0f;
            _actionDuration = 0.24f;
            _actionFacing = _facing;
            PlayAnim("Evade", "Jump", "Idle");
            NativeFx.PlaySfx(NativeFx.TryGetWallJumpClip(), 0.48f, 1.16f);
            _onLocalAction?.Invoke(BossAttackSlot.Backstep, origin, _facing);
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
        _visualRoot.transform.localPosition = new Vector3(0f, 0.35f, 0f);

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
        float duration, float windupDelay, int damage, bool silkSphere) {
        var go = new GameObject("TrialOfRivals BossStrikeZone");
        go.transform.position = followTarget ? followTarget.position + (Vector3)localOffset : Vector3.zero;
        var zone = go.AddComponent<RemoteBossStrikeZone>();
        zone.Initialize(followTarget, localOffset, size, duration, windupDelay, silkSphere, _refBody,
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

    private sealed class BossHurtboxResponder : MonoBehaviour, IHitResponder {
        // Boss Armor has super-armor (no knockback) and a short 0.20s nail hit cooldown instead of
        // the Knight's 1.3s invulnerability, while multi-hit spells pass through to the 40% leaky bucket.
        private const float NailHitCooldown = 0.20f;
        private const float SpellTickCooldown = 0.04f;
        internal Action<int> OnHit;
        private float _nextNailHitAt;
        private float _nextSpellHitAt;

        public void Hit(HitInstance hit) {
            bool isSpell = hit.AttackType == AttackTypes.Spell;
            float now = Time.unscaledTime;
            if (isSpell ? now < _nextSpellHitAt : now < _nextNailHitAt) return;

            int dmg = RemoteDownedHitbox.GetReviveHitDamage(hit, awakening: false);
            if (dmg <= 0) return;

            if (isSpell) _nextSpellHitAt = now + SpellTickCooldown;
            else _nextNailHitAt = now + NailHitCooldown;

            NativeFx.PlaySfx(NativeFx.TryGetTakeHitClip(), 0.42f, 1.15f);
            OnHit?.Invoke(dmg);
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
        private Action<Vector2> _onHitHero;
        private SoulFlare _flare;

        internal static void ClearAll() {
            for (int i = Active.Count - 1; i >= 0; i--) {
                if (Active[i]) UnityEngine.Object.Destroy(Active[i].gameObject);
            }
            Active.Clear();
        }

        internal void Initialize(Transform followTarget, Vector2 localOffset, Vector2 size, float duration,
            float windupDelay, bool silkSphere, Renderer refBody, Action<Vector2> onHitHero) {
            Active.Add(this);
            _followTarget = followTarget;
            _localOffset = localOffset;
            _size = size;
            _activeAt = Time.time + Max(0f, windupDelay);
            _endAt = Time.time + duration;
            _silkSphere = silkSphere;
            _onHitHero = onHitHero;
            if (silkSphere && refBody) _flare = new SoulFlare(gameObject, refBody);
        }

        private void Update() {
            if (Time.time >= _endAt) {
                Destroy(gameObject);
                return;
            }
            if (_followTarget) {
                transform.position = _followTarget.position + new Vector3(_localOffset.x, _localOffset.y, 0f);
            }
            if (_silkSphere) {
                _flare?.DrawGossamerStorm(Vector3.zero, Time.time);
            }
            if (_hitOnce || Time.time < _activeAt) return;

            var hero = HeroController.SilentInstance;
            if (!hero) return;
            Vector2 delta = (Vector2)hero.transform.position - (Vector2)transform.position;
            if (Abs(delta.x) <= _size.x * 0.5f && Abs(delta.y) <= _size.y * 0.5f) {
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
        private bool _harmLocalHero;
        private bool _hitOnce;
        private Action<Vector2> _onHitHero;
        private SoulFlare _flare;

        internal static void ClearAll() {
            for (int i = Active.Count - 1; i >= 0; i--) {
                if (Active[i]) UnityEngine.Object.Destroy(Active[i].gameObject);
            }
            Active.Clear();
        }

        internal static void Spawn(Vector2 origin, float facing, Renderer refBody,
            bool harmLocalHero, Action<Vector2> onHitHero) {
            var go = new GameObject("TrialOfRivals HornetNeedle");
            go.transform.position = new Vector3(origin.x, origin.y, 0f);
            var proj = go.AddComponent<HornetNeedleProjectile>();
            Active.Add(proj);
            proj._origin = go.transform.position;
            proj._facing = facing >= 0f ? 1f : -1f;
            proj._spawnTime = Time.time;
            proj._harmLocalHero = harmLocalHero;
            proj._onHitHero = onHitHero;
            if (refBody) proj._flare = new SoulFlare(go, refBody);
        }

        private void Update() {
            float age = Time.time - _spawnTime;
            const float total = 0.72f;
            if (age >= total) {
                Destroy(gameObject);
                return;
            }

            float t = age / total;
            float dist = Sin(t * PI) * 11.5f;
            transform.position = _origin + new Vector3(_facing * dist, 0f, 0f);
            Vector3 originLocal = transform.InverseTransformPoint(_origin);
            _flare?.DrawHornetNeedle(Vector3.zero, originLocal, _facing, Time.time);

            if (_harmLocalHero && !_hitOnce) {
                var hero = HeroController.SilentInstance;
                if (hero && Vector2.Distance(hero.transform.position, transform.position) <= 1.25f) {
                    _hitOnce = true;
                    _onHitHero?.Invoke(transform.position);
                }
            }
        }

        private void OnDestroy() {
            Active.Remove(this);
            _flare?.Dispose();
        }
    }
}
