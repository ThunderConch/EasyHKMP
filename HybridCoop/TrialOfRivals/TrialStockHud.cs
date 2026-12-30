using Hkmp.Ui;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EasyHKMP.HybridCoop.TrialOfRivals;

// Minimal zero-text combat HUD for Trial of Rivals:
// - Top-left (below local masks, Geo slot): local stock diamonds (◆ ◆ ◇) + dynamic Soul Shield
//   border scaling to actual mask count (including Joni's Blessing) when Boss-locked.
// - Top-right: opponent's remaining stock diamonds ONLY (quiet 0.55 alpha at rest; bright flash +
//   4 shatter shards when a stock breaks; micro-tremor when opponent is at 1~2 masks).
// - Non-combat prep/offer banner (Ink & Soul minimal text, zero grey boxes) only before fight starts.
internal sealed class TrialStockHud : MonoBehaviour {
    private static Texture2D _diamondTex;
    private static Texture2D _diamondHollowTex;
    private static GUIStyle _promptStyle;

    private int _prevRemoteStocks = 3;
    private int _shatterSlot = -1;
    private float _shatterTimer;

    internal bool Active { get; set; }
    internal int MaxStocks { get; set; } = 3;
    internal int LocalStocks { get; set; } = 3;
    internal int RemoteStocks { get; set; } = 3;
    internal int RemoteMasks { get; set; } = 9;
    internal bool LocalBossLocked { get; set; }
    internal string PrepPrompt { get; set; }

    internal void ResetTracker(int stocks) {
        _prevRemoteStocks = stocks;
        _shatterSlot = -1;
        _shatterTimer = 0f;
    }

    private void Update() {
        if (!Active) return;
        if (RemoteStocks < _prevRemoteStocks) {
            _shatterSlot = RemoteStocks;
            _shatterTimer = 0.45f;
        }
        _prevRemoteStocks = RemoteStocks;
        if (_shatterTimer > 0f) {
            _shatterTimer = Max(0f, _shatterTimer - Time.unscaledDeltaTime);
        }
    }

    private static Texture2D BuildDiamond(bool filled) {
        const int size = 32;
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++) {
            for (int x = 0; x < size; x++) {
                float dx = Abs((x + 0.5f) / size * 2f - 1f);
                float dy = Abs((y + 0.5f) / size * 2f - 1f);
                float d = dx + dy;
                float a = filled
                    ? SmoothStep(0.95f, 0.78f, d)
                    : SmoothStep(0.95f, 0.82f, d) * SmoothStep(0.56f, 0.68f, d);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Clamp(RoundToInt(a * 255f), 0, 255));
            }
        }
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };
        tex.SetPixels32(pixels);
        tex.Apply(false, true);
        return tex;
    }

    private void OnGUI() {
        if (Event.current.type != EventType.Repaint) return;

        float s = CoopHud.Scale;
        var old = GUI.color;

        // Optional non-combat offer / ready prompt (only shown before the match begins).
        if (!string.IsNullOrEmpty(PrepPrompt)) {
            _promptStyle ??= new GUIStyle(GUI.skin.label) {
                alignment = TextAnchor.MiddleCenter,
                fontStyle = FontStyle.Bold,
                richText = false
            };
            _promptStyle.fontSize = RoundToInt(17f * s);
            float w = 520f * s;
            float h = 34f * s;
            var rect = new Rect((Screen.width - w) * 0.5f, 44f * s, w, h);
            GUI.color = new Color(0.05f, 0.06f, 0.09f, 0.72f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = new Color(0.92f, 0.97f, 1f, 0.95f);
            GUI.Label(rect, PrepPrompt, _promptStyle);
        }

        if (!Active) {
            GUI.color = old;
            return;
        }

        _diamondTex ??= BuildDiamond(true);
        _diamondHollowTex ??= BuildDiamond(false);

        // Top-left: local stock diamonds directly below the native mask row (Geo slot).
        float lx = 112f * s;
        float ly = 86f * s;
        float dSize = 18f * s;
        float dGap = 24f * s;
        for (int i = 0; i < MaxStocks; i++) {
            bool lit = i < LocalStocks;
            GUI.color = lit ? new Color(0.95f, 0.99f, 1f, 0.92f) : new Color(0.72f, 0.84f, 0.95f, 0.32f);
            GUI.DrawTexture(new Rect(lx + i * dGap, ly, dSize, dSize), lit ? _diamondTex : _diamondHollowTex);
        }

        // Pure-white Soul Shield frame locking the local mask row while transformed into a Boss.
        // Dynamically sized to the player's actual total mask count (including Joni's Blessing).
        if (LocalBossLocked) {
            var data = PlayerData.instance;
            int totalMasks = data != null
                ? (data.equippedCharm_27 ? Max(1, data.joniHealthBlue) : Clamp(data.maxHealth, 1, 14))
                : 9;
            float shieldW = Clamp(totalMasks * 27.5f + 14f, 140f, 430f) * s;
            float pulse = 0.65f + 0.35f * Sin(Time.unscaledTime * 6f);
            var shieldRect = new Rect(102f * s, 26f * s, shieldW, 48f * s);
            float b = Max(1.5f, 2f * s);
            GUI.color = new Color(0.92f, 0.98f, 1f, 0.78f * pulse);
            GUI.DrawTexture(new Rect(shieldRect.x, shieldRect.y, shieldRect.width, b), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(shieldRect.x, shieldRect.yMax - b, shieldRect.width, b), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(shieldRect.x, shieldRect.y, b, shieldRect.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(shieldRect.xMax - b, shieldRect.y, b, shieldRect.height), Texture2D.whiteTexture);
        }

        // Top-right: opponent stock diamonds ONLY (mirrored right-to-left).
        float rx = Screen.width - 30f * s;
        float ry = 36f * s;
        float flashT = Clamp01(_shatterTimer / 0.45f);
        bool opponentCritical = RemoteMasks is >= 1 and <= 2 && RemoteStocks > 0;

        for (int i = 0; i < MaxStocks; i++) {
            bool lit = i < RemoteStocks;
            float x = rx - (i + 1) * dGap;
            float y = ry;

            if (opponentCritical && i == RemoteStocks - 1) {
                x += Sin(Time.unscaledTime * 54f) * 1.6f * s;
                y += Cos(Time.unscaledTime * 63f) * 1.3f * s;
            }

            float baseAlpha = lit ? Lerp(0.55f, 1.0f, flashT) : 0.22f;
            GUI.color = lit
                ? new Color(0.96f, 0.99f, 1f, baseAlpha)
                : new Color(0.75f, 0.85f, 0.95f, baseAlpha);
            GUI.DrawTexture(new Rect(x, y, dSize, dSize), lit ? _diamondTex : _diamondHollowTex);

            if (i == _shatterSlot && flashT > 0.01f) {
                float p = 1f - flashT;
                float shardSize = dSize * (0.48f * flashT);
                float spread = p * 26f * s;
                GUI.color = new Color(1f, 1f, 1f, flashT);
                GUI.DrawTexture(new Rect(x - 3f * s, y - 3f * s, dSize + 6f * s, dSize + 6f * s), _diamondTex);
                for (int k = 0; k < 4; k++) {
                    float ang = k * (PI * 0.5f) + 0.65f;
                    float sx = x + dSize * 0.5f + Cos(ang) * spread - shardSize * 0.5f;
                    float sy = y + dSize * 0.5f + Sin(ang) * spread - shardSize * 0.5f;
                    GUI.DrawTexture(new Rect(sx, sy, shardSize, shardSize), _diamondTex);
                }
            }
        }

        GUI.color = old;
    }
}
