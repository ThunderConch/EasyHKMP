using System.Collections;
using System.IO;
using Hkmp.Util;
using UnityEngine;

namespace EasyHKMP.HybridCoop.Core;

internal sealed class CoopEffects : MonoBehaviour {
    private CloakSoul _soul;
    private Sprite _summon;
    private SoulFlare _invitation;
    private GameObject _link;

    internal void Invite(GameObject from, GameObject to) {
        if (!from || !to || !from.TryGetComponent<Renderer>(out var body)) {
            EndInvite();
            return;
        }
        if (!_link) {
            _link = new GameObject("Soul invitation");
            _invitation = new SoulFlare(_link, body);
        }
        _invitation.Invite(from.transform.position, to.transform.position, Time.time);
    }

    internal void EndInvite() {
        _invitation?.Dispose();
        _invitation = null;
        if (_link) Destroy(_link);
        _link = null;
    }

    internal void Carry(GameObject carrier, GameObject rider, bool animate) {
        EndInvite();
        StopSoul();
        if (!carrier || !rider) return;
        _soul = gameObject.AddComponent<CloakSoul>();
        _soul.Begin(carrier, rider, animate);
    }

    internal void Pressure(float left, bool local) {
        if (_soul) _soul.Pressure(left, local);
    }

    internal void Burst() {
        if (_soul) _soul.Burst();
    }

    internal void ReleaseSoul(Vector2 point) {
        if (_soul) _soul.Release(point);
    }

    internal void StopSoul() {
        if (_soul) _soul.Stop();
        _soul = null;
    }

    internal void BossArrival(GameObject arrivingHero) {
        if (!_summon) _summon = Load("boss-summon", new Rect(45f, 72f, 934f, 1446f),
            new Vector2(0.5f, 0.5f), 2.55f);
        Play(_summon, arrivingHero, new Vector3(0f, 0.55f, 0f), 0.48f, 0.73f, 1.12f, 0.75f);
    }

    private static Sprite Load(string name, Rect rect, Vector2 pivot, float width) {
        using var input = typeof(CoopEffects).Assembly.GetManifestResourceStream($"Hkmp.HybridCoop.Effects.{name}.png");
        if (input == null) {
            Modding.Logger.LogWarn($"[HybridCoop] Missing effect texture {name}.");
            return null;
        }

        using var bytes = new MemoryStream();
        input.CopyTo(bytes);
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) {
            name = name,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        if (TextureUtil.LoadImage(texture, bytes.ToArray())) {
            var sprite = Sprite.Create(texture, rect, pivot, rect.width / width, 0, SpriteMeshType.FullRect);
            sprite.name = name;
            return sprite;
        }

        Destroy(texture);
        Modding.Logger.LogWarn($"[HybridCoop] Could not decode effect texture {name}.");
        return null;
    }

    private void Play(Sprite sprite, GameObject subject, Vector3 offset, float duration, float from, float to, float peak) {
        if (!sprite || !subject) return;

        var effect = new GameObject($"HybridCoop {sprite.name}");
        effect.transform.position = subject.transform.position + offset;
        var renderer = effect.AddComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        if (subject.TryGetComponent<Renderer>(out var source)) {
            renderer.sortingLayerID = source.sortingLayerID;
            renderer.sortingOrder = source.sortingOrder + 1;
        }
        StartCoroutine(Animate(renderer, duration, from, to, peak));
    }

    private static IEnumerator Animate(SpriteRenderer renderer, float duration, float from, float to, float peak) {
        for (float elapsed = 0f; elapsed < duration && renderer; elapsed += Time.unscaledDeltaTime) {
            float progress = elapsed / duration;
            float alpha = Mathf.Clamp01(progress * 9f) * (1f - progress) * peak;
            renderer.color = new Color(1f, 1f, 1f, alpha);
            renderer.transform.localScale = Vector3.one * Mathf.Lerp(from, to, Mathf.SmoothStep(0f, 1f, progress));
            yield return null;
        }

        if (renderer) Destroy(renderer.gameObject);
    }

    private void OnDestroy() {
        EndInvite();
        StopSoul();
        DestroySprite(_summon);
    }

    private static void DestroySprite(Sprite sprite) {
        if (!sprite) return;
        Destroy(sprite.texture);
        Destroy(sprite);
    }
}
