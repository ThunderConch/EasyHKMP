using System;
using UnityEngine;

namespace EasyHKMP.HybridCoop.Core;

// Unified Keyboard + Controller input helpers built on Hollow Knight's HeroActions so gamepad players
// can use every co-op feature without touching the keyboard or conflicting with Dreamgate/Spells.
//   - Carry / Accept:  Short tap G (<0.22s)  or  Up + QuickMap (LB/L1)
//   - Rider Dismount:  Short tap G (<0.22s)  or  Jump / Dash / Up + QuickMap
//   - Bench Warp:      Hold WarpKey (V)      or  Hold Down + QuickMap (LB/L1)
//   - Decline:         DeclineKey (N)        or  Down + QuickMap (LB/L1)
internal static class CoopInput {
    private const float CarryTapMaxSeconds = 0.22f;

    // Wired by HybridCoopManager in-game to block co-op hotkeys while ChatBox, UI InputField,
    // IMGUI text focus, or Pause Menu is active. Directly stubbable in HybridSmoke tests.
    internal static Func<bool> TextInputActiveProvider;
    internal static bool UseTapReleaseForCarryKey;

    private static float _gPressedAt = float.NegativeInfinity;
    private static int _consumedAcceptFrame = -1;
    private static int _consumedDeclineFrame = -1;

    private static HeroActions Actions => GameManager.UnsafeInstance?.inputHandler?.inputActions;

    internal static bool IsTextInputActive => TextInputActiveProvider?.Invoke() == true;

    internal static void ConsumeAccept() => _consumedAcceptFrame = Time.frameCount;
    internal static void ConsumeDecline() => _consumedDeclineFrame = Time.frameCount;

    internal static void ResetForTests() {
        TextInputActiveProvider = null;
        UseTapReleaseForCarryKey = false;
        _gPressedAt = float.NegativeInfinity;
        _consumedAcceptFrame = -1;
        _consumedDeclineFrame = -1;
    }

    internal static bool IsQuickMapComboActive() {
        if (IsTextInputActive) return false;
        var actions = Actions;
        return actions != null && actions.quickMap.IsPressed && (actions.down.IsPressed || actions.up.IsPressed);
    }

    internal static bool CarryPressed() {
        if (IsTextInputActive) {
            _gPressedAt = float.NegativeInfinity;
            return false;
        }
        var actions = Actions;
        if (actions != null && actions.up.IsPressed && actions.quickMap.WasPressed) {
            return true;
        }

        if (!UseTapReleaseForCarryKey) {
            return Input.GetKeyDown(KeyCode.G);
        }

        // Separate short G tap (<0.22s) for Carry from G hold (>=0.22s) for EmoteWheel.
        if (Input.GetKeyDown(KeyCode.G)) {
            _gPressedAt = Time.unscaledTime;
        }
        if (Input.GetKeyUp(KeyCode.G) && !float.IsNegativeInfinity(_gPressedAt)) {
            float held = Time.unscaledTime - _gPressedAt;
            _gPressedAt = float.NegativeInfinity;
            return held < CarryTapMaxSeconds;
        }
        return false;
    }

    internal static bool RiderHopOffPressed() {
        if (IsTextInputActive) return false;
        var actions = Actions;
        return actions != null && (actions.jump.WasPressed || actions.dash.WasPressed);
    }

    internal static bool WarpPressed(KeyCode warpKey) {
        if (IsTextInputActive) return false;
        var actions = Actions;
        return Input.GetKeyDown(warpKey) || (actions != null && actions.down.IsPressed && actions.quickMap.WasPressed);
    }

    internal static bool WarpHeld(KeyCode warpKey, out bool viaGamepad) {
        if (IsTextInputActive) {
            viaGamepad = false;
            return false;
        }
        if (Input.GetKey(warpKey)) {
            viaGamepad = false;
            return true;
        }
        var actions = Actions;
        if (actions != null && actions.down.IsPressed && actions.quickMap.IsPressed) {
            viaGamepad = true;
            return true;
        }
        viaGamepad = false;
        return false;
    }

    internal static bool AcceptPressed(KeyCode acceptKey) {
        if (IsTextInputActive || _consumedAcceptFrame == Time.frameCount) return false;
        var actions = Actions;
        return Input.GetKeyDown(acceptKey) || (actions != null && actions.up.IsPressed && actions.quickMap.WasPressed);
    }

    internal static bool DeclinePressed(KeyCode declineKey) {
        if (IsTextInputActive || _consumedDeclineFrame == Time.frameCount) return false;
        var actions = Actions;
        return Input.GetKeyDown(declineKey) || (actions != null && actions.down.IsPressed && actions.quickMap.WasPressed);
    }
}
