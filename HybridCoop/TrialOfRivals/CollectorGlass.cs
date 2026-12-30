using EasyHKMP.HybridCoop.Core;
using UnityEngine;

namespace EasyHKMP.HybridCoop.TrialOfRivals;

// Read the Collector's prefab without activating its contact damage or enemy spawner.
internal static class CollectorGlass {
    private static SpawnJarControl _source;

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
        if (clips?.Length > 0) NativeFx.PlaySfx(clips[Random.Range(0, clips.Length)],volume,pitch);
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
