using UnityEngine;
using EasyHKMP.HybridCoop.Core;

namespace EasyHKMP.HybridCoop.BossInstance
{
    /// <summary>
    /// [파트 3] 시각적 가독성 보정: 원격 아군 참격/주문 이펙트 불투명도 45% 보정 및 캐릭터 틴트.
    /// </summary>
    public static class VisualClarityPatcher
    {
        private const float RemoteEffectAlpha = 0.45f;

        /// <summary>Caps remote sprite and single-color particle opacity at 45% without brightening dimmer effects.</summary>
        public static void ApplyRemoteEffectAlpha(GameObject effectRoot)
        {
            if (effectRoot == null) return;

            foreach (var sr in effectRoot.GetComponentsInChildren<SpriteRenderer>(true))
            {
                Color c = sr.color;
                c.a = Mathf.Min(c.a, RemoteEffectAlpha);
                sr.color = c;
            }

            foreach (var sprite in effectRoot.GetComponentsInChildren<tk2dBaseSprite>(true))
            {
                Color color = sprite.color;
                color.a = Mathf.Min(color.a, RemoteEffectAlpha);
                sprite.color = color;
            }

            foreach (var ps in effectRoot.GetComponentsInChildren<ParticleSystem>(true))
            {
                var main = ps.main;
                var start = main.startColor;
                if (start.mode == ParticleSystemGradientMode.Color)
                {
                    Color color = start.color;
                    color.a = Mathf.Min(color.a, RemoteEffectAlpha);
                    main.startColor = color;
                }
            }
        }

        internal static void ApplyPartnerEffect(GameObject effect, GameObject player)
        {
            // Keep opponent combat VFX at 100% visibility during Trial of Rivals (prep & combat).
            var trial = HybridCoopManager.Instance?.TrialOfRivals;
            if (trial != null && (trial.IsPrepPhase || trial.IsMatchActive)) return;
            if (HybridCoopManager.Instance?.Transport is EasyHKMPTransportAdapter adapter && adapter.IsConnected &&
                adapter.ClientManager.GetPlayer(adapter.PartnerPlayerId)?.PlayerObject == player)
                ApplyRemoteEffectAlpha(effect);
        }

        /// <summary>Applies a neutral tint at 75% opacity for a field ghost and full opacity otherwise.</summary>
        public static void ApplyPartnerGhostStyle(GameObject partnerRoot, bool isFieldGhost)
        {
            if (partnerRoot == null) return;
            // Preserve 100% original cloak/skin RGB; use subtle 0.75 alpha only in non-shared field rooms.
            Color tint = new(1f, 1f, 1f, isFieldGhost ? 0.75f : 1.0f);
            if (partnerRoot.TryGetComponent<tk2dBaseSprite>(out var sprite)) sprite.color = tint;
            if (partnerRoot.TryGetComponent<SpriteRenderer>(out var renderer)) renderer.color = tint;
        }
    }
}
