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
    // Wired to true while an irreversible NPC branch vote toast is awaiting confirmation so
    // gamepad Up+QuickMap cannot simultaneously trigger Boss Summon / Carry and approve the vote.
    internal static Func<bool> ExclusivePromptActiveProvider;
    // A summon owns the shared buttons, but must not block the manager's crossed-offer arbitration.
    internal static Func<bool> SummonPromptActiveProvider;
    internal static bool UseTapReleaseForCarryKey;

    private static float _gPressedAt = float.NegativeInfinity;
    private static int _carryTapFrame = -1;
    private static int _consumedCarryFrame = -1;
    private static int _consumedAcceptFrame = -1;
    private static int _consumedDeclineFrame = -1;

    private static HeroActions Actions => GameManager.UnsafeInstance?.inputHandler?.inputActions;

    internal static bool IsTextInputActive => TextInputActiveProvider?.Invoke() == true;
    internal static bool IsExclusivePromptActive => ExclusivePromptActiveProvider?.Invoke() == true;
    internal static bool IsSummonPromptActive => SummonPromptActiveProvider?.Invoke() == true;
    internal static bool IsCarryBlocked => IsExclusivePromptActive || IsSummonPromptActive;
    internal static bool IsVoteInputBlocked => IsSummonPromptActive ||
        _consumedDeclineFrame == Time.frameCount || _consumedAcceptFrame == Time.frameCount;

    internal static void ConsumeAccept() {
        _consumedAcceptFrame = Time.frameCount;
        _consumedCarryFrame = Time.frameCount;
    }

    internal static void ConsumeCarry() {
        _consumedCarryFrame = Time.frameCount;
        _consumedAcceptFrame = Time.frameCount;
    }

    internal static void ConsumeDecline() => _consumedDeclineFrame = Time.frameCount;

    internal static void ResetForTests() {
        TextInputActiveProvider = null;
        ExclusivePromptActiveProvider = null;
        SummonPromptActiveProvider = null;
        UseTapReleaseForCarryKey = false;
        _gPressedAt = float.NegativeInfinity;
        _carryTapFrame = -1;
        _consumedCarryFrame = -1;
        _consumedAcceptFrame = -1;
        _consumedDeclineFrame = -1;
    }

    internal static bool IsQuickMapComboActive() {
        if (IsTextInputActive) return false;
        var actions = Actions;
        return actions != null && actions.quickMap.IsPressed && (actions.down.IsPressed || actions.up.IsPressed);
    }

    internal static bool CarryPressed() {
        if (IsTextInputActive || IsCarryBlocked) {
            _gPressedAt = float.NegativeInfinity;
            return false;
        }
        if (_consumedCarryFrame == Time.frameCount || _consumedAcceptFrame == Time.frameCount) {
            return false;
        }
        var actions = Actions;
        if (actions != null && actions.up.IsPressed && actions.quickMap.WasPressed) {
            return true;
        }

        if (!UseTapReleaseForCarryKey) {
            return Input.GetKeyDown(KeyCode.G);
        }

        // Separate short G tap (<0.22s) for Carry/Entrance Summon from G hold (>=0.22s) for EmoteWheel.
        // Cache the detected tap for the entire frame so whichever handler (BossSummon vs Carry)
        // actually acts can consume it via ConsumeCarry() regardless of Update() order.
        if (Input.GetKeyDown(KeyCode.G)) {
            _gPressedAt = Time.unscaledTime;
        }
        if (Input.GetKeyUp(KeyCode.G) && !float.IsNegativeInfinity(_gPressedAt)) {
            float held = Time.unscaledTime - _gPressedAt;
            _gPressedAt = float.NegativeInfinity;
            if (held < CarryTapMaxSeconds) {
                _carryTapFrame = Time.frameCount;
            }
        }
        return _carryTapFrame == Time.frameCount;
    }

    internal static bool RiderHopOffPressed() {
        if (IsTextInputActive) return false;
        var actions = Actions;
        return actions != null && (actions.jump.WasPressed || actions.dash.WasPressed);
    }

    // Down + QuickMap also declines prompts. Guard both Update orders and stop an
    // existing channel before a prompt can turn the same press into a teleport.
    private static bool IsWarpBlocked => IsTextInputActive || IsCarryBlocked ||
        _consumedDeclineFrame == Time.frameCount || _consumedAcceptFrame == Time.frameCount;

    internal static bool WarpPressed(KeyCode warpKey) {
        if (IsWarpBlocked) return false;
        var actions = Actions;
        return Input.GetKeyDown(warpKey) || (actions != null && actions.down.IsPressed && actions.quickMap.WasPressed);
    }

    internal static bool WarpHeld(KeyCode warpKey, out bool viaGamepad) {
        if (IsWarpBlocked) {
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

    internal struct SummonAcceptGate {
        internal const float HintDelay = 3.5f;
        private int _lastHintFrame;
        private bool _shown;
        private bool _armed;

        internal void OnHintPainted(float elapsed) {
            // CoopHud.DelayedWhisper fades in over 0.85 seconds.
            if (elapsed < HintDelay + 0.425f) return;
            _lastHintFrame = Time.frameCount;
            _shown = true;
        }

        internal bool TryAccept(KeyCode key) {
            if (!_shown || _lastHintFrame < Time.frameCount - 1 || IsTextInputActive ||
                _consumedAcceptFrame == Time.frameCount) {
                _armed = false;
                return false;
            }

            bool pressed = AcceptPressed(key);
            var actions = Actions;
            if (!pressed && !Input.GetKey(key) && actions != null &&
                !actions.up.IsPressed && !actions.quickMap.IsPressed) _armed = true;
            return _armed && pressed;
        }
    }

    // Distinct confirmation for irreversible NPC branch votes (5-11): keyboard AcceptKey (Y, distinct from Carry G)
    // or a deliberate gamepad Up+QuickMap hold (never a quick Carry tap).
    internal static bool IsVoteAcceptKeyPressed(KeyCode acceptKey) =>
        !IsTextInputActive && _consumedAcceptFrame != Time.frameCount && Input.GetKeyDown(acceptKey);

    internal static bool IsVoteAcceptGamepadHeld() {
        if (IsTextInputActive) return false;
        var actions = Actions;
        return actions != null && actions.up.IsPressed && actions.quickMap.IsPressed;
    }

    // A frame during chat, pause or another modal prompt says nothing about button release.
    internal struct VoteAcceptHold {
        internal const float RequiredSeconds = 0.60f;
        private bool _waitForRelease;
        private float? _startedAt;
        internal float Seconds { get; private set; }

        internal void Open() {
            this = default;
            _waitForRelease = IsTextInputActive || Actions == null || IsVoteAcceptGamepadHeld();
        }

        internal void Block() {
            this = default;
            _waitForRelease = true;
        }

        internal bool Sample() {
            if (IsTextInputActive || Actions == null || _consumedAcceptFrame == Time.frameCount) {
                Block();
                return false;
            }
            if (!IsVoteAcceptGamepadHeld()) {
                this = default;
                return false;
            }
            if (_waitForRelease) return false;
            // The first held sample starts at zero, even if the previous frame stalled.
            _startedAt ??= Time.unscaledTime;
            Seconds = Time.unscaledTime - _startedAt.Value;
            return Seconds >= RequiredSeconds;
        }
    }

    internal static bool DeclinePressed(KeyCode declineKey) {
        if (IsTextInputActive || _consumedDeclineFrame == Time.frameCount) return false;
        var actions = Actions;
        return Input.GetKeyDown(declineKey) || (actions != null && actions.down.IsPressed && actions.quickMap.WasPressed);
    }
}
