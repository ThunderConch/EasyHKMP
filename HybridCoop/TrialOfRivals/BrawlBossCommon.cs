using System;
using System.Collections.Generic;
using EasyHKMP.HybridCoop.Core;
using EasyHKMP.HybridCoop.Revive;
using Hkmp;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EasyHKMP.HybridCoop.TrialOfRivals;

// Shared visual preload, hurtbox, strike-zone, audio extraction, and arena-clamp helpers
// used across Hornet, False Knight, and Grimm playable bosses.
internal static class BrawlBossCommon {
    internal const int TerrainMask = 1 << 8;
    internal const int EnemiesLayer = 11;

    internal static bool TryAttachPreloadVisual(
        string preloadScene,
        string preloadPath,
        Transform host,
        Renderer refBody,
        Vector3 localOffset,
        out GameObject visualRoot,
        out GameObject overlayGo,
        out tk2dSprite bossSprite,
        out tk2dSpriteAnimator bossAnim,
        out SoulFlare overlayFlare) {
        visualRoot = new GameObject("TrialOfRivals BossVisual");
        visualRoot.transform.SetParent(host, false);
        visualRoot.transform.localPosition = localOffset;
        bossSprite = null;
        bossAnim = null;
        overlayGo = null;
        overlayFlare = null;

        GameObject prefab = null;
        if (HkmpMod.PreloadedObjects != null &&
            HkmpMod.PreloadedObjects.TryGetValue(preloadScene, out var sceneDict)) {
            sceneDict?.TryGetValue(preloadPath, out prefab);
        }

        if (prefab) {
            var srcSprite = prefab.GetComponent<tk2dSprite>() ?? prefab.GetComponentInChildren<tk2dSprite>(true);
            if (srcSprite && srcSprite.Collection) {
                bossSprite = tk2dSprite.AddComponent(visualRoot, srcSprite.Collection, srcSprite.spriteId);
                NativeFx.DisableSpriteColliders(bossSprite);
                if (bossSprite.TryGetComponent<Renderer>(out var rend) && refBody) {
                    rend.sortingLayerID = refBody.sortingLayerID;
                    rend.sortingOrder = refBody.sortingOrder + 5;
                }
            }
            var srcAnim = prefab.GetComponent<tk2dSpriteAnimator>() ?? prefab.GetComponentInChildren<tk2dSpriteAnimator>(true);
            if (srcAnim && srcAnim.Library) {
                bossAnim = visualRoot.AddComponent<tk2dSpriteAnimator>();
                bossAnim.Library = srcAnim.Library;
                bossAnim.DefaultClipId = srcAnim.DefaultClipId;
            }
        }

        // Dedicated child GameObject so SoulFlare never collides with tk2dSprite's MeshRenderer on visualRoot.
        if (refBody) {
            overlayGo = new GameObject("Boss Overlay Flare");
            overlayGo.transform.SetParent(visualRoot.transform, false);
            overlayGo.transform.localPosition = Vector3.zero;
            overlayFlare = new SoulFlare(overlayGo, refBody);
        }

        return bossSprite != null;
    }

    internal static GameObject CreateBossHurtbox(
        Transform host,
        Vector2 size,
        Vector2 offset,
        float hitPitch,
        Func<bool> isInvulnerable,
        Action<int, uint, bool, float> onHit) {
        var go = new GameObject("TrialOfRivals BossHurtbox");
        go.transform.SetParent(host, false);
        go.transform.localPosition = Vector3.zero;
        go.layer = EnemiesLayer;
        var col = go.AddComponent<BoxCollider2D>();
        col.isTrigger = true;
        col.size = size;
        col.offset = offset;
        var responder = go.AddComponent<SharedBossHurtboxResponder>();
        responder.HitPitch = hitPitch;
        responder.IsInvulnerable = isInvulnerable;
        responder.OnHit = onHit;
        return go;
    }

    internal static bool IsBossLocalInputBlocked() {
        var gm = GameManager.UnsafeInstance;
        return !gm || gm.isPaused || gm.gameState != GlobalEnums.GameState.PLAYING ||
            Hkmp.Ui.Chat.ChatBox.IsInventoryOpen() || Hkmp.Ui.UiManager.InternalChatBox?.IsOpen == true;
    }

    internal static bool IsNearFloor(Vector2 pos, float maxDist = 1.65f) {
        var hit = Physics2D.Raycast(pos + Vector2.up * 0.15f, Vector2.down, maxDist + 0.15f, TerrainMask);
        return hit.collider != null;
    }

    internal static void UpdateExpiryBlink(tk2dSprite sprite, float remainingSeconds) {
        if (!sprite) return;
        float alpha = 1f;
        if (remainingSeconds <= 3.5f && remainingSeconds > 0f) {
            float freq = remainingSeconds <= 1.5f ? 11f : 4.2f;
            alpha = 0.68f + 0.32f * Sin(Time.unscaledTime * freq * PI * 2f);
        }
        var c = sprite.color;
        c.r = 1f;
        c.g = 1f;
        c.b = 1f;
        c.a = alpha;
        sprite.color = c;
    }

    internal static AudioClip FindPrefabSfxClip(string preloadScene, string preloadPath, params string[] keywords) {
        try {
            if (HkmpMod.PreloadedObjects == null ||
                !HkmpMod.PreloadedObjects.TryGetValue(preloadScene, out var sceneDict) ||
                sceneDict == null || !sceneDict.TryGetValue(preloadPath, out var prefab) || !prefab) {
                return null;
            }
            bool Matches(string name) {
                if (string.IsNullOrEmpty(name)) return false;
                for (int i = 0; i < keywords.Length; i++) {
                    if (name.IndexOf(keywords[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
                }
                return false;
            }
            foreach (var src in prefab.GetComponentsInChildren<AudioSource>(true)) {
                if (src && src.clip && !src.loop && Matches(src.clip.name)) return src.clip;
            }
            foreach (var fsm in prefab.GetComponentsInChildren<PlayMakerFSM>(true)) {
                if (!fsm || fsm.FsmStates == null) continue;
                foreach (var st in fsm.FsmStates) {
                    if (st?.Actions == null) continue;
                    foreach (var act in st.Actions) {
                        if (act is HutongGames.PlayMaker.Actions.AudioPlayerOneShotSingle one &&
                            one.audioClip?.Value is AudioClip c1 && Matches(c1.name)) return c1;
                        if (act is HutongGames.PlayMaker.Actions.AudioPlaySimple simple &&
                            simple.oneShotClip?.Value is AudioClip c2 && Matches(c2.name)) return c2;
                    }
                }
            }
        } catch {
            // Optional preload clip extraction.
        }
        return null;
    }

    internal static void ShakeCamera(string eventName) {
        try {
            GameCameras.instance?.cameraShakeFSM?.SendEvent(eventName);
        } catch {
        }
    }

    internal static float SampleFloorY(float x, float fallbackY) {
        // Use a modest +0.8f start offset so high jumps (False Knight leap / Grimm double jump) never
        // start inside or above the Colosseum pit ceiling collider, with 22u downward reach to the pit floor.
        var hit = Physics2D.Raycast(new Vector2(x, fallbackY + 0.8f), Vector2.down, 22f, TerrainMask);
        return hit.collider ? hit.point.y : fallbackY;
    }

    internal static Vector2 ClampHorizontalTeleport(Vector2 origin, float deltaX, float margin = 0.85f) {
        float dist = Abs(deltaX);
        if (dist < 0.05f) return origin;
        Vector2 dir = deltaX >= 0f ? Vector2.right : Vector2.left;
        // Thin vertical slice (halfW = 0.10u < Knight's ~0.23u half-width) so standing flush against a wall
        // never self-overlaps the back wall when casting away, while preserving exact front margin clearance.
        const float halfW = 0.10f;
        float clearance = Max(0f, margin - halfW);
        var hit = Physics2D.BoxCast(origin, new Vector2(halfW * 2f, 1.10f), 0f, dir, dist + clearance, TerrainMask);
        float allowed = hit.collider ? Max(0f, hit.distance - clearance) : dist;
        return new Vector2(origin.x + dir.x * allowed, origin.y);
    }

    internal static float ClampArenaX(Vector2 referencePos, float targetX, float margin = 1.0f) {
        float delta = targetX - referencePos.x;
        return ClampHorizontalTeleport(referencePos, delta, margin).x;
    }

    internal static Transform FindRemotePartnerTransform() {
        var transport = HybridCoopManager.Instance?.Transport as EasyHKMPTransportAdapter;
        if (transport == null || !transport.IsConnected) return null;
        var player = transport.ClientManager.GetPlayer(transport.PartnerPlayerId);
        return player?.PlayerObject ? player.PlayerObject.transform : null;
    }

    internal static Vector2 GetVelocity(Rigidbody2D body) {
#if GAME_12620
        return body.linearVelocity;
#else
        return body.velocity;
#endif
    }

    internal static void SetVelocity(Rigidbody2D body, Vector2 vel) {
#if GAME_12620
        body.linearVelocity = vel;
#else
        body.velocity = vel;
#endif
    }

    // Keep one previous hero sample per projectile. Delayed shots sample during
    // their telegraph too, so the first active frame never sweeps the entire delay.
    internal struct ProjectileMotion {
        private Vector2? _hero;
        private float _time;

        internal void Sample() {
            var hero = HeroController.SilentInstance;
            _hero = hero ? (Vector2)hero.transform.position : (Vector2?)null;
            _time = Time.time;
        }

        internal bool Crosses(Vector2 from, Vector2 to, float limit, float radius, float activeAt, bool wave = false) {
            Vector2? previous = _hero;
            float previousTime = _time;
            Sample();
            if (!_hero.HasValue) return false;
            float fraction = TrialProjectileSweep.StartFraction(previousTime, _time, activeAt);
            Vector2 start = Vector2.Lerp(previous ?? _hero.Value, _hero.Value, fraction) - from;
            Vector2 end = _hero.Value - to;
            return wave
                ? TrialProjectileSweep.Wave(start.x, start.y, end.x, end.y, limit)
                : TrialProjectileSweep.Circle(start.x, start.y, end.x, end.y, radius, limit);
        }
    }

    internal sealed class SharedBossHurtboxResponder : MonoBehaviour, IHitResponder {
        private const float NailHitCooldown = 0.20f;
        private const float SpellTickCooldown = 0.04f;
        internal float HitPitch = 1.0f;
        internal Func<bool> IsInvulnerable;
        internal Action<int, uint, bool, float> OnHit;
        private readonly TrialCastBurstTracker _burstTracker = new();
        private float _nextNailHitAt;
        private float _nextSpellHitAt;

        public void Hit(HitInstance hit) {
            if (IsInvulnerable != null && IsInvulnerable()) return;
            bool isSpell = hit.AttackType == AttackTypes.Spell;
            float now = Time.unscaledTime;
            if (isSpell ? now < _nextSpellHitAt : now < _nextNailHitAt) return;

            int dmg = RemoteDownedHitbox.GetReviveHitDamage(hit, awakening: false);
            if (dmg <= 0) return;

            if (isSpell) _nextSpellHitAt = now + SpellTickCooldown;
            else _nextNailHitAt = now + NailHitCooldown;

            uint burstId = _burstTracker.StampHit(isSpell, now);
            // TC-10: Do NOT play local hit confirmation SFX before Boss owner approves via BossArmorSync.
            OnHit?.Invoke(dmg, burstId, isSpell, now);
        }
    }

    internal sealed class SharedRemoteStrikeZone : MonoBehaviour {
        private static readonly List<SharedRemoteStrikeZone> Active = new();
        private Transform _followTarget;
        private Vector2 _localOffset;
        private Vector2 _size;
        private float _activeAt;
        private float _endAt;
        private TrialStrikeSweep _sweep;
        private bool _hitOnce;
        private BossAttackSlot _slot;
        private uint _actionId;
        private Action<Vector2> _onHitHero;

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
                if (!match) continue;
                // Destroy is deferred until the end of the frame. Stop Update immediately.
                z.enabled = false;
                UnityEngine.Object.Destroy(z.gameObject);
            }
        }

        internal static void Spawn(Transform followTarget, Vector2 worldOrLocalPos, Vector2 size,
            float duration, float windupDelay, Action<Vector2> onHitHero, BossAttackSlot slot = 0, uint actionId = 0) {
            var go = new GameObject("TrialOfRivals SharedBossStrikeZone");
            go.transform.position = followTarget
                ? followTarget.position + new Vector3(worldOrLocalPos.x, worldOrLocalPos.y, 0f)
                : new Vector3(worldOrLocalPos.x, worldOrLocalPos.y, 0f);
            var zone = go.AddComponent<SharedRemoteStrikeZone>();
            Active.Add(zone);
            zone._followTarget = followTarget;
            zone._localOffset = worldOrLocalPos;
            zone._size = size;
            zone._activeAt = Time.time + Max(0f, windupDelay);
            zone._endAt = Time.time + duration;
            zone._slot = slot;
            zone._actionId = actionId;
            zone._onHitHero = onHitHero;
            zone.SampleHit();
        }

        private void Update() {
            if (_followTarget) {
                transform.position = _followTarget.position + new Vector3(_localOffset.x, _localOffset.y, 0f);
            }
            SampleHit();
            if (Time.time >= _endAt) Destroy(gameObject);
        }

        private void SampleHit() {
            if (_hitOnce) return;
            var hero = HeroController.SilentInstance;
            if (!hero) return;
            Vector2 delta = (Vector2)hero.transform.position - (Vector2)transform.position;
            if (_sweep.Step(Time.time, delta.x, delta.y, _activeAt, _endAt, _size.x * 0.5f, _size.y * 0.5f)) {
                _hitOnce = true;
                _onHitHero?.Invoke(transform.position);
            }
        }

        private void OnDestroy() => Active.Remove(this);
    }
}
