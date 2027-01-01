#if HYBRID_SMOKE
using System;
using System.Collections.Generic;
using EasyHKMP.HybridCoop.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EasyHKMP.HybridCoop.TrialOfRivals;

// Harness partial compiled alongside real TrialOfRivalsManager.Cleanup.cs inside tests/HybridSmoke.
// Any regression or omission in production CleanupMatchState() (M6) directly fails this verification!
public sealed partial class TrialOfRivalsManager : MonoBehaviour {
    private const string ArenaScene = "Room_Colosseum_Bronze";
    public static bool IsTrialOnlySession;

    public bool IsMatchActive { get; private set; }
    public bool IsPrepPhase { get; private set; }
    public bool IsLoadoutActive => _loadout.IsActive;

    private IHybridTransport _transport;
    private object _beginArenaCoroutine;
    private object _countdownCoroutine;
    private object _refillCoroutine;
    private object _expiryCoroutine;
    private object _finishCoroutine;
    private object _returnCoroutine;
    private StubPrepRoom _prepRoom;
    private GameObject _remoteGroggyHurtbox;
    private GameObject _remoteDamageAuraGo;
    private GameObject _localGroggyAuraGo;
    private StubFlare _remoteDamageAuraFlare;
    private StubFlare _localGroggyAuraFlare;
    private StubHud _hud;
    private readonly TrialSeriesState _series = new();
    private readonly TrialMatchConfig _config = new();
    private readonly TrialPrepHandshake _handshake = new();
    private byte[] _deferredNextPrepConfigSync;
    private uint _prepGen;
    private TrialReadySequence _readySequence = new();
    private uint _pendingPartnerArrivedSession;
    private uint _activeSessionId;
    private bool _groggyBonusAwarded;
    private bool _arenaGeometryLatched;
    private bool _isRematchPrep;
    private bool _partnerArrivedInArena;
    private bool _inCountdown;
    private readonly TrialEntry _entry = new();
    private bool _pendingStartAfterWarp;
    private bool _refillingStock;
    private bool _restoringFromBoss;
    private bool _finishingMatch;
    private bool _awaitingHostMatchEnd;
    private bool _localInRoarAnim;
    private float _groggyUntil;
    private bool _wasLocalGroggy;
    private float _remoteGroggyUntil;
    private float _roarLockUntil;
    private int _roundStartBlueMasks;
    private uint _transformGen;
    private uint _brokenTransformGen;
    private uint _remoteBossLocallyPausedGen;
    private readonly HashSet<uint> _endedTransformGens = new();
    private readonly HashSet<uint> _expiredKnockbackGens = new();
    private readonly HashSet<int> _endedJarIds = new();
    private readonly Dictionary<int, byte> _pendingJarMinHits = new();
    private readonly StubLoadout _loadout = new();
    private string _postCleanupPrompt;
    private float _postCleanupPromptSeconds;

    // Observable telemetry counters for assertions.
    private int _stoppedCoroutines;
    private bool _skinPickerClosed;
    private bool _bossEnded;
    private bool _jarDespawned;
    private bool _gravityRestored;
    private bool _forcedAnimReleased;
    private bool _uiSuppressed = true;
    private bool _throwInSkinPicker;

    private sealed class StubPrepRoom : MonoBehaviour {
        public bool StoodUp;
        public void StandUpFromBench() => StoodUp = true;
    }

    private sealed class StubFlare : IDisposable {
        public bool Disposed;
        public void Dispose() => Disposed = true;
    }

    private sealed class StubHud : MonoBehaviour {
        public bool Active = true;
        public bool LocalBossLocked = true;
        public string PrepPrompt = "stale";
        public string TransientShown;
        public float TransientSeconds;
        public void ShowTransientPrompt(string text, float seconds) {
            TransientShown = text;
            TransientSeconds = seconds;
        }
    }

    private sealed class StubLoadout {
        public bool IsActive;
        public int RestoreCalls;
        public void Restore() {
            RestoreCalls++;
            IsActive = false;
        }
    }

    private void StopManagedCoroutine(ref object co) {
        if (co != null) {
            _stoppedCoroutines++;
            co = null;
        }
    }

    private void ClosePrepSkinPickerImmediate() {
        if (_throwInSkinPicker) throw new InvalidOperationException("simulated destroyed skin picker");
        _skinPickerClosed = true;
    }

    private void EndBossLocalInternal(bool broken) => _bossEnded = true;
    private void DespawnActiveJar() => _jarDespawned = true;
    private void RestoreLocalGravity(HeroController hero) => _gravityRestored = true;
    private void ReleaseLocalForcedAnimation() => _forcedAnimReleased = true;
    private void SetTrialUiSuppression(bool suppressed) => _uiSuppressed = suppressed;

    public static void VerifyProductionCleanupMatchState(Action<bool, string> check) {
        var net = new EasyHKMPTransportAdapter(host: true);
        net.SetTrialPvpOverride(true);
        var mgr = new TrialOfRivalsManager {
            _transport = net,
            _beginArenaCoroutine = new object(),
            _countdownCoroutine = new object(),
            _refillCoroutine = new object(),
            _expiryCoroutine = new object(),
            _finishCoroutine = new object(),
            _prepRoom = new StubPrepRoom(),
            _remoteGroggyHurtbox = new GameObject(),
            _remoteDamageAuraGo = new GameObject(),
            _localGroggyAuraGo = new GameObject(),
            _remoteDamageAuraFlare = new StubFlare(),
            _localGroggyAuraFlare = new StubFlare(),
            _hud = new StubHud(),
            IsMatchActive = true,
            IsPrepPhase = true,
            _activeSessionId = 42u,
            _pendingPartnerArrivedSession = 42u,
            _groggyBonusAwarded = true,
            _isRematchPrep = true,
            _restoringFromBoss = true,
            _localInRoarAnim = true,
            _groggyUntil = 1f,
            _wasLocalGroggy = true,
            _remoteGroggyUntil = 2f,
            _roarLockUntil = 1.2f,
            _roundStartBlueMasks = 6,
            _remoteBossLocallyPausedGen = 7u,
            _deferredNextPrepConfigSync = new byte[] { 19, 3 },
            _arenaGeometryLatched = true,
            _partnerArrivedInArena = true,
            _inCountdown = true,
            _pendingStartAfterWarp = true,
            _refillingStock = true,
            _finishingMatch = true,
            _awaitingHostMatchEnd = true,
            _transformGen = 7u,
            _brokenTransformGen = 7u,
            _postCleanupPrompt = "Partner did not arrive — returning.",
            _postCleanupPromptSeconds = 3.5f,
            _throwInSkinPicker = true
        };
        mgr._endedTransformGens.Add(7u);
        mgr._expiredKnockbackGens.Add(7u);
        mgr._endedJarIds.Add(3);
        mgr._pendingJarMinHits[4] = 2;
        mgr._handshake.HostBeginProposal(1u, 1u, 1u, 10f);
        mgr._series.SetTarget(2);
        mgr._series.RecordRoundWin(true, 1);
        mgr._config.ResetForSession(42u, 7UL, isHost: true);
        mgr._prepGen = 3u;
        mgr._loadout.IsActive = true;
        Time.timeScale = 0.25f;
        SceneManager.current = new Scene { name = "Room_Colosseum_01" };

        var savedPrep = mgr._prepRoom;
        var savedRemoteFlare = mgr._remoteDamageAuraFlare;
        var savedLocalFlare = mgr._localGroggyAuraFlare;

        // Invoke the REAL production TrialOfRivalsManager.CleanupMatchState()!
        mgr._handshake.HostApplyToggles(1, TrialConfigTarget.Stocks, 0, (_, _) => { });
        mgr._readySequence.Receive(1, 1, 1, 1, 1, true);
        mgr.CleanupMatchState();

        check(!mgr._skinPickerClosed && !mgr._arenaGeometryLatched && !mgr._partnerArrivedInArena &&
              !mgr._inCountdown && !mgr._isRematchPrep && mgr._pendingPartnerArrivedSession == 0,
            "M6: interrupted UI cleanup still clears arrival, countdown, and rematch state");
        check(!mgr._refillingStock && !mgr._restoringFromBoss && !mgr._finishingMatch &&
              !mgr._awaitingHostMatchEnd && !mgr._localInRoarAnim && mgr._roundStartBlueMasks == 0,
            "M6: no queued stock, roar, or outcome crosses a session");
        check(!mgr._groggyBonusAwarded && !mgr._wasLocalGroggy && mgr._groggyUntil == 0 &&
              mgr._remoteGroggyUntil == 0 && mgr._roarLockUntil == 0 && mgr._transformGen == 0 &&
              mgr._brokenTransformGen == 0 && mgr._remoteBossLocallyPausedGen == 0,
            "M6: stun, bonus hit and transform counters reset on exit");
        check(Time.timeScale == 1f, "M6 production CleanupMatchState restores Time.timeScale to 1f even after UI exception");
        check(mgr._gravityRestored && mgr._forcedAnimReleased && !mgr._uiSuppressed,
            "M6 production CleanupMatchState restores gravity, animation, and Trial UI suppression");
        check(!net.TrialPvpOverride, "M6 production CleanupMatchState disables Trial PvP override");
        check(!mgr.IsLoadoutActive && mgr._loadout.RestoreCalls == 1,
            "M6 production CleanupMatchState restores TrialLoadoutSnapshot exactly once");
        check(!mgr.IsMatchActive && !mgr.IsPrepPhase && mgr._activeSessionId == 0u &&
              mgr._prepGen == 0u && mgr._config.SessionId == 0u &&
              !mgr._pendingStartAfterWarp && !mgr._handshake.IsHostProposalPending &&
              mgr._handshake.AppliedToggleSeq == 0u && !mgr._readySequence.Matches(1, 1) && mgr._deferredNextPrepConfigSync == null &&
              mgr._endedTransformGens.Count == 0 && mgr._expiredKnockbackGens.Count == 0 &&
              mgr._endedJarIds.Count == 0 && mgr._pendingJarMinHits.Count == 0 &&
              mgr._series.HostWins == 0,
            "M6 production CleanupMatchState resets all match/prep/session/config/series/handshake/jar flags");
        check(mgr._stoppedCoroutines == 5 && savedPrep.StoodUp && mgr._prepRoom == null &&
              mgr._bossEnded && mgr._jarDespawned && savedRemoteFlare.Disposed && savedLocalFlare.Disposed &&
              !mgr._hud.Active && !mgr._hud.LocalBossLocked && mgr._hud.PrepPrompt == null,
            "M6 production CleanupMatchState disposes coroutines, bench, boss, jar, auras, and HUD");
        check(mgr._hud.TransientShown == "Partner did not arrive — returning." && mgr._postCleanupPrompt == null,
            "5-10 production CleanupMatchState surfaces deferred return reason after HUD reset");
    }
}
#endif
