using UnityEngine;
using static UnityEngine.Mathf;

namespace EasyHKMP.HybridCoop.Revive;

// Visuals only. Neither the corpse's pickup logic nor its colliders belong on the hero.
internal sealed class FallenMask : MonoBehaviour {
    private Transform _target, _pivot;
    private Mesh _folds;
    internal bool Covers(Transform root) => _target && (_target == root || _target.parent == root);
    private Renderer _body;
    private bool _wasHidden;
    private float _hit = -1f;

    internal static void Sync(ref FallenMask pose, Transform target, bool down) {
        bool visible = down && target && target.gameObject.activeInHierarchy;
        if (pose && (!visible || pose._target != target)) {
            pose.gameObject.SetActive(false);
            Destroy(pose.gameObject);
            pose = null;
        }
        if (!visible) return;
        if (!pose) {
            pose = new GameObject("HybridCoop Fallen Mask").AddComponent<FallenMask>();
            pose.Setup(target);
        }
        pose.Draw();
    }

    private void Setup(Transform target) {
        _target = target;
        var hero = HeroController.SilentInstance;
        var animator = hero ? hero.GetComponent<tk2dSpriteAnimator>() : null;
        var frames = animator ? animator.GetClipByName("Death Head Cracked")?.frames : null;
        if (frames == null || frames.Length == 0 || !target.TryGetComponent<Renderer>(out var body)) return;

        _pivot = new GameObject("Mask pivot").transform;
        _pivot.SetParent(transform, false);
        var head = new GameObject("Cracked mask");
        head.transform.SetParent(_pivot, false);
        tk2dSprite.AddComponent(head, frames[0].spriteCollection, frames[0].spriteId);
        var mask = head.GetComponent<Renderer>();
        mask.sortingLayerID = body.sortingLayerID;
        mask.sortingOrder = body.sortingOrder + 10;
        head.transform.localPosition = -mask.bounds.center;

        var assets = Hkmp.HkmpMod.PreloadedObjects;
        if (assets != null && assets.TryGetValue("Fungus1_04", out var scene) &&
            scene.TryGetValue("Cloak Corpse", out var corpse) && corpse) {
            foreach (var source in corpse.GetComponentsInChildren<SpriteRenderer>(true)) {
                if (source.name != "Fallen" || !source.sprite) continue;
                AddCloak(source, body);
                break;
            }
        }
        _body = body;
        _wasHidden = body.forceRenderingOff;
        body.forceRenderingOff = true;
    }

    // Clip the atlas mesh in sprite space so packed/rotated sprites keep their own UVs.
    // The right half includes a second shell that would show when the mask bounces.
    private void AddCloak(SpriteRenderer source, Renderer body) {
        var sprite = source.sprite;
        var points = sprite.vertices;
        var uv = sprite.uv;
        var indices = sprite.triangles;
        var center = sprite.bounds.center;
        var vertices = new System.Collections.Generic.List<Vector3>();
        var coords = new System.Collections.Generic.List<Vector2>();
        var triangles = new System.Collections.Generic.List<int>();
        for (int i = 0; i < indices.Length; i += 3) {
            int start = vertices.Count;
            for (int j = 0; j < 3; j++) {
                int a = indices[i + j], b = indices[i + (j + 1) % 3];
                bool inside = points[a].x <= center.x;
                if (inside) {
                    vertices.Add(points[a]);
                    coords.Add(uv[a]);
                }
                if (inside == (points[b].x <= center.x)) continue;
                float t = (center.x - points[a].x) / (points[b].x - points[a].x);
                vertices.Add(Vector2.Lerp(points[a], points[b], t));
                coords.Add(Vector2.Lerp(uv[a], uv[b], t));
            }
            for (int k = start + 2; k < vertices.Count; k++) {
                triangles.Add(start);
                triangles.Add(k - 1);
                triangles.Add(k);
            }
        }
        var cloth = new GameObject("Fallen cloak").AddComponent<MeshRenderer>();
        cloth.transform.SetParent(transform, false);
        cloth.transform.localPosition = new Vector3(0.18f - center.x, -1.42f - sprite.bounds.min.y, 0);
        _folds = new Mesh { name = "Cloak folds" };
        _folds.SetVertices(vertices);
        _folds.SetUVs(0, coords);
        _folds.SetTriangles(triangles, 0);
        cloth.gameObject.AddComponent<MeshFilter>().sharedMesh = _folds;
        cloth.sharedMaterial = source.sharedMaterial;
        var properties = new MaterialPropertyBlock();
        properties.SetTexture("_MainTex", sprite.texture);
        cloth.SetPropertyBlock(properties);
        cloth.sortingLayerID = body.sortingLayerID;
        cloth.sortingOrder = body.sortingOrder + 8;
    }

    internal void Knock() => _hit = Time.time;

    private void Draw() {
        if (!_body) return;
        transform.position = _target.position + Vector3.back * 0.25f;
        float t = Time.time - _hit;
        float shake = Clamp01(1f - t / 0.34f);
        float wobble = shake * Sin(t * 72f);
        _pivot.localRotation = Quaternion.Euler(0,0,-58 + wobble * 24);
        _pivot.localPosition = new Vector3(0.25f + wobble * 0.15f,
            -0.72f + shake * Abs(Sin(t * 38f)) * 0.42f, -0.05f);
    }

    private void OnDestroy() {
        if (_folds) Destroy(_folds);
    }

    private void OnDisable() {
        if (_body) _body.forceRenderingOff = _wasHidden;
    }
}
