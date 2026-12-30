using System;
using EasyHKMP.HybridCoop.Core;
using UnityEngine;

namespace EasyHKMP.HybridCoop.TrialOfRivals;

// 4th Soul Signpost spawned in Room_Colosseum_01 ("Trial of Rivals").
// Reaching this room once permanently unlocks the Multiplayer -> Trial of Rivals shortcut.
internal sealed class TrialSignpost : MonoBehaviour {
    internal const string ColosseumLobbyScene = "Room_Colosseum_01";
    private const float InteractRadius = 2.4f;

    private SoulFlare _flare;
    private Action _onInteract;
    private float _nextPromptAt;
    private bool _wasNearby;

    internal static TrialSignpost SpawnInLobby(Renderer refBody, Action onInteract) {
        if (!refBody) return null;

        // Anchor beside the 3 existing Trial boards in Room_Colosseum_01; fall back to lobby floor.
        Vector3 pos = FindSignpostAnchor();
        var go = new GameObject("TrialOfRivals Signpost");
        go.transform.position = pos;

        var sign = go.AddComponent<TrialSignpost>();
        sign._onInteract = onInteract;
        sign._flare = new SoulFlare(go, refBody);
        return sign;
    }

    private static Vector3 FindSignpostAnchor() {
        var hero = HeroController.SilentInstance;
        // Look for existing Colosseum trial board objects to place the 4th signpost right beside them.
        var all = FindObjectsOfType<GameObject>();
        float rightmostBoardX = float.NegativeInfinity;
        float boardY = hero ? hero.transform.position.y - 0.8f : 6.4f;

        foreach (var obj in all) {
            if (!obj || !obj.activeInHierarchy) continue;
            string n = obj.name;
            if (n.IndexOf("Trial Board", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Colosseum Board", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Little Fool", StringComparison.OrdinalIgnoreCase) >= 0) {
                if (obj.transform.position.x > rightmostBoardX) {
                    rightmostBoardX = obj.transform.position.x;
                    boardY = obj.transform.position.y;
                }
            }
        }

        if (!float.IsNegativeInfinity(rightmostBoardX)) {
            return new Vector3(rightmostBoardX + 2.6f, boardY, 0f);
        }
        return hero
            ? new Vector3(hero.transform.position.x + 3.2f, hero.transform.position.y - 0.6f, 0f)
            : new Vector3(111.5f, 6.4f, 0f);
    }

    private void Update() {
        var hero = HeroController.SilentInstance;
        if (!hero) return;

        bool nearby = Vector2.Distance(hero.transform.position, transform.position) <= InteractRadius;
        if (nearby && !_wasNearby) {
            NativeFx.PlayBeaconChime(false);
        }
        _wasNearby = nearby;

        _flare?.DrawTrialSignpost(Vector3.zero, Time.time, nearby);

        if (!nearby || Time.unscaledTime < _nextPromptAt) return;

        var actions = GameManager.UnsafeInstance?.inputHandler?.inputActions;
        if (actions != null && actions.up.WasPressed && !hero.controlReqlinquished) {
            _nextPromptAt = Time.unscaledTime + 0.9f;
            NativeFx.SpawnFocusBurst(transform.position + Vector3.up * 1.1f, 0.9f, 1.0f);
            NativeFx.PlaySfx(NativeFx.TryGetFocusHealClip(), 0.65f, 1.12f);
            _onInteract?.Invoke();
        }
    }

    private void OnDestroy() => _flare?.Dispose();
}
