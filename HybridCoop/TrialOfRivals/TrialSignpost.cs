using UnityCompat = Hkmp.Util.UnityCompat;
using System;
using System.Collections;
using EasyHKMP.HybridCoop.Core;
using Hkmp.Util;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace EasyHKMP.HybridCoop.TrialOfRivals;

// 4th Soul Signpost spawned in Room_Colosseum_01 ("Trial of Rivals").
// Reaching this room once—even in solo play—permanently unlocks the Multiplayer -> Trial of Rivals shortcut.
internal sealed class TrialSignpost : MonoBehaviour {
    internal const string ColosseumLobbyScene = "Room_Colosseum_01";
    private const float InteractRadius = 2.4f;

    private static bool _sceneHookRegistered;
    private static TrialSignpost _activeSignpost;
    private static bool _savingForOverlay;
    private static uint _saveRequestGen;

    private SoulFlare _flare;
    private Action _onInteract;
    private float _nextPromptAt;
    private bool _wasNearby;
    private string _noticeText;
    private float _noticeUntil;

    internal void ShowNotice(string text) {
        _noticeText = text;
        _noticeUntil = Time.unscaledTime + 2.8f;
    }

    internal static void RegisterSceneHook() {
        if (_sceneHookRegistered) return;
        _sceneHookRegistered = true;
        UnitySceneManager.activeSceneChanged += OnAnySceneChanged;
    }

    private static void OnAnySceneChanged(Scene from, Scene to) {
        if (_activeSignpost) {
            Destroy(_activeSignpost.gameObject);
            _activeSignpost = null;
        }
        // TE-10: Invalidate any in-flight solo save callback whenever leaving the lobby scene.
        _saveRequestGen++;
        _savingForOverlay = false;
        if (to.name != ColosseumLobbyScene) return;

        TrialUnlockStore.MarkUnlocked();
        if (MonoBehaviourUtil.Instance) {
            MonoBehaviourUtil.Instance.StartCoroutine(SpawnNextFrame());
        }
    }

    private static IEnumerator SpawnNextFrame() {
        yield return null;
        if (_activeSignpost) yield break;
        var hero = HeroController.SilentInstance;
        if (!hero) yield break;
        var refBody = hero.GetComponent<Renderer>();
        if (!refBody) yield break;

        _activeSignpost = SpawnInLobby(refBody, () => {
            var mgr = HybridCoopManager.Instance?.TrialOfRivals;
            var adapter = HybridCoopManager.Instance?.Transport as EasyHKMPTransportAdapter;
            if (mgr != null && HybridCoopManager.Instance.Transport?.IsConnected == true) {
                mgr.RequestEntry();
            } else if (adapter != null && adapter.IsServerConnected) {
                // Connected to a room alone with no partner yet -> show clean diegetic whisper.
                _activeSignpost?.ShowNotice(Hkmp.Ui.CoopText.Pick(
                    "Waiting for a partner to join the room before starting Trial of Rivals.",
                    "동료가 방에 참가하면 결투의 시련을 시작할 수 있습니다."));
            } else {
                // Solo play (TE-05 / TE-10): guard against duplicate saves & delayed callbacks after scene/profile change.
                if (_savingForOverlay) return;
                var gm = GameManager.UnsafeInstance;
                var signpost = _activeSignpost;
                if (gm && signpost) {
                    int expectedProfile = gm.profileID;
                    uint reqGen = ++_saveRequestGen;
                    _savingForOverlay = true;
                    try {
                        gm.SaveGame(expectedProfile, saved => {
                            if (reqGen != _saveRequestGen) return;
                            _savingForOverlay = false;
                            var curGm = GameManager.UnsafeInstance;
                            if (!signpost || _activeSignpost != signpost || !curGm ||
                                UnitySceneManager.GetActiveScene().name != ColosseumLobbyScene ||
                                curGm.profileID != expectedProfile) {
                                return;
                            }
                            if (saved) {
                                NativeFx.PlayBeaconChime(true);
                                Hkmp.Ui.UiManager.Instance?.OpenSoloConnectOverlay();
                            } else {
                                signpost.ShowNotice(Hkmp.Ui.CoopText.Pick(
                                    "Could not save your solo game — please try again.",
                                    "솔로 세이브 저장에 실패했습니다. 다시 시도해 주세요."));
                            }
                        });
                    } catch {
                        if (reqGen == _saveRequestGen) _savingForOverlay = false;
                        signpost.ShowNotice(Hkmp.Ui.CoopText.Pick(
                            "Could not save your solo game — please try again.",
                            "솔로 세이브 저장에 실패했습니다. 다시 시도해 주세요."));
                    }
                }
            }
        });
    }

    internal static TrialSignpost SpawnInLobby(Renderer refBody, Action onInteract) {
        if (!refBody) return null;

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
        var all = UnityCompat.FindAll<GameObject>();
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

    private void OnGUI() {
        if (!string.IsNullOrEmpty(_noticeText) && Time.unscaledTime < _noticeUntil) {
            float age = 2.8f - (_noticeUntil - Time.unscaledTime);
            Hkmp.Ui.CoopHud.Whisper(_noticeText, age);
        }
    }

    private void OnDestroy() {
        _flare?.Dispose();
        if (_activeSignpost == this) _activeSignpost = null;
    }
}
