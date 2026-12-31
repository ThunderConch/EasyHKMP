using Hkmp.Ui.Resources;
using UnityEngine;

namespace Hkmp.Ui;

// Keep IMGUI notices on the same game font as the multiplayer menu without changing other mods' skins.
// Follows Hollow Knight's native "shimmer first, whisper only if unacted" pattern (like the Focus prompt).
internal static class CoopHud {
    private static GUIStyle _box;
    private static GUIStyle _label;
    private static GUIStyle _header;
    private static GUIStyle _toggle;
    private static GUIStyle _whisper;
    private static GUIStyle _caption;
    private static Texture2D _glowTex;

    internal static float Scale => Mathf.Clamp(Mathf.Min(Screen.width / 960f, Screen.height / 540f), 1f, 2.5f);

    private static GUIStyle Style(ref GUIStyle cached, GUIStyle source, TextAnchor alignment, float sizeMult = 1f) {
        cached ??= new GUIStyle(source) {
            alignment = alignment, wordWrap = true, richText = false,
            normal = { textColor = Color.white }
        };
        cached.font = UiFonts.HudFont;
        cached.fontSize = Mathf.RoundToInt(16f * sizeMult * Scale);
        return cached;
    }

    private static Texture2D GetGlowTex() {
        if (_glowTex) return _glowTex;
        const int size = 32;
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++) {
            for (int x = 0; x < size; x++) {
                float dx = (x + 0.5f) / size * 2f - 1f;
                float dy = (y + 0.5f) / size * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float a = r >= 1f ? 0f : Mathf.SmoothStep(1f, 0f, r) * Mathf.Exp(-2.8f * r * r);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255));
            }
        }
        _glowTex = new Texture2D(size, size, TextureFormat.RGBA32, false) {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };
        _glowTex.SetPixels32(pixels);
        _glowTex.Apply(false, true);
        return _glowTex;
    }

    internal static void Label(string text) =>
        GUILayout.Label(text, Style(ref _label, GUI.skin.label, TextAnchor.MiddleLeft));

    internal static void Header(string text) {
        var style = Style(ref _header, GUI.skin.label, TextAnchor.MiddleCenter, 1.08f);
        style.font = UiFonts.MenuFont ?? UiFonts.HudFont;
        GUILayout.Label(text, style);
        var line = GUILayoutUtility.GetRect(1f, 2f * Scale, GUILayout.ExpandWidth(true));
        var old = GUI.color;
        GUI.color = PanelStyle.LineColor;
        GUI.DrawTexture(line, Texture2D.whiteTexture);
        GUI.color = old;
        GUILayout.Space(6f * Scale);
    }

    internal static bool Toggle(bool value, string text) {
        var style = Style(ref _toggle, GUI.skin.toggle, TextAnchor.MiddleLeft);
        return GUILayout.Toggle(value, "  " + text, style);
    }

    // Ink & Soul horizontal slider (Void track + Soul fill + luminous ivory thumb, zero default Unity grey bar).
    internal static float Slider(float value, float min, float max, float step = 0.1f) {
        float s = Scale;
        var rect = GUILayoutUtility.GetRect(1f, 20f * s, GUILayout.ExpandWidth(true));
        int id = GUIUtility.GetControlID(FocusType.Passive, rect);
        float t = Mathf.Clamp01((value - min) / Mathf.Max(0.0001f, max - min));
        var ev = Event.current;
        if (ev != null) {
            if (ev.type == EventType.MouseDown && rect.Contains(ev.mousePosition)) {
                GUIUtility.hotControl = id;
                t = Mathf.Clamp01((ev.mousePosition.x - rect.x) / Mathf.Max(1f, rect.width));
                ev.Use();
            } else if (ev.type == EventType.MouseDrag && GUIUtility.hotControl == id) {
                t = Mathf.Clamp01((ev.mousePosition.x - rect.x) / Mathf.Max(1f, rect.width));
                ev.Use();
            } else if (ev.type == EventType.MouseUp && GUIUtility.hotControl == id) {
                GUIUtility.hotControl = 0;
                ev.Use();
            }
        }

        float trackH = Mathf.Max(3f, 3.5f * s);
        float cy = rect.y + rect.height * 0.5f;
        var old = GUI.color;
        GUI.color = new Color(0.88f, 0.94f, 1f, 0.22f);
        GUI.DrawTexture(new Rect(rect.x, cy - trackH * 0.5f, rect.width, trackH), Texture2D.whiteTexture);
        GUI.color = new Color(0.88f, 0.96f, 1f, 0.88f);
        GUI.DrawTexture(new Rect(rect.x, cy - trackH * 0.5f, rect.width * t, trackH), Texture2D.whiteTexture);
        float thumbR = 6.5f * s;
        float tx = rect.x + rect.width * t;
        GUI.color = new Color(0.95f, 0.99f, 1f, 0.96f);
        GUI.DrawTexture(new Rect(tx - thumbR, cy - thumbR, thumbR * 2f, thumbR * 2f), GetGlowTex());
        GUI.color = old;

        float raw = Mathf.Lerp(min, max, t);
        if (step > 0f) raw = Mathf.Round(raw / step) * step;
        return Mathf.Clamp(raw, min, max);
    }

    // Draws a Hollow Knight Void-ink translucent panel with a crisp 1px Soul-ivory border matching PanelStyle.
    internal static void DrawPanel(Rect rect) {
        var old = GUI.color;
        GUI.color = PanelStyle.BackgroundColor;
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = PanelStyle.LineColor;
        float b = Mathf.Max(1f, Mathf.Round(Scale));
        GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, b), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(rect.x, rect.yMax - b, rect.width, b), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(rect.x, rect.y, b, rect.height), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(rect.xMax - b, rect.y, b, rect.height), Texture2D.whiteTexture);
        GUI.color = old;
    }

    internal static void Whisper(string hint, float age) {
        var style = Style(ref _whisper, GUI.skin.label, TextAnchor.MiddleCenter);
        float alpha = age < 0f ? 0.9f : Mathf.SmoothStep(0f, 1f, Mathf.Min(age * 4f, (2f - age) * 2f));
        DrawWhisper(hint, alpha, Screen.height * 0.82f, style);
    }

    // Stays completely invisible while elapsed < delay; if the player hasn't acted, gently fades in
    // with a slow breathing pulse—mirroring Hollow Knight's delayed Focus tutorial prompt.
    internal static void DelayedWhisper(string hint, float elapsed, float delay = 3.5f) {
        if (elapsed < delay || string.IsNullOrEmpty(hint)) return;
        float fadeIn = Mathf.SmoothStep(0f, 1f, (elapsed - delay) / 0.85f);
        float breathe = 0.78f + 0.22f * Mathf.Sin((elapsed - delay) * 2.4f);
        var style = Style(ref _whisper, GUI.skin.label, TextAnchor.MiddleCenter);
        DrawWhisper(hint, fadeIn * breathe * 0.92f, Screen.height * 0.82f, style);
    }

    private static void DrawWhisper(string hint, float alpha, float y, GUIStyle style) {
        if (alpha < 0.01f) return;
        var rect = new Rect(0f, y, Screen.width, 36f * Scale);
        var old = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, alpha * 0.85f);
        GUI.Label(rect, hint, style);
        rect.y -= 1.5f * Scale;
        GUI.color = new Color(0.95f, 0.98f, 1f, alpha);
        GUI.Label(rect, hint, style);
        GUI.color = old;
    }

    // Soft shimmering Soul orb beacon (no grey IMGUI box), optionally paired with a delicate serif caption.
    internal static void Beacon(Vector2 center, float elapsed, float urgency = 0f, string caption = null, bool captionLeft = false) {
        float s = Scale;
        float speed = 3.2f + urgency * 4.5f;
        float pulse = 0.5f + 0.5f * Mathf.Sin(elapsed * speed);
        float fadeIn = Mathf.SmoothStep(0f, 1f, elapsed * 3f);
        float outerR = (16f + 6f * pulse) * s;
        float innerR = (7.5f + 2.5f * pulse) * s;
        var glow = GetGlowTex();
        var old = GUI.color;

        GUI.color = new Color(0.72f, 0.88f, 1f, fadeIn * (0.42f + 0.32f * pulse));
        GUI.DrawTexture(new Rect(center.x - outerR, center.y - outerR, outerR * 2f, outerR * 2f), glow);
        GUI.color = new Color(1f, 1f, 1f, fadeIn * (0.78f + 0.22f * pulse));
        GUI.DrawTexture(new Rect(center.x - innerR, center.y - innerR, innerR * 2f, innerR * 2f), glow);

        if (!string.IsNullOrEmpty(caption)) {
            var align = captionLeft ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft;
            var style = Style(ref _caption, GUI.skin.label, align, 0.92f);
            float w = 260f * s;
            float h = 28f * s;
            float x = captionLeft ? center.x - outerR - w - 6f * s : center.x + outerR + 6f * s;
            float y = center.y - h * 0.5f;
            float ca = fadeIn * (0.78f + 0.16f * pulse);
            GUI.color = new Color(0f, 0f, 0f, ca * 0.85f);
            GUI.Label(new Rect(x, y + 1.4f * s, w, h), caption, style);
            GUI.color = new Color(0.95f, 0.98f, 1f, ca);
            GUI.Label(new Rect(x, y, w, h), caption, style);
        }
        GUI.color = old;
    }

    // Minimal luminous Soul filament progress bar (used during bench warp channeling instead of a box).
    internal static void SoulBar(float progress) {
        float s = Scale;
        float w = 150f * s;
        float h = 3f * s;
        float x = (Screen.width - w) * 0.5f;
        float y = Screen.height * 0.83f;
        float p = Mathf.Clamp01(progress);
        var glow = GetGlowTex();
        var old = GUI.color;

        GUI.color = new Color(0.04f, 0.06f, 0.12f, 0.55f);
        GUI.DrawTexture(new Rect(x, y, w, h), Texture2D.whiteTexture);
        GUI.color = new Color(0.88f, 0.96f, 1f, 0.92f);
        GUI.DrawTexture(new Rect(x, y, w * p, h), Texture2D.whiteTexture);
        float tipR = 11f * s;
        GUI.color = new Color(1f, 1f, 1f, 0.85f);
        GUI.DrawTexture(new Rect(x + w * p - tipR, y + h * 0.5f - tipR, tipR * 2f, tipR * 2f), glow);
        GUI.color = old;
    }

    internal static void Box(Rect anchor, string text) {
        var style = Style(ref _box, GUI.skin.label, TextAnchor.MiddleCenter);
        var content = new GUIContent(text);
        var width = Mathf.Min(Screen.width - 16f, Mathf.Max(anchor.width * Scale, style.CalcSize(content).x + 28f * Scale));
        var height = Mathf.Max(anchor.height * Scale, style.CalcHeight(content, width) + 14f * Scale);
        var x = Mathf.Clamp(anchor.center.x - width / 2f, 8f, Screen.width - width - 8f);
        var y = Mathf.Clamp(anchor.y, 8f, Screen.height - height - 8f);
        var rect = new Rect(x, y, width, height);
        DrawPanel(rect);
        GUI.Label(rect, content, style);
    }
}
