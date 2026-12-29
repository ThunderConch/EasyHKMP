using UnityEngine;
using EasyHKMP.HybridCoop.Core;

namespace EasyHKMP.HybridCoop.Revive
{
    [RequireComponent(typeof(BoxCollider2D))]
    public class RemoteDownedHitbox : MonoBehaviour, IHitResponder
    {
        private const float HitCooldown = 0.2f;
        private const int EnemiesLayer = 11;

        public ushort RemotePlayerId { get; private set; }
        public bool IsActiveDownedTarget { get; private set; }

        private HybridPacketRouter _router;
        private BoxCollider2D _collider;
        private float _nextHitTime;
        private uint _episode;

        public void Setup(ushort remotePlayerId, HybridPacketRouter router)
        {
            RemotePlayerId = remotePlayerId;
            _router = router;
            gameObject.layer = EnemiesLayer;
            _collider = GetComponent<BoxCollider2D>();
            _collider.isTrigger = true;
            _collider.size = new Vector2(1.2f, 1.5f);
            _collider.enabled = false;
            IsActiveDownedTarget = false;
        }

        public void SetDownedState(bool downed)
        {
            bool enable = downed && _collider && !TryGetComponent<DamageHero>(out _);
            if (enable == IsActiveDownedTarget) return;
            IsActiveDownedTarget = enable;
            if (_collider) _collider.enabled = enable;
            _nextHitTime = 0f;
        }

        public void Hit(HitInstance hit)
        {
            var coop = HybridCoopManager.Instance;
            if (!IsActiveDownedTarget || _router == null || coop == null || coop.Downed.IsDowned ||
                !coop.Downed.IsPartnerDowned || !coop.Transport.IsConnected ||
                coop.Transport.PartnerPlayerId != RemotePlayerId || !IsLocalMelee(hit)) return;

            uint episode = coop.Downed.PartnerDownEpisode;
            if (_episode != episode)
            {
                _episode = episode;
                _nextHitTime = 0f;
            }

            float now = Time.unscaledTime;
            if (now < _nextHitTime) return;
            _nextHitTime = now + HitCooldown;

            var packet = new ReviveStatePacket
            {
                TargetPlayerId = RemotePlayerId,
                EventType = ReviveEventType.ReviveHit,
                Episode = episode,
                Scene = coop.Downed.PartnerDownScene
            };
            _router.SendReliable(HybridPacketId.ReviveState, packet.Serialize());
        }

        private static bool IsLocalMelee(HitInstance hit)
        {
            var hero = HeroController.instance;
            if (hit.AttackType != AttackTypes.Nail || hit.IsExtraDamage || !hit.Source || !hero) return false;

            Transform attacks = hero.transform.Find("Attacks");
            if (!attacks || !hit.Source.transform.IsChildOf(attacks)) return false;

            // Nail arts can deal damage from a nested collider. A beam or a minion has no melee ancestor here.
            for (Transform part = hit.Source.transform; part != attacks; part = part.parent)
            {
                if (part.TryGetComponent<NailSlash>(out _) || part.name is "Great Slash" or "Dash Slash" or "Cyclone Slash")
                    return true;
            }
            return false;
        }
    }
}
