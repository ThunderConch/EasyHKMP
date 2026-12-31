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

    private int _remaining, _maxHits;

    internal static void Sync(ref FallenMask pose, Transform target, bool down, int remaining = 0, int maxHits = 0, bool arriving = false) {
        bool finishing = pose && pose._rising && !down && Time.time - pose._start < 1.25f;
        bool visible = (down || finishing) && target && target.gameObject.activeInHierarchy;
        // Local control stays locked during the 0.45 s SoulReturn arrival window; only that
        // explicit arrival state preserves a rising pose while down == true, whereas any new
        // local or remote downed episode resets a stale rising mask immediately.
        if (pose && Core.FallenMaskPolicy.ShouldResetPose(visible, pose._target == target, down, arriving, pose._rising)) {
            pose.gameObject.SetActive(false);
            Destroy(pose.gameObject);
            pose = null;
        }
        if (!visible) return;
        if (!pose) {
            pose = new GameObject("HybridCoop Fallen Mask").AddComponent<FallenMask>();
            pose.Setup(target, silent: maxHits == 1);
        }
        pose._remaining = remaining;
        pose._maxHits = maxHits;
        pose.Draw();
    }

    private void Setup(Transform target, bool silent = false) {
        _target = target;
        var hero = HeroController.SilentInstance;
        var animator = hero ? hero.GetComponent<tk2dSpriteAnimator>() : null;
        var frames = animator ? animator.GetClipByName("Death Head Cracked")?.frames : null;
        if (frames == null || frames.Length == 0 || !target.TryGetComponent<Renderer>(out var body)) return;

        _pivot = new GameObject("Mask pivot").transform;
        _pivot.SetParent(transform, false);
        var head = new GameObject("Cracked mask");
        head.transform.SetParent(_pivot, false);
        var headSprite = tk2dSprite.AddComponent(head, frames[0].spriteCollection, frames[0].spriteId);
        // tk2d can recreate the source sprite's physics shape on the visual copy.
        Core.NativeFx.DisableSpriteColliders(headSprite);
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
        _pieces = new ShellPieces(mask);
        var light = new GameObject("Fracture light");
        light.transform.SetParent(transform, false);
        _flare = new Core.SoulFlare(light, body);
        light.GetComponent<MeshRenderer>().sortingOrder = body.sortingOrder + 11;
        _start = Time.time;
        _body = body;
        _wasHidden = body.forceRenderingOff;
        body.forceRenderingOff = true;
        if (!silent) Core.NativeFx.SpawnVoidBurst(target.position + Vector3.up * 0.2f, 0.72f, 0.85f);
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
        _cloak = cloth.transform;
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

    private ShellPieces _pieces;
    private Core.SoulFlare _flare;
    private float _start;
    private bool _rising, _revealed;
    private Transform _cloak;

    internal void Knock(bool last) {
        _hit = Time.time;
        if (last) {
            _rising = true;
            _start = _hit;
        }
    }

    // S8: Called on the exact SoulReturn arrival frame when local control unlocks so body visibility,
    // Focus burst, and control unlock occur together with zero invisible-knight gap.
    internal void FinishRevealNow() {
        if (!_body || _revealed) return;
        _revealed = true;
        _rising = true;
        Core.HybridCoopManager.Instance?.ReviveUI?.Release();
        if (_target) Core.NativeFx.SpawnFocusBurst(_target.position + Vector3.up * 0.2f, 1.15f, 1.5f);
        _body.forceRenderingOff = _wasHidden;
        if (_pivot) _pivot.gameObject.SetActive(false);
        if (_cloak) _cloak.gameObject.SetActive(false);
    }

    private void Draw() {
        if (!_body) return;
        transform.position = _target.position + Vector3.back * 0.25f;
        float age = Time.time - _start;
        float revealAt = Core.SoulReturn.Duration;
        if (_rising && age >= revealAt && !_revealed) {
            FinishRevealNow();
        }
        float t = Time.time - _hit;
        float shake = Clamp01(1f - t / 0.24f);
        float wobble = shake * shake * Sin(t * 64f);
        float progress = Clamp01(age / (_rising ? revealAt : 0.64f));
        float lift = SmoothStep(0, 1, _rising ? progress : 1 - progress);
        float arc = Sin(PI * progress);
        _pivot.localRotation = Quaternion.Euler(0, 0, -54 * (1 - lift) + wobble * 16);
        _pivot.localPosition = new Vector3(0.24f * (1 - lift) + wobble * 0.09f,
            -0.72f + 1.04f * lift + 0.52f * arc + shake * shake * Abs(Sin(t * 32f)) * 0.18f, -0.05f);
        if (_cloak) _cloak.localScale = Vector3.one * (1 - lift);
        if (progress < 1 || !_settled) {
            _pieces.Move(progress >= 1 ? 0 : arc * (_rising ? 0.92f : 0.68f), arc * (_rising ? 52 : -32));
            _settled = progress >= 1;
        }
        if (_rising || age <= 0.7f || _maxHits > 0 || !_cleared) {
            _flare.Fracture(_rising, age, _pivot.localPosition, _remaining, _maxHits, Time.time);
            _cleared = age > 0.7f && _maxHits <= 0;
        }
    }

    private bool _settled, _cleared;

    private void OnDestroy() {
        _pieces?.Dispose();
        _flare?.Dispose();
        if (_folds) Destroy(_folds);
    }

    private void OnDisable() {
        if (_body && !_revealed) _body.forceRenderingOff = _wasHidden;
    }
}
