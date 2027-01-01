using System;
using EasyHKMP.HybridCoop.Core;
using EasyHKMP.HybridCoop.Revive;
using GlobalEnums;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EasyHKMP.HybridCoop.Exploration;

// Proxy representation of a partner's vanilla field Shade so a co-op partner entering
// the partner's shadeScene can fight and defeat it on their behalf, sending their Soul
// and Geo flying back across scenes.
internal sealed class ProxyShade : MonoBehaviour, IHitResponder {
    private const float HitCooldown = 0.2f;
    private const int EnemiesLayer = 11;
    private const int MaxHp = 24;

    private readonly System.Collections.Generic.List<ProxyVoidOrb> _orbs = new();
    private string _scene;
    private uint _shadeId;
    private Renderer _refBody;
    private Transform _visual;
    private Vector3 _baseVisualScale = Vector3.one;
    private SoulFlare _flare;
    private Action<string, uint> _onDefeated;
    private int _hp = MaxHp;
    private float _nextHitTime;
    private float _hitFlash;
    private Vector2 _velocity;
    private float _facing = 1f;
    private float _attackCooldown = 1.6f;
    private float _windup;
    private float _orbCooldown = 3.2f;

    internal string ShadeScene => _scene;
    internal uint ShadeId => _shadeId;

    internal static ProxyShade Spawn(string scene, uint shadeId, Vector3 pos, Renderer refBody, Action<string, uint> onDefeated) {
        if (!refBody) return null;
        var go = new GameObject("HybridCoop Partner Vanilla Shade");
        go.transform.position = pos + Vector3.up * 0.9f;
        go.layer = EnemiesLayer;

        var shade = go.AddComponent<ProxyShade>();
        shade._scene = scene;
        shade._shadeId = shadeId;
        shade._refBody = refBody;
        shade._onDefeated = onDefeated;

        var col = go.AddComponent<BoxCollider2D>();
        col.isTrigger = true;
        col.size = new Vector2(1.25f, 1.45f);
        shade._flare = new SoulFlare(go, refBody);
        shade._visual = NativeFx.AttachVanillaShadeVisual(go.transform, refBody);
        if (shade._visual) shade._baseVisualScale = shade._visual.localScale;
        return shade;
    }

    private bool CanAttack {
        get {
            var map = HybridCoopManager.Instance?.MapPins;
            return map != null && ReviveEncounterRules.CanProxyAttack(isActiveAndEnabled, _hp,
                _scene, _shadeId, map.PartnerShadeScene, map.PartnerShadeId);
        }
    }

    private void Update() {
        var hero = HeroController.SilentInstance;
        if (!hero || !CanAttack) {
            Retire();
            return;
        }

        float dt = Time.deltaTime;
        float clock = Time.time;
        _hitFlash = Max(0f, _hitFlash - dt * 3.8f);

        Vector3 heroPos = hero.transform.position + Vector3.up * 0.2f;
        Vector3 toHero = heroPos - transform.position;
        float dist = toHero.magnitude;
        if (Abs(toHero.x) > 0.1f) _facing = Sign(toHero.x);

        if (_windup > 0f) {
            _windup -= dt;
            _velocity = Vector2.Lerp(_velocity, Vector2.zero, dt * 6f);
            if (_windup <= 0f) PerformMeleeLunge(toHero, hero);
        } else if (dist < 18f) {
            Vector3 desiredDir = (heroPos + Vector3.up * 0.55f) - transform.position;
            float desiredDist = desiredDir.magnitude;
            Vector2 desiredVel = desiredDist > 0.35f ? (Vector2)(desiredDir / desiredDist) * 3.55f : Vector2.zero;
            desiredVel.y += Sin(clock * 2.6f) * 0.55f;
            _velocity = Vector2.Lerp(_velocity, desiredVel, 1f - Exp(-4.2f * dt));

            _attackCooldown -= dt;
            if (_attackCooldown <= 0f && dist < 3.1f && !hero.cState.dead && !hero.cState.invulnerable) {
                _windup = 0.44f;
                _attackCooldown = 2.4f;
                NativeFx.PlayChargeCue(NativeFx.TryGetFocusChargeClip(), 0.28f, 0.88f);
            }

            _orbCooldown -= dt;
            if (_orbCooldown <= 0f && dist is >= 4.2f and <= 13.5f && !hero.cState.dead) {
                _orbCooldown = 4.5f;
                FireVoidOrb(toHero.normalized);
            }
        } else {
            _velocity = Vector2.Lerp(_velocity, new Vector2(0f, Sin(clock * 2.2f) * 0.45f), dt * 3f);
        }

        transform.position += (Vector3)(_velocity * dt);
        if (_visual) {
            float sx = -Sign(_facing) * Abs(_baseVisualScale.x);
            _visual.localScale = new Vector3(sx, _baseVisualScale.y, _baseVisualScale.z);
        }
        float windupNorm = _windup > 0f ? Clamp01(1f - _windup / 0.44f) : 0f;
        _flare.DrawShade(Vector3.zero, Vector3.zero, clock, windupNorm, _hitFlash,
            _hp, MaxHp, _facing, enraged: false, hasVanillaVisual: _visual != null);
    }

    private void PerformMeleeLunge(Vector3 toHero, HeroController hero) {
        Vector2 dir = toHero.sqrMagnitude > 0.01f ? ((Vector2)toHero).normalized : new Vector2(_facing, 0f);
        _velocity = dir * 9.0f;
        NativeFx.PlaySfx(NativeFx.TryGetShadowDashClip(), 0.42f, 0.92f);

        if (toHero.magnitude < 2.15f && !hero.cState.dead && !hero.cState.invulnerable) {
            CollisionSide side = toHero.x >= 0f ? CollisionSide.left : CollisionSide.right;
            hero.TakeDamage(gameObject, side, 1, 1);
        }
    }

    private void FireVoidOrb(Vector3 dir) {
        if (!_refBody) return;
        NativeFx.PlaySfx(NativeFx.TryGetShadowDashClip(), 0.46f, 1.15f);
        var go = new GameObject("HybridCoop Proxy Shade Orb");
        go.transform.position = transform.position;
        var orb = go.AddComponent<ProxyVoidOrb>();
        _orbs.Add(orb);
        orb.Launch(this, dir * 8.0f, _refBody);
    }

    public void Hit(HitInstance hit) {
        if (!CanAttack) return;
        int damage = RemoteDownedHitbox.GetReviveHitDamage(hit, awakening: false);
        if (damage <= 0) return;

        float now = Time.unscaledTime;
        if (now < _nextHitTime) return;
        _nextHitTime = now + HitCooldown;

        _hitFlash = 1f;
        _windup = 0f;
        _hp = Max(0, _hp - damage);

        var hero = HeroController.SilentInstance;
        if (hero) {
            Vector2 away = ((Vector2)(transform.position - hero.transform.position)).normalized;
            _velocity = away * 7.8f + Vector2.up * 1.4f;
            hero.AddMPCharge(6);
        }

        if (_hp <= 0) {
            Retire();
            SoulAscend.Launch(transform.position, _refBody);
            _onDefeated?.Invoke(_scene, _shadeId);
        } else {
            NativeFx.PlaySfx(NativeFx.TryGetImpactTapClip(), 0.36f, 1.42f);
            NativeFx.PlaySfx(NativeFx.TryGetWallJumpClip(), 0.24f, 1.28f);
        }
    }

    internal void Retire() {
        // Unity defers Destroy until end of frame. Revoke collision and projectile damage synchronously.
        enabled = false;
        if (TryGetComponent<BoxCollider2D>(out var collider)) collider.enabled = false;
        ClearOrbs();
        Destroy(gameObject);
    }

    private void ClearOrbs() {
        foreach (var orb in _orbs) {
            if (!orb) continue;
            orb.enabled = false;
            Destroy(orb.gameObject);
        }
        _orbs.Clear();
    }

    private void OnDestroy() {
        ClearOrbs();
        _flare?.Dispose();
    }

    private sealed class ProxyVoidOrb : MonoBehaviour {
        private ProxyShade _owner;
        private Vector3 _vel;
        private SoulFlare _flare;
        private float _born;

        internal void Launch(ProxyShade owner, Vector3 velocity, Renderer refBody) {
            _owner = owner;
            _vel = velocity;
            _born = Time.time;
            _flare = new SoulFlare(gameObject, refBody);
        }

        private void Update() {
            if (!_owner || !_owner.CanAttack || Time.time - _born > 2.6f) {
                Destroy(gameObject);
                return;
            }
            transform.position += _vel * Time.deltaTime;
            _flare.DrawVoidOrb(Vector3.zero, Time.time);

            var hero = HeroController.SilentInstance;
            if (hero && !hero.cState.dead && !hero.cState.invulnerable &&
                ((Vector2)(hero.transform.position - transform.position)).sqrMagnitude < 0.72f) {
                CollisionSide side = _vel.x >= 0f ? CollisionSide.left : CollisionSide.right;
                hero.TakeDamage(gameObject, side, 1, 1);
                NativeFx.SpawnVoidBurst(transform.position, 0.55f, 0.6f);
                Destroy(gameObject);
            }
        }

        private void OnDestroy() {
            if (_owner) _owner._orbs.Remove(this);
            _flare?.Dispose();
        }
    }
}
