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
    private const float DeathMotionDelay = 0.8f;
    private const float EmergeDuration = 0.45f;

    private ushort _partnerId;
    private HybridPacketRouter _router;
    private Transform _shell;
    private Renderer _refBody;
    private Transform _visual;
    private Vector3 _baseVisualScale = Vector3.one;
    private SoulFlare _flare;
    private BoxCollider2D _collider;
    private bool _isAwakening;
    private bool _isBoss;
    private int _downCount;
    private int _remaining;
    private int _maxHits;
    private uint _episode;
    private float _emergeDelay;
    private float _emergeElapsed;
    private bool _emergeStarted;
    private float _nextHitTime;
    private float _hitFlash;
    private Vector2 _velocity;
    private float _facing = 1f;
    private float _attackCooldown;
    private float _windup;
    private float _orbCooldown;

    internal Vector3 CurrentPosition => transform.position;

    private bool CanAttack {
        get {
            var downed = HybridCoopManager.Instance?.Downed;
            return isActiveAndEnabled && downed != null && ReviveEncounterRules.CanAttack(
                _episode, downed.PartnerDownEpisode, downed.IsPartnerDowned, downed.IsDowned,
                downed.HasRegularBossVictory);
        }
    }

    internal static ReviveShade Spawn(ushort partnerId, HybridPacketRouter router, Transform shell,
        Renderer refBody, bool awakening, bool isBoss, int downCount, int remaining, int maxHits, uint episode) {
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
        shade._downCount = Max(0, downCount);
        shade._remaining = remaining;
        shade._maxHits = maxHits;
        shade._episode = episode;
        shade._attackCooldown = awakening ? 1.8f : (isBoss ? (downCount >= 4 ? 1.7f : downCount == 3 ? 2.0f : 2.4f) : 1.5f);
        shade._orbCooldown = isBoss ? (downCount >= 4 ? 2.6f : 3.6f) : 3.2f;

        shade._collider = go.AddComponent<BoxCollider2D>();
        shade._collider.isTrigger = true;
        shade._collider.size = new Vector2(1.25f, 1.45f);
        shade._flare = new SoulFlare(go, refBody);
        shade._visual = NativeFx.AttachVanillaShadeVisual(go.transform, refBody);
        if (shade._visual) shade._baseVisualScale = shade._visual.localScale;

        if (awakening) {
            shade._emergeDelay = 0f;
            shade._emergeElapsed = EmergeDuration;
            shade._emergeStarted = true;
            NativeFx.SpawnVoidBurst(go.transform.position, 0.7f, 0.8f);
        } else {
            // Wait ~0.8s for the death shatter & shell drop before rising out of the fallen shell.
            shade._emergeDelay = DeathMotionDelay;
            shade._emergeElapsed = 0f;
            shade._emergeStarted = false;
            shade._collider.enabled = false;
            if (shade._visual) shade._visual.gameObject.SetActive(false);
        }
        return shade;
    }

    internal void UpdateProgress(int remaining, int maxHits) {
        _remaining = remaining;
        _maxHits = maxHits;
    }

    internal void DefeatAndReturnSoul() {
        SoulReturn.Launch(transform.position, _shell, _refBody);
        Retire();
    }

    internal void Retire() {
        // Destroy runs at end of frame. Stop damage and collision responses right now.
        enabled = false;
        if (_collider) _collider.enabled = false;
        ShadeVoidOrb.ClearAll();
        Destroy(gameObject);
    }

    private void Update() {
        var hero = HeroController.SilentInstance;
        if (!hero || !_shell || !CanAttack) {
            Retire();
            return;
        }

        float dt = Time.deltaTime;
        float clock = Time.time;
        _hitFlash = Max(0f, _hitFlash - dt * 3.8f);

        // Stage 1 (~0.8s): wait while the cracked mask shatters and bounces onto safe ground.
        if (_emergeDelay > 0f) {
            _emergeDelay -= dt;
            transform.position = _shell.position + Vector3.up * 0.2f;
            return;
        }

        // Stage 2 (~0.45s): smoothly rise out of the fallen shell before engaging.
        if (!_emergeStarted) {
            _emergeStarted = true;
            if (_visual) _visual.gameObject.SetActive(true);
            NativeFx.SpawnVoidBurst(_shell.position + Vector3.up * 0.25f, 0.78f, 0.85f);
            NativeFx.PlayChargeCue(NativeFx.TryGetFocusChargeClip(), 0.36f, 0.92f);
        }

        if (_emergeElapsed < EmergeDuration) {
            _emergeElapsed = Min(EmergeDuration, _emergeElapsed + dt);
            float e = SmoothStep(0f, 1f, _emergeElapsed / EmergeDuration);
            transform.position = _shell.position + Vector3.up * Lerp(0.18f, 1.18f, e);
            if (_visual) {
                float sx = -Sign(_facing) * Abs(_baseVisualScale.x);
                _visual.localScale = new Vector3(sx, _baseVisualScale.y, _baseVisualScale.z) * Lerp(0.35f, 1f, e);
            }
            if (_emergeElapsed >= EmergeDuration && _collider) _collider.enabled = true;
            _flare.DrawShade(Vector3.zero, transform.InverseTransformPoint(_shell.position), clock, 0f, (1f - e) * 0.55f,
                _remaining, _maxHits, _facing, _isBoss && _downCount >= 4, _visual != null);
            return;
        }

        Vector3 heroPos = hero.transform.position + Vector3.up * 0.2f;
        Vector3 toHero = heroPos - transform.position;
        float dist = toHero.magnitude;
        if (Abs(toHero.x) > 0.1f) _facing = Sign(toHero.x);

        // Gently orbit/chase the living partner; stay tethered near the shell during Tutorial_01.
        float maxRange = _isAwakening ? 7.5f : 26f;
        Vector3 target = dist < maxRange ? heroPos + Vector3.up * 0.55f : _shell.position + Vector3.up * 1.15f;
        Vector3 desiredDir = target - transform.position;
        float desiredDist = desiredDir.magnitude;

        // Boss Shade escalation by downCount (all attacks stay 1 mask damage):
        //   1-2: gentle melee only (2.6 speed / 2.4s melee cd)
        //   3:   unlocks Void orbs (3.3 speed / 2.0s melee cd / 3.6s orb cd)
        //   4+:  enraged Void Shade (3.8 speed / 1.7s melee cd / 2.6s orb cd + deeper aura & eyes)
        bool enraged = _isBoss && _downCount >= 4;
        bool allowOrbs = !_isAwakening && (!_isBoss || _downCount >= 3);
        float speed = _isAwakening ? 2.1f
            : _isBoss ? (_downCount >= 4 ? 3.8f : _downCount == 3 ? 3.3f : 2.6f)
            : 3.65f;
        float meleeCd = _isAwakening ? 3.2f
            : _isBoss ? (_downCount >= 4 ? 1.7f : _downCount == 3 ? 2.0f : 2.4f)
            : 2.3f;
        float orbCd = _isBoss ? (_downCount >= 4 ? 2.6f : 3.6f) : 4.2f;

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
                _windup = _isAwakening ? 0.65f : (_isBoss ? (enraged ? 0.44f : 0.56f) : 0.42f);
                _attackCooldown = meleeCd;
                NativeFx.PlayChargeCue(NativeFx.TryGetFocusChargeClip(), 0.28f, enraged ? 0.78f : 0.88f);
            }

            if (allowOrbs) {
                _orbCooldown -= dt;
                if (_orbCooldown <= 0f && dist is >= 4.2f and <= 13.5f && !hero.cState.dead) {
                    _orbCooldown = orbCd;
                    FireVoidOrb(toHero.normalized);
                }
            }
        }

        transform.position += (Vector3)(_velocity * dt);
        if (_visual) {
            float sx = -Sign(_facing) * Abs(_baseVisualScale.x);
            _visual.localScale = new Vector3(sx, _baseVisualScale.y, _baseVisualScale.z);
        }
        float windupNorm = _windup > 0f ? Clamp01(1f - _windup / 0.65f) : 0f;
        _flare.DrawShade(Vector3.zero, transform.InverseTransformPoint(_shell.position), clock, windupNorm, _hitFlash,
            _remaining, _maxHits, _facing, enraged, _visual != null);
    }

    private void PerformMeleeLunge(Vector3 toHero, HeroController hero) {
        Vector2 dir = toHero.sqrMagnitude > 0.01f ? ((Vector2)toHero).normalized : new Vector2(_facing, 0f);
        _velocity = dir * (_isBoss ? 7.2f : 9.4f);
        NativeFx.PlaySfx(NativeFx.TryGetShadowDashClip(), 0.42f, 0.92f);

        if (toHero.magnitude < 2.15f && !hero.cState.dead && !hero.cState.invulnerable &&
            HybridCoopManager.Instance?.Downed?.IsDowned != true) {
            CollisionSide side = toHero.x >= 0f ? CollisionSide.left : CollisionSide.right;
            DealOneMaskIgnoringGodhomeLevel(hero, gameObject, side);
        }
    }

    internal static void DealOneMaskIgnoringGodhomeLevel(HeroController hero, GameObject source, CollisionSide side) {
        var bsc = BossSceneController.Instance;
        if (bsc != null && bsc.BossLevel >= 1) {
            int saved = bsc.BossLevel;
            bsc.BossLevel = 0;
            try { hero.TakeDamage(source, side, 1, 1); }
            finally { bsc.BossLevel = saved; }
        } else {
            hero.TakeDamage(source, side, 1, 1);
        }
    }

    private void FireVoidOrb(Vector3 dir) {
        if (!_refBody) return;
        NativeFx.PlaySfx(NativeFx.TryGetShadowDashClip(), 0.48f, 1.15f);
        var go = new GameObject("HybridCoop Shade Orb");
        go.transform.position = transform.position;
        var orb = go.AddComponent<ShadeVoidOrb>();
        orb.Launch(this, dir * 8.2f, _refBody);
    }

    public void Hit(HitInstance hit) => TryHit(hit);

    private bool TryHit(HitInstance hit) {
        if (!CanAttack) return false;
        var coop = HybridCoopManager.Instance;
        int damage = RemoteDownedHitbox.GetReviveHitDamage(hit, _isAwakening);
        if (_router == null || coop == null || coop.Downed.IsDowned ||
            !coop.Downed.IsPartnerDowned || !coop.Transport.IsConnected ||
            coop.Transport.PartnerPlayerId != _partnerId ||
            !ReviveEncounterRules.TryReserveHit(damage, Time.unscaledTime, HitCooldown, ref _nextHitTime)) return false;

        // Crisp knockback & hit flash away from the hero's nail slash.
        _hitFlash = 1f;
        _windup = 0f;
        var hero = HeroController.SilentInstance;
        if (hero) {
            Vector2 away = ((Vector2)(transform.position - hero.transform.position)).normalized;
            _velocity = away * 7.8f + Vector2.up * 1.4f;
        }

        uint hitSeq = coop.Downed.RecordLocalRescueHit(_episode, damage);
        var packet = new ReviveStatePacket {
            TargetPlayerId = _partnerId,
            EventType = ReviveEventType.ReviveHit,
            RemainingHits = (ushort)Clamp(damage, 1, ushort.MaxValue),
            Episode = _episode,
            Scene = coop.Downed.PartnerDownScene,
            HasShadePos = true,
            ShadeX = transform.position.x,
            ShadeY = transform.position.y,
            HitSeq = hitSeq
        };
        _router.SendReliable(HybridPacketId.ReviveState, packet.Serialize());
        return true;
    }

    private void OnTriggerEnter2D(Collider2D other) {
        if (!other || !CanAttack) return;
        var fluke = other.GetComponent<SpellFluke>();
        if (!fluke || other.GetComponentInParent<Hkmp.Animation.RemoteNail>() != null) return;
        int flukeDmg = PlayerData.instance?.equippedCharm_19 == true ? 5 : 4;
        if (TryHit(new HitInstance {
            Source = other.gameObject,
            AttackType = AttackTypes.Spell,
            DamageDealt = flukeDmg,
            Multiplier = 1f
        })) other.gameObject.Recycle();
    }

    private void OnDestroy() {
        ShadeVoidOrb.ClearAll();
        _flare?.Dispose();
    }

    private sealed class ShadeVoidOrb : MonoBehaviour {
        private static readonly System.Collections.Generic.List<ShadeVoidOrb> Active = new();
        private ReviveShade _owner;
        private Vector3 _vel;
        private SoulFlare _flare;
        private float _born;

        internal static void ClearAll() {
            for (int i = Active.Count - 1; i >= 0; i--) {
                if (!Active[i]) continue;
                Active[i].enabled = false;
                Destroy(Active[i].gameObject);
            }
            Active.Clear();
        }

        internal void Launch(ReviveShade owner, Vector3 velocity, Renderer refBody) {
            _owner = owner;
            _vel = velocity;
            _born = Time.time;
            _flare = new SoulFlare(gameObject, refBody);
            Active.Add(this);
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
                DealOneMaskIgnoringGodhomeLevel(hero, gameObject, side);
                NativeFx.SpawnVoidBurst(transform.position, 0.55f, 0.6f);
                Destroy(gameObject);
            }
        }

        private void OnDestroy() {
            Active.Remove(this);
            _flare?.Dispose();
        }
    }
}
