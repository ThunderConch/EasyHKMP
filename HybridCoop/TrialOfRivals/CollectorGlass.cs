using EasyHKMP.HybridCoop.Core;
using UnityEngine;

namespace EasyHKMP.HybridCoop.TrialOfRivals;

// Read the Collector's prefab without activating its contact damage or enemy spawner.
internal static class CollectorGlass {
    private static SpawnJarControl _source;
    private static bool _searched;
    private static AudioClip _contact;

    internal static bool Contact(float volume, float pitch) {
        if (!_contact) _contact = NativeFx.FindClip("sword_hit_window_1");
        if (_contact) NativeFx.PlaySfx(_contact, volume, pitch);
        else return Sound(volume * 0.45f, pitch);
        return true;
    }

    internal static SpawnJarControl Source {
        get {
            if (!_source && !_searched) {
                _searched = true;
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

    internal static SpriteRenderer Make(Renderer parent, float scale, int orderOffset = -3) {
        if (!Source || !parent) return null;
        var original = Source.GetComponent<SpriteRenderer>();
        if (!original || !original.sprite) return null;
        var copy = new GameObject("Collector glass").AddComponent<SpriteRenderer>();
        copy.transform.SetParent(parent.transform, false);
        copy.transform.localScale = Vector3.one * scale;
        copy.sprite = original.sprite;
        copy.sharedMaterial = original.sharedMaterial;
        copy.sortingLayerID = parent.sortingLayerID;
        copy.sortingOrder = parent.sortingOrder + orderOffset;
        return copy;
    }

    internal static bool Sound(float volume, float pitch) {
        if (!Source) return false;
        var clips = Source.breakSound.Clips;
        if (clips == null || clips.Length == 0) return false;
        // Both clients should hear the same shower of glass on the winning strike.
        foreach (var clip in clips) {
            if (!clip || clip.name != "globe_break_larger") continue;
            NativeFx.PlaySfx(clip, volume, pitch);
            return true;
        }
        if (!clips[0]) return false;
        NativeFx.PlaySfx(clips[0], volume, pitch);
        return true;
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
