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

    internal int JarId => _jarId;

    internal static BossSoulJar Spawn(int jarId, Vector3 groundPos, Renderer refBody, Action<int> onLocalHit) {
        if (!refBody) return null;
        var go = new GameObject("TrialOfRivals BossSoulJar");
        go.transform.position = groundPos + Vector3.up * DropHeight;
        go.layer = EnemiesLayer;

        var jar = go.AddComponent<BossSoulJar>();
        jar._jarId = jarId;
        jar._groundPos = groundPos;
        jar._spawnTime = Time.time;
        jar._onLocalHit = onLocalHit;

        var col = go.AddComponent<BoxCollider2D>();
        col.isTrigger = true;
        col.size = new Vector2(1.25f, 1.55f);
        jar._flare = new SoulFlare(go, refBody);
        NativeFx.PlaySfx(NativeFx.TryGetShadowDashClip(), 0.25f, 1.35f);
        return jar;
    }

    internal void ApplyHitsRemaining(int remaining) {
        if (remaining < _hitsRemaining) {
            _hitFlash = 1f;
            _wobble = 1f;
            int cracks = TrialJarState.MaxHits - remaining;
            NativeFx.PlaySfx(NativeFx.TryGetImpactTapClip(), 0.36f + cracks * 0.08f, 1.55f + cracks * 0.12f);
        }
        _hitsRemaining = Max(0, remaining);
    }

    internal void Shatter(bool wonByLocal) {
        NativeFx.SpawnFocusBurst(_groundPos + Vector3.up * 0.5f, 1.35f, 1.5f);
        NativeFx.PlaySfx(NativeFx.TryGetFocusHealClip(), 0.85f, wonByLocal ? 1.04f : 0.94f);
        NativeFx.PlaySfx(NativeFx.TryGetTakeHitClip(), 0.48f, 1.32f);
        Destroy(gameObject);
    }

    internal void DespawnFade() {
        NativeFx.SpawnVoidBurst(transform.position + Vector3.up * 0.4f, 0.7f, 0.8f);
        Destroy(gameObject);
    }

    private void Update() {
        float dt = Time.deltaTime;
        float age = Time.time - _spawnTime;
        _hitFlash = Max(0f, _hitFlash - dt * 4.2f);
        _wobble = Max(0f, _wobble - dt * 4.8f);

        if (age < DropDuration) {
            float t = Clamp01(age / DropDuration);
            float ease = t * t;
            transform.position = _groundPos + Vector3.up * (DropHeight * (1f - ease));
        } else {
            if (!_landed) {
                _landed = true;
                NativeFx.PlaySfx(NativeFx.TryGetImpactTapClip(), 0.34f, 1.68f);
            }
            float bAge = age - DropDuration;
            if (bAge < BounceDuration) {
                float bt = Clamp01(bAge / BounceDuration);
                transform.position = _groundPos + Vector3.up * (Sin(PI * bt) * BounceHeight);
            } else {
                if (!_bounced) {
                    _bounced = true;
                    NativeFx.PlaySfx(NativeFx.TryGetImpactTapClip(), 0.18f, 1.85f);
                }
                transform.position = _groundPos;
            }
        }

        int cracks = Clamp(TrialJarState.MaxHits - _hitsRemaining, 0, 3);
        float wobbleWave = _wobble * Sin(Time.time * 48f);
        _flare.DrawBossJar(Vector3.zero, Time.time, cracks, _hitFlash, wobbleWave);
    }

    public void Hit(HitInstance hit) {
        if (!_landed || Time.unscaledTime < _nextLocalHitAt) return;
        if (RemoteDownedHitbox.GetReviveHitDamage(hit, awakening: true) <= 0) return;
        _nextLocalHitAt = Time.unscaledTime + TrialJarState.HitCooldown;
        _onLocalHit?.Invoke(_jarId);
    }

    private void OnDestroy() => _flare?.Dispose();
}
