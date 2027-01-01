using System;
using EasyHKMP.HybridCoop.Core;
using EasyHKMP.HybridCoop.Revive;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EasyHKMP.HybridCoop.TrialOfRivals;

// Collector-style Boss Soul Glass Jar that drops from the arena ceiling with a 0.12s glass
// micro-bounce ("clink... tap!"), cracks across 3 visual stages, and triggers a host-authoritative
// 4-hit last-hit race.
internal sealed class BossSoulJar : MonoBehaviour, IHitResponder {
    private const int EnemiesLayer = 11;
    private const float DropHeight = 10.5f;
    private const float DropDuration = 0.55f;
    private const float BounceDuration = 0.12f;
    private const float BounceHeight = 0.24f;

    private int _jarId;
    private SoulFlare _flare;
    private Action<int> _onLocalHit;
    private Vector3 _groundPos;
    private float _spawnTime;
    private bool _landed;
    private bool _bounced;
    private int _hitsRemaining = TrialJarState.MaxHits;
    private float _hitFlash;
    private float _wobble;
    private float _nextLocalHitAt;
    private float _brokenAt = -1f;
    private Transform _recipient;
    private SpriteRenderer _glass;
    private ParticleSystem _trail;
    private Transform _soul;
    private BrawlBossKind _bossKind = BrawlBossKind.Hornet;

    internal int JarId => _jarId;

    internal static BossSoulJar Spawn(int jarId, Vector3 groundPos, Renderer refBody,
        BrawlBossKind bossKind, Action<int> onLocalHit) {
        if (!refBody) return null;
        var go = new GameObject("TrialOfRivals BossSoulJar");
        go.transform.position = groundPos + Vector3.up * DropHeight;
        go.layer = EnemiesLayer;

        var jar = go.AddComponent<BossSoulJar>();
        jar._jarId = jarId;
        jar._groundPos = groundPos;
        jar._spawnTime = Time.unscaledTime;
        jar._bossKind = bossKind;
        jar._onLocalHit = onLocalHit;

        var col = go.AddComponent<BoxCollider2D>();
        col.isTrigger = true;
        col.offset = new Vector2(0, 1.22f);
        col.size = new Vector2(2.08f, 2.44f);
        jar._flare = new SoulFlare(go, refBody);
        // Layer order: Bound soul (+2) < Collector glass (+3) < SoulFlare _ink cracks (+4) < _light rays (+6)
        jar._glass = CollectorGlass.Make(go.GetComponent<MeshRenderer>(), 0.67f, orderOffset: -3);
        if (jar._glass) {
            jar._glass.transform.localPosition = Vector3.up * 1.04f;
            jar._trail = CollectorGlass.Emit(CollectorGlass.Source.dustTrail, jar._glass.transform.position);
            if (jar._trail) jar._trail.transform.SetParent(go.transform, true);
            var entry = BrawlBossRegistry.Get(bossKind);
            var assets = Hkmp.HkmpMod.PreloadedObjects;
            if (entry != null && assets != null && assets.TryGetValue(entry.PreloadScene, out var scene) &&
                scene != null && scene.TryGetValue(entry.PreloadPath, out var boss) && boss) {
                var src = boss.GetComponent<tk2dSprite>() ?? boss.GetComponentInChildren<tk2dSprite>(true);
                if (src && src.Collection) {
                    var soul = new GameObject("Bound soul");
                    jar._soul = soul.transform;
                    soul.transform.SetParent(go.transform, false);
                    soul.transform.localScale = Vector3.one * entry.JarScale;
                    var sprite = tk2dSprite.AddComponent(soul, src.Collection, src.spriteId);
                    NativeFx.DisableSpriteColliders(sprite);
                    sprite.color = bossKind == BrawlBossKind.Grimm
                        ? new Color(1f, 0.86f, 0.84f, 0.88f)
                        : new Color(1f, 1f, 1f, 0.84f);
                    var r = soul.GetComponent<Renderer>();
                    r.sortingLayerID = refBody.sortingLayerID;
                    r.sortingOrder = refBody.sortingOrder + 2;
                }
            }
        } else {
            NativeFx.PlaySfx(NativeFx.TryGetShadowDashClip(), 0.25f, 1.35f);
        }
        return jar;
    }

    internal void ApplyHitsRemaining(int remaining) {
        // TC-05: Monotonic guard — stale out-of-order updates can never increase remaining jar hits.
        if (remaining >= _hitsRemaining || !TrialJarState.HasLandedFromHitCount(remaining)) return;
        if (!_bounced) {
            // The state packet may overtake the spawn or arrive mid-drop. Move the hitbox as well
            // as the art immediately, without replaying the landing sounds after the first crack.
            _landed = _bounced = true;
            transform.position = _groundPos;
            if (_trail) _trail.Stop();
        }
        _hitFlash = 1f;
        _wobble = 1f;
        int cracks = TrialJarState.MaxHits - remaining;
        if (!CollectorGlass.Contact(0.36f + cracks * 0.09f, 0.82f + cracks * 0.12f)) {
            NativeFx.PlaySfx(NativeFx.TryGetImpactTapClip(), 0.36f + cracks * 0.08f, 1.55f + cracks * 0.12f);
        }
        _hitsRemaining = remaining;
    }

    internal void Shatter(Transform winner) {
        _recipient = winner;
        _brokenAt = Time.unscaledTime;
        GetComponent<BoxCollider2D>().enabled = false;
        NativeFx.SpawnFocusBurst(_groundPos + Vector3.up * 0.7f, 0.78f, 0.6f);
        bool playedBreak = false;
        if (_glass) {
            _glass.enabled = false;
            if (_soul) _soul.gameObject.SetActive(false);
            if (CollectorGlass.Source) {
                CollectorGlass.Emit(CollectorGlass.Source.ptBreakS, _glass.transform.position);
                CollectorGlass.Emit(CollectorGlass.Source.ptBreakL, _glass.transform.position);
            }
            playedBreak = CollectorGlass.Sound(0.72f, 1f);
        }
        if (!playedBreak) {
            NativeFx.PlaySfx(NativeFx.TryGetFocusHealClip(), 0.65f, 1.0f);
            NativeFx.PlaySfx(NativeFx.TryGetTakeHitClip(), 0.48f, 1.32f);
        }
    }

    internal void DespawnFade() {
        NativeFx.SpawnVoidBurst(transform.position + Vector3.up * 0.4f, 0.7f, 0.8f);
        Destroy(gameObject);
    }

    private void Update() {
        float dt = Time.deltaTime;
        if (_brokenAt >= 0f) {
            float t = (Time.unscaledTime - _brokenAt) / 0.48f;
            if (t >= 1f) { Destroy(gameObject); return; }
            var target = _recipient ? _recipient.position - transform.position : Vector3.up * 3f;
            target.z = 0;
            _flare.DrawGlassBurst(t, target);
            return;
        }
        float age = Time.unscaledTime - _spawnTime;
        _hitFlash = Max(0f, _hitFlash - dt * 4.2f);
        _wobble = Max(0f, _wobble - dt * 4.8f);

        if (_bounced) {
            transform.position = _groundPos;
        } else if (age < DropDuration) {
            float t = Clamp01(age / DropDuration);
            float ease = t * t;
            transform.position = _groundPos + Vector3.up * (DropHeight * (1f - ease));
        } else {
            if (!_landed) {
                _landed = true;
                if (_trail) _trail.Stop();
                if (!CollectorGlass.Contact(0.34f, 0.84f)) {
                    NativeFx.PlaySfx(NativeFx.TryGetImpactTapClip(), 0.34f, 1.68f);
                }
            }
            float bAge = age - DropDuration;
            if (bAge < BounceDuration) {
                float bt = Clamp01(bAge / BounceDuration);
                transform.position = _groundPos + Vector3.up * (Sin(PI * bt) * BounceHeight);
            } else {
                _bounced = true;
                if (!CollectorGlass.Contact(0.18f, 1.22f)) {
                    NativeFx.PlaySfx(NativeFx.TryGetImpactTapClip(), 0.18f, 1.85f);
                }
                transform.position = _groundPos;
            }
        }

        int cracks = Clamp(TrialJarState.MaxHits - _hitsRemaining, 0, 3);
        float wobbleWave = _wobble * Sin(Time.time * 48f);
        if (_glass) _glass.transform.localRotation = Quaternion.Euler(0,0,-5f*wobbleWave);
        if (_soul) _soul.localPosition = Vector3.up * (1.04f + 0.08f * Sin(Time.time * 4f));
        _flare.DrawBossJar(Vector3.zero, Time.time, cracks, _hitFlash, wobbleWave,
            hasGlass: _glass != null, bossKind: _bossKind, hasBossSprite: _soul != null);
    }

    public void Hit(HitInstance hit) {
        if (!_bounced || _brokenAt >= 0f || Time.unscaledTime < _nextLocalHitAt) return;
        if (RemoteDownedHitbox.GetReviveHitDamage(hit, awakening: true) <= 0) return;
        _nextLocalHitAt = Time.unscaledTime + TrialJarState.HitCooldown;
        _onLocalHit?.Invoke(_jarId);
    }

    private void OnDestroy() => _flare?.Dispose();
}
