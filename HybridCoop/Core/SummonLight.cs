using UnityEngine;
using static UnityEngine.Mathf;

namespace EasyHKMP.HybridCoop.Core;

// Render only. Scene gates, collision, player transforms and character animation stay with the game.
internal sealed class SummonLight : MonoBehaviour {
    internal enum Stage { Wait, Rise, Fall }
    private static SummonLight _active;
    internal static bool InTransit(Transform root) => _active &&
        (_active._self?.Matches(root) == true || _active._other?.Matches(root) == true);

    private Stage _stage;
    private Renderer _body;
    private SoulFlare _flare;
    private float _start, _wash;
    private Echo _self, _other;
    private Vector3 _point;

    private sealed class Echo {
        private readonly Renderer _original;
        private readonly bool _hidden;
        private readonly MeshRenderer _copy;

        internal Echo(Renderer body, Transform parent) {
            if (!body.TryGetComponent<MeshFilter>(out var filter) || !filter.sharedMesh) return;
            var go = new GameObject("Summoned silhouette");
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
            _copy = go.AddComponent<MeshRenderer>();
            _copy.sharedMaterials = body.sharedMaterials;
            _copy.sortingLayerID = body.sortingLayerID;
            _copy.sortingOrder = body.sortingOrder + 8;
            _original = body;
            _hidden = body.forceRenderingOff;
            body.forceRenderingOff = true;
            Place(0, 0);
        }

        internal bool Matches(Transform root) => _original &&
            (_original.transform == root || _original.transform.parent == root);

        internal void Place(float lift, float offset) {
            if (!_original || !_copy) return;
            var source = _original.transform;
            _copy.enabled = !_hidden && lift < 4.8f;
            _copy.transform.position = source.position + new Vector3(offset, lift, -0.36f);
            _copy.transform.rotation = source.rotation;
            float stretch = SmoothStep(0, 1, lift / 4.8f);
            _copy.transform.localScale = Vector3.Scale(source.lossyScale, new Vector3(1f - stretch * 0.92f, 1f + stretch, 1));
        }

        internal void Restore() {
            if (_original) _original.forceRenderingOff = _hidden;
            if (_copy) _copy.enabled = false;
        }
    }

    internal void Begin(Renderer body, Stage stage) {
        _stage = stage;
        _start = Time.realtimeSinceStartup;
        _body = body;
        _point = body.transform.position;
        _flare = new SoulFlare(gameObject, body);
        if (stage != Stage.Wait) {
            _active = this;
            _self = new Echo(body, transform);
        }
        LateUpdate();
    }

    internal void AddPartner(GameObject other) {
        if (_stage == Stage.Fall && _other == null && Time.realtimeSinceStartup - _start < 0.6f &&
            other.TryGetComponent<Renderer>(out var body)) _other = new Echo(body, transform);
    }

    private void LateUpdate() {
        if (!_body || !_body.gameObject.activeInHierarchy) { Stop(); return; }
        float elapsed = Time.realtimeSinceStartup - _start;
        bool waiting = _stage == Stage.Wait, rise = _stage == Stage.Rise;
        if (!waiting && elapsed > (rise ? 1.6f : 1.14f)) { Stop(); return; }
        if (waiting) _point = _body.transform.position;
        float t = waiting ? 0 : rise ? Clamp01(elapsed / 1.05f) : Clamp01(elapsed / 1.14f);
        float travel = rise ? Clamp01((t - 0.22f) / 0.69f) : Clamp01(1f - t / 0.58f);
        float lift = 14f * travel * travel * travel;
        float split = rise ? 0 : Sin(PI * travel) * 1.12f;
        _self?.Place(lift, split);
        _other?.Place(lift, -split);
        if (!rise && t >= 0.59f) Restore();
        _wash = waiting ? 0 : rise
            ? 0.43f * SmoothStep(0, 1, (t - 0.54f) / 0.4f) * (1 - SmoothStep(0, 1, (elapsed - 1.05f) / 0.34f))
            : 0.32f * Exp(-Pow((t - 0.58f) * 10f, 2));
        _flare.Gate(_point + new Vector3(0, -0.72f, -0.18f), elapsed, t, lift, waiting, rise);
    }

    private void OnGUI() {
        if (_wash < 0.001f || Event.current.type != EventType.Repaint) return;
        var color = GUI.color;
        GUI.color = new Color(0.79f, 0.94f, 1, _wash);
        GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
        GUI.color = color;
    }

    private void Restore() {
        if (_active == this) _active = null;
        _self?.Restore();
        _other?.Restore();
        _self = _other = null;
    }

    internal void Stop() {
        Restore();
        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    private void OnDisable() => Restore();
    private void OnDestroy() => _flare?.Dispose();
}

internal sealed partial class SoulFlare {
    private static readonly Color Opal = new(0.49f, 0.85f, 1f);
    private static readonly Color Lilac = new(0.73f, 0.69f, 1f);

    internal void Gate(Vector3 floor, float clock, float t, float lift, bool wait, bool rise) {
        _points.Clear();
        _colors.Clear();
        _indices.Clear();
        float pulse = Sin(clock * 4f);
        float alpha = wait ? 0.56f * SmoothStep(0, 1, clock * 4) : rise ? 1 - SmoothStep(0, 1, (clock - 1.04f) * 3) : 1 - SmoothStep(0, 1, (t - 0.62f) / 0.38f);
        float power = wait ? 0.22f + 0.05f * pulse : rise ? SmoothStep(0, 1, t * 1.9f) : 1f - SmoothStep(0, 1, (t - 0.55f) * 3);
        var heart = floor + Vector3.up * (0.86f + lift);
        float r = (1.65f + 0.13f * pulse + power * 0.58f) * (rise ? SmoothStep(0,1, t * 5f) : 1f);
        Disk(floor + Vector3.up, 6f, Ink, alpha * 0.56f);
        Disk(floor, 3.3f, Opal, 0.53f * alpha);
        // Counter-rotating ellipses, with a raised crown of tapered petals.
        for (int j = 0; j < 3; j++) {
            for (int i = 0; i <= 128; i++) {
                float a = i * PI / 64f;
                float scallop = Pow(Abs(Cos(a * 6 + clock * (j == 0 ? -2 : 2))), 3);
                float radius = r * (0.7f + j * 0.15f + (j == 1 ? scallop * 0.19f : 0));
                var radial = new Vector3(Cos(a), Sin(a) * 0.21f, 0);
                var p = floor + radial * radius + Vector3.up * (j == 2 ? 0.38f * scallop : 0);
                Pair(p, radial * (0.025f + 0.064f * scallop), j == 1 ? Opal : Pearl, alpha, i);
            }
        }
        for (int j = 0; j < 12; j++) {
            float a = j * PI / 6 + clock * 0.8f;
            var p = floor + new Vector3(Cos(a) * r, 0.21f * Sin(a) * r, 0);
            Ray(p, PI / 2f - 0.36f * Cos(a), 0.56f + power * 1.32f, 0.059f, Pearl, alpha);
        }
        // Spirals narrow at the throat of the gate, then uncurl in the upper air.
        for (int j = 0; j < 10; j++) {
            for (int i = 0; i <= 72; i++) {
                float u = i / 72f;
                float h = u * (wait ? 3.6f : 18f);
                float a = j * 2.4f + h * (j % 2 == 0 ? 0.68f : -0.54f) + clock * (rise ? -4 : 4);
                float x = Cos(a) * (1.25f + 0.52f * Sin(h * 0.75f + clock * 3f) + h * 0.045f);
                var p = floor + new Vector3(x, h, 0);
                Pair(p, Vector3.right * (0.025f + 0.065f * power) * (1f - u), j % 3 == 0 ? Lilac : Pearl,
                    alpha * (0.16f + 0.76f * power) * (1f - u) * (0.6f + 0.4f * Sin(a)), i);
            }
        }
        for (int j = 0; j < 86; j++) {
            float q = Repeat(j * 0.618f + clock * (rise || wait ? 1 : -1) * (wait ? 0.62f : 1.2f) * (0.8f + 0.2f * Sin(j)), 1);
            float x = Sin(21f * j + q * 1.8f) * (0.38f + 2.7f * Repeat(j * 0.37f, 1));
            var p = floor + new Vector3(x, q * (wait ? 4f : 16f), 0);
            Ray(p, rise || wait ? PI / 2 : -PI / 2, 0.12f + power * (0.76f + 0.62f * Cos(j)), 0.03f,
                j % 3 == 1 ? Lilac : Pearl, alpha * Sin(PI * q));
        }
        if (!wait) {
            for (int j = 0; j < 6; j++) {
                float width = (0.12f + j * j * 0.092f) * power;
                for (int i = 0; i <= 16; i++) {
                    float h = i * 1.2f;
                    Pair(floor + Vector3.up * h, Vector3.right * width * (1f + 0.27f * Sin(h + clock * 4f)),
                        j == 0 ? Pearl : Opal, alpha * power * (j == 0 ? 0.83f : 0.24f - j * 0.032f), i);
                }
            }
            Disk(heart, 3.9f, Opal, power * alpha);
            Disk(heart, 1.45f, Pearl, alpha * power * 0.83f, 0.14f);
            for (int j = 0; j < 4; j++)
                Ray(heart, PI * j / 2, j % 2 == 0 ? 3.6f : 5.3f, 0.15f, Pearl, alpha * power);
            Impact(floor + Vector3.up * 0.72f, rise ? (t - 0.32f) / 0.47f : (t - 0.57f) / 0.43f, 3.65f, Opal);
        }
        Submit();
    }
}
