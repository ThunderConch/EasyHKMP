using Hkmp.Ui.Resources;
using UnityEngine;

namespace Hkmp.Ui;

// Keep IMGUI notices on the same game font as the multiplayer menu without changing other mods' skins.
internal static class CoopHud {
    private static GUIStyle _box;
    private static GUIStyle _label;
    internal static float Scale => Mathf.Clamp(Mathf.Min(Screen.width / 960f, Screen.height / 540f), 1f, 2.5f);

    private static GUIStyle Style(ref GUIStyle cached, GUIStyle source, TextAnchor alignment) {
        cached ??= new GUIStyle(source) {
            alignment = alignment, wordWrap = true, richText = false,
            normal = { textColor = Color.white }
        };
        cached.font = UiFonts.HudFont;
        cached.fontSize = Mathf.RoundToInt(16f * Scale);
        return cached;
    }

    internal static void Label(string text) =>
        GUILayout.Label(text, Style(ref _label, GUI.skin.label, TextAnchor.MiddleLeft));

    private static GUIStyle _whisper;

    internal static void Whisper(string hint, float age) {
        var style = Style(ref _whisper, GUI.skin.label, TextAnchor.MiddleCenter);
        float alpha = age < 0f ? 0.9f : Mathf.SmoothStep(0f, 1f, Mathf.Min(age * 4f, (2f - age) * 2f));
        var rect = new Rect(0, Screen.height * 0.8f, Screen.width, 36f * Scale);
        var old = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, alpha);
        GUI.Label(rect, hint, style);
        rect.y -= 1.6f * Scale;
        GUI.color = new Color(0.9f, 0.97f, 1f, alpha);
        GUI.Label(rect, hint, style);
        GUI.color = old;
    }

    internal static void Box(Rect anchor, string text) {
        var style = Style(ref _box, GUI.skin.box, TextAnchor.MiddleCenter);
        var content = new GUIContent(text);
        var width = Mathf.Min(Screen.width - 16f, Mathf.Max(anchor.width * Scale, style.CalcSize(content).x + 24f * Scale));
        var height = Mathf.Max(anchor.height * Scale, style.CalcHeight(content, width) + 10f * Scale);
        var x = Mathf.Clamp(anchor.center.x - width / 2f, 8f, Screen.width - width - 8f);
        var y = Mathf.Clamp(anchor.y, 8f, Screen.height - height - 8f);
        GUI.Box(new Rect(x, y, width, height), content, style);
    }
}
