using UnityCompat = Hkmp.Util.UnityCompat;
using System;
using System.Collections;
using System.IO;
using EasyHKMP.HybridCoop.Core;
using EasyHKMP.HybridCoop.Revive;
using Hkmp.Ui;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;
using PauseManager = Hkmp.Game.Client.PauseManager;
using static UnityEngine.Mathf;

namespace EasyHKMP.HybridCoop.TrialOfRivals;

// Main orchestrator for "Trial of Rivals" (결투의 시련) Phase 1:
// - Offer/Accept consent -> Arena Prep Phase (standardized loadout + charm setup + Ready) -> Match
// - Lossless standardized loadout with zero save/ItemFlagSync pollution
// - Temporary HKMP PvP override (restored on exit) + remote Boss body-damage suppression
// - 3-stock system (including Joni's Blessing) with 0.35s shockwave + 1.15s sequential refill
// - Host-authoritative 4-hit Boss Soul Glass Jar with raycasted floor Y & per-player cooldown
// - Hornet IBrawlBoss transform with 0.70s dual Roar Lock, 40% leaky bucket, expiry & 1.5s groggy
public sealed partial class TrialOfRivalsManager : MonoBehaviour {
    internal const string ArenaScene = "Room_Colosseum_Bronze";
    private const int TerrainMask = 1 << 8;
    private const float RoarLockSeconds = 0.70f;
    private const float GroggySeconds = 1.50f;
    private const float ExpiryRestoreSeconds = 0.50f;
    private const float FinishSlowMoDuration = 0.30f;
    private const float WarpTimeoutSeconds = 15f;
    private const float PartnerArrivalTimeoutSeconds = 20f;
    private const float SceneSettleTimeout = 30f;

    /// <summary>Whether the next multiplayer connection should request a Trial invitation.</summary>
    public static bool PendingMenuLaunch { get; set; }
    /// <summary>Whether this connection must bypass shared co-op saves and progression.</summary>
    public static bool IsTrialOnlySession { get; set; }

    /// <summary>Whether the round has begun, including its countdown and combat lockouts.</summary>
    public bool IsMatchActive { get; private set; }
    /// <summary>Whether the temporary loadout or pending blue mask restoration is still in effect.</summary>
    public bool IsLoadoutActive => _loadout.SaveLocked;
    /// <summary>Whether saving now would store temporary Trial values.</summary>
    public bool BlocksSaving => _loadout.BlocksSaving();
    internal bool IsPrepPhase { get; private set; }
    internal bool TrialSkinPickerLocked => _handshake.GuestInputLocked || IsMatchActive;
    internal bool HasPendingEntry => _entry.Pending(Time.unscaledTime) || _pendingStartAfterWarp ||
        _beginArenaCoroutine != null || _loadout.SaveLocked || _returnCoroutine != null;
    internal bool IsEnteringFromLobby => _entry.EnteringFromLobby(Time.unscaledTime) || _pendingStartAfterWarp;
    internal bool IsLocalBoss => IsMatchActive && _bossOwner.HasValue && _transport != null &&
        _bossOwner.Value == _transport.LocalPlayerId;
    internal bool IsRoarLocked => IsMatchActive && Time.unscaledTime < _roarLockUntil;
    internal bool IsLocalGroggy => IsMatchActive && Time.unscaledTime < _groggyUntil;
    internal bool IsLocalRefilling => _refillingStock || _restoringFromBoss || _finishingMatch || _awaitingHostMatchEnd || _inCountdown;

    private IHybridTransport _transport;
    private HybridPacketRouter _router;
    private readonly TrialLoadoutSnapshot _loadout = new();
    private readonly TrialStockState _stocks = new();
    private readonly TrialMatchConfig _config = new();
    private readonly TrialSeriesState _series = new();
    private readonly TrialJarState _jarState = new();
    private readonly TrialArmorBucket _armorBucket = new();
    private BrawlBossKind _pendingJarBoss = BrawlBossKind.Hornet;

    private TrialStockHud _hud;
    private TrialPrepRoom _prepRoom;
    private BossSoulJar _activeJar;
    private IBrawlBoss _activeBoss;
    private GameObject _remoteGroggyHurtbox;
    private GameObject _remoteDamageAuraGo;
    private SoulFlare _remoteDamageAuraFlare;
    private GameObject _localGroggyAuraGo;
    private SoulFlare _localGroggyAuraFlare;

    // Offer & Prep Phase state
    private readonly TrialEntry _entry = new();
    // Non-zero random process seed ensures a restarted Host never collides with a prior process's sessionId (P1-1).
    private uint _nextInviteId = (uint)((Guid.NewGuid().GetHashCode() & 0x7FFF0000) | 1);
    private uint _activeSessionId;
    private uint _pendingPartnerArrivedSession;
    private int _offeredStocks = 3;
    private bool _localReady;
    private bool _remoteReady;
    private readonly TrialPrepHandshake _handshake = new();
    private TrialReadySequence _readySequence = new();
    private readonly System.Collections.Generic.HashSet<uint> _closedSessionIds = new();
    private byte[] _deferredNextPrepConfigSync;
    private uint _remoteReadyPrepGen;
    private uint _remoteReadyRev;
    private bool _pendingStartAfterWarp;
    private float _pendingWarpDeadline;
    private bool _isRematchPrep;
    private bool _partnerArrivedInArena;
    private float _partnerArrivalDeadline;
    private uint _prepGen;
    private uint _matchGen;
    private string _postCleanupPrompt;
    private float _postCleanupPromptSeconds;

    // Arena geometry sampled via Terrain raycast + origin scene/position for safe return
    private float _arenaCenterX = 100f;
    private float _arenaFloorY = 6.4f;
    private bool _arenaGeometryLatched;
    private readonly System.Collections.Generic.List<PlayMakerFSM> _disabledWaveFsms = new();
    private bool _restoringWaves;
    private string _returnScene;
    private string _returnGate;
    private Vector2 _returnPosition;
    private bool _hasReturnPosition;
    private Coroutine _returnCoroutine;
    private bool _warpingOutOfTrial;
    private bool _syncingHudVitals;
    private GameObject _hiddenGeoCounter;
    private bool _savedGeoCounterActive;

    // Active combat & boss state
    private ushort? _bossOwner;
    private uint _transformGen;
    private uint _brokenTransformGen;
    private uint _remoteBossLocallyPausedGen;
    private uint _localJarHitSeq;
    private readonly System.Collections.Generic.HashSet<uint> _endedTransformGens = new();
    private readonly System.Collections.Generic.HashSet<uint> _expiredKnockbackGens = new();
    private readonly System.Collections.Generic.HashSet<int> _endedJarIds = new();
    private readonly System.Collections.Generic.Dictionary<int, byte> _pendingJarMinHits = new();
    private readonly TrialBossClock _bossClock = new();
    private float _roarStartedAt = -10f;
    private float _roarLockUntil;
    private float _knockbackUntil;
    private bool _promptSeated;
    private bool _localInRoarAnim;
    private float _remoteArmorRatio = 1f;
    private int _remoteMasks = 9;
    private int _remoteMaxMasks = 9;
    private int _lowestObservedRemoteStocks = 3;
    private uint _localStockSeq;
    private uint _remoteStockSeq;
    private float _groggyUntil;
    private bool _wasLocalGroggy;
    private float _remoteGroggyUntil;
    private bool _refillingStock;
    private bool _restoringFromBoss;
    private bool _finishingMatch;
    private bool _inCountdown;
    private bool _awaitingHostMatchEnd;
    private float _awaitingHostMatchEndUntil;
    private bool _groggyBonusAwarded;
    private int _lastSyncedHealth = -1;
    private int _lastSyncedStocks = -1;
    private int _roundStartBlueMasks;
    private float _nextHudSyncAt;

    // Saved physics/coroutine handles for softlock-proof cleanup
    private float _savedGravityScale = 0.79f;
    private bool _gravityOverridden;
    private Coroutine _beginArenaCoroutine;
    private Coroutine _countdownCoroutine;
    private Coroutine _refillCoroutine;
    private Coroutine _expiryCoroutine;
    private Coroutine _finishCoroutine;

    // Saved charm flags temporarily suppressed during Boss transform (Thorns + Minions).
    private bool _savedThorns;
    private bool _savedDreamshield;
    private bool _savedWeaversong;
    private bool _savedGrimmchild;
    private bool _savedGlowingWomb;
    private bool _bossCharmsSuppressed;

    /// <summary>Attaches the Trial HUD and registers transport, scene, save and hero hooks.</summary>
    public void Initialize(IHybridTransport transport, HybridPacketRouter router) {
        _transport = transport;
        _router = router;
        _hud = gameObject.AddComponent<TrialStockHud>();

        _router.RegisterHandler(HybridPacketId.TrialOfRivals, Receive);
        Modding.ModHooks.SavegameLoadHook += _loadout.OnProfileLoaded;
        UnitySceneManager.activeSceneChanged += OnSceneChanged;
        On.PlayMakerFSM.OnEnable += OnWaveFsmEnabled;
        _transport.OnPartnerDisconnected += OnPartnerDisconnected;
        if (_transport is EasyHKMPTransportAdapter adapter) {
            adapter.OnPartnerConnected += OnPartnerConnected;
        }

        On.HeroController.Die += OnHeroDie;
        On.HeroController.TakeDamage += OnHeroTakeDamage;
        On.PlayerData.TakeHealth += OnTakeHealth;
        On.HeroController.AddMPCharge += OnAddMPCharge;
        On.HeroController.CanAttack += OnCanAttack;
        On.HeroController.CanCast += OnCanCast;
        On.HeroController.CanFocus += OnCanFocus;
        On.HeroController.CanDash += OnCanDash;
        On.HeroController.CanBackDash += OnCanBackDash;
        On.HeroController.CanJump += OnCanJump;
        On.HeroController.CanDoubleJump += OnCanDoubleJump;
        On.HeroController.CanWallJump += OnCanWallJump;
        On.HeroController.CanSuperDash += OnCanSuperDash;
        On.HeroController.CanNailArt += OnCanNailArt;
        On.HeroController.CanNailCharge += OnCanNailCharge;
        On.HeroController.CanDreamNail += OnCanDreamNail;
        On.HeroController.Move += OnMove;
        On.HeroController.Jump += OnJump;
        On.HeroController.JumpReleased += OnJumpReleased;
    }

    private bool CanStartTransition() {
        if (_returnCoroutine != null) return false;
        var gm = GameManager.UnsafeInstance;
        var hero = HeroController.SilentInstance;
        if (!gm || !hero || gm.profileID <= 0 || PlayerData.instance == null || _loadout.SaveLocked ||
            gm.IsInSceneTransition || hero.cState.dead || hero.controlReqlinquished) return false;
        if (HybridCoopManager.Instance?.Downed?.IsDowned == true) return false;
        return true;
    }

    private bool IsInVanillaColosseumArena() =>
        BossArenaDetector.IsColosseumScene(UnitySceneManager.GetActiveScene().name) &&
        !IsPrepPhase && !IsMatchActive && !_loadout.IsActive;

    private void RememberClosedSession(uint sessionId) {
        if (sessionId == 0u) return;
        if (_closedSessionIds.Count > 128) _closedSessionIds.Clear();
        _closedSessionIds.Add(sessionId);
    }

    internal void BeginLobbyLaunch(bool partnerWantsTrial) {
        _entry.BeginLobbyLaunch(_transport.IsHost, partnerWantsTrial, Time.unscaledTime);
    }

    private static bool Summoning => HybridCoopManager.Instance?.BossSummon?.HasPendingSummon == true;

    // Triggered by the 4th Soul Signpost in Room_Colosseum_01 or the Multiplayer menu shortcut.
    /// <summary>Offers a duel when both the connection and local scene allow arena entry.</summary>
    public void RequestEntry() => RequestEntry(false);

    private void RequestEntry(bool fromLobby) {
        if (!_transport.IsConnected || Summoning || _entry.AwaitingConfirmation) return;
        if (_entry.AnswersInvite(fromLobby, Time.unscaledTime)) {
            AcceptIncomingOffer();
            return;
        }
        // TE-02: Block re-sending OfferEntry while an unexpired invite or arena entry is already in flight.
        if (IsMatchActive || IsPrepPhase || _pendingStartAfterWarp || _beginArenaCoroutine != null ||
            _loadout.IsActive || (_entry.InviteId != 0 && Time.unscaledTime < _entry.ExpiresAt) || !CanStartTransition()) return;
        // TE-04: Never hijack an active vanilla Colosseum of Fools trial run.
        if (IsInVanillaColosseumArena()) {
            _entry.Clear();
            _hud.ShowTransientPrompt(CoopText.Pick(
                "Finish or leave the Colosseum trial first before starting Trial of Rivals.",
                "바보들의 투기장 전투를 마친 뒤 대기실 표지판에서 결투의 시련을 시작하세요."), 3.5f);
            return;
        }

        PendingMenuLaunch = false;
        // Keep the two directions disjoint even when both processes generated the same random seed.
        _nextInviteId = (_nextInviteId + 1u) & 0x7fffffffu;
        if (_nextInviteId == 0u) _nextInviteId = 1u;
        uint id = _nextInviteId | (_transport.IsHost ? 0u : 0x80000000u);
        _entry.Open(id, incoming: false, fromLobby, Time.unscaledTime);
        _offeredStocks = 3;
        SendPacket(TrialEvent.OfferEntry, w => {
            w.Write((byte)_offeredStocks);
            w.Write(id);
            w.Write(fromLobby);
        });
        UpdatePrepPrompt();
    }

    /// <summary>Optionally notifies the peer, then starts the return journey or cleans up locally.</summary>
    public void LeaveTrial(bool notifyPartner = true) {
        uint sessionId = _activeSessionId;
        if (notifyPartner && sessionId != 0) NotifyTrialExit(sessionId);
        if (_pendingStartAfterWarp || (_loadout.IsActive && UnitySceneManager.GetActiveScene().name == ArenaScene))
            ReturnToOriginScene();
        else
            CleanupMatchState();
    }

    private static bool IsSeated => PlayerData.instance?.atBench == true &&
        HeroController.SilentInstance && HeroController.SilentInstance.controlReqlinquished;

    private void AcceptIncomingOffer() {
        if (Summoning || !CanStartTransition() || IsInVanillaColosseumArena() ||
            !_entry.BeginAcceptance(Time.unscaledTime)) return;
        uint inviteId = _entry.InviteId;
        UpdatePrepPrompt();
        SendPacket(TrialEvent.AcceptEntry, w => {
            w.Write((byte)_offeredStocks);
            w.Write(inviteId);
        });
    }

    private bool EnterArenaPrep(int maxStocks, uint sessionId) {
        if (Summoning || !CanStartTransition() || IsInVanillaColosseumArena()) return false;
        try {
            // The world keeps running behind the pause menu, so a partner can accept while it is open. Entering
            // another scene closes the menu but leaves GameManager.isPaused set, and the knight ignores all input.
            PauseManager.ImmediateUnpauseIfPaused();
            return BeginEntry(maxStocks, sessionId);
        } catch (Exception ex) {
            // The caller must still close this exact invite and notify the peer.
            CleanupMatchState();
            Modding.Logger.LogWarn($"[TrialOfRivals] Could not start entry: {ex.Message}");
            return false;
        }
    }

    private bool BeginEntry(int maxStocks, uint sessionId) {
        _warpingOutOfTrial = false;
        _isRematchPrep = false;
        _partnerArrivedInArena = false;
        _handshake.Reset(_transport.IsHost);
        _readySequence = new TrialReadySequence();
        _deferredNextPrepConfigSync = null;
        _activeSessionId = sessionId;
        _prepGen = 0u;

        string cur = UnitySceneManager.GetActiveScene().name;
        var hero = HeroController.SilentInstance;
        if (cur != ArenaScene) {
            _returnScene = cur;
            _returnGate = FindExistingSceneGate();
            if (hero) {
                _returnPosition = hero.transform.position;
                _hasReturnPosition = true;
            }
        }

        // PR-06: Session-scoped reset so prior aborted entries never leave Guest on a higher revision than Host.
        _config.ResetForSession(_activeSessionId, BrawlBossRegistry.RegisteredMask, _transport.IsHost);
        if (maxStocks >= 5 && _config.MaxStocks == 3) {
            _config.ApplyToggle(TrialConfigTarget.Stocks, 0, BrawlBossRegistry.RegisteredMask);
        }
        _series.ResetForSession();
        _series.SetTarget(_config.WinsTarget);
        _stocks.Reset(_config.MaxStocks);
        _loadout.ApplyStandardizedLoadout();
        _pendingStartAfterWarp = true;
        _pendingWarpDeadline = Time.unscaledTime + WarpTimeoutSeconds;
        IsPrepPhase = false;

        if (cur == ArenaScene) {
            _pendingStartAfterWarp = false;
            _beginArenaCoroutine = StartCoroutine(BeginPrepInArenaRoutine());
        } else if (!WarpToScene(ArenaScene, "left1")) {
            CleanupMatchState();
            return false;
        }
        return true;
    }

    private static string FindExistingSceneGate() {
        var gates = UnityCompat.FindAll<TransitionPoint>();
        if (gates != null) {
            foreach (var g in gates) {
                if (g && !string.IsNullOrEmpty(g.name)) return g.name;
            }
        }
        return "left1";
    }

    private void OnSceneChanged(Scene from, Scene to) {
        if (to.name == "Menu_Title") _loadout.OnProfileLoaded(0);
        if (_loadout.NeedsDeferredRestore && PlayerData.instance != null) {
            _loadout.Restore();
        }
        if (to.name != ArenaScene) {
            // Only clear captured Colosseum wave FSMs once we have actually left the arena scene,
            // so RecoverFailedArenaExit() always retains them if an exit warp fails or times out!
            _disabledWaveFsms.Clear();
        }
        if (to.name == ArenaScene && _pendingStartAfterWarp) {
            _pendingStartAfterWarp = false;
            _beginArenaCoroutine = StartCoroutine(BeginPrepInArenaRoutine());
        } else if ((IsMatchActive || IsPrepPhase || _pendingStartAfterWarp || _loadout.IsActive) &&
                   to.name != ArenaScene && !_warpingOutOfTrial) {
            // Warp cancelled or player left the arena -> always restore loadout cleanly.
            LeaveTrial(notifyPartner: true);
        }
        _warpingOutOfTrial = false;
    }

    private IEnumerator BeginPrepInArenaRoutine() {
        yield return null;
        yield return null;

        // Guard against disconnect or missing hero during the 2-frame scene initialization gap.
        var hero = HeroController.SilentInstance;
        if (_transport == null || !_transport.IsConnected || !hero) {
            _beginArenaCoroutine = null;
            LeaveTrialAndReturn();
            yield break;
        }

        DisableVanillaColosseumWaves();
        // The result receipt expires in 12 seconds. A menu left open after the last hit must not hold up the next
        // preparation round for that long, because both players would lose the series.
        PauseManager.ImmediateUnpauseIfPaused();
        yield return WaitUntilSceneSettled();
        hero = HeroController.SilentInstance;
        if (!hero || !IsSceneSettled() || UnitySceneManager.GetActiveScene().name != ArenaScene ||
            !_transport.IsConnected || !_loadout.IsActive) {
            _beginArenaCoroutine = null;
            LeaveTrialAndReturn();
            yield break;
        }

        // TE-07: Protect post-arrival initialization (second CharmUpdate, TrialPrepRoom.Spawn, etc.) so any
        // exception guarantees cleanup, loadout restoration, and save unlock instead of stranding in arena.
        try {
            // Sample safe arena center & floor height ONCE on initial entry (via wall-to-wall raycast)
            // so Host & Guest share identical centered tablet coordinates across unlimited rematches.
            Vector3 cur = hero.transform.position;
            if (!_arenaGeometryLatched) {
                // left1 is in the long approach tunnel. Probe inside the Bronze fighting pit.
                const float pitX = 102.5f;
                _arenaFloorY = SampleArenaFloorY(pitX, 6.4f);
                _arenaCenterX = SampleArenaCenterX(pitX, _arenaFloorY);
                _arenaGeometryLatched = true;
            }

            float targetX = _transport.IsHost ? _arenaCenterX - 6.0f : _arenaCenterX + 6.0f;
            float safeY = SampleArenaFloorY(targetX, _arenaFloorY);
            if (!IsFloorValidAt(targetX, _arenaFloorY)) {
                targetX = _arenaCenterX + (_transport.IsHost ? -2.0f : 2.0f);
                safeY = SampleArenaFloorY(targetX, _arenaFloorY);
            }
            var body = hero.GetComponent<Rigidbody2D>();
            var spawnPos = new Vector2(targetX, safeY + 1.42f);
            hero.transform.position = new Vector3(spawnPos.x, spawnPos.y, cur.z);
            if (body) {
                body.position = spawnPos;
                SetVelocity(body, Vector2.zero);
            }
            // The vanilla entrance normally returns control after its scripted walk.
            if (hero.controlReqlinquished) hero.RegainControl();
            hero.StartAnimationControl();
            hero.CharmUpdate();
            PlayMakerFSM.BroadcastEvent("CHARM EQUIP CHECK");
            EventRegister.SendEvent("UPDATE BLUE HEALTH");

            IsPrepPhase = true;
            // PR-01: ONLY Host advances _prepGen; Guest adopts Host's _prepGen via ConfigSync so both never diverge.
            if (_transport.IsHost) _prepGen++;
            _localReady = false;
            _handshake.Reset(_transport.IsHost);
            // A peer can be ready before the arena finishes loading.
            ApplyRemoteReady();
            // TE-03: Require genuine PrepArrived/ConfigSync/Ready confirmation for this session (never pooled PlayerObject).
            _partnerArrivedInArena = _isRematchPrep || _remoteReady ||
                (_pendingPartnerArrivedSession != 0u && _pendingPartnerArrivedSession == _activeSessionId);
            _pendingPartnerArrivedSession = 0u;
            _partnerArrivalDeadline = Time.unscaledTime + PartnerArrivalTimeoutSeconds;
            _hud.PrepPrompt = null; // Zero text UI in the arena prep room.
            SetTrialUiSuppression(true);

            var refBody = hero.GetComponent<Renderer>();
            if (_prepRoom) Destroy(_prepRoom.gameObject);
            _prepRoom = TrialPrepRoom.Spawn(
                new Vector3(_arenaCenterX, _arenaFloorY, 0f),
                refBody,
                _transport.IsHost,
                _config,
                _series,
                OnLocalConfigToggle,
                ToggleLocalReady,
                LeaveTrialAndReturn,
                ResetLocalReady,
                () => _handshake.GuestInputLocked,
                OnLocalCharmsChanged,
                OpenPrepSkinPicker,
                IsPrepSkinPickerOpen,
                ResolveSeriesPlayerTransform,
                PlayColosseumCheerSfx);

            // TC-01/TC-12: Apply any next-prep ConfigSync deferred while finishing the prior match.
            if (!_transport.IsHost && _deferredNextPrepConfigSync != null) {
                byte[] deferred = _deferredNextPrepConfigSync;
                _deferredNextPrepConfigSync = null;
                Receive(_transport.PartnerPlayerId, deferred);
                if (!IsPrepPhase) yield break;
            }

            SendPacket(TrialEvent.PrepArrived, w => w.Write(_activeSessionId));
            if (_transport.IsHost) {
                BroadcastConfigSync();
            }
            _prepRoom?.SyncReady(_localReady, _remoteReady);
            NativeFx.PlayBeaconChime(false);
        } catch (Exception ex) {
            Modding.Logger.LogError($"[TrialOfRivals] Failed initializing arena prep room: {ex}");
            _beginArenaCoroutine = null;
            LeaveTrialAndReturn();
            yield break;
        }
        _beginArenaCoroutine = null;
    }

    private static string ConnectionTooSlow => CoopText.Pick(
        "The connection was too slow to start the duel — returning.",
        "연결 응답이 늦어 결투를 중단하고 복귀합니다.");

    private void LeaveTrialAndReturn() => LeaveTrialAndReturn(null);

    // The reason is shown after the return, because the arena hides all prompts.
    private void LeaveTrialAndReturn(string reason) {
        if (reason != null) {
            _postCleanupPrompt = reason;
            _postCleanupPromptSeconds = 4f;
        }
        if (_activeSessionId != 0) NotifyTrialExit(_activeSessionId);
        ReturnToOriginScene();
    }

    private void NotifyTrialExit(uint sessionId) {
        try {
            SendPacket(TrialEvent.LeaveTrial, w => w.Write(sessionId));
        } catch (Exception ex) {
            // The local rollback must still run if the transport is being torn down.
            Modding.Logger.LogWarn($"[TrialOfRivals] Could not send exit notice: {ex.Message}");
        }
    }

    private void SendStartDecision(TrialEvent ev, uint proposalId) {
        SendPacket(ev, w => {
            w.Write(_activeSessionId);
            w.Write(_prepGen);
            w.Write(proposalId);
        });
    }

    private void HostCancelPendingMatchStart() {
        if (_transport != null && _transport.IsHost && _handshake.HostCancelProposal(out uint id))
            SendStartDecision(TrialEvent.MatchStartCancel, id);
    }

    private void SendCountdownSample(TrialEvent ev, uint id, uint sample, float rtt = 0f) {
        if (sample == 0) return;
        SendPacket(ev, w => {
            w.Write(_activeSessionId);
            w.Write(_prepGen);
            w.Write(id);
            w.Write(sample);
            if (ev == TrialEvent.CountdownSchedule) w.Write(rtt);
        });
    }

    private void RejectStart(uint id) {
        _handshake.GuestCancelProposal(id);
        SendStartDecision(TrialEvent.MatchStartReject, id);
        ResetLocalReady();
    }

    private bool CanStartFromPrep => IsPrepPhase && _localReady && !_series.AwaitingOutcomeReceipt && IsSceneSettled() &&
        (_prepRoom == null || !_prepRoom.IsSeatedOnBench) && !IsPrepSkinPickerOpen();

    private void ApplyRemoteReady() {
        _remoteReady = _readySequence.Matches(_prepGen, _config.Revision);
        _remoteReadyPrepGen = _remoteReady ? _prepGen : 0u;
        _remoteReadyRev = _remoteReady ? _config.Revision : 0u;
        _prepRoom?.SyncReady(_localReady, _remoteReady);
    }

    private void OnLocalCharmsChanged() {
        if (!IsPrepPhase) return;
        HostCancelPendingMatchStart();
        // PR-02: Actual charm change invalidates BOTH players' Ready state so opponent sees new build before fight.
        ResetBothReady();
        SendReadyState(false);
        SendPacket(TrialEvent.CharmsChanged, w => {
            w.Write(_prepGen);
            w.Write(_activeSessionId);
        });
    }

    private void ResetLocalReady() {
        if (!IsPrepPhase) return;
        HostCancelPendingMatchStart();
        if (!_localReady) return;
        _localReady = false;
        _prepRoom?.SyncReady(_localReady, _remoteReady);
        SendReadyState(false);
    }

    private void SendReadyState(bool ready) {
        SendPacket(TrialEvent.ReadyState, w => {
            w.Write(ready);
            w.Write(_prepGen);
            w.Write(_config.Revision);
            w.Write(_activeSessionId);
            w.Write(_readySequence.Next());
        });
    }

    private bool OpenPrepSkinPicker() {
        if (!IsPrepPhase || _transport is not EasyHKMPTransportAdapter adapter) return false;
        if (_handshake.GuestInputLocked) return false;
        ResetLocalReady();
        return adapter.ClientManager.SkinPicker.OpenForTrialMirror();
    }

    private bool IsPrepSkinPickerOpen() =>
        _transport is EasyHKMPTransportAdapter adapter && adapter.ClientManager.SkinPicker.IsOpen;

    private void ClosePrepSkinPickerImmediate() {
        if (_transport is EasyHKMPTransportAdapter adapter) {
            adapter.ClientManager.SkinPicker.CloseImmediate();
        }
    }

    private Transform ResolveSeriesPlayerTransform(bool isHostPlayer) {
        if (_transport == null) return null;
        if (isHostPlayer == _transport.IsHost) {
            return HeroController.SilentInstance ? HeroController.SilentInstance.transform : null;
        }
        return FindRemotePlayerTransform(_transport.PartnerPlayerId);
    }

    private void SetTrialUiSuppression(bool suppressed) {
        Hkmp.Game.Client.FriendHealth.SuppressDisplay = suppressed;
        HybridCoopGameBridge.SuppressPartnerDamageAura = suppressed;
        HybridCoopGameBridge.IsPartnerSolidOverride = suppressed;
        var hostMenu = HybridCoopManager.Instance?.HostConfig;
        if (hostMenu) hostMenu.SuppressMenu = suppressed;

        try {
            if (_transport is EasyHKMPTransportAdapter adapter) {
                adapter.ClientManager.SetTrialDisplayNamesHidden(suppressed);
            }
        } catch (Exception ex) {
            Modding.Logger.LogWarn($"[TrialOfRivals] Failed toggling display names ({suppressed}): {ex.Message}");
        }

        // Hide Hollow Knight's native Geo Counter HUD during Trial so stock diamonds sit cleanly in its slot.
        try {
            if (suppressed) {
                if (!_hiddenGeoCounter) {
                    var geo = GameCameras.instance?.hudCanvas?.transform.Find("Geo Counter")?.gameObject;
                    if (geo) {
                        _hiddenGeoCounter = geo;
                        _savedGeoCounterActive = geo.activeSelf;
                        geo.SetActive(false);
                    }
                } else if (_hiddenGeoCounter.activeSelf) {
                    _hiddenGeoCounter.SetActive(false);
                }
            } else if (_hiddenGeoCounter) {
                _hiddenGeoCounter.SetActive(_savedGeoCounterActive);
                _hiddenGeoCounter = null;
            }
        } catch (Exception ex) {
            Modding.Logger.LogWarn($"[TrialOfRivals] Failed toggling Geo Counter ({suppressed}): {ex.Message}");
        }
    }

    private void OnLocalConfigToggle(TrialConfigTarget target, byte arg) {
        if (!IsPrepPhase || _series.AwaitingOutcomeReceipt) return;
        if (_transport.IsHost) {
            HostCancelPendingMatchStart();
            _config.ApplyToggle(target, arg, BrawlBossRegistry.RegisteredMask);
            if (target == TrialConfigTarget.WinsTarget) {
                _series.SetTarget(_config.WinsTarget);
            }
            ResetBothReady();
            BroadcastConfigSync();
            _prepRoom?.SyncConfig(_config, _series, playClack: true);
        } else {
            // PR-07: Block config toggle before initial Host ConfigSync or while locked awaiting MatchStartCommit.
            if (!_handshake.CanGuestToggleConfig) return;
            uint toggleSeq = _handshake.GuestRecordToggle();
            ResetLocalReady();
            SendPacket(TrialEvent.ConfigToggleRequest, w => {
                w.Write((byte)target);
                w.Write(arg);
                w.Write(toggleSeq);
                w.Write(_activeSessionId);
                w.Write(_prepGen);
            });
        }
    }

    private void ResetBothReady() {
        HostCancelPendingMatchStart();
        _readySequence.Invalidate();
        if (!_localReady && !_remoteReady) return;
        _localReady = false;
        _remoteReady = false;
        _remoteReadyPrepGen = 0u;
        _remoteReadyRev = 0u;
        _prepRoom?.SyncReady(false, false);
    }

    private void BroadcastConfigSync() {
        SendPacket(TrialEvent.ConfigSync, w => {
            w.Write(_config.MaxStocks);
            w.Write(_config.JarFrequencyTier);
            w.Write(_config.EnabledBossMask);
            w.Write(_config.WinsTarget);
            w.Write(_series.HostWins);
            w.Write(_series.GuestWins);
            w.Write(_series.HasLastWinner);
            w.Write(_series.LastWinnerIsHost);
            w.Write(_series.PendingAwardAnimation);
            w.Write(_config.Revision);
            w.Write(_activeSessionId);
            w.Write(_prepGen);
            w.Write(_series.ScoreSeq);
            w.Write(_handshake.AppliedToggleSeq);
            w.Write(_series.LastScoredMatchGen);
            w.Write(_series.SettledMatchGen);
        });
    }

    private void SendAuthoritativeMatchEnd(uint matchGen, ushort winnerId) {
        SendPacket(TrialEvent.MatchEnd, w => {
            w.Write(_activeSessionId);
            w.Write(matchGen);
            w.Write(winnerId);
            w.Write(_series.WinsTarget);
            w.Write(_series.HostWins);
            w.Write(_series.GuestWins);
            w.Write(_series.HasLastWinner);
            w.Write(_series.LastWinnerIsHost);
            w.Write(_series.PendingAwardAnimation);
            w.Write(_series.ScoreSeq);
            w.Write(_series.LastScoredMatchGen);
        });
    }

    private void ToggleLocalReady() {
        if (!IsPrepPhase || _series.AwaitingOutcomeReceipt) return;
        if (!_transport.IsHost && !_handshake.CanGuestReady) return;
        // Disallow staying Ready while seated on the prep bench or browsing the Skin Mirror.
        if ((_prepRoom != null && _prepRoom.IsSeatedOnBench) || IsPrepSkinPickerOpen()) {
            ResetLocalReady();
            return;
        }
        _localReady = !_localReady;
        if (!_localReady) HostCancelPendingMatchStart();
        _prepRoom?.SyncReady(_localReady, _remoteReady);
        SendReadyState(_localReady);
    }

    private void BeginActiveCombat(uint proposalId) {
        if (IsMatchActive || _inCountdown || _series.AwaitingOutcomeReceipt) return;
        IsPrepPhase = false;
        _inCountdown = true;
        _handshake.Countdown.Begin(proposalId, Time.unscaledTime);
        try {
            _hud.PrepPrompt = null;
            ClosePrepSkinPickerImmediate();

            if (_prepRoom) {
                _prepRoom.SinkAndDestroy();
                _prepRoom = null;
            }

            if (_countdownCoroutine != null) StopCoroutine(_countdownCoroutine);
            _countdownCoroutine = StartCoroutine(StartCountdownAndFightRoutine(proposalId));
        } catch (Exception ex) {
            Modding.Logger.LogError($"[TrialOfRivals] Failed starting countdown: {ex}");
            LeaveTrialAndReturn();
        }
    }

    private IEnumerator StartCountdownAndFightRoutine(uint proposalId) {
        IsMatchActive = true;
        SetTrialUiSuppression(true);
        _stocks.Reset(_config.MaxStocks);

        _bossOwner = null;
        _transformGen = 0u;
        _brokenTransformGen = 0u;
        _remoteBossLocallyPausedGen = 0u;
        _localJarHitSeq = 0u;
        _endedTransformGens.Clear();
        _expiredKnockbackGens.Clear();
        _endedJarIds.Clear();
        _pendingJarMinHits.Clear();
        _lowestObservedRemoteStocks = _stocks.MaxStocks;
        _localStockSeq = 0u;
        _remoteStockSeq = 0u;
        _groggyUntil = 0f;
        _wasLocalGroggy = false;
        _remoteGroggyUntil = 0f;
        _roarLockUntil = 0f;
        _knockbackUntil = 0f;
        _refillingStock = false;
        _restoringFromBoss = false;
        _finishingMatch = false;
        _awaitingHostMatchEnd = false;
        _lastSyncedHealth = -1;
        _lastSyncedStocks = -1;
        _roundStartBlueMasks = 0;

        var data = PlayerData.instance;
        var hero = HeroController.SilentInstance;
        if (hero && data != null) {
            data.atBench = false;
            // Both rivals begin every round at 0 Soul (fair neutral start), while Overcharming from the bench is allowed!
            hero.ClearMPSendEvents();
            // Team Cherry's standard 3-step refresh (same as BossSequenceController) clears old HUD blue masks
            // before rebuilding the exact vanilla counts for Joni's Blessing, Lifeblood Heart/Core, and Fragile Heart.
            hero.CharmUpdate();
            PlayMakerFSM.BroadcastEvent("CHARM EQUIP CHECK");
            EventRegister.SendEvent("UPDATE BLUE HEALTH");
        }

        _hud.Active = true;
        _hud.MaxStocks = _stocks.MaxStocks;
        _hud.LocalStocks = _stocks.LocalStocks;
        _hud.RemoteStocks = _stocks.RemoteStocks;
        int initMax = data != null ? GetTargetRefillMasks(data) : 9;
        _hud.RemoteMasks = initMax;
        _hud.LocalBossLocked = false;
        _hud.ResetTracker(_stocks.RemoteStocks);
        _remoteMasks = initMax;
        _remoteMaxMasks = initMax;

        // The guest signals only after receiving activation and initializing the match.
        // The probe and confirmations run alongside the existing three beats.
        var clock = _handshake.Countdown;
        if (!_transport.IsHost) SendStartDecision(TrialEvent.CountdownReady, proposalId);
        var beat = NativeFx.FindClip("Zote_Tonk") ?? NativeFx.TryGetNailArtChimeClip();
        float[] pitches = { 0.94f, 1.08f, 1.24f };
        int nextBeat = 0;
        float nextBeatAt = Time.unscaledTime + 0.24f;
        // Only a live, initialized countdown may attest readiness to the other player.
        while (true) {
            float now = Time.unscaledTime;
            // Both players are released at the same moment. An open pause menu would miss it and void the duel.
            PauseManager.ImmediateUnpauseIfPaused();
            if (clock.Expired(now) || _transport == null || !_transport.IsConnected) {
                _countdownCoroutine = null;
                LeaveTrialAndReturn(ConnectionTooSlow);
                yield break;
            }
            if (now >= nextBeatAt && nextBeat < pitches.Length) {
                if (nextBeat == 1 && data != null) _roundStartBlueMasks = Max(0, data.healthBlue);
                NativeFx.PlaySfx(beat ?? NativeFx.TryGetFocusHealClip(), 0.31f, pitches[nextBeat++]);
                nextBeatAt += 0.52f;
            }
            if (IsSceneSettled()) {
                if (clock.CanFight(now)) break;
                if (clock.TryPulse(now, out uint proposal, out byte sequence, out byte echo)) {
                    SendPacket(TrialEvent.CountdownDone, w => {
                        w.Write(_activeSessionId);
                        w.Write(_prepGen);
                        w.Write(proposal);
                        w.Write(sequence);
                        w.Write(echo);
                    });
                }
            }
            yield return null;
        }
        _series.ResetIfCompletedForNewMatch();
        _series.ConsumeAwardAnimation();
        PlayColosseumCheerSfx();
        if (hero) NativeFx.SpawnFocusBurst(hero.transform.position, 1.15f, 0.9f);

        // Enable temporary HKMP PvP for Knight-vs-Knight combat; restored when returning to prep or exiting.
        if (_transport is EasyHKMPTransportAdapter adapter) {
            adapter.ClientManager.SetTrialPvpOverride(true);
        }

        if (_transport.IsHost && !_config.IsPureKnightMode) {
            var (minI, maxI) = _config.GetJarInterval();
            _jarState.ScheduleNext(Time.unscaledTime, UnityEngine.Random.Range(minI, maxI));
        }

        _inCountdown = false;
        _countdownCoroutine = null;
        SyncLocalStockHud(force: true, shockwave: false);
    }

    private static void PlayColosseumCheerSfx() {
        try {
            var cheer = NativeFx.FindClip("crowd_cheer");
            if (cheer) {
                NativeFx.PlaySfx(cheer, 0.48f);
                return;
            }
            foreach (var src in UnityCompat.FindAll<AudioSource>()) {
                if (src && src.clip && !src.loop && src.clip.length < 5f &&
                    src.clip.name.IndexOf("cheer", StringComparison.OrdinalIgnoreCase) >= 0) {
                    NativeFx.PlaySfx(src.clip, 0.72f, 1.0f);
                    return;
                }
            }
        } catch {
        }
        NativeFx.PlaySfx(NativeFx.TryGetFocusHealClip(), 0.78f, 1.05f);
        NativeFx.PlaySfx(NativeFx.TryGetNailArtChimeClip(), 0.58f, 1.18f);
    }

    private static bool IsWaveController(PlayMakerFSM fsm) =>
        fsm && fsm.gameObject.scene.name == ArenaScene &&
        fsm.gameObject.name.StartsWith("Colosseum Manager", StringComparison.OrdinalIgnoreCase) &&
        fsm.FsmName is "Manager" or "Battle Control";

    private void OnWaveFsmEnabled(On.PlayMakerFSM.orig_OnEnable orig, PlayMakerFSM fsm) {
        orig(fsm);
        // HKMP enables the authoritative copy after scene load and during host transfers;
        // keep blocking until the arena exit warp actually leaves Room_Colosseum_Bronze.
        if (_restoringWaves || (!_loadout.IsActive && _returnCoroutine == null && !_warpingOutOfTrial) ||
            !IsWaveController(fsm) || !fsm.enabled) return;
        fsm.enabled = false;
        if (!_disabledWaveFsms.Contains(fsm)) _disabledWaveFsms.Add(fsm);
    }

    private void DisableVanillaColosseumWaves() {
        // Target ONLY Colosseum wave-spawner FSMs so doors, cameras, and hero FSMs remain intact.
        // Preserve already-captured FSMs across rematches so RestoreVanillaColosseumWaves() always
        // has the complete list even after multiple consecutive rematches.
        var fsms = UnityCompat.FindAll<PlayMakerFSM>();
        foreach (var fsm in fsms) {
            if (!fsm || !fsm.gameObject || !fsm.enabled) continue;
            if (IsWaveController(fsm)) {
                fsm.enabled = false;
                if (!_disabledWaveFsms.Contains(fsm)) _disabledWaveFsms.Add(fsm);
            }
        }
    }

    private void RestoreVanillaColosseumWaves() {
        _restoringWaves = true;
        try {
            for (int i = 0; i < _disabledWaveFsms.Count; i++) {
                var fsm = _disabledWaveFsms[i];
                if (fsm) fsm.enabled = true;
            }
            _disabledWaveFsms.Clear();
        } finally {
            _restoringWaves = false;
        }
    }

    private float SampleArenaCenterX(float refX, float floorY) {
        Vector2 origin = new(refX, floorY + 2.0f);
        var leftHit = Physics2D.Raycast(origin, Vector2.left, 45f, TerrainMask);
        var rightHit = Physics2D.Raycast(origin, Vector2.right, 45f, TerrainMask);
        if (leftHit.collider && rightHit.collider) {
            float span = rightHit.point.x - leftHit.point.x;
            if (span >= 20f && span <= 45f) return (leftHit.point.x + rightHit.point.x) * 0.5f;
        }
        return refX;
    }

    private float SampleArenaFloorY(float x, float refY) {
        var hit = Physics2D.Raycast(new Vector2(x, refY + 4.5f), Vector2.down, 18f, TerrainMask);
        return hit.collider ? hit.point.y : refY;
    }

    private bool IsFloorValidAt(float x, float refY) {
        var hit = Physics2D.Raycast(new Vector2(x, refY + 4.5f), Vector2.down, 18f, TerrainMask);
        return hit.collider && hit.collider.GetComponentInParent<DamageHero>() == null;
    }

    private void Update() {
        float now = Time.unscaledTime;
        _loadout.ReconcileBlue(now);

        // Deferred loadout restoration if CleanupMatchState ran while PlayerData was temporarily null.
        if (_loadout.NeedsDeferredRestore && PlayerData.instance != null) {
            _loadout.Restore();
        }

        if (IsSceneSettled() && CanStartTransition()) _entry.Arrive(now);
        // A profile can wake up on a bench. Without a word, both players would wait for the whole loading limit.
        else if (_entry.TakeSeatHint(IsSceneSettled() && IsSeated)) {
            _hud.ShowTransientPrompt(CoopText.Pick("Stand up from the bench to enter the duel.",
                "벤치에서 일어나면 결투에 입장할 수 있습니다."), 5f);
        }
        bool waitingForHost = _entry.WaitingForHost;
        if (_entry.ExpireLaunch(now)) {
            _hud.ShowTransientPrompt(waitingForHost
                ? CoopText.Pick("Your partner is still loading. Accept their invite when it arrives.",
                    "동료가 아직 입장 중입니다. 초대가 오면 수락해 주세요.")
                : CoopText.Pick("Trial entry timed out. Please invite again.",
                    "결투 입장 시간이 지났습니다. 다시 초대해 주세요."));
        } else if (_entry.ShouldOffer(now) && _transport != null && _transport.IsConnected && IsSceneSettled()) {
            RequestEntry(fromLobby: true);
        }

        // Recover standardized loadout & save lock if an arena warp silently failed or timed out,
        // and route through ReturnToOriginScene so a player who landed in Colosseum is never stranded.
        if (_pendingStartAfterWarp && now >= _pendingWarpDeadline) {
            LeaveTrialAndReturn();
            return;
        }

        // Offer accept / timeout handling
        if (_entry.InviteId != 0) {
            if (now >= _entry.ExpiresAt) {
                uint expired = _entry.InviteId;
                RememberClosedSession(expired);
                if (_entry.AwaitingConfirmation) SendPacket(TrialEvent.LeaveTrial, w => w.Write(expired));
                else if (_entry.OwesDecline) SendPacket(TrialEvent.DeclineEntry, w => w.Write(expired));
                _entry.Clear();
                _hud.ShowTransientPrompt(CoopText.Pick(
                    "Trial invite timed out — try again from the signpost or menu.",
                    "결투 초대가 만료되었습니다. 표지판이나 메뉴에서 다시 시도해 주세요."), 3.5f);
            } else if (_entry.ShouldAutoAccept(now) && IsSceneSettled()) {
                AcceptIncomingOffer();
            } else if (_entry.Incoming) {
                if (_promptSeated != IsSeated) UpdatePrepPrompt();
                var cfg = HybridCoopManager.Instance?.Config;
                KeyCode acc = cfg != null ? cfg.AcceptKey : KeyCode.Y;
                bool otherModalActive = HybridCoopManager.Instance?.NpcVoteUI?.IsVisible == true ||
                    HybridCoopManager.Instance?.NpcVote?.HasActiveVote == true ||
                    HybridCoopManager.Instance?.BossSummonUI?.IsVisible == true;
                var actions = GameManager.UnsafeInstance?.inputHandler?.inputActions;
                bool held = Input.GetKey(KeyCode.F) || Input.GetKey(acc) ||
                    (actions != null && (actions.up.IsPressed || actions.quickMap.IsPressed));
                if (_entry.CheckInput(_hud.PromptVisible, otherModalActive || CoopInput.IsTextInputActive ||
                        HybridCoopManager.Instance?.Lobby?.IsOpen == true || !IsSceneSettled(),
                        held, Input.GetKeyDown(KeyCode.F) || CoopInput.AcceptPressed(acc))) {
                    CoopInput.ConsumeAccept();
                    AcceptIncomingOffer();
                }
            }
        }

        // Prep phase: zero-text diegetic tablets + Ready Statue (F key remains as optional shortcut).
        if (IsPrepPhase) {
            if (LeaveIfOutcomeExpired(now)) return;
            // TE-03: Require genuine PrepArrived / Ready / ConfigSync from partner; show reason AFTER return (5-10).
            if (_handshake.PrepTimedOut(_partnerArrivedInArena, _partnerArrivalDeadline, now)) {
                _postCleanupPrompt = CoopText.Pick(
                    "Partner failed to reach the arena — returning.",
                    "상대가 투기장에 입장하지 못해 복귀합니다.");
                _postCleanupPromptSeconds = 3.5f;
                LeaveTrialAndReturn();
                return;
            }
            if (!CoopInput.IsTextInputActive && Input.GetKeyDown(KeyCode.F)) {
                ToggleLocalReady();
            }
            if (_transport.IsHost) {
                bool hostCanStart = CanStartFromPrep;
                if (_handshake.IsHostProposalPending) {
                    if (!hostCanStart || !_remoteReady) {
                        HostCancelPendingMatchStart();
                    } else if (_handshake.HostCheckTimeout(now, out uint cancelledId)) {
                        SendStartDecision(TrialEvent.MatchStartCancel, cancelledId);
                        ResetLocalReady();
                        BroadcastConfigSync();
                    }
                } else if (hostCanStart && _remoteReady && _partnerArrivedInArena &&
                    _remoteReadyPrepGen == _prepGen && _remoteReadyRev == _config.Revision) {
                    uint proposalId = _handshake.HostBeginProposal(_matchGen + 1u, _prepGen, _config.Revision, now, 4.0f);
                    SendPacket(TrialEvent.MatchStart, w => {
                        w.Write(_handshake.PendingMatchGen);
                        w.Write(_prepGen);
                        w.Write(_config.Revision);
                        w.Write(_activeSessionId);
                        w.Write(proposalId);
                    });
                }
            } else if (_handshake.GuestActivationExpired(now)) {
                // The receipt is binding. Never silently release it into a second match.
                LeaveTrialAndReturn(ConnectionTooSlow);
            } else {
                uint id = _handshake.GuestLockedProposalId;
                if (_handshake.GuestCheckCommitTimeout(now)) RejectStart(id);
            }
            return;
        }

        // Check independently of the countdown coroutine. An interrupted animation
        // or failing setup must not leave the save and movement locks in place.
        if (_inCountdown) {
            if (_handshake.Countdown.Expired(now) || _transport == null || !_transport.IsConnected)
                LeaveTrialAndReturn(ConnectionTooSlow);
            return;
        }
        if (!IsMatchActive) return;

        float dt = Time.deltaTime;

        if (AbortExpiredMatchEnd(now)) return;

        // 1) Host-authoritative Boss Soul Glass Jar scheduling (paused during boss, disabled in Pure Knight mode).
        if (_transport.IsHost && !_finishingMatch && !_config.IsPureKnightMode) {
            bool bossActive = _bossOwner.HasValue;
            float spawnX = _arenaCenterX + UnityEngine.Random.Range(-5.5f, 5.5f);
            if (!bossActive && _jarState.TrySpawn(now, false, spawnX, _config.IsPureKnightMode)) {
                BrawlBossKind chosen = _config.PickRandomEnabledBoss(UnityEngine.Random.Range(0, 1024));
                if (chosen != BrawlBossKind.None) {
                    _pendingJarBoss = chosen;
                    float floorY = SampleArenaFloorY(_jarState.SpawnX, _arenaFloorY);
                    SpawnJarVisual(_jarState.JarId, _jarState.SpawnX, floorY, chosen);
                    SendPacket(TrialEvent.JarSpawn, w => {
                        w.Write(_matchGen);
                        w.Write(_jarState.JarId);
                        w.Write(_jarState.SpawnX);
                        w.Write(floorY);
                        w.Write((byte)chosen);
                    });
                }
            }

            var (minI, maxI) = _config.GetJarInterval();
            float nextDelay = UnityEngine.Random.Range(minI, maxI);
            if (_jarState.CheckExpired(now, nextDelay)) {
                DespawnActiveJar();
                SendPacket(TrialEvent.JarState, w => {
                    w.Write(_matchGen);
                    w.Write(_jarState.JarId);
                    w.Write((byte)255);
                });
            }
        }

        // 2) Active Boss tick (roar lock, moveset, diegetic fracture rays, 3.5s->1.5s blink, 15s expiry).
        if (_activeBoss != null && _activeBoss.IsActive) {
            float remaining = Max(0f, _bossClock.EndsAt - now);
            float roarElapsed = now < _roarLockUntil ? now - _roarStartedAt : -1f;
            if (_bossClock.TakeViewerReady(now, IsRoarLocked)) {
                SendPacket(TrialEvent.BossViewerReady, w => {
                    w.Write(_activeSessionId);
                    w.Write(_matchGen);
                    w.Write(_transformGen);
                });
            }
            if (remaining <= 0f || _bossClock.ViewerTimedOut(now)) {
                if (IsLocalBoss) {
                    EndLocalBossExpired();
                } else {
                    // B09 & B10: Shut down remote hazards at the estimated owner deadline so post-expiry hits
                    // cannot land, WITHOUT adding to _endedTransformGens (reserved for authoritative BossExpire)
                    // so a rightful late BossBreak arriving ~0.12s later still opens _remoteGroggyHurtbox!
                    _remoteBossLocallyPausedGen = _transformGen;
                    EndBossLocalInternal(broken: false);
                }
            } else {
                float ratio = IsLocalBoss ? _armorBucket.Ratio : _remoteArmorRatio;
                _activeBoss.Tick(dt, remaining, ratio, roarElapsed);
            }
        }

        // Release Roar Lock / groggy animation control once the lock finishes.
        if (_localInRoarAnim && !IsRoarLocked && !IsLocalGroggy) {
            ReleaseLocalForcedAnimation();
        }

        // 2b) Local 1.5s Groggy aura & natural expiry ("Bang! knockback + 0.5s airborne restore").
        UpdateLocalGroggyState();

        // 2c) Opponent Knight diegetic damage aura (3~4 masks: mist, 1~2 masks: Void + Soul rays).
        UpdateRemoteKnightDamageAura();

        // 3) Remote groggy hurtbox lifetime cleanup.
        if (_remoteGroggyHurtbox && now >= _remoteGroggyUntil) {
            Destroy(_remoteGroggyHurtbox);
            _remoteGroggyHurtbox = null;
        }

        // 4) Sync HUD & opponent health/stocks.
        _hud.LocalStocks = _stocks.LocalStocks;
        _hud.RemoteStocks = _stocks.RemoteStocks;
        _hud.LocalBossLocked = IsLocalBoss;
        if (now >= _nextHudSyncAt) {
            _nextHudSyncAt = now + 0.12f;
            SyncLocalStockHud(force: false, shockwave: false);
        }
    }

    private void UpdatePrepPrompt() {
        // Zero text UI during arena prep phase; minimal prompt only for pre-entry invite consent.
        if (_entry.Incoming) {
            // A seated knight cannot enter the arena, so the keys alone would seem broken.
            _promptSeated = IsSeated;
            // 5-06: Mention both keyboard [F] and gamepad [↑+Map] accept inputs accurately.
            _hud.PrepPrompt = _promptSeated ? CoopText.Pick(
                "Trial of Rivals invite — Stand up, then press [F / ↑+Map] to accept",
                "결투의 시련 초대 — 벤치에서 일어난 뒤 [F / ↑+지도] 키로 수락") : CoopText.Pick(
                "Trial of Rivals invite — Press [F / ↑+Map] to accept",
                "결투의 시련 초대 — [F / ↑+지도] 키로 수락");
        } else if (_entry.AwaitingConfirmation) {
            _hud.PrepPrompt = CoopText.Pick("Waiting for partner to confirm...", "상대의 입장 확인을 기다리는 중...");
        } else if (_entry.Outgoing) {
            _hud.PrepPrompt = CoopText.Pick("Waiting for partner to accept Trial of Rivals...", "상대의 결투의 시련 수락을 기다리는 중...");
        } else {
            _hud.PrepPrompt = null;
        }
    }

    private void UpdateLocalGroggyState() {
        bool groggyNow = IsLocalGroggy;
        if (groggyNow) {
            _wasLocalGroggy = true;
            var hero = HeroController.SilentInstance;
            if (hero) {
                if (!_localGroggyAuraGo) {
                    var refBody = hero.GetComponent<Renderer>();
                    if (refBody) {
                        _localGroggyAuraGo = new GameObject("TrialOfRivals LocalGroggyAura");
                        _localGroggyAuraGo.transform.SetParent(hero.transform, false);
                        _localGroggyAuraGo.transform.localPosition = Vector3.zero;
                        _localGroggyAuraFlare = new SoulFlare(_localGroggyAuraGo, refBody);
                    }
                }
                _localGroggyAuraGo?.SetActive(true);
                _localGroggyAuraFlare?.DrawGroggyAura(Vector3.zero, Time.time);
            }
        } else if (_wasLocalGroggy) {
            _wasLocalGroggy = false;
            if (_localGroggyAuraGo) _localGroggyAuraGo.SetActive(false);
            // Natural 1.5s groggy end (survived without Bonus 1-Hit) -> Bang! knockback + 0.5s hover restore.
            if (!_refillingStock && !_finishingMatch) {
                SendPacket(TrialEvent.BossExpire, w => {
                    w.Write(_matchGen);
                    w.Write(_transformGen);
                });
                StartExpiryRestore();
            }
        }
    }

    private static int GetTotalHealth(PlayerData data) =>
        data == null ? 0 : Max(0, data.health) + Max(0, data.healthBlue);

    private int GetTargetRefillMasks(PlayerData data) {
        if (data == null) return 9;
        if (_roundStartBlueMasks > 0) {
            return Max(1, data.maxHealth) + _roundStartBlueMasks;
        }
        int baseMasks = data.equippedCharm_27 ? Max(1, data.joniHealthBlue) : Clamp(data.maxHealth, 1, 12);
        int blueBonus = (data.equippedCharm_8 ? 2 : 0) + (data.equippedCharm_9 ? 4 : 0);
        return baseMasks + blueBonus;
    }

    private void SyncLocalStockHud(bool force, bool shockwave) {
        var data = PlayerData.instance;
        int hp = Clamp(GetTotalHealth(data), 0, 30);
        int maxHp = Clamp(GetTargetRefillMasks(data), 1, 30);
        if (!force && hp == _lastSyncedHealth && _stocks.LocalStocks == _lastSyncedStocks) return;
        _lastSyncedHealth = hp;
        _lastSyncedStocks = _stocks.LocalStocks;
        uint seq = ++_localStockSeq;

        SendPacket(TrialEvent.StockSync, w => {
            w.Write(_matchGen);
            w.Write((byte)_stocks.LocalStocks);
            w.Write((byte)hp);
            w.Write((byte)maxHp);
            w.Write(shockwave);
            w.Write(seq);
        });
    }

    #region Combat & Stock Hooks

    // Incoming decisions can run before Update. Never let them clear an expired wait.
    private bool LeaveIfOutcomeExpired(float now) {
        if (!_series.OutcomeReceiptExpired(now)) return false;
        LeaveTrialAndReturn(ConnectionTooSlow);
        return true;
    }

    private void ObserveGuestMatchEnd() {
        if (!_transport.IsHost && IsMatchActive && !_finishingMatch) {
            TrialSeriesState.ObserveMatchEnd(Time.unscaledTime, ref _awaitingHostMatchEnd, ref _awaitingHostMatchEndUntil);
        }
    }

    private void SendOutcomeDecision(TrialEvent decision) {
        SendPacket(decision, w => {
            w.Write(_activeSessionId);
            w.Write(_matchGen);
        });
    }

    // Check on receipt too: a late MatchEnd can be dispatched before this frame's Update.
    private bool AbortExpiredMatchEnd(float now) {
        if (!_awaitingHostMatchEnd || _finishingMatch || now < _awaitingHostMatchEndUntil) return false;
        _awaitingHostMatchEnd = false;
        if (_transport != null && _transport.IsConnected && UnitySceneManager.GetActiveScene().name == ArenaScene) {
            _deferredNextPrepConfigSync = null;
            _series.AwaitOutcomeReceipt(_matchGen, now);
            SendOutcomeDecision(TrialEvent.MatchAbort);
            ReturnToPrepForRematch();
        } else {
            ReturnToOriginScene();
        }
        return true;
    }

    private IEnumerator OnHeroDie(On.HeroController.orig_Die orig, HeroController self) {
        if (!IsMatchActive) return orig(self);
        if (IsLocalRefilling) return EmptyCoroutine();

        HandleLocalStockDepleted(self);
        return EmptyCoroutine();
    }

    private void HandleLocalStockDepleted(HeroController hero) {
        if (IsLocalBoss) EndBossLocalInternal(broken: true);
        _groggyUntil = 0f;
        _wasLocalGroggy = false;
        if (_localGroggyAuraGo) _localGroggyAuraGo.SetActive(false);

        bool hasMoreStocks = _stocks.ConsumeLocalStock();
        SyncLocalStockHud(force: true, shockwave: true);

        if (hasMoreStocks) {
            if (_refillCoroutine != null) StopCoroutine(_refillCoroutine);
            _refillCoroutine = StartCoroutine(StockRefillRoutine(hero));
        } else if (!_finishingMatch) {
            // Host-authoritative single winner resolution prevents simultaneous-KO disagreement.
            if (_transport.IsHost) {
                _series.RecordRoundWin(hostWon: false, _matchGen, Time.unscaledTime);
                SendAuthoritativeMatchEnd(_matchGen, _transport.PartnerPlayerId);
                _finishCoroutine = StartCoroutine(MatchFinishRoutine(localWon: false));
            } else {
                ObserveGuestMatchEnd();
            }
        }
    }

    // 0.00~0.35s: "Bang!" shockwave (knocks opponent back + levitates local knight +1 unit)
    // 0.35~1.50s: Airborne sequential mask refill ("tak-tak-tak-tak!" with rising pitch; supports Joni's Blessing)
    private IEnumerator StockRefillRoutine(HeroController hero) {
        _refillingStock = true;
        var data = PlayerData.instance;
        var body = hero ? hero.GetComponent<Rigidbody2D>() : null;

        if (hero) {
            hero.CancelSuperDash();
            NativeFx.SpawnFocusBurst(hero.transform.position, 1.55f, 1.4f);
            // The local hero already plays TAKE_HIT on stock loss.
            NativeFx.PlaySfx(NativeFx.TryGetFocusHealClip(), 0.50f, 0.92f);
        }

        Vector2 startPos = body ? body.position : (hero ? (Vector2)hero.transform.position : Vector2.zero);
        Vector2 hoverPos = startPos + Vector2.up * 1.15f;
        OverrideLocalGravity(body);

        float started = Time.unscaledTime;
        while (Time.unscaledTime - started < TrialStockRefill.LaunchSeconds) {
            if (hero) {
                float u = SmoothStep(0f, 1f, Clamp01((Time.unscaledTime - started) / TrialStockRefill.LaunchSeconds));
                Vector2 p = Vector2.Lerp(startPos, hoverPos, u);
                if (body) {
                    body.position = p;
                    SetVelocity(body, Vector2.zero);
                } else {
                    hero.transform.position = new Vector3(p.x, p.y, hero.transform.position.z);
                }
            }
            yield return null;
        }

        bool isJoni = data != null && data.equippedCharm_27;
        int whiteTarget = data != null ? Clamp(data.maxHealth, 1, 12) : 9;
        int blueTarget = _roundStartBlueMasks > 0
            ? _roundStartBlueMasks
            : (data != null
                ? (isJoni ? Max(0, Max(1, data.joniHealthBlue) - 1) : 0)
                  + (data.equippedCharm_8 ? 2 : 0) + (data.equippedCharm_9 ? 4 : 0)
                : 0);
        int totalSteps = Max(1, whiteTarget + blueTarget);
        if (data != null) {
            data.health = 0;
            data.healthBlue = 0;
        }
        float floorSample = SampleArenaFloorY(startPos.x, Min(startPos.y, _arenaFloorY));
        Vector2 landPos = new(startPos.x, floorSample + 1.42f);
        int lit = 0;
        while (lit < totalSteps) {
            float elapsed = Time.unscaledTime - started;
            int due = TrialStockRefill.MasksDue(elapsed, totalSteps);
            if (hero) {
                // Interpolate every frame, even on frames that do not light a new mask.
                float descent = TrialStockRefill.Descent(elapsed, totalSteps);
                Vector2 targetPos = Vector2.Lerp(hoverPos, landPos, SmoothStep(0f, 1f, descent));
                if (body) {
                    body.position = targetPos;
                    SetVelocity(body, Vector2.zero);
                } else {
                    hero.transform.position = new Vector3(targetPos.x, targetPos.y, hero.transform.position.z);
                }
                // Catch up missed beats without stacking their audio or sending stale HUD packets.
                for (int i = lit + 1; i <= due; i++) {
                    if (i <= whiteTarget) hero.AddHealth(1);
                    else if (data != null) EventRegister.SendEvent("ADD BLUE HEALTH");
                }
                if (due > lit) {
                    float pitch = Lerp(0.92f, 1.44f, (due - 1f) / Max(1, totalSteps - 1));
                    NativeFx.PlaySfx(NativeFx.TryGetNailArtChimeClip() ?? NativeFx.TryGetFocusHealClip(), 0.14f, pitch);
                    if (due == totalSteps) {
                        NativeFx.PlaySfx(NativeFx.TryGetFocusHealClip(), 0.36f, 1.18f);
                        NativeFx.SpawnFocusBurst(landPos, 0.85f, 0.6f);
                    }
                }
            }
            if (due > lit) SyncLocalStockHud(force: true, shockwave: false);
            lit = due;
            if (lit < totalSteps) yield return null;
        }

        RestoreLocalGravity(body);
        _refillingStock = false;
        _refillCoroutine = null;
    }

    private IEnumerator MatchFinishRoutine(bool localWon) {
        if (_finishingMatch) yield break;
        _finishingMatch = true;

        try {
            var hero = HeroController.SilentInstance;
            if (hero) {
                NativeFx.SpawnFocusBurst(hero.transform.position, 1.85f, 1.6f);
                // Hosts hear the victory cheer only after the guest acknowledges the result.
                if (localWon && !_transport.IsHost) PlayColosseumCheerSfx();
                float pitch = _series.AwaitingOutcomeReceipt && _transport.IsHost ? 1f : localWon ? 1.12f : 0.78f;
                NativeFx.PlaySfx(NativeFx.TryGetFocusHealClip(), 0.55f, pitch);
            }

            Time.timeScale = 0.25f;
            yield return new WaitForSecondsRealtime(FinishSlowMoDuration);
            Time.timeScale = 1f;

            yield return new WaitForSecondsRealtime(2.0f);
            _finishCoroutine = null;
            // Default rematch loop: return straight to the Arena Prep Room; players exit via the Exit Lever.
            if (_transport != null && _transport.IsConnected && UnitySceneManager.GetActiveScene().name == ArenaScene) {
                ReturnToPrepForRematch();
            } else {
                ReturnToOriginScene();
            }
        } finally {
            Time.timeScale = 1f;
        }
    }

    private void ReturnToPrepForRematch() {
        StopManagedCoroutine(ref _countdownCoroutine);
        StopManagedCoroutine(ref _refillCoroutine);
        StopManagedCoroutine(ref _expiryCoroutine);
        StopManagedCoroutine(ref _finishCoroutine);

        Time.timeScale = 1f;
        RestoreLocalGravity(null);
        ReleaseLocalForcedAnimation();

        // End active Boss transform (releasing remote PvP body suppression) BEFORE turning off PvP override.
        try { EndBossLocalInternal(broken: false); } catch { }
        try { DespawnActiveJar(); } catch { }

        try {
            if (_transport is EasyHKMPTransportAdapter adapter) {
                adapter.ClientManager.SetTrialPvpOverride(false);
            }
        } catch { }

        IsMatchActive = false;
        _inCountdown = false;
        _refillingStock = false;
        _restoringFromBoss = false;
        _finishingMatch = false;
        _awaitingHostMatchEnd = false;
        _groggyBonusAwarded = false;
        _groggyUntil = 0f;
        _wasLocalGroggy = false;
        _remoteGroggyUntil = 0f;
        _roarLockUntil = 0f;
        _knockbackUntil = 0f;
        _roundStartBlueMasks = 0;
        _remoteBossLocallyPausedGen = 0u;
        _endedJarIds.Clear();
        _pendingJarMinHits.Clear();

        if (_remoteGroggyHurtbox) {
            Destroy(_remoteGroggyHurtbox);
            _remoteGroggyHurtbox = null;
        }
        if (_remoteDamageAuraGo) _remoteDamageAuraGo.SetActive(false);
        if (_localGroggyAuraGo) _localGroggyAuraGo.SetActive(false);
        if (_hud) {
            _hud.Active = false;
            _hud.LocalBossLocked = false;
            _hud.PrepPrompt = null;
        }

        _isRematchPrep = true;
        _beginArenaCoroutine = StartCoroutine(BeginPrepInArenaRoutine());
    }

    private void ReturnToOriginScene() {
        bool wasMidWarp = _pendingStartAfterWarp;
        bool inArena = UnitySceneManager.GetActiveScene().name == ArenaScene;
        CleanupMatchState();
        if ((inArena || wasMidWarp) && _returnCoroutine == null) {
            _returnCoroutine = StartCoroutine(ReturnToOriginRoutine());
        }
    }

    private IEnumerator ReturnToOriginRoutine() =>
        TrialEntry.GuardReturn(ReturnToOriginSteps(), () => {
            _warpingOutOfTrial = false;
            _returnCoroutine = null;
        });

    private IEnumerator ReturnToOriginSteps() {
        string dest = !string.IsNullOrEmpty(_returnScene) ? _returnScene : TrialSignpost.ColosseumLobbyScene;
        string gate = !string.IsNullOrEmpty(_returnGate) ? _returnGate : "left1";
        bool restorePosition = _hasReturnPosition && dest == _returnScene;
        Vector2 position = _returnPosition;

        // Let the caller store _returnCoroutine before this routine can finish.
        yield return null;

        // The game ignores BeginSceneTransition until the current load and hero entry have finished.
        yield return WaitUntilSceneSettled();
        if (!IsSceneSettled() || UnitySceneManager.GetActiveScene().name != ArenaScene) {
            if (UnitySceneManager.GetActiveScene().name == ArenaScene) {
                RecoverFailedArenaExit();
            }
            yield break;
        }

        _warpingOutOfTrial = true;
        if (!WarpToScene(dest, gate)) {
            _warpingOutOfTrial = false;
            RecoverFailedArenaExit();
            yield break;
        }

        // Hero entry moves the knight to the gate, so restore the exact position only after it settles.
        yield return WaitUntilSceneSettled(leavingArena: true);
        var hero = HeroController.SilentInstance;
        if (hero && IsSceneSettled() && UnitySceneManager.GetActiveScene().name == dest) {
            if (restorePosition) {
                DownedController.PlaceHero(hero, position);
            }
            // TE-04: Clear return metadata once we have safely arrived back in the origin scene.
            _returnScene = null;
            _returnGate = null;
            _hasReturnPosition = false;
            // 5-10: Display deferred return reason once safely back in origin scene.
            if (!string.IsNullOrEmpty(_postCleanupPrompt)) {
                _hud.ShowTransientPrompt(_postCleanupPrompt, _postCleanupPromptSeconds > 0f ? _postCleanupPromptSeconds : 3.5f);
                _postCleanupPrompt = null;
                _postCleanupPromptSeconds = 0f;
            }
        } else if (UnitySceneManager.GetActiveScene().name == ArenaScene) {
            RecoverFailedArenaExit();
        }
    }

    private void RecoverFailedArenaExit() {
        Modding.Logger.LogWarn("[TrialOfRivals] Arena return warp failed or timed out; spawning emergency exit.");
        RestoreVanillaColosseumWaves();
        var hero = HeroController.SilentInstance;
        if (!hero || _prepRoom) return;
        var refBody = hero.GetComponent<Renderer>();
        if (!refBody) return;
        float floorY = SampleArenaFloorY(hero.transform.position.x, hero.transform.position.y);
        _prepRoom = TrialPrepRoom.SpawnEmergencyExit(
            new Vector3(hero.transform.position.x + 2.2f, floorY, 0f),
            refBody,
            () => {
                if (_prepRoom) {
                    Destroy(_prepRoom.gameObject);
                    _prepRoom = null;
                }
                if (_returnCoroutine == null) {
                    _returnCoroutine = StartCoroutine(ReturnToOriginRoutine());
                }
            });
    }

    private static bool IsSceneSettled() {
        var gm = GameManager.UnsafeInstance;
        var hero = HeroController.SilentInstance;
        return gm && hero && !gm.IsInSceneTransition && !hero.cState.transitioning &&
            gm.gameState == GlobalEnums.GameState.PLAYING;
    }

    private static IEnumerator WaitUntilSceneSettled(bool leavingArena = false) {
        float waited = 0f;
        // BeginSceneTransition can return before the first frame of the transition.
        while (waited < SceneSettleTimeout &&
               (!IsSceneSettled() || (leavingArena && UnitySceneManager.GetActiveScene().name == ArenaScene))) {
            var gm = GameManager.UnsafeInstance;
            if (!gm || gm.gameState != GlobalEnums.GameState.PAUSED) waited += Time.unscaledDeltaTime;
            yield return null;
        }
    }

    private void OnTakeHealth(On.PlayerData.orig_TakeHealth orig, PlayerData self, int amount) {
        if (!_syncingHudVitals && IsMatchActive && self == PlayerData.instance &&
            (IsLocalBoss || IsLocalRefilling || IsRoarLocked || IsLocalGroggy)) return;
        orig(self, amount);
    }

    private void OnHeroTakeDamage(On.HeroController.orig_TakeDamage orig, HeroController self,
        GameObject source, GlobalEnums.CollisionSide side, int amount, int hazardType) {
        if (!IsMatchActive) {
            orig(self, source, side, amount, hazardType);
            return;
        }
        if (IsLocalRefilling || IsLocalBoss || IsRoarLocked || IsLocalGroggy) return;
        orig(self, source, side, amount, hazardType);
    }

    private void OnAddMPCharge(On.HeroController.orig_AddMPCharge orig, HeroController self, int amount) {
        if (IsLocalBoss) return;
        orig(self, amount);
    }

    private bool BlockedByBossOrLock => IsLocalBoss || IsLocalGroggy || IsLocalRefilling || IsRoarLocked;
    private bool BlockedByStunOrLock => IsLocalGroggy || IsLocalRefilling || IsRoarLocked;
    private bool BlockedFromJump => BlockedByStunOrLock || (IsLocalBoss && _activeBoss?.IsInAttackAction == true);

    private bool OnCanAttack(On.HeroController.orig_CanAttack orig, HeroController self) => !BlockedByBossOrLock && orig(self);
    private bool OnCanCast(On.HeroController.orig_CanCast orig, HeroController self) => !BlockedByBossOrLock && orig(self);
    private bool OnCanFocus(On.HeroController.orig_CanFocus orig, HeroController self) => !BlockedByBossOrLock && orig(self);
    private bool OnCanDash(On.HeroController.orig_CanDash orig, HeroController self) => !BlockedByBossOrLock && orig(self);
    private bool OnCanBackDash(On.HeroController.orig_CanBackDash orig, HeroController self) => !BlockedByBossOrLock && orig(self);
    private bool OnCanJump(On.HeroController.orig_CanJump orig, HeroController self) => !BlockedFromJump && orig(self);
    private bool OnCanDoubleJump(On.HeroController.orig_CanDoubleJump orig, HeroController self) => !BlockedFromJump && orig(self);
    private bool OnCanWallJump(On.HeroController.orig_CanWallJump orig, HeroController self) => !BlockedFromJump && orig(self);
    private bool OnCanSuperDash(On.HeroController.orig_CanSuperDash orig, HeroController self) => !BlockedByBossOrLock && orig(self);
    private bool OnCanNailArt(On.HeroController.orig_CanNailArt orig, HeroController self) => !BlockedByBossOrLock && orig(self);
    private bool OnCanNailCharge(On.HeroController.orig_CanNailCharge orig, HeroController self) => !BlockedByBossOrLock && orig(self);
    private bool OnCanDreamNail(On.HeroController.orig_CanDreamNail orig, HeroController self) => !BlockedByBossOrLock && orig(self);

    private void OnMove(On.HeroController.orig_Move orig, HeroController self, float direction) {
        // Block vanilla Move while Boss or during brief shockwave/roar knockback impulse so velocity isn't overwritten.
        if (IsLocalBoss || (IsMatchActive && Time.unscaledTime < _knockbackUntil)) return;
        if (IsLocalGroggy || IsLocalRefilling || IsRoarLocked) {
            orig(self, 0f);
            return;
        }
        orig(self, direction);
    }

    // The game sets its own jump speed on every physics step of a held jump, so a single push at take-off is lost.
    private void OnJump(On.HeroController.orig_Jump orig, HeroController self) {
        orig(self);
        if (!IsLocalBoss || _activeBoss?.Kind != BrawlBossKind.FalseKnight) return;
        var body = self.GetComponent<Rigidbody2D>();
        if (!body) return;
        Vector2 velocity = BrawlBossCommon.GetVelocity(body);
        float vy = TrialBossMotion.LeapSpeed(velocity.y);
        if (vy > velocity.y) SetVelocity(body, new Vector2(velocity.x, vy));
    }

    // The game runs this on every frame without the jump key and stops any rise once the last jump was long enough.
    private void OnJumpReleased(On.HeroController.orig_JumpReleased orig, HeroController self) {
        var body = self.GetComponent<Rigidbody2D>();
        float vy = body ? BrawlBossCommon.GetVelocity(body).y : 0f;
        orig(self);
        if (!body || !TrialBossMotion.KeepsRise(vy, IsLocalBoss && _activeBoss?.IsInAttackAction == true,
                IsMatchActive && Time.unscaledTime < _knockbackUntil)) return;
        SetVelocity(body, new Vector2(BrawlBossCommon.GetVelocity(body).x, vy));
    }

    #endregion

    #region Boss Jar & Transform Lifecycle

    private void SpawnJarVisual(int jarId, float spawnX, float floorY, BrawlBossKind bossKind) {
        DespawnActiveJar();
        var hero = HeroController.SilentInstance;
        if (!hero) return;
        var refBody = hero.GetComponent<Renderer>();
        _activeJar = BossSoulJar.Spawn(jarId, new Vector3(spawnX, floorY, 0f), refBody, bossKind, OnLocalJarHit);
    }

    private void DespawnActiveJar() {
        if (_activeJar) {
            _activeJar.DespawnFade();
            _activeJar = null;
        }
    }

    private void OnLocalJarHit(int jarId) {
        if (!IsMatchActive || IsLocalRefilling) return;
        float sentAt = Time.unscaledTime;
        uint hitSeq = ++_localJarHitSeq;
        if (_transport.IsHost) {
            ProcessHostJarHit(jarId, _transport.LocalPlayerId, sentAt, hitSeq);
        } else {
            SendPacket(TrialEvent.JarHitRequest, w => {
                w.Write(_matchGen);
                w.Write(jarId);
                w.Write(sentAt);
                w.Write(hitSeq);
            });
        }
    }

    private void ProcessHostJarHit(int jarId, ushort hitterId, float? senderNow = null, uint hitSeq = 0u) {
        if (!IsMatchActive || _finishingMatch) return;
        bool broke = _jarState.TryRegisterHit(jarId, hitterId, Time.unscaledTime, out bool accepted, senderNow, hitSeq);
        if (!accepted) return;

        if (!broke) {
            _activeJar?.ApplyHitsRemaining(_jarState.HitsRemaining);
            SendPacket(TrialEvent.JarState, w => {
                w.Write(_matchGen);
                w.Write(jarId);
                w.Write((byte)_jarState.HitsRemaining);
            });
            return;
        }

        if (_activeJar) {
            _activeJar.Shatter(hitterId == _transport.LocalPlayerId
                ? HeroController.SilentInstance?.transform : FindRemotePlayerTransform(hitterId));
            _activeJar = null;
        }
        BrawlBossKind chosen = _pendingJarBoss != BrawlBossKind.None && _config.IsBossEnabled(_pendingJarBoss)
            ? _pendingJarBoss
            : _config.PickRandomEnabledBoss(UnityEngine.Random.Range(0, 1024));
        if (chosen == BrawlBossKind.None) return;

        uint tGen = ++_transformGen;
        _endedJarIds.Add(jarId);
        _pendingJarMinHits.Remove(jarId);
        SendPacket(TrialEvent.BossTransform, w => {
            w.Write(_matchGen);
            w.Write(tGen);
            w.Write(hitterId);
            w.Write((byte)chosen);
            w.Write(jarId);
        });
        StartBossTransform(hitterId, chosen, tGen);
    }

    private void StartBossTransform(ushort ownerId, BrawlBossKind kind, uint transformGen) {
        bool isLocal = ownerId == _transport.LocalPlayerId;
        var hero = HeroController.SilentInstance;
        Transform remoteHost = isLocal ? null : FindRemotePlayerTransform(ownerId);
        if (!hero || (!isLocal && !remoteHost)) {
            // Never publish an inactive boss with no Tick path to expire it.
            LeaveTrialAndReturn();
            return;
        }
        EndBossLocalInternal(broken: false);
        _bossOwner = ownerId;
        _transformGen = transformGen;
        _remoteBossLocallyPausedGen = 0u;
        _activeBoss = BrawlBossRegistry.Create(kind);
        _roarStartedAt = Time.unscaledTime;
        _roarLockUntil = _roarStartedAt + RoarLockSeconds;
        _remoteArmorRatio = 1f;

        _bossClock.Start(_roarStartedAt, _activeBoss.MaxDuration, waitingForGuest: _transport.IsHost && !isLocal,
            waitForViewer: _transport.IsHost && isLocal, notifyOwner: !_transport.IsHost && !isLocal);

        if (isLocal) {
            // TC-08: If a stock refill was interrupted by Boss transform, complete ALL remaining white + blue masks
            // cleanly and sync HUD before entering Boss state so Joni / Lifeblood / partial refills never lose masks.
            if (_refillingStock) {
                StopManagedCoroutine(ref _refillCoroutine);
                RestoreLocalGravity(null);
                _refillingStock = false;
                var data = PlayerData.instance;
                if (data != null) {
                    bool isJoni = data.equippedCharm_27;
                    int whiteTarget = Clamp(data.maxHealth, 1, 12);
                    int blueTarget = _roundStartBlueMasks > 0
                        ? _roundStartBlueMasks
                        : (isJoni ? Max(0, Max(1, data.joniHealthBlue) - 1) : 0)
                          + (data.equippedCharm_8 ? 2 : 0) + (data.equippedCharm_9 ? 4 : 0);
                    // The HUD can ignore a mask event while it is being rebuilt. The count is what matters for
                    // the duel, so set it directly rather than throwing both players out of the match.
                    if (!TrialBossTransition.FillMasks(whiteTarget, () => data.health, () => hero.AddHealth(1)))
                        data.health = Max(data.health, whiteTarget);
                    if (!TrialBossTransition.FillMasks(blueTarget, () => data.healthBlue,
                            () => EventRegister.SendEvent("ADD BLUE HEALTH")))
                        data.healthBlue = Max(data.healthBlue, blueTarget);
                    SyncLocalStockHud(force: true, shockwave: false);
                }
            }
            if (_restoringFromBoss) {
                StopManagedCoroutine(ref _expiryCoroutine);
                RestoreLocalGravity(null);
                _restoringFromBoss = false;
            }
            hero.CancelSuperDash();
        }
        // The roar locks both players, so neither may keep healing through it.
        try { hero.spellControl?.SendEvent("FOCUS CANCEL"); } catch { }

        if (!isLocal) {
            PlayLocalForcedAnimation(hero, "Roar Lock");
            ApplyRemoteShockwaveKnockback(ownerId, horizontalImpulse: 8.5f, upwardImpulse: 3.2f);

            // Suppress HKMP's default PvP body DamageHero on the remote Boss so only BossHurtbox registers hits.
            if (_transport is EasyHKMPTransportAdapter adapter) {
                adapter.ClientManager.SetRemotePlayerPvpBodySuppressed(ownerId, true);
            }
        }

        if (isLocal) {
            int nail = PlayerData.instance != null ? Max(5, PlayerData.instance.nailDamage) : 21;
            int armorMax = BrawlBossSpecs.ComputeArmorHp(kind, nail);
            _armorBucket.Reset(armorMax);
            SuppressBossRestrictedCharms(true);
            _activeBoss.Begin(
                hero.transform,
                hero.GetComponent<Renderer>(),
                isLocal: true,
                onLocalAction: (slot, pos, facing, actionId) => {
                    float ownerRem = Max(0f, _bossClock.EndsAt - Time.unscaledTime);
                    SendPacket(TrialEvent.BossAction, w => {
                        w.Write(_matchGen);
                        w.Write(_transformGen);
                        w.Write((byte)slot);
                        w.Write(pos.x);
                        w.Write(pos.y);
                        w.Write(facing);
                        w.Write(actionId);
                        w.Write(ownerRem);
                    });
                },
                onRemoteHitReceived: null,
                onRemoteAttackHitLocal: null,
                isRoarLocked: () => IsRoarLocked || _bossClock.WaitingForViewer,
                onLocalActionEnd: (slot, actionId, landed, landPos, landFacing) => {
                    SendPacket(TrialEvent.BossActionEnd, w => {
                        w.Write(_matchGen);
                        w.Write(_transformGen);
                        w.Write((byte)slot);
                        w.Write(actionId);
                        w.Write(landed);
                        w.Write(landPos.x);
                        w.Write(landPos.y);
                        w.Write(landFacing);
                    });
                },
                onLocalApexOrbs: (apex, actionId) => {
                    SendPacket(TrialEvent.BossApexOrbs, w => {
                        w.Write(_matchGen);
                        w.Write(_transformGen);
                        w.Write(apex.x);
                        w.Write(apex.y);
                        w.Write(actionId);
                    });
                },
                onLocalLandImpact: (landPos, facing, actionId) => {
                    SendPacket(TrialEvent.BossLandImpact, w => {
                        w.Write(_matchGen);
                        w.Write(_transformGen);
                        w.Write(landPos.x);
                        w.Write(landPos.y);
                        w.Write(facing);
                        w.Write(actionId);
                    });
                });
        } else {
            var remoteRend = remoteHost.GetComponent<Renderer>() ?? hero.GetComponent<Renderer>();
            _activeBoss.Begin(
                remoteHost,
                remoteRend,
                isLocal: false,
                onLocalAction: null,
                onRemoteHitReceived: (dmg, burstId, isSpell, sentAt) => {
                    SendPacket(TrialEvent.BossDamageRequest, w => {
                        w.Write(_matchGen);
                        w.Write(_transformGen);
                        w.Write((ushort)Clamp(dmg, 1, 500));
                        w.Write(burstId);
                        w.Write(isSpell);
                        w.Write(sentAt);
                    });
                },
                onRemoteAttackHitLocal: (dmg, sourcePos) => ApplyRemoteBossDamageToLocalHero(dmg, sourcePos),
                isRoarLocked: () => IsRoarLocked);
        }
    }

    private void ApplyRemoteBossDamageToLocalHero(int damage, Vector2 sourcePos) {
        var hero = HeroController.SilentInstance;
        // B09: Enforce transform active + expiry cutoff right at damage application time.
        if (!IsMatchActive || !hero || IsLocalBoss || !_bossOwner.HasValue || Time.unscaledTime >= _bossClock.EndsAt ||
            IsLocalRefilling || IsRoarLocked || hero.cState.invulnerable || hero.cState.shadowDashing) return;
        var side = hero.transform.position.x >= sourcePos.x
            ? GlobalEnums.CollisionSide.left
            : GlobalEnums.CollisionSide.right;
        hero.TakeDamage(gameObject, side, Clamp(damage, 1, 2), 1);
    }

    private void EndLocalBossExpired() {
        uint tGen = _transformGen;
        EndBossLocalInternal(broken: false);
        SendPacket(TrialEvent.BossExpire, w => {
            w.Write(_matchGen);
            w.Write(tGen);
        });
        StartExpiryRestore();
    }

    private void StartExpiryRestore() {
        if (_expiryCoroutine != null) StopCoroutine(_expiryCoroutine);
        _expiryCoroutine = StartCoroutine(BossExpiryRestoreRoutine());
    }

    // 0.50s airborne hover recovery ("Bang! -> hover snap-back") with invulnerability.
    private IEnumerator BossExpiryRestoreRoutine() {
        _restoringFromBoss = true;
        var hero = HeroController.SilentInstance;
        var body = hero ? hero.GetComponent<Rigidbody2D>() : null;
        if (hero) {
            NativeFx.SpawnFocusBurst(hero.transform.position, 1.25f, 1.0f);
            NativeFx.PlaySfx(NativeFx.TryGetFocusHealClip(), 0.58f, 1.16f);
        }

        Vector2 startPos = body ? body.position : (hero ? (Vector2)hero.transform.position : Vector2.zero);
        Vector2 hoverPos = startPos + Vector2.up * 0.85f;
        OverrideLocalGravity(body);

        float t = 0f;
        while (t < ExpiryRestoreSeconds) {
            t += Time.deltaTime;
            if (body) {
                float u = SmoothStep(0f, 1f, Clamp01(t / (ExpiryRestoreSeconds * 0.5f)));
                body.position = Vector2.Lerp(startPos, hoverPos, u);
                SetVelocity(body, Vector2.zero);
            }
            yield return null;
        }

        RestoreLocalGravity(body);
        _restoringFromBoss = false;
        _expiryCoroutine = null;
    }

    private void EndBossLocalInternal(bool broken) {
        _bossClock.Stop();
        ushort? prevOwner = _bossOwner;
        if (_activeBoss != null) {
            _activeBoss.End(broken);
            _activeBoss = null;
        }
        _bossOwner = null;
        if (prevOwner.HasValue && _transport is EasyHKMPTransportAdapter adapter) {
            adapter.ClientManager.SetRemotePlayerPvpBodySuppressed(prevOwner.Value, false);
        }
        SuppressBossRestrictedCharms(false);
        if (_transport != null && _transport.IsHost && IsMatchActive && !_config.IsPureKnightMode) {
            var (minI, maxI) = _config.GetJarInterval();
            _jarState.ScheduleNext(Time.unscaledTime, UnityEngine.Random.Range(minI, maxI));
        }
    }

    private void SuppressBossRestrictedCharms(bool suppress) {
        var data = PlayerData.instance;
        var hero = HeroController.SilentInstance;
        if (data == null) {
            if (!suppress) _bossCharmsSuppressed = false;
            return;
        }

        // None of charms 12/22/38/39/40 modify maxHealth or blue health; toggling via SetBoolInternal +
        // carefreeShieldEquipped + CHARM EQUIP CHECK despawns/respawns minions & Dreamshield cleanly
        // without calling CharmUpdate()/UPDATE BLUE HEALTH (which would alter health or double Joni masks).
        if (suppress && !_bossCharmsSuppressed) {
            bool anyRestricted = data.equippedCharm_12 || data.equippedCharm_38 ||
                data.equippedCharm_39 || data.equippedCharm_40 || data.equippedCharm_22;
            if (!anyRestricted) return;
            _bossCharmsSuppressed = true;
            _savedThorns = data.equippedCharm_12;
            _savedDreamshield = data.equippedCharm_38;
            _savedWeaversong = data.equippedCharm_39;
            _savedGrimmchild = data.equippedCharm_40;
            _savedGlowingWomb = data.equippedCharm_22;

            data.SetBoolInternal("equippedCharm_12", false);
            data.SetBoolInternal("equippedCharm_38", false);
            data.SetBoolInternal("equippedCharm_39", false);
            data.SetBoolInternal("equippedCharm_40", false);
            data.SetBoolInternal("equippedCharm_22", false);
        } else if (!suppress && _bossCharmsSuppressed) {
            _bossCharmsSuppressed = false;
            data.SetBoolInternal("equippedCharm_12", _savedThorns);
            data.SetBoolInternal("equippedCharm_38", _savedDreamshield);
            data.SetBoolInternal("equippedCharm_39", _savedWeaversong);
            data.SetBoolInternal("equippedCharm_40", _savedGrimmchild);
            data.SetBoolInternal("equippedCharm_22", _savedGlowingWomb);
        } else {
            return;
        }

        if (hero) {
            hero.carefreeShieldEquipped = data.equippedCharm_40 && data.grimmChildLevel == 5;
        }
        PlayMakerFSM.BroadcastEvent("CHARM EQUIP CHECK");
    }

    private void SpawnRemoteGroggyHurtbox(ushort partnerId, float duration = GroggySeconds) {
        if (_remoteGroggyHurtbox) Destroy(_remoteGroggyHurtbox);
        Transform remote = FindRemotePlayerTransform(partnerId);
        if (!remote) return;

        _remoteGroggyUntil = Time.unscaledTime + Max(0.20f, duration);
        _remoteGroggyHurtbox = new GameObject("TrialOfRivals GroggyHurtbox");
        _remoteGroggyHurtbox.transform.SetParent(remote, false);
        _remoteGroggyHurtbox.transform.localPosition = Vector3.zero;
        _remoteGroggyHurtbox.layer = 11;

        var col = _remoteGroggyHurtbox.AddComponent<BoxCollider2D>();
        col.isTrigger = true;
        col.size = new Vector2(1.4f, 1.8f);
        var resp = _remoteGroggyHurtbox.AddComponent<GroggyHurtboxResponder>();
        resp.OnBonusHit = () => {
            if (_remoteGroggyHurtbox) {
                Destroy(_remoteGroggyHurtbox);
                _remoteGroggyHurtbox = null;
            }
            // TC-02: Bonus impact VFX/SFX & +11 Soul fire strictly upon GroggyBonusConfirm from the groggy rival.
            SendPacket(TrialEvent.GroggyBonusHit, w => {
                w.Write(_matchGen);
                w.Write(_transformGen);
            });
        };
    }

    #endregion

    #region Networking

    private void SendPacket(TrialEvent ev, Action<BinaryWriter> writeBody) {
        if (_transport == null || !_transport.IsConnected) return;
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms)) {
            if (!TrialEnvelope.Write(w, ev, _activeSessionId)) return;
            writeBody?.Invoke(w);
        }
        _transport.SendReliable((byte)HybridPacketId.TrialOfRivals, ms.ToArray());
    }

    private void Receive(ushort sender, byte[] payload) {
        if (payload == null || payload.Length < 1) return;
        using var ms = new MemoryStream(payload);
        using var r = new BinaryReader(ms);
        if (sender != _transport.PartnerPlayerId || !TrialEnvelope.TryRead(r, _activeSessionId, out var ev)) return;

        switch (ev) {
            case TrialEvent.OfferEntry: {
                int stocks = ms.Position < ms.Length ? r.ReadByte() : 3;
                uint inviteId = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : 0u;
                bool fromLobby = ms.Position < ms.Length && r.ReadBoolean();
                if (inviteId == 0u || _closedSessionIds.Contains(inviteId)) break;
                if (_entry.AwaitingConfirmation && Time.unscaledTime < _entry.ExpiresAt) {
                    // A retransmit or a crossed offer cannot replace an accepted invitation.
                    if (_entry.InviteId != inviteId)
                        SendPacket(TrialEvent.DeclineEntry, w => w.Write(inviteId));
                    break;
                }
                // TE-02: Ignore new offers while warping/initializing/active so accepted invite ID cannot be overwritten.
                if (IsMatchActive || IsPrepPhase || _pendingStartAfterWarp || _beginArenaCoroutine != null || _loadout.IsActive) break;
                if (Summoning || _returnCoroutine != null) {
                    RememberClosedSession(inviteId);
                    SendPacket(TrialEvent.DeclineEntry, w => w.Write(inviteId));
                    break;
                }
                // TE-02: Expire stale outgoing offer BEFORE checking simultaneous-offer tie-breaker!
                if (_entry.InviteId != 0 && Time.unscaledTime >= _entry.ExpiresAt) {
                    uint expired = _entry.InviteId;
                    RememberClosedSession(expired);
                    if (_entry.AwaitingConfirmation) SendPacket(TrialEvent.LeaveTrial, w => w.Write(expired));
                    else if (_entry.OwesDecline) SendPacket(TrialEvent.DeclineEntry, w => w.Write(expired));
                    _entry.Clear();
                    _hud.PrepPrompt = null;
                    if (_closedSessionIds.Contains(inviteId)) break;
                }
                if (_entry.Incoming && _entry.InviteId == inviteId) break;
                // Simultaneous OfferEntry tie-breaker: Host keeps its offer; Guest yields & accepts Host's offer.
                bool crossed = _entry.Outgoing;
                if (crossed && _transport.IsHost) break;
                RememberClosedSession(_entry.InviteId);
                _entry.Open(inviteId, incoming: true, fromLobby, Time.unscaledTime);
                _offeredStocks = stocks;
                NativeFx.PlayBeaconChime(true);
                _hud.PrepPrompt = null;
                UpdatePrepPrompt();
                if (crossed) AcceptIncomingOffer();
                break;
            }

            case TrialEvent.AcceptEntry: {
                int stocks = ms.Position < ms.Length ? r.ReadByte() : _offeredStocks;
                uint inviteId = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : 0u;
                // TE-02 & TE-03: Check expiry, matching invite ID, and closed-session set (out-of-order LeaveTrial).
                if (TrialEntry.MatchesSession(inviteId, _activeSessionId)) break;
                bool validInvite = !_closedSessionIds.Contains(inviteId) &&
                    !IsMatchActive && !IsPrepPhase && !_pendingStartAfterWarp && _beginArenaCoroutine == null &&
                    _entry.TakeOutgoing(inviteId, Time.unscaledTime);
                if (!validInvite) {
                    SendPacket(TrialEvent.DeclineEntry, w => w.Write(inviteId));
                    break;
                }
                _hud.PrepPrompt = null;
                if (!EnterArenaPrep(stocks, inviteId)) {
                    // Requester could not enter (e.g. bench/cutscene) -> notify partner so they aren't stranded.
                    RememberClosedSession(inviteId);
                    SendPacket(TrialEvent.LeaveTrial, w => w.Write(inviteId));
                    _hud.ShowTransientPrompt(CoopText.Pick("Could not enter the trial. Please try again.",
                        "결투에 입장할 수 없습니다. 다시 시도해 주세요."));
                } else {
                    SendPacket(TrialEvent.EntryConfirmed, w => w.Write(inviteId));
                }
                break;
            }

            case TrialEvent.EntryConfirmed: {
                if (ms.Length - ms.Position < 4) break;
                uint inviteId = r.ReadUInt32();
                if (TrialEntry.MatchesSession(inviteId, _activeSessionId)) break;
                if (!_entry.TakeConfirmation(inviteId, Time.unscaledTime)) {
                    SendPacket(TrialEvent.LeaveTrial, w => w.Write(inviteId));
                    break;
                }
                _hud.PrepPrompt = null;
                if (!EnterArenaPrep(_offeredStocks, inviteId)) {
                    RememberClosedSession(inviteId);
                    SendPacket(TrialEvent.LeaveTrial, w => w.Write(inviteId));
                    _hud.ShowTransientPrompt(CoopText.Pick("Could not enter the trial. Please try again.",
                        "결투에 입장할 수 없습니다. 다시 시도해 주세요."));
                }
                break;
            }

            case TrialEvent.DeclineEntry: {
                uint inviteId = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : 0u;
                RememberClosedSession(inviteId);
                if ((_entry.Outgoing || _entry.AwaitingConfirmation) && inviteId == _entry.InviteId) {
                    _entry.Clear();
                    _hud.ShowTransientPrompt(CoopText.Pick("Partner unavailable. Please try again.",
                        "동료가 지금은 입장할 수 없습니다. 다시 시도해 주세요."));
                }
                // TE-03: Accept DeclineEntry across ALL pre-match phases (warp, 2-frame settle, prep room).
                if ((_pendingStartAfterWarp || _beginArenaCoroutine != null || IsPrepPhase || _loadout.IsActive) &&
                    !IsMatchActive && TrialEntry.MatchesSession(inviteId, _activeSessionId)) {
                    ReturnToOriginScene();
                }
                break;
            }

            case TrialEvent.PrepArrived: {
                if (ms.Length - ms.Position < 4) break;
                uint sessionId = r.ReadUInt32();
                if (sessionId == 0u || _closedSessionIds.Contains(sessionId)) break;
                if (IsPrepPhase && TrialEntry.MatchesSession(sessionId, _activeSessionId)) {
                    _partnerArrivedInArena = true;
                    if (_transport.IsHost) {
                        BroadcastConfigSync();
                        // PR-08: Resend Host's current ReadyState when Guest arrives in rematch Prep Room.
                        SendReadyState(_localReady);
                    }
                } else if (_entry.CanBufferArrival(sessionId, _activeSessionId,
                        _pendingStartAfterWarp || _beginArenaCoroutine != null)) {
                    _pendingPartnerArrivedSession = sessionId;
                }
                break;
            }

            case TrialEvent.ReadyState: {
                if (ms.Length - ms.Position < 17 || _activeSessionId == 0u) break;
                bool ready = r.ReadBoolean();
                uint prepGen = r.ReadUInt32();
                uint rev = r.ReadUInt32();
                uint session = r.ReadUInt32();
                uint seq = r.ReadUInt32();
                if (!_readySequence.Receive(session, _activeSessionId, prepGen, rev, seq, ready)) break;
                if (!IsPrepPhase || prepGen != _prepGen || rev != _config.Revision) {
                    if (IsPrepPhase && _transport.IsHost) BroadcastConfigSync();
                    break;
                }
                _partnerArrivedInArena = true;
                ApplyRemoteReady();
                if (!ready) HostCancelPendingMatchStart();
                break;
            }

            case TrialEvent.CharmsChanged: {
                if (ms.Length - ms.Position < 8) break;
                uint prepGen = r.ReadUInt32();
                if (r.ReadUInt32() == _activeSessionId && IsPrepPhase && prepGen == _prepGen) {
                    // The sender's sequenced Ready(false) can be overtaken by a newer Ready(true).
                    // This event only revokes our own agreement to their previous build.
                    ResetLocalReady();
                }
                break;
            }

            case TrialEvent.ConfigToggleRequest: {
                if (!_transport.IsHost || !IsPrepPhase || ms.Length - ms.Position < 14) break;
                var target = (TrialConfigTarget)r.ReadByte();
                byte arg = r.ReadByte();
                uint seq = r.ReadUInt32();
                if (r.ReadUInt32() != _activeSessionId || r.ReadUInt32() != _prepGen ||
                    _series.AwaitingOutcomeReceipt) break;
                if (_handshake.HostApplyToggles(seq, target, arg, (rule, value) => {
                    _config.ApplyToggle(rule, value, BrawlBossRegistry.RegisteredMask);
                    if (rule == TrialConfigTarget.WinsTarget) _series.SetTarget(_config.WinsTarget);
                })) {
                    ResetBothReady();
                    _prepRoom?.SyncConfig(_config, _series, playClack: true);
                }
                BroadcastConfigSync();
                break;
            }

            case TrialEvent.ConfigSync: {
                // PR-04: Only the Host is authoritative for ConfigSync; ignore any guest-originated ConfigSync.
                if (_transport.IsHost || ms.Position + 16 > ms.Length) break;
                byte stocks = r.ReadByte();
                byte jarTier = r.ReadByte();
                ulong mask = r.ReadUInt64();
                byte winsTarget = r.ReadByte();
                byte hostWins = r.ReadByte();
                byte guestWins = r.ReadByte();
                bool hasLastWinner = r.ReadBoolean();
                bool lastWinnerIsHost = r.ReadBoolean();
                bool pendingAward = r.ReadBoolean();
                uint? rev = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : (uint?)null;
                uint? sessionId = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : (uint?)null;
                uint? hostPrepGen = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : (uint?)null;
                uint? scoreSeq = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : (uint?)null;
                uint ackedToggleSeq = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : 0u;
                uint? lastScoredGen = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : (uint?)null;
                uint settledMatchGen = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : 0u;

                if (_activeSessionId == 0u || sessionId != _activeSessionId ||
                    !hostPrepGen.HasValue || hostPrepGen.Value == 0 || hostPrepGen.Value < _prepGen) break;
                // A rematch starts with the last generation until the new host snapshot arrives.
                if (IsPrepPhase && !_handshake.HasInitialConfig && hostPrepGen == _prepGen) break;
                // Do not display a provisional victory after the guest has already voided it.
                float receivedAt = Time.unscaledTime;
                if (LeaveIfOutcomeExpired(receivedAt) || !_series.CanApplyOutcomeSnapshot(settledMatchGen)) break;
                if (IsMatchActive || _finishingMatch) {
                    if (!hostPrepGen.HasValue || hostPrepGen.Value <= _prepGen) break;
                    ObserveGuestMatchEnd();
                    _deferredNextPrepConfigSync = (byte[])payload.Clone();
                    break;
                }
                if (!IsPrepPhase) {
                    if (_pendingStartAfterWarp || _beginArenaCoroutine != null)
                        _deferredNextPrepConfigSync = (byte[])payload.Clone();
                    break;
                }
                bool isNewSession = sessionId.HasValue && sessionId.Value > _config.SessionId;
                bool configChanged = rev != _config.Revision ||
                    stocks != _config.MaxStocks || jarTier != _config.JarFrequencyTier ||
                    mask != _config.EnabledBossMask || winsTarget != _config.WinsTarget;
                bool scoreChanged = winsTarget != _series.WinsTarget || hostWins != _series.HostWins || guestWins != _series.GuestWins;
                // PR-06: Session-scoped revision gate prevents prior aborted entries from poisoning next entry.
                if (!_config.ApplySync(stocks, jarTier, mask, winsTarget, rev, sessionId)) break;
                bool prepGenChanged = hostPrepGen.Value != _prepGen;
                if (prepGenChanged) {
                    _handshake.Reset(false);
                    _prepGen = hostPrepGen.Value;
                }
                _partnerArrivedInArena = true;
                _handshake.GuestOnConfigSync(ackedToggleSeq, configChanged);
                // TC-01 & TC-12: Guest ONLY adopts Host's authoritative ScoreSeq & series snapshot.
                if (!_series.SyncFromHost(winsTarget, hostWins, guestWins, hasLastWinner, lastWinnerIsHost,
                    pendingAward: scoreChanged ? pendingAward : _series.PendingAwardAnimation,
                    scoreSeq: scoreSeq, newSession: isNewSession, lastScoredMatchGen: lastScoredGen)) break;
                _series.ConfirmOutcome(settledMatchGen, receivedAt);
                if (configChanged) ResetLocalReady();
                ApplyRemoteReady();
                _prepRoom?.SyncConfig(_config, _series, playClack: configChanged);
                break;
            }

            case TrialEvent.MatchStart: {
                if (_transport.IsHost || !IsPrepPhase || ms.Length - ms.Position < 20) break;
                uint match = r.ReadUInt32();
                uint prep = r.ReadUInt32();
                uint rev = r.ReadUInt32();
                uint session = r.ReadUInt32();
                uint id = r.ReadUInt32();
                if (session != _activeSessionId || prep != _prepGen || id == 0u ||
                    id == _handshake.GuestLockedProposalId) break;
                if (!_handshake.GuestTryAckProposal(id, match, prep, rev, _prepGen, _config.Revision,
                        CanStartFromPrep, Time.unscaledTime)) {
                    // A refused proposal never invalidates a match generation.
                    _handshake.GuestCancelProposal(id);
                    SendStartDecision(TrialEvent.MatchStartReject, id);
                    break;
                }
                SendPacket(TrialEvent.MatchStartAck, w => {
                    w.Write(_activeSessionId);
                    w.Write(match);
                    w.Write(_prepGen);
                    w.Write(id);
                });
                break;
            }

            case TrialEvent.MatchStartAck: {
                if (!_transport.IsHost || !IsPrepPhase || ms.Length - ms.Position < 16) break;
                uint session = r.ReadUInt32();
                uint match = r.ReadUInt32();
                uint prep = r.ReadUInt32();
                uint id = r.ReadUInt32();
                if (session != _activeSessionId || id != _handshake.ActiveProposalId ||
                    prep != _prepGen || _handshake.HostAwaitingReceipt) break;
                if (!_handshake.HostTryCommitOnAck(id, match, prep, _prepGen, _config.Revision,
                        CanStartFromPrep, _remoteReady, out uint pending, Time.unscaledTime)) {
                    HostCancelPendingMatchStart();
                    break;
                }
                SendPacket(TrialEvent.MatchStartCommit, w => {
                    w.Write(id);
                    w.Write(pending);
                    w.Write(_activeSessionId);
                    w.Write(_prepGen);
                });
                break;
            }

            case TrialEvent.MatchStartCommit: {
                if (_transport.IsHost || !IsPrepPhase || ms.Length - ms.Position < 16) break;
                uint id = r.ReadUInt32();
                uint match = r.ReadUInt32();
                if (r.ReadUInt32() != _activeSessionId || r.ReadUInt32() != _prepGen ||
                    id != _handshake.GuestLockedProposalId || _handshake.GuestAwaitingActivation) break;
                if (!CanStartFromPrep || _config.Revision != _handshake.GuestLockedRev ||
                    !_handshake.GuestTryCommit(id, match, Time.unscaledTime)) {
                    RejectStart(id);
                    break;
                }
                SendStartDecision(TrialEvent.MatchStartReceipt, id);
                break;
            }

            case TrialEvent.CountdownReady:
            case TrialEvent.CountdownProbe:
            case TrialEvent.CountdownSample:
            case TrialEvent.CountdownSchedule:
            case TrialEvent.CountdownDone: {
                if (!_inCountdown || sender != _transport.PartnerPlayerId || ms.Length - ms.Position < 12 ||
                    r.ReadUInt32() != _activeSessionId || r.ReadUInt32() != _prepGen) break;
                uint id = r.ReadUInt32();
                var clock = _handshake.Countdown;
                float now = Time.unscaledTime;
                bool host = _transport.IsHost;
                if (ev == TrialEvent.CountdownDone) {
                    if (ms.Length - ms.Position == 2) clock.ReceivePulse(id, r.ReadByte(), r.ReadByte(), now);
                } else if (ev == TrialEvent.CountdownReady && host) {
                    SendCountdownSample(TrialEvent.CountdownProbe, id, clock.Probe(id, now));
                } else if (ms.Length - ms.Position >= 4) {
                    uint sample = r.ReadUInt32();
                    if (ev == TrialEvent.CountdownProbe && !host && clock.Stamp(id, sample, now)) {
                        SendCountdownSample(TrialEvent.CountdownSample, id, sample);
                    } else if (ev == TrialEvent.CountdownSample && host) {
                        if (clock.Measure(id, sample, now, out float rtt, out bool retry))
                            SendCountdownSample(TrialEvent.CountdownSchedule, id, sample, rtt);
                        else if (retry)
                            SendCountdownSample(TrialEvent.CountdownProbe, id, clock.Probe(id, now));
                    } else if (ev == TrialEvent.CountdownSchedule && !host && ms.Length - ms.Position >= 4) {
                        clock.Schedule(id, sample, r.ReadSingle(), now);
                    }
                }
                break;
            }

            case TrialEvent.MatchStartReceipt:
            case TrialEvent.MatchStartReject:
            case TrialEvent.MatchStartActivate:
            case TrialEvent.MatchStartCancel: {
                if (!IsPrepPhase || ms.Length - ms.Position < 12 ||
                    r.ReadUInt32() != _activeSessionId || r.ReadUInt32() != _prepGen) break;
                uint id = r.ReadUInt32();
                if (_transport.IsHost) {
                    if (id == 0 || id != _handshake.ActiveProposalId) break;
                    if (ev == TrialEvent.MatchStartReject) {
                        HostCancelPendingMatchStart();
                        ResetLocalReady();
                    } else if (ev == TrialEvent.MatchStartReceipt) {
                        uint match = _handshake.PendingMatchGen;
                        if (!CanStartFromPrep || !_remoteReady || _config.Revision != _handshake.PendingRev ||
                            !_handshake.HostTryActivate(id, match, Time.unscaledTime)) {
                            HostCancelPendingMatchStart();
                            break;
                        }
                        SendStartDecision(TrialEvent.MatchStartActivate, id);
                        _matchGen = match;
                        BeginActiveCombat(id);
                    }
                } else if (ev == TrialEvent.MatchStartCancel) {
                    if (_handshake.GuestCancelProposal(id)) ResetLocalReady();
                    else if (!_handshake.GuestInputLocked) SendReadyState(_localReady);
                } else if (ev == TrialEvent.MatchStartActivate) {
                    if (!_handshake.GuestAwaitingActivation || id != _handshake.GuestLockedProposalId) break;
                    if (!CanStartFromPrep || _config.Revision != _handshake.GuestLockedRev ||
                        _handshake.GuestActivationExpired(Time.unscaledTime)) {
                        // Host is already waiting in countdown. Release both via the session leave.
                        LeaveTrialAndReturn();
                        break;
                    }
                    uint match = _handshake.GuestLockedMatchGen;
                    if (!_handshake.GuestTryActivate(id, match)) break;
                    _matchGen = match;
                    BeginActiveCombat(id);
                }
                break;
            }

            case TrialEvent.StockSync: {
                if (!IsMatchActive || ms.Position + 8 > ms.Length) break;
                uint gen = r.ReadUInt32();
                if (gen != _matchGen) break;
                int stocks = r.ReadByte();
                int hp = r.ReadByte();
                int maxHp = Max(1, (int)r.ReadByte());
                bool shockwave = r.ReadBoolean();
                uint seq = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : (_remoteStockSeq + 1u);

                // TC-11: Detect first observation of each stock drop independently of mask seq ordering so
                // an out-of-order first refill packet arriving ahead of the shockwave packet never skips knockback.
                bool observedNewStockDrop = stocks < _lowestObservedRemoteStocks;
                if (observedNewStockDrop) {
                    _lowestObservedRemoteStocks = stocks;
                    _stocks.SetRemoteStocks(stocks);
                    _hud.RemoteStocks = stocks;
                    ApplyRemoteShockwaveKnockback(sender);
                }

                // TC-05: Ignore out-of-order stale mask/HUD updates after processing monotonic stock drops.
                if (seq > _remoteStockSeq) {
                    _remoteStockSeq = seq;
                    int prevHp = _remoteMasks;
                    _remoteMasks = hp;
                    _remoteMaxMasks = maxHp;
                    _stocks.SetRemoteStocks(Min(stocks, _lowestObservedRemoteStocks));
                    _hud.RemoteStocks = _stocks.RemoteStocks;
                    _hud.RemoteMasks = hp;
                    // TC-07: Unified absolute mask thresholds (3-4 mist/crack, 1-2 Void crisis) matching TrialStockHud & aura.
                    if (hp < prevHp && hp > 0) {
                        if ((prevHp > 4 && hp <= 4) || (prevHp > 2 && hp <= 2)) {
                            NativeFx.PlaySfx(NativeFx.TryGetImpactTapClip(), 0.36f, hp <= 2 ? 1.62f : 1.42f);
                        }
                    }
                    if (shockwave && !observedNewStockDrop && stocks < _stocks.MaxStocks) {
                        // Fallback if shockwave arrived cleanly without a prior drop check
                    }
                }
                // Host authoritatively finalizes match when Guest reports 0 remaining stocks.
                if (stocks == 0) ObserveGuestMatchEnd();
                if (_transport.IsHost && stocks == 0 && IsMatchActive && !_inCountdown && !_finishingMatch) {
                    _series.RecordRoundWin(hostWon: true, _matchGen, Time.unscaledTime);
                    SendAuthoritativeMatchEnd(_matchGen, _transport.LocalPlayerId);
                    _finishCoroutine = StartCoroutine(MatchFinishRoutine(localWon: true));
                }
                break;
            }

            case TrialEvent.JarSpawn: {
                if (_transport.IsHost || !IsMatchActive || ms.Position + 17 > ms.Length) break;
                uint gen = r.ReadUInt32();
                if (gen != _matchGen) break;
                int jarId = r.ReadInt32();
                float spawnX = r.ReadSingle();
                float floorY = r.ReadSingle();
                var bossKind = (BrawlBossKind)r.ReadByte();
                // TC-13: Never resurrect a jar whose shatter/despawn arrived ahead of JarSpawn!
                if (_endedJarIds.Contains(jarId) || (_activeJar && _activeJar.JarId >= jarId)) break;
                _pendingJarBoss = bossKind;
                SpawnJarVisual(jarId, spawnX, floorY, bossKind);
                if (_activeJar && _pendingJarMinHits.TryGetValue(jarId, out byte bufferedRem)) {
                    _pendingJarMinHits.Remove(jarId);
                    _activeJar.ApplyHitsRemaining(bufferedRem);
                }
                break;
            }

            case TrialEvent.JarHitRequest: {
                if (!_transport.IsHost || !IsMatchActive || ms.Position + 12 > ms.Length) break;
                uint gen = r.ReadUInt32();
                if (gen != _matchGen) break;
                int jarId = r.ReadInt32();
                float sentAt = r.ReadSingle();
                uint hitSeq = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : 0u;
                ProcessHostJarHit(jarId, sender, sentAt, hitSeq);
                break;
            }

            case TrialEvent.JarState: {
                if (_transport.IsHost || !IsMatchActive || ms.Position + 9 > ms.Length) break;
                uint gen = r.ReadUInt32();
                if (gen != _matchGen) break;
                int jarId = r.ReadInt32();
                byte rem = r.ReadByte();
                if (rem != 255 && !TrialJarState.HasLandedFromHitCount(rem)) break;
                if (rem == 255) {
                    _endedJarIds.Add(jarId);
                    _pendingJarMinHits.Remove(jarId);
                    if (_activeJar && _activeJar.JarId == jarId) DespawnActiveJar();
                } else if (_activeJar && _activeJar.JarId == jarId) {
                    _activeJar.ApplyHitsRemaining(rem);
                } else if (!_endedJarIds.Contains(jarId)) {
                    // TC-13: Buffer out-of-order JarState arriving ahead of JarSpawn.
                    if (!_pendingJarMinHits.TryGetValue(jarId, out byte prevMin) || rem < prevMin) {
                        _pendingJarMinHits[jarId] = rem;
                    }
                }
                break;
            }

            case TrialEvent.BossTransform: {
                if (_transport.IsHost || !IsMatchActive || ms.Position + 15 > ms.Length) break;
                uint gen = r.ReadUInt32();
                if (gen != _matchGen) break;
                uint tGen = r.ReadUInt32();
                ushort ownerId = r.ReadUInt16();
                var kind = (BrawlBossKind)r.ReadByte();
                int brokenJarId = r.ReadInt32();
                // The matching jar is gone even if expiration arrived before transformation.
                // A newer jar may already have spawned and must not be shattered by this packet.
                bool expired = _endedTransformGens.Contains(tGen);
                if (expired && brokenJarId != 0) {
                    _endedJarIds.Add(brokenJarId);
                    _pendingJarMinHits.Remove(brokenJarId);
                    if (_activeJar && _activeJar.JarId == brokenJarId) DespawnActiveJar();
                }
                if (!TrialBossTransition.AcceptTransform(IsMatchActive, _finishingMatch, _inCountdown,
                        _transformGen, tGen, expired,
                        ownerId == _transport.LocalPlayerId || ownerId == _transport.PartnerPlayerId,
                        _config.IsBossEnabled(kind))) break;
                if (brokenJarId != 0) {
                    _endedJarIds.Add(brokenJarId);
                    _pendingJarMinHits.Remove(brokenJarId);
                }
                if (_activeJar && _activeJar.JarId == brokenJarId) {
                    _activeJar.Shatter(ownerId == _transport.LocalPlayerId
                        ? HeroController.SilentInstance?.transform : FindRemotePlayerTransform(ownerId));
                    _activeJar = null;
                }
                StartBossTransform(ownerId, kind, tGen);
                if (IsLocalBoss && _activeBoss?.IsActive == true) {
                    SendPacket(TrialEvent.BossTransformStarted, w => {
                        w.Write(gen);
                        w.Write(tGen);
                        w.Write(Max(0f, _bossClock.EndsAt - Time.unscaledTime));
                    });
                }
                break;
            }

            case TrialEvent.BossTransformStarted: {
                if (!_transport.IsHost || !IsMatchActive || sender != _bossOwner ||
                    _activeBoss?.IsActive != true || ms.Position + 12 > ms.Length) break;
                uint gen = r.ReadUInt32();
                uint tGen = r.ReadUInt32();
                if (gen == _matchGen && tGen == _transformGen)
                    _bossClock.ObserveOwner(Time.unscaledTime, r.ReadSingle());
                break;
            }

            case TrialEvent.BossViewerReady: {
                if (_transport.IsHost && IsLocalBoss && sender == _transport.PartnerPlayerId &&
                    ms.Length - ms.Position >= 12 && r.ReadUInt32() == _activeSessionId &&
                    r.ReadUInt32() == _matchGen && r.ReadUInt32() == _transformGen)
                    _bossClock.ConfirmViewer(Time.unscaledTime);
                break;
            }

            case TrialEvent.BossAction: {
                if (!IsMatchActive || ms.Position + 29 > ms.Length) break;
                uint gen = r.ReadUInt32();
                uint tGen = r.ReadUInt32();
                if (gen != _matchGen || tGen != _transformGen) break;
                var slot = (BossAttackSlot)r.ReadByte();
                float x = r.ReadSingle();
                float y = r.ReadSingle();
                float facing = r.ReadSingle();
                uint actionId = r.ReadUInt32();
                float now = Time.unscaledTime;
                if (actionId != 0 && !IsLocalBoss && _activeBoss?.IsActive == true && sender == _bossOwner) {
                    float ownerRemaining = r.ReadSingle();
                    if (!_bossClock.ObserveOwner(now, ownerRemaining)) break;
                    float age = Max(0f, ownerRemaining - (_bossClock.EndsAt - now));
                    _activeBoss.PlayRemoteAction(slot, new Vector2(x, y), facing, actionId, ownerRemaining, age);
                }
                break;
            }

            case TrialEvent.BossActionEnd: {
                if (!IsMatchActive || sender != _bossOwner || ms.Position + 26 > ms.Length) break;
                uint gen = r.ReadUInt32();
                uint tGen = r.ReadUInt32();
                if (gen != _matchGen || tGen != _transformGen) break;
                var slot = (BossAttackSlot)r.ReadByte();
                uint actionId = r.ReadUInt32();
                if (actionId == 0) break;
                bool landed = r.ReadBoolean();
                float lx = r.ReadSingle();
                float ly = r.ReadSingle();
                float lFacing = r.ReadSingle();
                if (!IsLocalBoss && _activeBoss != null && _activeBoss.IsActive) {
                    _activeBoss.OnRemoteActionEnd(slot, actionId, landed, new Vector2(lx, ly), lFacing);
                }
                break;
            }

            case TrialEvent.BossApexOrbs: {
                if (!IsMatchActive || sender != _bossOwner || ms.Position + 20 > ms.Length) break;
                uint gen = r.ReadUInt32();
                uint tGen = r.ReadUInt32();
                if (gen != _matchGen || tGen != _transformGen) break;
                float x = r.ReadSingle();
                float y = r.ReadSingle();
                if (!IsLocalBoss && _activeBoss != null && _activeBoss.IsActive) {
                    _activeBoss.OnRemoteApexOrbs(new Vector2(x, y), r.ReadUInt32());
                }
                break;
            }

            case TrialEvent.BossLandImpact: {
                if (!IsMatchActive || sender != _bossOwner || ms.Position + 24 > ms.Length) break;
                uint gen = r.ReadUInt32();
                uint tGen = r.ReadUInt32();
                if (gen != _matchGen || tGen != _transformGen) break;
                float x = r.ReadSingle();
                float y = r.ReadSingle();
                float facing = r.ReadSingle();
                uint actionId = r.ReadUInt32();
                if (!IsLocalBoss && _activeBoss != null && _activeBoss.IsActive) {
                    _activeBoss.OnRemoteLandImpact(new Vector2(x, y), facing, actionId);
                }
                break;
            }

            case TrialEvent.BossDamageRequest: {
                // TC-10: Exact symmetric IsRoarLocked cutoff matching the attacker's roar window.
                if (!IsMatchActive || !IsLocalBoss || IsRoarLocked || _bossClock.WaitingForViewer ||
                    ms.Position + 19 > ms.Length) break;
                uint gen = r.ReadUInt32();
                uint tGen = r.ReadUInt32();
                if (gen != _matchGen || tGen != _transformGen) break;
                int raw = r.ReadUInt16();
                uint burstId = r.ReadUInt32();
                bool isSpell = r.ReadBoolean();
                float senderNow = r.ReadSingle();
                int applied = _armorBucket.ApplyDamage(raw, Time.unscaledTime, burstId, isSpell, senderNow, _bossClock.EndsAt);
                if (applied <= 0) break;
                _activeBoss?.TriggerHitFlash();
                SendPacket(TrialEvent.BossArmorSync, w => {
                    w.Write(_matchGen);
                    w.Write(_transformGen);
                    w.Write(_armorBucket.Ratio);
                });

                if (_armorBucket.IsBroken) {
                    uint brokenGen = _transformGen;
                    EndBossLocalInternal(broken: true);
                    _groggyUntil = Time.unscaledTime + GroggySeconds;
                    var hero = HeroController.SilentInstance;
                    if (hero) {
                        NativeFx.SpawnVoidBurst(hero.transform.position, 1.4f, 1.2f);
                        NativeFx.PlaySfx(NativeFx.TryGetTakeHitClip(), 0.78f, 0.78f);
                        PlayLocalForcedAnimation(hero, "Roar Lock");
                    }
                    SendPacket(TrialEvent.BossBreak, w => {
                        w.Write(_matchGen);
                        w.Write(brokenGen);
                    });
                }
                break;
            }

            case TrialEvent.BossArmorSync: {
                if (!IsMatchActive || sender != _bossOwner || ms.Position + 12 > ms.Length) break;
                uint gen = r.ReadUInt32();
                uint tGen = r.ReadUInt32();
                if (gen != _matchGen || tGen != _transformGen) break;
                float nextRatio = Clamp01(r.ReadSingle());
                // TC-05: Monotonic armor decrease so stale out-of-order packets never heal visual armor cracks.
                if (!(nextRatio < _remoteArmorRatio)) break;
                _remoteArmorRatio = nextRatio;
                // TC-10: Play hit flash + confirm SFX strictly when Boss owner confirms the hit.
                _activeBoss?.TriggerHitFlash();
                float pitch = _activeBoss?.Kind == BrawlBossKind.FalseKnight ? 0.78f
                    : _activeBoss?.Kind == BrawlBossKind.Grimm ? 1.08f : 1.0f;
                NativeFx.PlaySfx(NativeFx.TryGetTakeHitClip(), 0.42f, pitch);
                break;
            }

            case TrialEvent.BossBreak: {
                if (!IsMatchActive || ms.Position + 8 > ms.Length) break;
                uint gen = r.ReadUInt32();
                uint tGen = r.ReadUInt32();
                // TC-02: Generation-scoped & idempotent; if BossExpire already ended tGen, still grant +33 Soul
                // once WITHOUT spawning a stale 1.5s RemoteGroggyHurtbox after groggy already ended.
                if (gen != _matchGen || tGen != _transformGen || tGen == _brokenTransformGen) break;
                _brokenTransformGen = tGen;
                _groggyBonusAwarded = false;
                EndBossLocalInternal(broken: true);
                var hero = HeroController.SilentInstance;
                if (hero) {
                    hero.AddMPCharge(33);
                    NativeFx.SpawnFocusBurst(hero.transform.position, 1.25f, 1.2f);
                    NativeFx.PlaySfx(NativeFx.TryGetFocusHealClip(), 0.75f, 1.15f);
                }
                if (!_endedTransformGens.Contains(tGen)) {
                    // B10: If local remote timer paused just before late BossBreak arrived, still open the
                    // bonus hurtbox for the remaining groggy window.
                    float groggyWindow = _remoteBossLocallyPausedGen == tGen
                        ? Max(0.25f, GroggySeconds - Max(0f, Time.unscaledTime - _bossClock.EndsAt))
                        : GroggySeconds;
                    SpawnRemoteGroggyHurtbox(sender, groggyWindow);
                }
                break;
            }

            case TrialEvent.BossExpire: {
                if (!IsMatchActive || ms.Position + 8 > ms.Length) break;
                uint gen = r.ReadUInt32();
                uint tGen = r.ReadUInt32();
                if (gen != _matchGen || tGen == 0 || tGen < _transformGen ||
                    !_endedTransformGens.Add(tGen) || tGen != _transformGen) break;
                // TC-02: Immediately destroy any open remote groggy hurtbox when authoritative BossExpire arrives.
                if (_remoteGroggyHurtbox) {
                    Destroy(_remoteGroggyHurtbox);
                    _remoteGroggyHurtbox = null;
                }
                _remoteGroggyUntil = 0f;
                Transform remotePos = FindRemotePlayerTransform(sender);
                EndBossLocalInternal(broken: false);
                // B09: Ensure expiry burst & knockback execute at most once per transform generation.
                if (_expiredKnockbackGens.Add(tGen)) {
                    if (remotePos) {
                        NativeFx.SpawnFocusBurst(remotePos.position, 1.25f, 1.0f);
                        NativeFx.PlaySfx(NativeFx.TryGetFocusHealClip(), 0.45f, 1.16f);
                    }
                    ApplyRemoteShockwaveKnockback(sender);
                }
                break;
            }

            case TrialEvent.GroggyBonusHit: {
                if (!IsMatchActive || !IsLocalGroggy || ms.Position + 8 > ms.Length) break;
                uint gen = r.ReadUInt32();
                uint tGen = r.ReadUInt32();
                if (gen != _matchGen || tGen != _transformGen) break;
                _groggyUntil = 0f;
                _wasLocalGroggy = false;
                if (_localGroggyAuraGo) _localGroggyAuraGo.SetActive(false);
                ReleaseLocalForcedAnimation();

                // Confirm valid groggy strike back to attacker so they receive +11 Soul exactly once.
                SendPacket(TrialEvent.GroggyBonusConfirm, w => {
                    w.Write(_matchGen);
                    w.Write(_transformGen);
                });

                var hero = HeroController.SilentInstance;
                var data = PlayerData.instance;
                if (hero && data != null) {
                    int incomingDamage = data.overcharmed ? 2 : 1;
                    if (GetTotalHealth(data) <= incomingDamage) {
                        NativeFx.PlaySfx(NativeFx.TryGetTakeHitClip(), 0.75f, 0.92f);
                        // Shatter remaining HUD white/blue masks cleanly via TakeHealth(1) before stock refill.
                        int rem = GetTotalHealth(data);
                        _syncingHudVitals = true;
                        try {
                            for (int i = 0; i < rem; i++) hero.TakeHealth(1);
                        } finally {
                            _syncingHudVitals = false;
                        }
                        data.health = 0;
                        data.healthBlue = 0;
                        HandleLocalStockDepleted(hero);
                    } else {
                        hero.TakeDamage(gameObject, GlobalEnums.CollisionSide.other, 1, 1);
                        // Survived Bonus 1-Hit -> Bang! knockback + 0.50s airborne hover recovery.
                        SendPacket(TrialEvent.BossExpire, w => {
                            w.Write(_matchGen);
                            w.Write(_transformGen);
                        });
                        StartExpiryRestore();
                    }
                }
                break;
            }

            case TrialEvent.GroggyBonusConfirm: {
                if (!IsMatchActive || _groggyBonusAwarded || sender != _transport.PartnerPlayerId ||
                    ms.Position + 8 > ms.Length) break;
                uint gen = r.ReadUInt32();
                uint tGen = r.ReadUInt32();
                if (gen != _matchGen || tGen != _transformGen) break;
                _groggyBonusAwarded = true;
                // TC-02: Play bonus hit VFX/SFX strictly upon authoritative confirmation.
                Transform remote = FindRemotePlayerTransform(sender);
                if (remote) NativeFx.SpawnFocusBurst(remote.position, 1.15f, 1.0f);
                NativeFx.PlaySfx(NativeFx.TryGetTakeHitClip(), 0.72f, 1.05f);
                HeroController.SilentInstance?.AddMPCharge(11);
                break;
            }

            case TrialEvent.MatchEndAck:
            case TrialEvent.MatchAbort: {
                if (!_transport.IsHost || sender != _transport.PartnerPlayerId || ms.Position + 8 > ms.Length ||
                    _activeSessionId == 0u || r.ReadUInt32() != _activeSessionId) break;
                uint gen = r.ReadUInt32();
                if (gen != _matchGen) break;
                float receivedAt = Time.unscaledTime;
                if (LeaveIfOutcomeExpired(receivedAt)) break;
                bool playing = IsMatchActive || _finishingMatch;
                if (ev == TrialEvent.MatchEndAck) {
                    if (!_series.ConfirmOutcome(gen, receivedAt)) break;
                    if (_series.LastWinnerIsHost) PlayColosseumCheerSfx();
                } else if (!_series.TryAbortPlayedMatch(gen, _matchGen, playing, receivedAt)) {
                    break;
                }
                // A resolution reached during combat will be published by BeginPrepInArenaRoutine
                // with the NEXT prep generation. A delayed decision must refresh the existing room.
                if (IsPrepPhase) {
                    BroadcastConfigSync();
                    _prepRoom?.SyncConfig(_config, _series, playClack: false);
                } else if (ev == TrialEvent.MatchAbort && playing) {
                    if (UnitySceneManager.GetActiveScene().name == ArenaScene) {
                        ReturnToPrepForRematch();
                    } else {
                        ReturnToOriginScene();
                    }
                }
                break;
            }

            case TrialEvent.MatchEnd: {
                // TC-02 & TC-12: Only Host is authoritative for MatchEnd & series score; Guest NEVER locally increments!
                if (_transport.IsHost || !IsMatchActive || _finishingMatch || sender != _transport.PartnerPlayerId ||
                    ms.Position + 24 > ms.Length || r.ReadUInt32() != _activeSessionId) break;
                uint gen = r.ReadUInt32();
                ushort winnerId = r.ReadUInt16();
                if (gen != _matchGen) break;
                if (winnerId != _transport.LocalPlayerId && winnerId != _transport.PartnerPlayerId) break;
                if (AbortExpiredMatchEnd(Time.unscaledTime)) break;
                byte winsTarget = r.ReadByte();
                byte hostWins = r.ReadByte();
                byte guestWins = r.ReadByte();
                bool hasLastWinner = r.ReadBoolean();
                bool lastWinnerIsHost = r.ReadBoolean();
                bool pendingAward = r.ReadBoolean();
                uint scoreSeq = r.ReadUInt32();
                uint lastScoredGen = r.ReadUInt32();
                if (lastScoredGen != gen || !_series.SyncFromHost(winsTarget, hostWins, guestWins,
                    hasLastWinner, lastWinnerIsHost, pendingAward, scoreSeq: scoreSeq,
                    newSession: false, lastScoredMatchGen: lastScoredGen)) break;
                _awaitingHostMatchEnd = false;
                _series.AwaitOutcomeReceipt(gen, Time.unscaledTime);
                SendOutcomeDecision(TrialEvent.MatchEndAck);
                bool localWon = winnerId == _transport.LocalPlayerId;
                _finishCoroutine = StartCoroutine(MatchFinishRoutine(localWon));
                break;
            }

            case TrialEvent.LeaveTrial: {
                // TE-03 & TE-04: Remember closed session IDs (so out-of-order LeaveTrial -> AcceptEntry -> PrepArrived
                // never strands requester) AND never abort a vanilla Colosseum run or mismatched session!
                uint sessionId = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : 0u;
                RememberClosedSession(sessionId);
                if (TrialEntry.MatchesSession(sessionId, _entry.InviteId)) {
                    _entry.Clear();
                    _hud.PrepPrompt = null;
                    break;
                }
                bool activeInTrial = IsMatchActive || IsPrepPhase || _pendingStartAfterWarp ||
                    _beginArenaCoroutine != null || _loadout.IsActive;
                if (!activeInTrial) break;
                if (!TrialEntry.MatchesSession(sessionId, _activeSessionId)) break;
                if (!IsMatchActive && !IsPrepPhase) {
                    _postCleanupPrompt = CoopText.Pick("Partner could not enter the trial. Please try again.",
                        "동료가 결투에 입장하지 못했습니다. 다시 시도해 주세요.");
                    _postCleanupPromptSeconds = 3.5f;
                }
                ReturnToOriginScene();
                break;
            }
        }
    }

    private void ApplyRemoteShockwaveKnockback(ushort remoteId, float horizontalImpulse = 14f, float upwardImpulse = 6.5f) {
        var hero = HeroController.SilentInstance;
        Transform remote = FindRemotePlayerTransform(remoteId);
        if (!hero || !remote) return;
        float dist = Vector2.Distance(hero.transform.position, remote.position);
        if (dist > 8.5f) return;
        var body = hero.GetComponent<Rigidbody2D>();
        if (!body) return;
        float dir = hero.transform.position.x >= remote.position.x ? 1f : -1f;
        _knockbackUntil = Time.unscaledTime + 0.22f;
        SetVelocity(body, new Vector2(dir * horizontalImpulse, upwardImpulse));
    }

    private void PlayLocalForcedAnimation(HeroController hero, string clipName) {
        if (!hero) return;
        var anim = hero.GetComponent<tk2dSpriteAnimator>();
        var clip = anim?.GetClipByName(clipName);
        if (clip == null) return;
        hero.StopAnimationControl();
        anim.Play(clip);
        _localInRoarAnim = true;
    }

    private void ReleaseLocalForcedAnimation() {
        if (!_localInRoarAnim) return;
        _localInRoarAnim = false;
        var hero = HeroController.SilentInstance;
        if (hero) hero.StartAnimationControl();
    }

    #endregion

    private Transform FindRemotePlayerTransform(ushort playerId) {
        if (_transport is not EasyHKMPTransportAdapter adapter) return null;
        var player = adapter.ClientManager.GetPlayer(playerId);
        return player?.PlayerObject ? player.PlayerObject.transform : null;
    }

    private static bool WarpToScene(string sceneName, string entryGate) {
        var gm = GameManager.UnsafeInstance;
        if (!gm || gm.IsInSceneTransition) return false;
        try {
            gm.BeginSceneTransition(new GameManager.SceneLoadInfo {
                SceneName = sceneName,
                EntryGateName = entryGate,
                HeroLeaveDirection = GlobalEnums.GatePosition.unknown,
                EntryDelay = 0.25f,
                WaitForSceneTransitionCameraFade = true,
                Visualization = GameManager.SceneLoadVisualizations.Default,
                AlwaysUnloadUnusedAssets = false
            });
            return true;
        } catch (Exception e) {
            Modding.Logger.LogWarn("[TrialOfRivals] Scene transition failed: " + e.Message);
            return false;
        }
    }

    private void OnPartnerConnected(ushort _) {
        // P1-1: Reset idle session/prep counters when a new or restarted partner connects so stale numbers never collide.
        if (!IsMatchActive && !IsPrepPhase && !_pendingStartAfterWarp && !_loadout.IsActive && _beginArenaCoroutine == null) {
            _prepGen = 0u;
            _activeSessionId = 0u;
            _config.ResetForSession(0u, BrawlBossRegistry.RegisteredMask, _transport?.IsHost ?? true);
            _series.ResetForSession();
        }
    }

    private void OnPartnerDisconnected(ushort _) {
        // TE-04: If only an invite offer was pending outside the Trial, clear the offer without warping or touching vanilla Colosseum!
        _closedSessionIds.Clear();
        _deferredNextPrepConfigSync = null;
        if (!IsMatchActive && !IsPrepPhase && !_pendingStartAfterWarp && !_loadout.IsActive && _beginArenaCoroutine == null) {
            if (_entry.InviteId != 0) _hud.PrepPrompt = null;
            _entry.Clear();
            _prepGen = 0u;
            _activeSessionId = 0u;
            _config.ResetForSession(0u, BrawlBossRegistry.RegisteredMask, _transport?.IsHost ?? true);
            _series.ResetForSession();
            return;
        }
        ReturnToOriginScene();
    }

    private void UpdateRemoteKnightDamageAura() {
        bool remoteIsBoss = _bossOwner.HasValue && _transport != null && _bossOwner.Value != _transport.LocalPlayerId;
        Transform remote = _transport != null ? FindRemotePlayerTransform(_transport.PartnerPlayerId) : null;
        // TC-07: Unified absolute mask thresholds (3-4 mist, 1-2 Void + Soul fracture) matching TrialStockHud & GDD.
        if (!remote || remoteIsBoss || _remoteMasks <= 0 || _remoteMasks >= 5) {
            if (_remoteDamageAuraGo) _remoteDamageAuraGo.SetActive(false);
            return;
        }

        if (!_remoteDamageAuraGo) {
            var refBody = HeroController.SilentInstance?.GetComponent<Renderer>();
            if (!refBody) return;
            _remoteDamageAuraGo = new GameObject("TrialOfRivals RemoteDamageAura");
            _remoteDamageAuraGo.transform.SetParent(remote, false);
            _remoteDamageAuraGo.transform.localPosition = Vector3.zero;
            _remoteDamageAuraFlare = new SoulFlare(_remoteDamageAuraGo, refBody);
        } else if (_remoteDamageAuraGo.transform.parent != remote) {
            _remoteDamageAuraGo.transform.SetParent(remote, false);
            _remoteDamageAuraGo.transform.localPosition = Vector3.zero;
        }

        if (!_remoteDamageAuraGo.activeSelf) _remoteDamageAuraGo.SetActive(true);
        _remoteDamageAuraFlare?.DrawKnightDamageAura(Vector3.zero, Time.time, _remoteMasks);
    }

    private void OverrideLocalGravity(Rigidbody2D body) {
        if (!body) return;
        if (!_gravityOverridden) {
            _savedGravityScale = body.gravityScale > 0.01f ? body.gravityScale : 0.79f;
            _gravityOverridden = true;
        }
        body.gravityScale = 0f;
        SetVelocity(body, Vector2.zero);
    }

    private void RestoreLocalGravity(Rigidbody2D body) {
        if (!_gravityOverridden) return;
        _gravityOverridden = false;
        body ??= HeroController.SilentInstance?.GetComponent<Rigidbody2D>();
        if (body) body.gravityScale = _savedGravityScale;
    }

    private void StopManagedCoroutine(ref Coroutine handle) {
        if (handle != null) {
            StopCoroutine(handle);
            handle = null;
        }
    }

    private static IEnumerator EmptyCoroutine() { yield break; }

    private static Vector2 GetVelocity(Rigidbody2D body) {
#if GAME_12620
        return body.linearVelocity;
#else
        return body.velocity;
#endif
    }

    private static void SetVelocity(Rigidbody2D body, Vector2 vel) {
#if GAME_12620
        body.linearVelocity = vel;
#else
        body.velocity = vel;
#endif
    }

    private void OnDestroy() {
        StopManagedCoroutine(ref _returnCoroutine);
        CleanupMatchState();
        _loadout.ReconcileBlue(Time.unscaledTime, shuttingDown: true);
        Modding.ModHooks.SavegameLoadHook -= _loadout.OnProfileLoaded;
        UnitySceneManager.activeSceneChanged -= OnSceneChanged;
        On.PlayMakerFSM.OnEnable -= OnWaveFsmEnabled;
        if (_transport != null) {
            _transport.OnPartnerDisconnected -= OnPartnerDisconnected;
            if (_transport is EasyHKMPTransportAdapter adapter) {
                adapter.OnPartnerConnected -= OnPartnerConnected;
            }
        }

        On.HeroController.Die -= OnHeroDie;
        On.HeroController.TakeDamage -= OnHeroTakeDamage;
        On.PlayerData.TakeHealth -= OnTakeHealth;
        On.HeroController.AddMPCharge -= OnAddMPCharge;
        On.HeroController.CanAttack -= OnCanAttack;
        On.HeroController.CanCast -= OnCanCast;
        On.HeroController.CanFocus -= OnCanFocus;
        On.HeroController.CanDash -= OnCanDash;
        On.HeroController.CanBackDash -= OnCanBackDash;
        On.HeroController.CanJump -= OnCanJump;
        On.HeroController.CanDoubleJump -= OnCanDoubleJump;
        On.HeroController.CanWallJump -= OnCanWallJump;
        On.HeroController.CanSuperDash -= OnCanSuperDash;
        On.HeroController.CanNailArt -= OnCanNailArt;
        On.HeroController.CanNailCharge -= OnCanNailCharge;
        On.HeroController.CanDreamNail -= OnCanDreamNail;
        On.HeroController.Move -= OnMove;
        On.HeroController.Jump -= OnJump;
        On.HeroController.JumpReleased -= OnJumpReleased;
    }

    private sealed class GroggyHurtboxResponder : MonoBehaviour, IHitResponder {
        internal Action OnBonusHit;
        private bool _consumed;

        public void Hit(HitInstance hit) {
            if (_consumed) return;
            if (RemoteDownedHitbox.GetReviveHitDamage(hit, awakening: true) <= 0) return;
            _consumed = true;
            OnBonusHit?.Invoke();
        }
    }
}
