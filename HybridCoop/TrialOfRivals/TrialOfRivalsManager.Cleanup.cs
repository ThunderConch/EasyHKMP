using System;
using UnityEngine;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace EasyHKMP.HybridCoop.TrialOfRivals;

// Isolated cleanup partial compiled into BOTH HKMP.dll and tests/HybridSmoke so mutating
// CleanupMatchState() or omitting any mandatory core restore step immediately fails HybridSmoke (D08 / M6).
/// <summary>Coordinates entry, temporary equipment, combat and restoration for both Trial participants.</summary>
public sealed partial class TrialOfRivalsManager {
    internal void CleanupMatchState() {
        // TE-07: Isolate UI/VFX disposal from mandatory core state restoration via TrialCleanupGuard
        // so an exception in a destroyed Unity component can NEVER skip TimeScale, Gravity, PvP, or Loadout restore.
        TrialCleanupGuard.Run(
            uiSteps: new Action[] {
                () => StopManagedCoroutine(ref _beginArenaCoroutine),
                () => StopManagedCoroutine(ref _countdownCoroutine),
                () => StopManagedCoroutine(ref _refillCoroutine),
                () => StopManagedCoroutine(ref _expiryCoroutine),
                () => StopManagedCoroutine(ref _finishCoroutine),
                ClosePrepSkinPickerImmediate,
                () => {
                    if (_prepRoom) {
                        _prepRoom.StandUpFromBench();
                        Destroy(_prepRoom.gameObject);
                        _prepRoom = null;
                    }
                },
                () => EndBossLocalInternal(broken: false),
                DespawnActiveJar,
                () => {
                    if (_remoteGroggyHurtbox) {
                        Destroy(_remoteGroggyHurtbox);
                        _remoteGroggyHurtbox = null;
                    }
                },
                () => {
                    _remoteDamageAuraFlare?.Dispose();
                    _remoteDamageAuraFlare = null;
                    if (_remoteDamageAuraGo) {
                        Destroy(_remoteDamageAuraGo);
                        _remoteDamageAuraGo = null;
                    }
                },
                () => {
                    _localGroggyAuraFlare?.Dispose();
                    _localGroggyAuraFlare = null;
                    if (_localGroggyAuraGo) {
                        Destroy(_localGroggyAuraGo);
                        _localGroggyAuraGo = null;
                    }
                },
                () => {
                    if (_hud) {
                        _hud.Active = false;
                        _hud.LocalBossLocked = false;
                        _hud.PrepPrompt = null;
                    }
                }
            },
            coreSteps: new Action[] {
                () => Time.timeScale = 1f,
                () => RestoreLocalGravity(null),
                ReleaseLocalForcedAnimation,
                () => SetTrialUiSuppression(false),
                () => {
                    if (_transport is EasyHKMPTransportAdapter adapter) {
                        adapter.ClientManager.SetTrialPvpOverride(false);
                    }
                },
                () => {
                    _series.ResetForSession();
                    _config.ResetForSession(0u, _config.EnabledBossMask, _transport?.IsHost ?? true);
                    _handshake.Reset(_transport?.IsHost ?? true);
                    _deferredNextPrepConfigSync = null;
                    _prepGen = 0u;
                    _readySequence = new TrialReadySequence();
                    _pendingPartnerArrivedSession = 0u;
                    _activeSessionId = 0u;
                    _groggyBonusAwarded = false;
                    IsMatchActive = false;
                    IsPrepPhase = false;
                    _arenaGeometryLatched = false;
                    _isRematchPrep = false;
                    _partnerArrivedInArena = false;
                    _inCountdown = false;
                    _entry.Clear();
                    _pendingStartAfterWarp = false;
                    _refillingStock = false;
                    _restoringFromBoss = false;
                    _finishingMatch = false;
                    _awaitingHostMatchEnd = false;
                    _localInRoarAnim = false;
                    _groggyUntil = 0f;
                    _wasLocalGroggy = false;
                    _remoteGroggyUntil = 0f;
                    _roarLockUntil = 0f;
                    _roundStartBlueMasks = 0;
                    _transformGen = 0u;
                    _brokenTransformGen = 0u;
                    _remoteBossLocallyPausedGen = 0u;
                    _endedTransformGens.Clear();
                    _expiredKnockbackGens.Clear();
                    _endedJarIds.Clear();
                    _pendingJarMinHits.Clear();
                },
                () => _loadout.Restore()
            },
            onError: (stage, ex) => Modding.Logger.LogWarn($"[TrialOfRivals] Cleanup {stage} error: {ex.Message}"));
        // 5-10: If we are already outside the arena (no ReturnToOriginRoutine warp needed), show deferred reason now.
        if (_returnCoroutine == null && UnitySceneManager.GetActiveScene().name != ArenaScene &&
            !string.IsNullOrEmpty(_postCleanupPrompt) && _hud) {
            _hud.ShowTransientPrompt(_postCleanupPrompt, _postCleanupPromptSeconds > 0f ? _postCleanupPromptSeconds : 3.5f);
            _postCleanupPrompt = null;
            _postCleanupPromptSeconds = 0f;
        }
    }
}
