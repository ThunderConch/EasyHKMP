using EasyHKMP.HybridCoop.Core;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EasyHKMP.HybridCoop.Revive;

// "Approaching Light in the Dark" — diegetic waiting experience during King's Pass first encounter.
// - Dormant Guest: soft Void edge vignette + a pure-white Soul glow on the screen edge facing the Host
//   that brightens and pulses faster as the Host approaches, dissolving in a white flash upon awakening.
// - Host (if > 10s without reaching the Guest): subtle Soul edge shimmer guiding their eye toward the Guest.
internal sealed class AwakeningOverlay : MonoBehaviour {
    private static Texture2D _vignetteTex;
    private static Texture2D _edgeGlowTex;

    private float _vignetteAlpha;
    private float _wakeFlash;
    private bool _wasAwakening;
    private float _hostWaitingSince = -1f;

    private static Texture2D GetVignetteTex() {
        if (_vignetteTex) return _vignetteTex;
        const int size = 64;
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++) {
            for (int x = 0; x < size; x++) {
                float dx = (x + 0.5f) / size * 2f - 1f;
                float dy = (y + 0.5f) / size * 2f - 1f;
                float r = Sqrt(dx * dx + dy * dy);
                float a = VfxMath.AwakeningVignetteAlpha(r);
                pixels[y * size + x] = new Color32(4, 5, 12, (byte)Clamp(RoundToInt(a * 225f), 0, 255));
            }
        }
        _vignetteTex = new Texture2D(size, size, TextureFormat.RGBA32, false) {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };
        _vignetteTex.SetPixels32(pixels);
        _vignetteTex.Apply(false, true);
        return _vignetteTex;
    }

    private static Texture2D GetEdgeGlowTex() {
        if (_edgeGlowTex) return _edgeGlowTex;
        const int size = 64;
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++) {
            for (int x = 0; x < size; x++) {
                float u = (x + 0.5f) / size; // 0 = screen edge, 1 = inward fade
                float dy = (y + 0.5f) / size * 2f - 1f;
                float radial = SmoothStep(1f, 0f, Sqrt(u * u * 1.15f + dy * dy * 0.85f));
                float a = radial * radial * Exp(-1.6f * u);
                pixels[y * size + x] = new Color32(245, 251, 255, (byte)Clamp(RoundToInt(a * 255f), 0, 255));
            }
        }
        _edgeGlowTex = new Texture2D(size, size, TextureFormat.RGBA32, false) {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };
        _edgeGlowTex.SetPixels32(pixels);
        _edgeGlowTex.Apply(false, true);
        return _edgeGlowTex;
    }

    private void Update() {
        var downed = HybridCoopManager.Instance?.Downed;
        bool awakening = downed != null && downed.IsAwakening;
        float dt = Time.unscaledDeltaTime;

        if (_wasAwakening && !awakening) {
            _wakeFlash = 0.55f;
        }
        _wasAwakening = awakening;

        _vignetteAlpha = MoveTowards(_vignetteAlpha, awakening ? 0.88f : 0f, dt * (awakening ? 1.4f : 2.6f));
        _wakeFlash = MoveTowards(_wakeFlash, 0f, dt * 1.45f);

        bool partnerAwakening = downed != null && downed.IsPartnerAwakening;
        if (partnerAwakening) {
            if (_hostWaitingSince < 0f) _hostWaitingSince = Time.unscaledTime;
        } else {
            _hostWaitingSince = -1f;
        }
    }

    private void OnGUI() {
        if (Event.current.type != EventType.Repaint) return;
        var old = GUI.color;

        if (_vignetteAlpha > 0.005f) {
            GUI.color = new Color(1f, 1f, 1f, _vignetteAlpha);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), GetVignetteTex());
            DrawApproachingLight(forGuest: true, _vignetteAlpha);
        } else if (_hostWaitingSince >= 0f && Time.unscaledTime - _hostWaitingSince >= 10f) {
            float fade = SmoothStep(0f, 1f, (Time.unscaledTime - _hostWaitingSince - 10f) / 1.5f);
            DrawApproachingLight(forGuest: false, fade * 0.65f);
        }

        if (_wakeFlash > 0.005f) {
            GUI.color = new Color(0.96f, 0.99f, 1f, _wakeFlash);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
        }

        GUI.color = old;
    }

    private static void DrawApproachingLight(bool forGuest, float strength) {
        var hero = HeroController.SilentInstance;
        var coop = HybridCoopManager.Instance;
        if (!hero || coop == null) return;

        Vector3? partnerPos = null;
        if (coop.Transport is EasyHKMPTransportAdapter adapter) {
            var partner = adapter.ClientManager.GetPlayer(coop.Transport.PartnerPlayerId);
            if (partner?.IsInLocalScene == true && partner.PlayerObject) {
                partnerPos = partner.PlayerObject.transform.position;
            }
        }
        if (!partnerPos.HasValue) return;

        Vector3 delta = partnerPos.Value - hero.transform.position;
        float dist = delta.magnitude;
        bool onRight = delta.x >= 0f;
        // Brighter and faster heartbeat as the rescuer draws near.
        float proximity = forGuest ? Clamp01(1f - (dist - 3f) / 22f) : 0.45f;
        float speed = 2.4f + proximity * 3.8f;
        float pulse = 0.65f + 0.35f * Sin(Time.unscaledTime * speed);
        float alpha = strength * (0.28f + 0.58f * proximity) * pulse;

        float w = Screen.width * (0.16f + 0.14f * proximity);
        float h = Screen.height * (0.58f + 0.22f * proximity);
        float y = (Screen.height - h) * 0.5f;
        var tex = GetEdgeGlowTex();

        GUI.color = new Color(0.86f, 0.95f, 1f, alpha);
        if (onRight) {
            // Flip horizontally so u=0 sits on the right screen edge.
            GUI.DrawTextureWithTexCoords(new Rect(Screen.width - w, y, w, h), tex, new Rect(1f, 0f, -1f, 1f));
        } else {
            GUI.DrawTexture(new Rect(0f, y, w, h), tex);
        }
    }
}
