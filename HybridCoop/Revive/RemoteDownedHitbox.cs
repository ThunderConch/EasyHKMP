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
        public void Hit(HitInstance hit) => TryHit(hit);

        private bool TryHit(HitInstance hit)
        {
            var coop = HybridCoopManager.Instance;
            if (_router == null || coop?.Downed == null || !coop.Transport.IsConnected ||
                coop.Transport.PartnerPlayerId != RemotePlayerId ||
                !ReviveEncounterRules.CanHitShell(IsActiveDownedTarget, coop.ReviveUI?.HasPartnerShade == true,
                    coop.Downed.IsPartnerDowned, coop.Downed.IsDowned)) return false;
            int damage = GetReviveHitDamage(hit, coop.Downed.IsPartnerAwakening);
            if (damage <= 0) return false;

            uint episode = coop.Downed.PartnerDownEpisode;
            if (_episode != episode)
            {
                _episode = episode;
                _nextHitTime = 0f;
            }

            float now = Time.unscaledTime;
            if (now < _nextHitTime) return false;
            _nextHitTime = now + HitCooldown;

            uint hitSeq = coop.Downed.RecordLocalRescueHit(episode, damage);
            var packet = new ReviveStatePacket
            {
                TargetPlayerId = RemotePlayerId,
                EventType = ReviveEventType.ReviveHit,
                RemainingHits = (ushort)Mathf.Clamp(damage, 1, ushort.MaxValue),
                Episode = episode,
                Scene = coop.Downed.PartnerDownScene,
                HasShadePos = true,
                ShadeX = transform.position.x,
                ShadeY = transform.position.y,
                HitSeq = hitSeq
            };
            _router.SendReliable(HybridPacketId.ReviveState, packet.Serialize());
            return true;
        }

        private void OnTriggerEnter2D(Collider2D other)
        {
            if (!IsActiveDownedTarget || !other) return;
            var fluke = other.GetComponent<SpellFluke>();
            if (!fluke || other.GetComponentInParent<Hkmp.Animation.RemoteNail>() != null) return;
            int flukeDmg = PlayerData.instance?.equippedCharm_19 == true ? 5 : 4;
            if (TryHit(new HitInstance
            {
                Source = other.gameObject,
                AttackType = AttackTypes.Spell,
                DamageDealt = flukeDmg,
                Multiplier = 1f
            })) other.gameObject.Recycle();
        }

        // Uses real Hollow Knight attack damage (nail upgrades, Strength, Nail Arts, Elegy Beam, Spells, Flukenest).
        // Strictly ignores RemoteNail copies so a partner's replicated attacks never count as local hits.
        // King's Pass first encounter stays a clean 1-hit awakening.
        internal static int GetReviveHitDamage(HitInstance hit, bool awakening)
        {
            var hero = HeroController.instance;
            if (hit.IsExtraDamage || !hit.Source || !hero) return 0;
            if (hit.Source.GetComponentInParent<Hkmp.Animation.RemoteNail>() != null) return 0;

            bool valid = false;
            if (hit.AttackType == AttackTypes.Spell)
            {
                valid = hit.Source.transform.IsChildOf(hero.transform) ||
                    hit.Source.GetComponentInParent<SpellFluke>() != null ||
                    hit.Source.name.Contains("Fireball") || hit.Source.name.Contains("Quake") ||
                    hit.Source.name.Contains("Scream") || hit.Source.name.Contains("Fluke");
            }
            else if (hit.AttackType == AttackTypes.NailBeam)
            {
                // Grubberfly's Elegy beam (already confirmed non-RemoteNail above).
                valid = true;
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
