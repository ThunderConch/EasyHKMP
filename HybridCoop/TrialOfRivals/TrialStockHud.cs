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

    private int _prevRemoteStocks = 3;
    private int _shatterSlot = -1;
    private float _shatterTimer;
    private string _prepPrompt;
    private float _promptShownAt;
    private float _promptExpireAt;
    private int _lastPromptFrame = -2;

    internal bool PromptVisible => !string.IsNullOrEmpty(_prepPrompt) && _lastPromptFrame >= Time.frameCount - 1;

    internal bool Active { get; set; }
    internal int MaxStocks { get; set; } = 3;
    internal int LocalStocks { get; set; } = 3;
    internal int RemoteStocks { get; set; } = 3;
    internal int RemoteMasks { get; set; } = 9;
    internal bool LocalBossLocked { get; set; }
    internal string PrepPrompt {
        get => _prepPrompt;
        set {
            if (_prepPrompt != value) {
                _prepPrompt = value;
                _promptShownAt = Time.unscaledTime;
                _promptExpireAt = 0f;
                _lastPromptFrame = -2;
            }
        }
    }

    internal void ShowTransientPrompt(string text, float durationSeconds = 3.5f) {
        _prepPrompt = text;
        _promptShownAt = Time.unscaledTime;
        _promptExpireAt = Time.unscaledTime + Max(1f, durationSeconds);
        _lastPromptFrame = -2;
    }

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
                float a = TrialDiamondMask.EvaluateAlpha(dx, dy, filled);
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
        var gm = GameManager.UnsafeInstance;
        if (gm && (gm.isPaused || Hkmp.Ui.Chat.ChatBox.IsInventoryOpen())) return;

        float s = CoopHud.Scale;
        var old = GUI.color;

        // Optional non-combat offer whisper using Hollow Knight's serif CoopHud.DelayedWhisper (zero black boxes).
        if (!string.IsNullOrEmpty(_prepPrompt)) {
            if (_promptExpireAt > 0f && Time.unscaledTime >= _promptExpireAt) {
                _prepPrompt = null;
                _promptExpireAt = 0f;
            } else {
                const float delay = 0.25f;
                float elapsed = Time.unscaledTime - _promptShownAt;
                CoopHud.DelayedWhisper(_prepPrompt, elapsed, delay);
                // DelayedWhisper initially skips drawing while nearly transparent. Wait for half its 0.85s fade.
                if (elapsed >= delay + 0.425f) _lastPromptFrame = Time.frameCount;
            }
        }

        float hudOpacity = HudVisibility.GetOpacity();
        if (!Active || hudOpacity < 0.05f) {
            GUI.color = old;
            return;
        }

        _diamondTex ??= BuildDiamond(true);
        _diamondHollowTex ??= BuildDiamond(false);

        // Align with Hollow Knight's 16:9 HUD safe area on 21:9 ultrawide monitors.
        float safeInsetX = Max(0f, (Screen.width - Screen.height * (16f / 9f)) * 0.5f);

        // Top-left: local stock diamonds directly below the native mask row (Geo slot).
        float lx = safeInsetX + 112f * s;
        float ly = 86f * s;
        float dSize = 18f * s;
        float dGap = 24f * s;
        for (int i = 0; i < MaxStocks; i++) {
            bool lit = i < LocalStocks;
            GUI.color = lit
                ? new Color(0.95f, 0.99f, 1f, 0.92f * hudOpacity)
                : new Color(0.72f, 0.84f, 0.95f, 0.32f * hudOpacity);
            GUI.DrawTexture(new Rect(lx + i * dGap, ly, dSize, dSize), lit ? _diamondTex : _diamondHollowTex);
        }

        // Pure-white Soul Shield frame locking the local mask row while transformed into a Boss.
        // Dynamically sized to the player's actual total mask count (including Joni's Blessing + Lifeblood Heart/Core).
        if (LocalBossLocked) {
            var data = PlayerData.instance;
            int totalMasks = data != null
                ? Max(
                    (data.equippedCharm_27 ? Max(1, data.joniHealthBlue) : Clamp(data.maxHealth, 1, 14))
                        + (data.equippedCharm_8 ? 2 : 0) + (data.equippedCharm_9 ? 4 : 0),
                    Max(0, data.health) + Max(0, data.healthBlue))
                : 9;
            float shieldW = Clamp(totalMasks * 27.5f + 14f, 140f, 620f) * s;
            float pulse = 0.65f + 0.35f * Sin(Time.unscaledTime * 6f);
            var shieldRect = new Rect(safeInsetX + 102f * s, 26f * s, shieldW, 48f * s);
            float b = Max(1.5f, 2f * s);
            GUI.color = new Color(0.92f, 0.98f, 1f, 0.78f * pulse * hudOpacity);
            GUI.DrawTexture(new Rect(shieldRect.x, shieldRect.y, shieldRect.width, b), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(shieldRect.x, shieldRect.yMax - b, shieldRect.width, b), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(shieldRect.x, shieldRect.y, b, shieldRect.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(shieldRect.xMax - b, shieldRect.y, b, shieldRect.height), Texture2D.whiteTexture);
        }

        // Top-right: opponent stock diamonds ONLY (mirrored right-to-left).
        float rx = Screen.width - safeInsetX - 30f * s;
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

            float baseAlpha = (lit ? Lerp(0.55f, 1.0f, flashT) : 0.22f) * hudOpacity;
            GUI.color = lit
                ? new Color(0.96f, 0.99f, 1f, baseAlpha)
                : new Color(0.75f, 0.85f, 0.95f, baseAlpha);
            GUI.DrawTexture(new Rect(x, y, dSize, dSize), lit ? _diamondTex : _diamondHollowTex);

            if (i == _shatterSlot && flashT > 0.01f) {
                float p = 1f - flashT;
                float shardSize = dSize * (0.48f * flashT);
                float spread = p * 26f * s;
                GUI.color = new Color(1f, 1f, 1f, flashT * hudOpacity);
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
