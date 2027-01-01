using UnityEngine;
using EasyHKMP.HybridCoop.Core;

namespace EasyHKMP.HybridCoop.Revive
{
    /// <summary>Forwards eligible hits on a downed partner's shell while their Shade is absent.</summary>
    [RequireComponent(typeof(BoxCollider2D))]
    public class RemoteDownedHitbox : MonoBehaviour, IHitResponder
    {
        private const float HitCooldown = 0.2f;
        private const int EnemiesLayer = 11;

        /// <summary>Network ID of the partner represented by this shell.</summary>
        public ushort RemotePlayerId { get; private set; }
        /// <summary>Whether the shell's rescue trigger is enabled.</summary>
        public bool IsActiveDownedTarget { get; private set; }

        private HybridPacketRouter _router;
        private BoxCollider2D _collider;
        private float _nextHitTime;
        private uint _episode;

        /// <summary>Binds the partner and packet router and prepares an initially disabled trigger.</summary>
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

        /// <summary>Toggles the rescue trigger unless the object can damage the hero.</summary>
        public void SetDownedState(bool downed)
        {
            bool enable = downed && _collider && !TryGetComponent<DamageHero>(out _);
            if (enable == IsActiveDownedTarget) return;
            IsActiveDownedTarget = enable;
            if (_collider) _collider.enabled = enable;
            _nextHitTime = 0f;
        }

        /// <summary>Forwards rescue damage for a valid strike subject to the episode's hit cooldown.</summary>
        public void Hit(HitInstance hit)
        {
            var coop = HybridCoopManager.Instance;
            // When the partner's escaped ReviveShade is active, the rescuer strikes the Shade rather than the empty shell.
            if (coop?.ReviveUI?.HasPartnerShade == true) return;
            int damage = GetReviveHitDamage(hit, coop?.Downed?.IsPartnerAwakening == true);
            if (!IsActiveDownedTarget || _router == null || coop == null || coop.Downed.IsDowned ||
                !coop.Downed.IsPartnerDowned || !coop.Transport.IsConnected ||
                coop.Transport.PartnerPlayerId != RemotePlayerId || damage <= 0) return;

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
                RemainingHits = (ushort)Mathf.Clamp(damage, 1, ushort.MaxValue),
                Episode = episode,
                Scene = coop.Downed.PartnerDownScene,
                HasShadePos = true,
                ShadeX = transform.position.x,
                ShadeY = transform.position.y
            };
            _router.SendReliable(HybridPacketId.ReviveState, packet.Serialize());
        }

        // Uses real Hollow Knight attack damage (nail upgrades, Strength, Nail Arts, Spells, Shaman Stone).
        // King's Pass first encounter stays a clean 1-hit awakening.
        internal static int GetReviveHitDamage(HitInstance hit, bool awakening)
        {
            var hero = HeroController.instance;
            if (hit.IsExtraDamage || !hit.Source || !hero) return 0;

            bool valid = false;
            if (hit.AttackType == AttackTypes.Spell)
            {
                valid = hit.Source.transform.IsChildOf(hero.transform) ||
                    hit.Source.name.Contains("Fireball") || hit.Source.name.Contains("Quake") ||
                    hit.Source.name.Contains("Scream");
            }
            else if (hit.AttackType == AttackTypes.Nail)
            {
                Transform attacks = hero.transform.Find("Attacks");
                if (attacks && hit.Source.transform.IsChildOf(attacks))
                {
                    for (Transform part = hit.Source.transform; part != attacks; part = part.parent)
                    {
                        if (part.TryGetComponent<NailSlash>(out _) ||
                            part.name is "Great Slash" or "Dash Slash" or "Cyclone Slash")
                        {
                            valid = true;
                            break;
                        }
                    }
                }
            }

            if (!valid) return 0;
            if (awakening) return 1;
            float mult = hit.Multiplier > 0f ? hit.Multiplier : 1f;
            return Mathf.Max(1, Mathf.RoundToInt(hit.DamageDealt * mult));
        }
    }
}
