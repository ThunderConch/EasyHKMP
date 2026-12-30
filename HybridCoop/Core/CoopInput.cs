using UnityEngine;

namespace EasyHKMP.HybridCoop.Core;

// Unified Keyboard + Controller input helpers built on Hollow Knight's HeroActions so gamepad players
// can use every co-op feature without touching the keyboard or conflicting with Dreamgate/Spells.
//   - Carry / Accept:  G  or  Up + QuickMap (LB/L1)
//   - Rider Dismount:  G  or  Jump / Dash / Up + QuickMap
//   - Bench Warp:      Hold WarpKey (V)  or  Hold Down + QuickMap (LB/L1)
//   - Decline:         DeclineKey (N)  or  Down + QuickMap (LB/L1)
internal static class CoopInput {
    private static HeroActions Actions => GameManager.UnsafeInstance?.inputHandler?.inputActions;

    internal static bool CarryPressed() {
        var actions = Actions;
        return Input.GetKeyDown(KeyCode.G) || (actions != null && actions.up.IsPressed && actions.quickMap.WasPressed);
    }

    internal static bool RiderHopOffPressed() {
        var actions = Actions;
        return actions != null && (actions.jump.WasPressed || actions.dash.WasPressed);
    }

    internal static bool WarpPressed(KeyCode warpKey) {
        var actions = Actions;
        return Input.GetKeyDown(warpKey) || (actions != null && actions.down.IsPressed && actions.quickMap.WasPressed);
    }

    internal static bool WarpHeld(KeyCode warpKey, out bool viaGamepad) {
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
        var actions = Actions;
        return Input.GetKeyDown(acceptKey) || (actions != null && actions.up.IsPressed && actions.quickMap.WasPressed);
    }

    internal static bool DeclinePressed(KeyCode declineKey) {
        var actions = Actions;
        return Input.GetKeyDown(declineKey) || (actions != null && actions.down.IsPressed && actions.quickMap.WasPressed);
    }
}
