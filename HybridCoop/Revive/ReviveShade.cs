using EasyHKMP.HybridCoop.Core;
using GlobalEnums;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EasyHKMP.HybridCoop.Revive;

// The escaped Void Shade of a downed partner.
// - Boss fights: drifts slowly and performs telegraphed melee swipes only (fair alongside boss patterns).
// - Regular field: full vanilla-style Shade (faster chase, melee swipe, and dodgeable Void Soul orbs).
// - King's Pass first encounter: restless 1-hit hostile Shade so the host instinctively slashes to awaken.
internal sealed class ReviveShade : MonoBehaviour, IHitResponder {
    private const float HitCooldown = 0.2f;
    private const int EnemiesLayer = 11;

    private ushort _partnerId;
    private HybridPacketRouter _router;
    private Transform _shell;
    private Renderer _refBody;
    private SoulFlare _flare;
    private BoxCollider2D _collider;
    private bool _isAwakening;
    private bool _isBoss;
    private int _remaining;
    private int _maxHits;
    private uint _episode;
    private float _nextHitTime;
    private float _hitFlash;
    private Vector2 _velocity;
    private float _facing = 1f;
    private float _attackCooldown;
    private float _windup;
    private float _orbCooldown;

    internal Vector3 CurrentPosition => transform.position;

    internal static ReviveShade Spawn(ushort partnerId, HybridPacketRouter router, Transform shell,
        Renderer refBody, bool awakening, bool isBoss, int remaining, int maxHits, uint episode) {
        if (!shell || !refBody) return null;
        var go = new GameObject("HybridCoop Revive Shade");
        go.transform.position = shell.position + Vector3.up * 1.1f;
        go.layer = EnemiesLayer;

        var shade = go.AddComponent<ReviveShade>();
        shade._partnerId = partnerId;
        shade._router = router;
        shade._shell = shell;
        shade._refBody = refBody;
        shade._isAwakening = awakening;
        shade._isBoss = isBoss;
        shade._remaining = remaining;
        shade._maxHits = maxHits;
        shade._episode = episode;
        shade._attackCooldown = awakening ? 1.8f : (isBoss ? 2.4f : 1.5f);
        shade._orbCooldown = 3.2f;

        shade._collider = go.AddComponent<BoxCollider2D>();
        shade._collider.isTrigger = true;
        shade._collider.size = new Vector2(1.25f, 1.45f);
        shade._flare = new SoulFlare(go, refBody);

        NativeFx.SpawnVoidBurst(go.transform.position, 0.7f, 0.8f);
        return shade;
    }

    internal void UpdateProgress(int remaining, int maxHits) {
        _remaining = remaining;
        _maxHits = maxHits;
    }

    internal void DefeatAndReturnSoul() {
        SoulReturn.Launch(transform.position, _shell, _refBody);
        Destroy(gameObject);
    }

    private void Update() {
        var hero = HeroController.SilentInstance;
        if (!hero || !_shell) {
            Destroy(gameObject);
            return;
        }

        float dt = Time.deltaTime;
        float clock = Time.time;
        _hitFlash = Max(0f, _hitFlash - dt * 3.8f);

        Vector3 heroPos = hero.transform.position + Vector3.up * 0.2f;
        Vector3 toHero = heroPos - transform.position;
        float dist = toHero.magnitude;
        if (Abs(toHero.x) > 0.1f) _facing = Sign(toHero.x);

        // Gently orbit/chase the living partner; stay tethered near the shell during Tutorial_01.
        float maxRange = _isAwakening ? 7.5f : 26f;
        Vector3 target = dist < maxRange ? heroPos + Vector3.up * 0.55f : _shell.position + Vector3.up * 1.15f;
        Vector3 desiredDir = target - transform.position;
        float desiredDist = desiredDir.magnitude;
        float speed = _isAwakening ? 2.1f : (_isBoss ? 2.65f : 3.65f);

        if (_windup > 0f) {
            // Brief telegraph before melee lunge.
            _windup -= dt;
            _velocity = Vector2.Lerp(_velocity, Vector2.zero, dt * 6f);
            if (_windup <= 0f) {
                PerformMeleeLunge(toHero, hero);
            }
        } else {
            Vector2 desiredVel = desiredDist > 0.35f ? (Vector2)(desiredDir / desiredDist) * speed : Vector2.zero;
            desiredVel.y += Sin(clock * 2.6f) * 0.55f;
            _velocity = Vector2.Lerp(_velocity, desiredVel, 1f - Exp(-4.2f * dt));

            _attackCooldown -= dt;
            if (_attackCooldown <= 0f && dist < 3.1f && !hero.cState.dead && !hero.cState.invulnerable) {
                _windup = _isAwakening ? 0.65f : (_isBoss ? 0.58f : 0.42f);
                _attackCooldown = _isAwakening ? 3.2f : (_isBoss ? 3.4f : 2.3f);
                NativeFx.PlaySfx(NativeFx.TryGetFocusChargeClip(), 0.28f, 0.88f);
            }

            // Regular field only: vanilla-style Shade Soul projectile at medium range.
            if (!_isBoss && !_isAwakening) {
                _orbCooldown -= dt;
                if (_orbCooldown <= 0f && dist is >= 4.2f and <= 13.5f && !hero.cState.dead) {
                    _orbCooldown = 4.6f;
                    FireVoidOrb(toHero.normalized);
                }
            }
        }

        transform.position += (Vector3)(_velocity * dt);
        float windupNorm = _windup > 0f ? Clamp01(1f - _windup / 0.65f) : 0f;
        _flare.DrawShade(transform.position, _shell.position, clock, windupNorm, _hitFlash,
            _remaining, _maxHits, _facing);
    }

    private void PerformMeleeLunge(Vector3 toHero, HeroController hero) {
        Vector2 dir = toHero.sqrMagnitude > 0.01f ? ((Vector2)toHero).normalized : new Vector2(_facing, 0f);
        _velocity = dir * (_isBoss ? 7.2f : 9.4f);
        NativeFx.PlaySfx(NativeFx.TryGetShadowDashClip(), 0.42f, 0.92f);

        if (toHero.magnitude < 2.15f && !hero.cState.dead && !hero.cState.invulnerable &&
            HybridCoopManager.Instance?.Downed?.IsDowned != true) {
            CollisionSide side = toHero.x >= 0f ? CollisionSide.left : CollisionSide.right;
            hero.TakeDamage(gameObject, side, 1, 1);
        }
    }

    private void FireVoidOrb(Vector3 dir) {
        if (!_refBody) return;
        NativeFx.PlaySfx(NativeFx.TryGetShadowDashClip(), 0.48f, 1.15f);
        var go = new GameObject("HybridCoop Shade Orb");
        go.transform.position = transform.position;
        var orb = go.AddComponent<ShadeVoidOrb>();
        orb.Launch(dir * 8.2f, _refBody);
    }

    public void Hit(HitInstance hit) {
        var coop = HybridCoopManager.Instance;
        int weight = RemoteDownedHitbox.GetReviveHitWeight(hit);
        if (_router == null || coop == null || coop.Downed.IsDowned ||
            !coop.Downed.IsPartnerDowned || !coop.Transport.IsConnected ||
            coop.Transport.PartnerPlayerId != _partnerId || weight <= 0) return;

        float now = Time.unscaledTime;
        if (now < _nextHitTime) return;
        _nextHitTime = now + HitCooldown;

        // Crisp knockback & hit flash away from the hero's nail slash.
        _hitFlash = 1f;
        _windup = 0f;
        var hero = HeroController.SilentInstance;
        if (hero) {
            Vector2 away = ((Vector2)(transform.position - hero.transform.position)).normalized;
            _velocity = away * 7.8f + Vector2.up * 1.4f;
        }

        var packet = new ReviveStatePacket {
            TargetPlayerId = _partnerId,
            EventType = ReviveEventType.ReviveHit,
            RemainingHits = (byte)weight,
            Episode = _episode,
            Scene = coop.Downed.PartnerDownScene
        };
        _router.SendReliable(HybridPacketId.ReviveState, packet.Serialize());
    }

    private void OnDestroy() => _flare?.Dispose();

    private sealed class ShadeVoidOrb : MonoBehaviour {
        private Vector3 _vel;
        private SoulFlare _flare;
        private float _born;

        internal void Launch(Vector3 velocity, Renderer refBody) {
            _vel = velocity;
            _born = Time.time;
            _flare = new SoulFlare(gameObject, refBody);
        }

        private void Update() {
            if (Time.time - _born > 2.6f) {
                Destroy(gameObject);
                return;
            }
            transform.position += _vel * Time.deltaTime;
            _flare.DrawVoidOrb(transform.position, Time.time);

            var hero = HeroController.SilentInstance;
            if (hero && !hero.cState.dead && !hero.cState.invulnerable &&
                ((Vector2)(hero.transform.position - transform.position)).sqrMagnitude < 0.72f) {
                CollisionSide side = _vel.x >= 0f ? CollisionSide.left : CollisionSide.right;
                hero.TakeDamage(gameObject, side, 1, 1);
                NativeFx.SpawnVoidBurst(transform.position, 0.55f, 0.6f);
                Destroy(gameObject);
            }
        }

        private void OnDestroy() => _flare?.Dispose();
    }
}
