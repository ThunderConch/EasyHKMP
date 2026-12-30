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
            // When the partner's escaped ReviveShade is active, the rescuer strikes the Shade rather than the empty shell.
            if (coop?.ReviveUI?.HasPartnerShade == true) return;
            int weight = GetReviveHitWeight(hit);
            if (!IsActiveDownedTarget || _router == null || coop == null || coop.Downed.IsDowned ||
                !coop.Downed.IsPartnerDowned || !coop.Transport.IsConnected ||
                coop.Transport.PartnerPlayerId != RemotePlayerId || weight <= 0) return;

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
                RemainingHits = (byte)weight,
                Episode = episode,
                Scene = coop.Downed.PartnerDownScene
            };
            _router.SendReliable(HybridPacketId.ReviveState, packet.Serialize());
        }

        // Normal nail slashes count as 1 hit; Nail Arts and Spells count as 2 hits for risk-reward rescues.
        internal static int GetReviveHitWeight(HitInstance hit)
        {
            var hero = HeroController.instance;
            if (hit.IsExtraDamage || !hit.Source || !hero) return 0;

            if (hit.AttackType == AttackTypes.Spell)
            {
                return hit.Source.transform.IsChildOf(hero.transform) ||
                    hit.Source.name.Contains("Fireball") || hit.Source.name.Contains("Quake") ||
                    hit.Source.name.Contains("Scream") ? 2 : 0;
            }

            if (hit.AttackType != AttackTypes.Nail) return 0;

            Transform attacks = hero.transform.Find("Attacks");
            if (!attacks || !hit.Source.transform.IsChildOf(attacks)) return 0;

            for (Transform part = hit.Source.transform; part != attacks; part = part.parent)
            {
                if (part.name is "Great Slash" or "Dash Slash" or "Cyclone Slash") return 2;
                if (part.TryGetComponent<NailSlash>(out _)) return 1;
            }
            return 0;
        }
    }
}
