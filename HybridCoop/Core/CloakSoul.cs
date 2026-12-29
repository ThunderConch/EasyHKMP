using UnityEngine;

namespace EasyHKMP.HybridCoop.Core;

// Keep the actual hero, physics and network transforms intact. Only the visual copy shrinks.
internal sealed class CloakSoul : MonoBehaviour {
    private static CloakSoul _active;
    internal static bool IsPassenger(Transform root) =>
        _active && _active._rider && (_active._rider == root || _active._rider.parent == root);

    private const float Duration = 0.5f;
    private readonly SpriteRenderer[] _trail = new SpriteRenderer[14];
    private Transform _carrier, _rider;
    private Renderer _body;
    private bool _wasHidden;
    private GameObject _root;
    private MeshRenderer _ghost;
    private Mesh _mesh;
    private Color32[] _colors;
    private Sprite _spark;
    private Vector3 _origin, _scale;
    private float _start;
    private bool _leaving;

    internal void Begin(GameObject carrier, GameObject rider, bool animate) {
        _carrier = carrier.transform;
        _rider = rider.transform;
        _body = rider.GetComponent<Renderer>();
        var filter = rider.GetComponent<MeshFilter>();
        if (!_body || !filter || !filter.sharedMesh) {
            Destroy(this);
            return;
        }
        _wasHidden = _body.forceRenderingOff;
        _root = new GameObject("HybridCoop Cloak Soul");
        var copy = new GameObject("Fading silhouette");
        copy.transform.SetParent(_root.transform, false);
        _ghost = copy.AddComponent<MeshRenderer>();
        _ghost.sharedMaterials = _body.sharedMaterials;
        _ghost.sortingLayerID = _body.sortingLayerID;
        _ghost.sortingOrder = _body.sortingOrder + 1;
        _mesh = Instantiate(filter.sharedMesh);
        copy.AddComponent<MeshFilter>().sharedMesh = _mesh;
        _colors = _mesh.colors32;
        if (_colors.Length != _mesh.vertexCount) _colors = new Color32[_mesh.vertexCount];
        _scale = _rider.lossyScale;
        copy.transform.rotation = _rider.rotation;
        _origin = _rider.position;
        _spark = MakeSpark();
        for (int i = 0; i < _trail.Length; i++) {
            var dot = new GameObject("Wisp").AddComponent<SpriteRenderer>();
            dot.transform.SetParent(_root.transform, false);
            dot.sprite = _spark;
            dot.sortingLayerID = _body.sortingLayerID;
            dot.sortingOrder = _body.sortingOrder + 4;
            _trail[i] = dot;
        }
        _active = this;
        _body.forceRenderingOff = true;
        _start = Time.unscaledTime - (animate ? 0f : Duration);
        LateUpdate();
    }

    private static Sprite MakeSpark() {
        const int size = 64;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        var pixels = new Color32[size * size];
        for (int i = 0; i < pixels.Length; i++) {
            float x = (i % size - 31.5f) / 32f, y = (i / size - 31.5f) / 32f;
            float radius = x * x + y * y;
            float core = Mathf.Exp(-36f * radius);
            float halo = Mathf.Exp(-5f * radius);
            pixels[i] = new Color(0.43f + core, 0.85f + core, 1f, Mathf.Clamp01(1.7f * core + 0.46f * halo));
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return Sprite.Create(texture, new Rect(0, 0, size, size), Vector2.one * 0.5f, size);
    }

    internal void Release(Vector2 point) {
        if (!_root || !_rider || !_carrier) { Stop(); return; }
        _leaving = true;
        _origin = new Vector3(point.x, point.y, _rider.position.z);
        _start = Time.unscaledTime;
    }

    private void LateUpdate() {
        if (!_root || !_carrier || !_rider || !_body || !_rider.gameObject.activeInHierarchy ||
            !_carrier.gameObject.activeInHierarchy) { Stop(); return; }
        float t = Mathf.Clamp01((Time.unscaledTime - _start) / Duration);
        if (_leaving && t >= 1f) { Stop(); return; }
        float side = Mathf.Sign(_carrier.lossyScale.x);
        var cloak = _carrier.position + new Vector3(side * 0.44f, -0.54f, -0.05f);
        float fade = Mathf.SmoothStep(0f, 1f, (_leaving ? t - 0.45f : 0.55f - t) / 0.55f);
        _ghost.enabled = fade > 0.001f;
        if (_ghost.enabled) {
            _ghost.transform.position = _origin + Vector3.up * (0.42f * (1f - fade));
            _ghost.transform.localScale = _scale * (0.25f + 0.75f * fade);
            for (int i = 0; i < _colors.Length; i++)
                _colors[i] = new Color(0.7f + fade * 0.3f, 1f, 1f, fade);
            _mesh.colors32 = _colors;
        }
        for (int i = 0; i < _trail.Length; i++) {
            var dot = _trail[i];
            float lag = i / (float)_trail.Length;
            float u = Mathf.Clamp01(t * 1.45f - lag * 0.45f);
            float path = _leaving ? 1f - u : u;
            float arc = Mathf.Sin(path * Mathf.PI);
            Vector3 pos = Vector3.Lerp(_origin, cloak, path);
            pos.x += side * arc * (0.62f + 0.12f * Mathf.Sin(i * 3f));
            pos.y += arc * (1.24f + 0.14f * Mathf.Cos(i * 2f));
            pos.z = cloak.z;
            float pulse = Mathf.Sin(Time.unscaledTime * 4f);
            float size = i == 0 ? 0.82f + pulse * 0.08f : 0.38f * (1f - lag);
            float opacity = i == 0 ? 1f - fade : arc * (1f - lag);
            if (!_leaving && t >= 1f) pos.y += pulse * 0.045f;
            dot.enabled = opacity > 0.01f;
            dot.transform.position = pos;
            dot.transform.localScale = Vector3.one * size;
            dot.color = new Color(1f, 1f, 1f, opacity);
        }
    }

    internal void Stop() {
        if (_active == this) _active = null;
        enabled = false;
        if (_body) _body.forceRenderingOff = _wasHidden;
        _body = null;
        if (_root) _root.SetActive(false);
        Destroy(this);
    }

    private void OnDestroy() {
        if (_active == this) _active = null;
        if (_body) _body.forceRenderingOff = _wasHidden;
        if (_root) Destroy(_root);
        if (_mesh) Destroy(_mesh);
        if (_spark) {
            Destroy(_spark.texture);
            Destroy(_spark);
        }
    }
}
