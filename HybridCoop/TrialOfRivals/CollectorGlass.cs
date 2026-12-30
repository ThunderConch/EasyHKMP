using EasyHKMP.HybridCoop.Core;
using UnityEngine;

namespace EasyHKMP.HybridCoop.TrialOfRivals;

// Read the Collector's prefab without activating its contact damage or enemy spawner.
internal static class CollectorGlass {
    private static SpawnJarControl _source;
    private static AudioClip _contact;

    internal static void Contact(float volume, float pitch) {
        if (!_contact) _contact = NativeFx.FindClip("sword_hit_window_1");
        if (_contact) NativeFx.PlaySfx(_contact, volume, pitch);
        else Sound(volume * 0.45f, pitch);
    }

    internal static SpawnJarControl Source {
        get {
            if (!_source) {
                foreach (var jar in Resources.FindObjectsOfTypeAll<SpawnJarControl>()) {
                    var render = jar.GetComponent<SpriteRenderer>();
                    if (!render || !render.sprite || render.sprite.name != "jar_col_throw_bottle") continue;
                    _source = jar;
                    break;
                }
            }
            return _source;
        }
    }

    internal static SpriteRenderer Make(Renderer parent, float scale) {
        if (!Source) return null;
        var original = Source.GetComponent<SpriteRenderer>();
        var copy = new GameObject("Collector glass").AddComponent<SpriteRenderer>();
        copy.transform.SetParent(parent.transform, false);
        copy.transform.localScale = Vector3.one * scale;
        copy.sprite = original.sprite;
        copy.sharedMaterial = original.sharedMaterial;
        copy.sortingLayerID = parent.sortingLayerID;
        copy.sortingOrder = parent.sortingOrder - 4;
        return copy;
    }

    internal static void Sound(float volume, float pitch) {
        if (!Source) return;
        var clips = Source.breakSound.Clips;
        if (clips == null || clips.Length == 0) return;
        // Both clients should hear the same shower of glass on the winning strike.
        foreach (var clip in clips) {
            if (!clip || clip.name != "globe_break_larger") continue;
            NativeFx.PlaySfx(clip, volume, pitch);
            return;
        }
        NativeFx.PlaySfx(clips[0], volume, pitch);
    }

    internal static ParticleSystem Emit(ParticleSystem original, Vector3 point) {
        if (!original) return null;
        var effect = Object.Instantiate(original, point, Quaternion.identity);
        effect.gameObject.SetActive(true);
        effect.Play();
        Object.Destroy(effect.gameObject, 2f);
        return effect;
    }
}
