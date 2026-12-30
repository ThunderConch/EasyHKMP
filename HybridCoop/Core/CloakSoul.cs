using UnityEngine;

namespace EasyHKMP.HybridCoop.Core;

// Keep the actual hero, physics and network transforms intact. Only the visual copy shrinks.
internal sealed class CloakSoul : MonoBehaviour {
    private static CloakSoul _active;
    internal static bool IsPassenger(Transform root) =>
        _active && _active._rider && (_active._rider == root || _active._rider.parent == root);

    private const float Duration = 0.94f;
    private SoulFlare _flare;
    private AudioSource _audio;
    private AudioClip _thud, _crack;
    private bool _ownsThud, _ownsCrack;
    private Transform _health;
    private Vector3 _before, _applied, _tail;
    private bool _shaking, _local;
    private float _left = 12f, _burst = 2f, _beat, _phase, _side;
    private Transform _carrier, _rider;
    private Renderer _body;
    private bool _wasHidden;
    private GameObject _root;
    private MeshRenderer _ghost;
    private Mesh _mesh;
    private Color32[] _colors;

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
        _flare = new SoulFlare(_root, _body);
        _side = Mathf.Sign(_carrier.lossyScale.x);
        _tail = _carrier.position + new Vector3(_side * 0.98f, 0.1f, -0.1f);
        var hero = HeroController.SilentInstance;
        var source = hero ? hero.GetComponent<AudioSource>() : null;
        if (source && source.outputAudioMixerGroup) {
            _audio = _root.AddComponent<AudioSource>();
            _audio.outputAudioMixerGroup = source.outputAudioMixerGroup;
            _audio.spatialBlend = 0f;
            var nativeThud = NativeFx.TryGetImpactTapClip();
            if (nativeThud) {
                _thud = nativeThud;
            } else {
                _thud = Sound(false);
                _ownsThud = true;
            }
            var nativeCrack = NativeFx.TryGetShadowDashClip();
            if (nativeCrack) {
                _crack = nativeCrack;
            } else {
                _crack = Sound(true);
                _ownsCrack = true;
            }
            if (animate) _audio.PlayOneShot(_crack, 0.32f);
        }
        _active = this;
        _body.forceRenderingOff = true;
        _start = Time.unscaledTime - (animate ? 0f : Duration);
        LateUpdate();
    }

    private static AudioClip Sound(bool burst) {
        const int rate = 24000;
        var samples = new float[burst ? 12000 : 6000];
        var noise = new System.Random(77);
        float low = 0;
        for (int i = 0; i < samples.Length; i++) {
            float t = i / (float)rate;
            float f = burst ? 205f : 95f;
            float wave = Mathf.Sin(6.283f * (48f * t + (f - 48f) * (1f - Mathf.Exp(-24f * t)) / 24f));
            low += 0.34f * ((float)noise.NextDouble() * 2f - 1f - low);
            samples[i] = Mathf.Min(t * 500f, 1f) * (wave * 0.68f + low * (burst ? 0.64f : 0.07f)) *
                Mathf.Exp(-t * (burst ? 12f : 26f));
        }
        var clip = AudioClip.Create("Cloak pulse", samples.Length, 1, rate, false);
        // Select the array overload without binding the newer Unity Span API on net472.
        typeof(AudioClip).GetMethod("SetData", new[] { typeof(float[]), typeof(int) })?
            .Invoke(clip, new object[] { samples, 0 });
        return clip;
    }

    internal void Pressure(float left, bool local) {
        _left = Mathf.Max(0, left);
        _local = local;
        if (left > 3.5f || _leaving) return;
        float p = Mathf.Clamp01(1f - left / 3.5f);
        // Integrate the accelerating pulse against the carrier clock, independent of frame rate.
        float phase = 0.99f + 3.5f * (1.3f * p + 1.1f * p * p * p);
        if ((int)phase > (int)_phase) {
            _beat = 1f;
            if (_audio) _audio.PlayOneShot(_thud, 0.32f + 0.42f * p);
        }
        _phase = phase;
        if (local && !_health && GameCameras.instance && GameCameras.instance.hudCanvas)
            _health = GameCameras.instance.hudCanvas.transform.Find("Health");
    }

    internal void Burst() {
        _burst = 0f;
        _phase = _beat = 0f;
        if (_audio) _audio.PlayOneShot(_crack, 0.85f);
    }

    private void RestoreMasks() {
        if (_shaking && _health && _health.localPosition == _applied) _health.localPosition = _before;
        _shaking = false;
    }

    private void Update() => RestoreMasks();

    internal void Release(Vector2 point) {
        if (!_root || !_rider || !_carrier) { Stop(); return; }
        RestoreMasks();
        _leaving = true;
        _beat = 0f;
        _left = 12f;
        _side = Mathf.Sign(_carrier.lossyScale.x);
        _origin = new Vector3(point.x, point.y, _rider.position.z);
        _start = Time.unscaledTime;
        if (_audio) {
            _audio.Stop();
            _audio.PlayOneShot(_crack, 0.28f);
        }
    }

    private void LateUpdate() {
        if (!_root || !_carrier || !_rider || !_body || !_rider.gameObject.activeInHierarchy ||
            !_carrier.gameObject.activeInHierarchy) { Stop(); return; }
        float t = Mathf.Clamp01((Time.unscaledTime - _start) / Duration);
        if (_leaving && t >= 1f) { Stop(); return; }
        float dt = Time.deltaTime;
        float clock = Time.time;
        float danger = Mathf.Clamp01(1f - _left / 3.5f);
        _beat = Mathf.Max(0, _beat - dt * (4.8f + danger * 2.5f));
        _burst += dt / 0.48f;
        if (_local && _health && _beat > 0 && dt > 0) {
            _before = _health.localPosition;
            _applied = _before + new Vector3(Mathf.Sin(clock * 104f), Mathf.Cos(clock * 83f), 0) *
                ((0.045f + 0.105f * danger) * _beat);
            _health.localPosition = _applied;
            _shaking = true;
        }
        if (!_leaving && t >= 1f) _side = Mathf.Sign(_carrier.lossyScale.x);
        var cloak = _carrier.position + new Vector3(_side * 0.36f, -0.46f, -0.1f);
        var target = _carrier.position + new Vector3(_side * 1.05f, 0.1f + Mathf.Sin(clock * 3.8f) * 0.13f, -0.1f);
        _tail = Vector3.MoveTowards(Vector3.Lerp(_tail, target, 1f - Mathf.Exp(-12f * dt)), target, dt * 1.8f);
        if ((_tail - target).sqrMagnitude > 9f) _tail = target;
        if (_leaving) _origin = _rider.position;
        float fade = _leaving ? Mathf.SmoothStep(0, 1, (t - 0.51f) / 0.46f) : 1f - Mathf.SmoothStep(0, 1, t / 0.41f);
        _ghost.enabled = fade > 0.001f;
        if (_ghost.enabled) {
            _ghost.transform.position = _origin + Vector3.up * (0.6f * (1f - fade));
            _ghost.transform.localScale = Vector3.Scale(_scale, new Vector3(fade, 0.45f + fade * 0.55f, 1));
            for (int i = 0; i < _colors.Length; i++)
                _colors[i] = new Color(0.82f + 0.18f * fade, 0.91f + 0.09f * fade, 1f, fade);
            _mesh.colors32 = _colors;
        }
        float emerge = _leaving ? 1f : Mathf.SmoothStep(0, 1, (t - 0.76f) / 0.24f);
        _flare.Draw(_origin + Vector3.up * 0.48f, Vector3.Lerp(cloak, _tail, emerge), t, _leaving,
            clock, danger, _beat, _burst, _side);
    }

    internal void Stop() {
        if (_active == this) _active = null;
        RestoreMasks();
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
        RestoreMasks();
        _flare?.Dispose();
        if (_ownsThud && _thud) Destroy(_thud);
        if (_ownsCrack && _crack) Destroy(_crack);
    }
}
