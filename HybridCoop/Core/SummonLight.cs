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
    private ParticleSystem _dust;
    private float _start, _wash;
    private bool _burstTriggered;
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
        _dust = NativeFx.SpawnFocusDust(transform, Vector3.zero, stage == Stage.Wait ? 18f : 42f);
        if (stage == Stage.Wait) {
            NativeFx.PlaySfx(NativeFx.TryGetFocusChargeClip(), 0.22f, 1.12f);
        } else if (stage == Stage.Rise) {
            NativeFx.PlaySfx(NativeFx.TryGetFocusChargeClip(), 0.46f, 1.04f);
        }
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

        var floor = _point + new Vector3(0, -0.72f, -0.18f);
        if (_dust) {
            _dust.transform.position = floor + Vector3.up * 0.25f;
            if (!waiting && t > 0.65f && _dust.isEmitting) _dust.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }
        if (!waiting && !_burstTriggered && ((rise && t >= 0.34f) || (!rise && t >= 0.56f))) {
            _burstTriggered = true;
            NativeFx.SpawnFocusBurst(_point + Vector3.up * 0.1f, rise ? 1.15f : 1.35f, 1.5f);
            if (rise) {
                NativeFx.PlaySfx(NativeFx.TryGetShadowDashClip(), 0.55f, 1.16f);
            } else {
                NativeFx.PlaySfx(NativeFx.TryGetFocusHealClip(), 0.72f, 0.96f);
                NativeFx.PlaySfx(NativeFx.TryGetImpactTapClip(), 0.34f, 0.88f);
            }
        }

        // Brief, subtle pure-white Soul gleam instead of a harsh cyan full-screen wash.
        _wash = waiting ? 0 : rise
            ? 0.18f * SmoothStep(0, 1, (t - 0.54f) / 0.38f) * (1 - SmoothStep(0, 1, (elapsed - 1.05f) / 0.34f))
            : 0.14f * Exp(-Pow((t - 0.58f) * 11f, 2));
        _flare.Gate(floor, elapsed, t, lift, waiting, rise);
    }

    private void OnGUI() {
        if (_wash < 0.001f || Event.current.type != EventType.Repaint) return;
        var color = GUI.color;
        GUI.color = new Color(0.96f, 0.99f, 1f, _wash);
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
    private void OnDestroy() {
        if (_dust) Destroy(_dust.gameObject);
        _flare?.Dispose();
    }
}

internal sealed partial class SoulFlare {
    internal void Gate(Vector3 floor, float clock, float t, float lift, bool wait, bool rise) {
        BeginFrame();
        float pulse = Sin(clock * 3.4f);
        float alpha = wait
            ? 0.62f * SmoothStep(0f, 1f, clock * 3.5f)
            : rise
                ? 1f - SmoothStep(0f, 1f, (clock - 1.02f) * 2.8f)
                : 1f - SmoothStep(0f, 1f, (t - 0.62f) / 0.38f);
        float power = wait
            ? 0.24f + 0.05f * pulse
            : rise
                ? SmoothStep(0f, 1f, t * 1.85f)
                : 1f - SmoothStep(0f, 1f, (t - 0.55f) * 2.8f);
        var heart = floor + Vector3.up * (0.86f + lift);
        float r = (1.55f + 0.08f * pulse + power * 0.42f) * (rise ? SmoothStep(0f, 1f, t * 4.5f) : 1f);

        // Soft Void shadow cushion on the ground so white Soul light reads clearly on any floor.
        Glow(floor + Vector3.up * 0.4f, 2.8f, Ink, alpha * 0.34f, 0.42f);
        Glow(floor + Vector3.up * 0.06f, r * 1.35f, Mist, alpha * (0.28f + 0.22f * power), 0.26f);

        // Two delicate perspective-foreshortened painterly halos on the floor.
        Halo(floor + Vector3.up * 0.05f, r, Pearl, alpha * (0.55f + 0.3f * power), 0.24f, clock * 0.35f);
        Halo(floor + Vector3.up * 0.05f, r * 0.72f, Blue, alpha * (0.42f + 0.22f * power), 0.24f, -clock * 0.48f);

        // 4 subtle rising silk wisps curling gracefully upward around the pillar.
        for (int j = 0; j < 4; j++) {
            float height = wait ? 3.2f : 15f;
            var color = j % 2 == 0 ? Pearl : Blue;
            for (int i = 0; i <= 40; i++) {
                float u = i / 40f;
                float h = u * height;
                float a = j * (PI * 0.5f) + h * (j % 2 == 0 ? 0.52f : -0.44f) + clock * (rise ? -2.8f : 2.8f);
                float radius = (0.82f + 0.22f * Sin(h * 0.65f + clock * 2.2f)) * (1f - 0.18f * u);
                float x = Cos(a) * radius;
                var p = floor + new Vector3(x, h, 0f);
                float env = SmoothStep(0f, 0.12f, u) * Pow(1f - u, 1.35f);
                float w = (0.045f + 0.065f * power) * (1f - 0.55f * u);
                RibbonPoint(_light, p, Vector3.right * w, color,
                    alpha * (0.22f + 0.58f * power) * env * (0.65f + 0.35f * Sin(a)), u, i);
            }
        }

        // Restrained drifting Soul motes (complements the native Focus Dust particles).
        int moteCount = wait ? 12 : 22;
        for (int j = 0; j < moteCount; j++) {
            float speed = (wait ? 0.48f : 0.95f) * (0.8f + 0.2f * Sin(j * 1.7f));
            float q = Repeat(j * 0.618f + clock * (rise || wait ? 1f : -1f) * speed, 1f);
            float x = Sin(17f * j + q * 1.6f) * (0.28f + 1.15f * Repeat(j * 0.37f, 1f));
            var p = floor + new Vector3(x, q * (wait ? 3.4f : 14f), 0f);
            float env = Sin(PI * q);
            var col = j % 3 == 0 ? Blue : Pearl;
            Streak(p, rise || wait ? PI * 0.5f : -PI * 0.5f,
                0.18f + power * (0.42f + 0.28f * Cos(j)), 0.032f, col, alpha * env * 0.68f);
        }

        if (!wait) {
            // Soft, feathered Additive vertical Soul pillar (outer mist shaft + inner pure-white core).
            for (int layerIdx = 0; layerIdx < 2; layerIdx++) {
                bool inner = layerIdx == 1;
                float baseW = (inner ? 0.34f : 1.15f) * power;
                var col = inner ? Pearl : Mist;
                float baseAlpha = alpha * power * (inner ? 0.52f : 0.26f);
                for (int i = 0; i <= 18; i++) {
                    float u = i / 18f;
                    float h = u * 16.5f;
                    float breathe = 1f + 0.12f * Sin(h * 0.6f + clock * 3.2f);
                    float env = SmoothStep(0f, 0.08f, u) * SmoothStep(1f, 0.15f, u);
                    RibbonPoint(_light, floor + Vector3.up * h, Vector3.right * (baseW * breathe),
                        col, baseAlpha * env, u, i);
                }
            }

            Glow(heart, 2.25f, Blue, power * alpha * 0.55f);
            Glow(heart, 0.98f, Pearl, alpha * power * 0.85f);
            for (int j = 0; j < 4; j++) {
                Streak(heart, PI * j * 0.5f, j % 2 == 0 ? 1.85f : 2.95f, 0.11f, Pearl, alpha * power * 0.78f);
            }
            Impact(floor + Vector3.up * 0.68f, rise ? (t - 0.32f) / 0.47f : (t - 0.57f) / 0.43f, 2.45f, Blue);
        }
        Submit();
    }
}
