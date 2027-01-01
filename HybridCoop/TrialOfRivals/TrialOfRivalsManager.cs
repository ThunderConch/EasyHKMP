using System;
using System.Collections;
using System.IO;
using EasyHKMP.HybridCoop.Core;
using EasyHKMP.HybridCoop.Revive;
using Hkmp.Ui;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;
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
    private const float ShockwaveDuration = 0.35f;
    private const float RefillDuration = 1.15f;
    private const float FinishSlowMoDuration = 0.30f;
    private const float OfferTimeoutSeconds = 15f;
    private const float WarpTimeoutSeconds = 15f;
    private const float PartnerArrivalTimeoutSeconds = 20f;
    private const float SceneSettleTimeout = 30f;

    public static bool PendingMenuLaunch { get; set; }
    public static bool IsTrialOnlySession { get; set; }

    public bool IsMatchActive { get; private set; }
    public bool IsLoadoutActive => _loadout.IsActive;
    internal bool IsPrepPhase { get; private set; }
    internal bool HasIncomingOffer => _incomingOffer && Time.unscaledTime < _offerExpiresAt;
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
    private bool _incomingOffer;
    private bool _outgoingOffer;
    // Non-zero random process seed ensures a restarted Host never collides with a prior process's sessionId (P1-1).
    private uint _nextInviteId = (uint)((Guid.NewGuid().GetHashCode() & 0x7FFF0000) | 1);
    private uint _outgoingInviteId;
    private uint _incomingInviteId;
    private uint _activeSessionId;
    private uint _pendingPartnerArrivedSession;
    private int _offeredStocks = 3;
    private float _offerExpiresAt;
    private bool _localReady;
    private bool _remoteReady;
    private readonly TrialPrepHandshake _handshake = new();
    private uint _lastAckedGuestToggleSeq;
    private readonly System.Collections.Generic.HashSet<uint> _closedSessionIds = new();
    private byte[] _deferredNextPrepConfigSync;
    private uint _remoteReadyPrepGen;
    private uint _remoteReadyRev;
    private bool _pendingRemoteReady;
    private uint _pendingRemoteReadyGen;
    private uint _pendingRemoteReadyRev;
    private bool _pendingStartAfterWarp;
    private float _pendingWarpDeadline;
    private bool _isRematchPrep;
    private bool _partnerArrivedInArena;
    private float _partnerArrivalDeadline;
    private uint _prepGen;
    private uint _matchGen;
    private uint _lastFinishedMatchGen;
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
    private float _bossEndsAt;
    private float _roarStartedAt = -10f;
    private float _roarLockUntil;
    private float _knockbackUntil;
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

    public void Initialize(IHybridTransport transport, HybridPacketRouter router) {
        _transport = transport;
        _router = router;
        _hud = gameObject.AddComponent<TrialStockHud>();

        _router.RegisterHandler(HybridPacketId.TrialOfRivals, Receive);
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
    }

    private bool CanStartTransition() {
        if (_returnCoroutine != null) return false;
        var gm = GameManager.UnsafeInstance;
        var hero = HeroController.SilentInstance;
        if (!gm || !hero || gm.IsInSceneTransition || hero.cState.dead || hero.controlReqlinquished) return false;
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

    // Triggered by the 4th Soul Signpost in Room_Colosseum_01 or the Multiplayer menu shortcut.
    public void RequestEntry() {
        if (!_transport.IsConnected) {
            PendingMenuLaunch = true;
            return;
        }
        // TE-02: Block re-sending OfferEntry while an unexpired invite or arena entry is already in flight.
        if (IsMatchActive || IsPrepPhase || _pendingStartAfterWarp || _beginArenaCoroutine != null ||
            _loadout.IsActive || (_outgoingOffer && Time.unscaledTime < _offerExpiresAt) || !CanStartTransition()) return;
        // TE-04: Never hijack an active vanilla Colosseum of Fools trial run.
        if (IsInVanillaColosseumArena()) {
            _hud.ShowTransientPrompt(CoopText.Pick(
                "Finish or leave the Colosseum trial first before starting Trial of Rivals.",
                "바보들의 투기장 전투를 마친 뒤 대기실 표지판에서 결투의 시련을 시작하세요."), 3.5f);
            return;
        }

        PendingMenuLaunch = false;
        if (_incomingOffer) {
            AcceptIncomingOffer();
            return;
        }

        _outgoingOffer = true;
        _outgoingInviteId = ++_nextInviteId;
        _offeredStocks = 3;
        _offerExpiresAt = Time.unscaledTime + OfferTimeoutSeconds;
        SendPacket(TrialEvent.OfferEntry, w => {
            w.Write((byte)_offeredStocks);
            w.Write(_outgoingInviteId);
        });
        UpdatePrepPrompt();
    }

    public void LeaveTrial(bool notifyPartner = true) {
        uint sessionId = _activeSessionId;
        if (notifyPartner && _transport != null && _transport.IsConnected &&
            (IsMatchActive || IsPrepPhase || _pendingStartAfterWarp || _beginArenaCoroutine != null || _loadout.IsActive)) {
            SendPacket(TrialEvent.LeaveTrial, w => w.Write(sessionId));
        }
        if (_loadout.IsActive && UnitySceneManager.GetActiveScene().name == ArenaScene)
            ReturnToOriginScene();
        else
            CleanupMatchState();
    }

    private void AcceptIncomingOffer() {
        // TE-02: Verify invite has not expired AND we can actually transition BEFORE telling partner to warp!
        if (Time.unscaledTime >= _offerExpiresAt || !CanStartTransition() || IsInVanillaColosseumArena()) return;
        uint inviteId = _incomingInviteId;
        _incomingOffer = false;
        _outgoingOffer = false;
        SendPacket(TrialEvent.AcceptEntry, w => {
            w.Write((byte)_offeredStocks);
            w.Write(inviteId);
        });
        if (!EnterArenaPrep(_offeredStocks, inviteId)) {
            // TE-03: Notify requester immediately if our own arena warp failed so they are never stranded.
            SendPacket(TrialEvent.LeaveTrial, w => w.Write(inviteId));
        }
    }

    private bool EnterArenaPrep(int maxStocks, uint sessionId) {
        if (!CanStartTransition() || IsInVanillaColosseumArena()) return false;
        _incomingOffer = false;
        _outgoingOffer = false;
        _warpingOutOfTrial = false;
        _isRematchPrep = false;
        _partnerArrivedInArena = false;
        _handshake.Reset(_transport.IsHost);
        _lastAckedGuestToggleSeq = 0u;
        _deferredNextPrepConfigSync = null;
        _activeSessionId = sessionId != 0u ? sessionId : ++_nextInviteId;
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
        var gates = FindObjectsOfType<TransitionPoint>();
        if (gates != null) {
            foreach (var g in gates) {
                if (g && !string.IsNullOrEmpty(g.name)) return g.name;
            }
        }
        return "left1";
    }

    private void OnSceneChanged(Scene from, Scene to) {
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
            if (!_transport.IsHost && _isRematchPrep) {
                // On rematch return, keep HasInitialConfig = false until Host's fresh ConfigSync for this prep round arrives.
            }
            // Preserve partner's Ready if it arrived while we were still finishing the arena scene load.
            _remoteReady = _pendingRemoteReady && _pendingRemoteReadyGen == _prepGen && _pendingRemoteReadyRev == _config.Revision;
            _remoteReadyPrepGen = _remoteReady ? _prepGen : 0u;
            _remoteReadyRev = _remoteReady ? _config.Revision : 0u;
            _pendingRemoteReady = false;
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

    private void LeaveTrialAndReturn() {
        uint sessionId = _activeSessionId;
        if (_transport != null && _transport.IsConnected) {
            SendPacket(TrialEvent.LeaveTrial, w => w.Write(sessionId));
        }
        ReturnToOriginScene();
    }

    private void HostCancelPendingMatchStart() {
        if (_transport != null && _transport.IsHost && _handshake.HostCancelProposal(out uint cancelledId)) {
            SendPacket(TrialEvent.MatchStartCancel, w => w.Write(cancelledId));
        }
    }

    private void OnLocalCharmsChanged() {
        if (!IsPrepPhase) return;
        HostCancelPendingMatchStart();
        // PR-02: Actual charm change invalidates BOTH players' Ready state so opponent sees new build before fight.
        ResetBothReady();
        SendReadyState(false);
        SendPacket(TrialEvent.CharmsChanged, w => w.Write(_prepGen));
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
        });
    }

    private bool OpenPrepSkinPicker() {
        if (!IsPrepPhase || _transport is not EasyHKMPTransportAdapter adapter) return false;
        if (!_transport.IsHost && _handshake.IsGuestAwaitingCommit) return false;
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
        if (!IsPrepPhase) return;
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
            });
        }
    }

    private void ResetBothReady() {
        HostCancelPendingMatchStart();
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
            w.Write(_lastAckedGuestToggleSeq);
            w.Write(_series.LastScoredMatchGen);
        });
    }

    private void SendAuthoritativeMatchEnd(uint matchGen, ushort winnerId) {
        SendPacket(TrialEvent.MatchEnd, w => {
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
        if (!IsPrepPhase) return;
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

    private void BeginActiveCombat() {
        if (IsMatchActive || _inCountdown) return;
        IsPrepPhase = false;
        _hud.PrepPrompt = null;
        ClosePrepSkinPickerImmediate();
        _series.ResetIfCompletedForNewMatch();
        _series.ConsumeAwardAnimation();

        if (_prepRoom) {
            _prepRoom.SinkAndDestroy();
            _prepRoom = null;
        }

        if (_countdownCoroutine != null) StopCoroutine(_countdownCoroutine);
        _countdownCoroutine = StartCoroutine(StartCountdownAndFightRoutine());
    }

    private IEnumerator StartCountdownAndFightRoutine() {
        _inCountdown = true;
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

        // 3-beat diegetic countdown + Colosseum crowd cheer fanfare before unlocking combat.
        var beat = NativeFx.FindClip("Zote_Tonk") ?? NativeFx.TryGetNailArtChimeClip();
        // Leave space for the ready sound without lengthening the 1.8 s countdown.
        yield return new WaitForSeconds(0.24f);
        float[] pitches = { 0.94f, 1.08f, 1.24f };
        for (int i = 0; i < 3; i++) {
            NativeFx.PlaySfx(beat ?? NativeFx.TryGetFocusHealClip(), 0.31f, pitches[i]);
            yield return new WaitForSeconds(0.52f);
            if (i == 0 && data != null) {
                // Latch the actual PlayMaker-populated blue mask count once UPDATE BLUE HEALTH has settled.
                _roundStartBlueMasks = Max(0, data.healthBlue);
            }
        }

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
            foreach (var src in FindObjectsOfType<AudioSource>()) {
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
        var fsms = FindObjectsOfType<PlayMakerFSM>();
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

        // Deferred loadout restoration if CleanupMatchState ran while PlayerData was temporarily null.
        if (_loadout.NeedsDeferredRestore && PlayerData.instance != null) {
            _loadout.Restore();
        }

        // Auto-launch into Trial Prep Room once connected & settled (Host initiates to avoid
        // dual-OfferEntry deadlock; Guest with PendingMenuLaunch auto-accepts OfferEntry on receipt).
        if (PendingMenuLaunch && _transport != null && _transport.IsConnected && _transport.IsHost &&
            HeroController.SilentInstance && IsSceneSettled() && !IsMatchActive && !IsPrepPhase &&
            !_outgoingOffer && !_incomingOffer && !_pendingStartAfterWarp) {
            RequestEntry();
        }

        // Recover standardized loadout & save lock if an arena warp silently failed or timed out,
        // and route through ReturnToOriginScene so a player who landed in Colosseum is never stranded.
        if (_pendingStartAfterWarp && now >= _pendingWarpDeadline) {
            LeaveTrialAndReturn();
            return;
        }

        // Offer accept / timeout handling
        if (_incomingOffer || _outgoingOffer) {
            if (now >= _offerExpiresAt) {
                bool hadAutoLaunch = PendingMenuLaunch;
                if (_incomingOffer) PendingMenuLaunch = false;
                _incomingOffer = false;
                _outgoingOffer = false;
                // 5-09: Auto-expire timeout whisper after 3.5s so it never sticks permanently on screen.
                if (hadAutoLaunch) {
                    _hud.ShowTransientPrompt(CoopText.Pick(
                        "Trial invite timed out — try again from the signpost or menu.",
                        "결투 초대가 만료되었습니다. 표지판이나 메뉴에서 다시 시도해 주세요."), 3.5f);
                } else {
                    _hud.PrepPrompt = null;
                }
            } else if (_incomingOffer && PendingMenuLaunch && CanStartTransition() && IsSceneSettled()) {
                // Guest received OfferEntry while still loading -> auto-accept as soon as scene settles!
                PendingMenuLaunch = false;
                AcceptIncomingOffer();
            } else if (_incomingOffer) {
                var cfg = HybridCoopManager.Instance?.Config;
                KeyCode acc = cfg != null ? cfg.AcceptKey : KeyCode.Y;
                bool otherModalActive = HybridCoopManager.Instance?.NpcVoteUI?.IsVisible == true ||
                    HybridCoopManager.Instance?.NpcVote?.HasActiveVote == true ||
                    HybridCoopManager.Instance?.BossSummonUI?.IsVisible == true;
                if ((!CoopInput.IsTextInputActive && Input.GetKeyDown(KeyCode.F)) ||
                    (!otherModalActive && CoopInput.AcceptPressed(acc))) {
                    CoopInput.ConsumeAccept();
                    AcceptIncomingOffer();
                }
            }
        }

        // Prep phase: zero-text diegetic tablets + Ready Statue (F key remains as optional shortcut).
        if (IsPrepPhase) {
            // TE-03: Require genuine PrepArrived / Ready / ConfigSync from partner; show reason AFTER return (5-10).
            if (!_partnerArrivedInArena && now >= _partnerArrivalDeadline) {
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
            // PR-01: 3-step MatchStart handshake (MatchStart -> MatchStartAck -> MatchStartCommit/Cancel)
            // ensures neither peer enters combat if Host changes rules or un-readies mid-flight.
            if (_transport.IsHost) {
                bool hostCanStart = _localReady && (_prepRoom == null || !_prepRoom.IsSeatedOnBench) && !IsPrepSkinPickerOpen();
                if (_handshake.IsHostProposalPending) {
                    if (!hostCanStart || !_remoteReady) {
                        HostCancelPendingMatchStart();
                    } else if (_handshake.HostCheckTimeout(now, out uint cancelledId)) {
                        SendPacket(TrialEvent.MatchStartCancel, w => w.Write(cancelledId));
                        ResetBothReady();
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
            } else if (_handshake.GuestCheckCommitTimeout(now)) {
                ResetLocalReady();
            }
            return;
        }

        if (!IsMatchActive) return;

        float dt = Time.deltaTime;

        // Safety fallback if Guest does not receive Host's MatchEnd within 3s: notify Host with MatchAbort
        // so Host authoritatively voids the round and syncs both scores back in the Prep Room (TC-01 / TC-12).
        if (_awaitingHostMatchEnd && !_finishingMatch && now >= _awaitingHostMatchEndUntil) {
            _awaitingHostMatchEnd = false;
            if (_transport != null && _transport.IsConnected && UnitySceneManager.GetActiveScene().name == ArenaScene) {
                SendPacket(TrialEvent.MatchAbort, w => w.Write(_matchGen));
                ReturnToPrepForRematch();
            } else {
                ReturnToOriginScene();
            }
            return;
        }

        if (_inCountdown) return;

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
            float remaining = Max(0f, _bossEndsAt - now);
            float roarElapsed = now < _roarLockUntil ? now - _roarStartedAt : -1f;
            float ratio = IsLocalBoss ? _armorBucket.Ratio : _remoteArmorRatio;
            _activeBoss.Tick(dt, remaining, ratio, roarElapsed);

            if (remaining <= 0f) {
                if (IsLocalBoss) {
                    EndLocalBossExpired();
                } else {
                    // B09 & B10: Locally shut down remote boss hazards at 15.0s so phantom post-expiry hits
                    // cannot land, WITHOUT adding to _endedTransformGens (reserved for authoritative BossExpire)
                    // so a rightful late BossBreak arriving ~0.12s later still opens _remoteGroggyHurtbox!
                    _remoteBossLocallyPausedGen = _transformGen;
                    EndBossLocalInternal(broken: false);
                }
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
        if (_incomingOffer) {
            // 5-06: Mention both keyboard [F] and gamepad [↑+Map] accept inputs accurately.
            _hud.PrepPrompt = CoopText.Pick(
                "Trial of Rivals invite — Press [F / ↑+Map] to accept",
                "결투의 시련 초대 — [F / ↑+지도] 키로 수락");
        } else if (_outgoingOffer) {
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
                _lastFinishedMatchGen = _matchGen;
                _series.RecordRoundWin(hostWon: false, _matchGen);
                SendAuthoritativeMatchEnd(_matchGen, _transport.PartnerPlayerId);
                _finishCoroutine = StartCoroutine(MatchFinishRoutine(localWon: false));
            } else {
                _awaitingHostMatchEnd = true;
                _awaitingHostMatchEndUntil = Time.unscaledTime + 3.0f;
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

        float t = 0f;
        while (t < ShockwaveDuration) {
            t += Time.deltaTime;
            if (hero) {
                float u = SmoothStep(0f, 1f, Clamp01(t / ShockwaveDuration));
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
        // TC-06: Distribute intervals across (totalSteps - 1) so mask 1 lights at 0.35s, and smoothly descend
        // onto the true raycasted arena floor during the final beats (even if stock was lost high mid-jump!).
        float stepWait = totalSteps > 1 ? RefillDuration / (totalSteps - 1) : RefillDuration;
        float floorSample = SampleArenaFloorY(startPos.x, Min(startPos.y, _arenaFloorY));
        float landY = floorSample + 1.42f;
        Vector2 landPos = new(startPos.x, landY);
        int descentSteps = Min(3, Max(1, totalSteps - 1));

        for (int i = 1; i <= totalSteps; i++) {
            if (hero) {
                Vector2 targetPos = hoverPos;
                if (i == totalSteps) {
                    targetPos = landPos;
                } else if (i > totalSteps - descentSteps) {
                    float du = (float)(i - (totalSteps - descentSteps)) / descentSteps;
                    targetPos = Vector2.Lerp(hoverPos, landPos, SmoothStep(0f, 1f, du));
                }
                if (body) {
                    body.position = targetPos;
                    SetVelocity(body, Vector2.zero);
                } else {
                    hero.transform.position = new Vector3(targetPos.x, targetPos.y, hero.transform.position.z);
                }
                if (i <= whiteTarget) {
                    // Use HeroController.AddHealth(1) so even Joni's 1st mask fires HeroCtrl-Healed and restores HUD.
                    hero.AddHealth(1);
                } else if (data != null) {
                    // ADD BLUE HEALTH increments data.healthBlue internally and spawns each blue mask on HUD.
                    EventRegister.SendEvent("ADD BLUE HEALTH");
                }
                float pitch = Lerp(0.92f, 1.44f, (i - 1f) / Max(1, totalSteps - 1));
                NativeFx.PlaySfx(NativeFx.TryGetNailArtChimeClip() ?? NativeFx.TryGetFocusHealClip(), 0.14f, pitch);
                if (i == totalSteps) {
                    NativeFx.PlaySfx(NativeFx.TryGetFocusHealClip(), 0.36f, 1.18f);
                    NativeFx.SpawnFocusBurst(targetPos, 0.85f, 0.6f);
                }
            }
            SyncLocalStockHud(force: true, shockwave: false);
            if (i < totalSteps || totalSteps == 1) {
                yield return new WaitForSeconds(stepWait);
            }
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
                if (localWon) PlayColosseumCheerSfx();
                NativeFx.PlaySfx(NativeFx.TryGetFocusHealClip(), 0.55f, localWon ? 1.12f : 0.78f);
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

    private IEnumerator ReturnToOriginRoutine() {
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
            _returnCoroutine = null;
            yield break;
        }

        _warpingOutOfTrial = true;
        if (!WarpToScene(dest, gate)) {
            _warpingOutOfTrial = false;
            RecoverFailedArenaExit();
            _returnCoroutine = null;
            yield break;
        }

        // Hero entry moves the knight to the gate, so restore the exact position only after it settles.
        yield return WaitUntilSceneSettled();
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
        _returnCoroutine = null;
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

    private static IEnumerator WaitUntilSceneSettled() {
        float waited = 0f;
        while (!IsSceneSettled() && waited < SceneSettleTimeout) {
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
        EndBossLocalInternal(broken: false);
        _bossOwner = ownerId;
        _transformGen = transformGen;
        _remoteBossLocallyPausedGen = 0u;
        _activeBoss = BrawlBossRegistry.Create(kind);
        _roarStartedAt = Time.unscaledTime;
        _roarLockUntil = _roarStartedAt + RoarLockSeconds;
        _bossEndsAt = _roarStartedAt + _activeBoss.MaxDuration;
        _remoteArmorRatio = 1f;

        bool isLocal = ownerId == _transport.LocalPlayerId;
        var hero = HeroController.SilentInstance;
        if (!hero) return;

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
                    while (data.health < whiteTarget) hero.AddHealth(1);
                    while (data.healthBlue < blueTarget) EventRegister.SendEvent("ADD BLUE HEALTH");
                    SyncLocalStockHud(force: true, shockwave: false);
                }
            }
            if (_restoringFromBoss) {
                StopManagedCoroutine(ref _expiryCoroutine);
                RestoreLocalGravity(null);
                _restoringFromBoss = false;
            }
            hero.CancelSuperDash();
            try { hero.spellControl?.SendEvent("FOCUS CANCEL"); } catch { }
        }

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
                    float ownerRem = Max(0f, _bossEndsAt - Time.unscaledTime);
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
                isRoarLocked: () => IsRoarLocked,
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
                onLocalApexOrbs: apex => {
                    SendPacket(TrialEvent.BossApexOrbs, w => {
                        w.Write(_matchGen);
                        w.Write(_transformGen);
                        w.Write(apex.x);
                        w.Write(apex.y);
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
            Transform remoteHost = FindRemotePlayerTransform(ownerId);
            if (!remoteHost) return;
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
        if (!IsMatchActive || !hero || IsLocalBoss || !_bossOwner.HasValue || Time.unscaledTime >= _bossEndsAt ||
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
            w.Write((byte)ev);
            writeBody?.Invoke(w);
        }
        _transport.SendReliable((byte)HybridPacketId.TrialOfRivals, ms.ToArray());
    }

    private void Receive(ushort sender, byte[] payload) {
        if (payload == null || payload.Length < 1) return;
        using var ms = new MemoryStream(payload);
        using var r = new BinaryReader(ms);
        var ev = (TrialEvent)r.ReadByte();

        switch (ev) {
            case TrialEvent.OfferEntry: {
                int stocks = ms.Position < ms.Length ? r.ReadByte() : 3;
                uint inviteId = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : 0u;
                // TE-02: Ignore new offers while warping/initializing/active so accepted invite ID cannot be overwritten.
                if (IsMatchActive || IsPrepPhase || _pendingStartAfterWarp || _beginArenaCoroutine != null || _loadout.IsActive) break;
                // TE-02: Expire stale outgoing offer BEFORE checking simultaneous-offer tie-breaker!
                if (_outgoingOffer && Time.unscaledTime >= _offerExpiresAt) {
                    _outgoingOffer = false;
                    _outgoingInviteId = 0u;
                }
                // Simultaneous OfferEntry tie-breaker: Host keeps its offer; Guest yields & accepts Host's offer.
                if (_outgoingOffer) {
                    if (_transport.IsHost) break;
                    _outgoingOffer = false;
                    _incomingOffer = true;
                    _incomingInviteId = inviteId;
                    _offeredStocks = stocks;
                    _offerExpiresAt = Time.unscaledTime + OfferTimeoutSeconds;
                    AcceptIncomingOffer();
                    break;
                }
                _incomingOffer = true;
                _incomingInviteId = inviteId;
                _offeredStocks = stocks;
                _offerExpiresAt = Time.unscaledTime + OfferTimeoutSeconds;
                NativeFx.PlayBeaconChime(true);
                if (PendingMenuLaunch && CanStartTransition() && !IsInVanillaColosseumArena()) {
                    // Guest also launched via Trial signpost/menu -> auto-accept straight into Arena Prep Room!
                    PendingMenuLaunch = false;
                    AcceptIncomingOffer();
                } else {
                    UpdatePrepPrompt();
                }
                break;
            }

            case TrialEvent.AcceptEntry: {
                int stocks = ms.Position < ms.Length ? r.ReadByte() : _offeredStocks;
                uint inviteId = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : 0u;
                // TE-02 & TE-03: Check expiry, matching invite ID, and closed-session set (out-of-order LeaveTrial).
                bool validInvite = _outgoingOffer && Time.unscaledTime < _offerExpiresAt &&
                    (inviteId == 0u || (inviteId == _outgoingInviteId && !_closedSessionIds.Contains(inviteId))) &&
                    !IsMatchActive && !IsPrepPhase && !_pendingStartAfterWarp && _beginArenaCoroutine == null;
                if (!validInvite) {
                    SendPacket(TrialEvent.DeclineEntry, w => w.Write(inviteId));
                    break;
                }
                if (!EnterArenaPrep(stocks, _outgoingInviteId)) {
                    // Requester could not enter (e.g. bench/cutscene) -> notify partner so they aren't stranded.
                    SendPacket(TrialEvent.LeaveTrial, w => w.Write(_outgoingInviteId));
                }
                break;
            }

            case TrialEvent.DeclineEntry: {
                uint inviteId = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : 0u;
                RememberClosedSession(inviteId);
                if (_outgoingOffer && (inviteId == 0u || inviteId == _outgoingInviteId)) {
                    _outgoingOffer = false;
                    _outgoingInviteId = 0u;
                    _hud.PrepPrompt = null;
                }
                // TE-03: Accept DeclineEntry across ALL pre-match phases (warp, 2-frame settle, prep room).
                if ((_pendingStartAfterWarp || _beginArenaCoroutine != null || IsPrepPhase || _loadout.IsActive) &&
                    !IsMatchActive && (inviteId == 0u || inviteId == _activeSessionId || inviteId == _incomingInviteId)) {
                    ReturnToOriginScene();
                }
                break;
            }

            case TrialEvent.PrepArrived: {
                uint sessionId = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : _activeSessionId;
                if (sessionId != 0u && _closedSessionIds.Contains(sessionId)) break;
                if (IsPrepPhase && (sessionId == 0u || sessionId == _activeSessionId)) {
                    _partnerArrivedInArena = true;
                    if (_transport.IsHost) {
                        BroadcastConfigSync();
                        // PR-08: Resend Host's current ReadyState when Guest arrives in rematch Prep Room.
                        SendReadyState(_localReady);
                    }
                } else if (_pendingStartAfterWarp || _beginArenaCoroutine != null) {
                    _pendingPartnerArrivedSession = sessionId;
                }
                break;
            }

            case TrialEvent.ReadyState: {
                bool ready = ms.Position < ms.Length && r.ReadBoolean();
                uint prepGen = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : _prepGen;
                uint rev = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : _config.Revision;
                if (IsPrepPhase) {
                    _partnerArrivedInArena = true;
                    if (prepGen != _prepGen || rev != _config.Revision) {
                        // PR-06: Self-heal if Guest sent Ready on a stale config revision by pushing latest ConfigSync.
                        if (_transport.IsHost && ready) BroadcastConfigSync();
                        break;
                    }
                    _remoteReady = ready;
                    _remoteReadyPrepGen = ready ? prepGen : 0u;
                    _remoteReadyRev = ready ? rev : 0u;
                    if (!ready) HostCancelPendingMatchStart();
                    _prepRoom?.SyncReady(_localReady, _remoteReady);
                } else if (_pendingStartAfterWarp || _beginArenaCoroutine != null) {
                    // Buffer partner's Ready if it arrives before our arena prep room finishes initializing.
                    _pendingRemoteReady = ready;
                    _pendingRemoteReadyGen = prepGen;
                    _pendingRemoteReadyRev = rev;
                }
                break;
            }

            case TrialEvent.CharmsChanged: {
                uint prepGen = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : _prepGen;
                if (IsPrepPhase && prepGen == _prepGen) {
                    bool wasLocalReady = _localReady;
                    ResetBothReady();
                    if (wasLocalReady) SendReadyState(false);
                }
                break;
            }

            case TrialEvent.ConfigToggleRequest: {
                if (!_transport.IsHost || !IsPrepPhase || ms.Position + 2 > ms.Length) break;
                var target = (TrialConfigTarget)r.ReadByte();
                byte arg = r.ReadByte();
                uint toggleSeq = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : 0u;
                if (toggleSeq > _lastAckedGuestToggleSeq) _lastAckedGuestToggleSeq = toggleSeq;
                HostCancelPendingMatchStart();
                _config.ApplyToggle(target, arg, BrawlBossRegistry.RegisteredMask);
                if (target == TrialConfigTarget.WinsTarget) {
                    _series.SetTarget(_config.WinsTarget);
                }
                ResetBothReady();
                BroadcastConfigSync();
                _prepRoom?.SyncConfig(_config, _series, playClack: true);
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

                if (sessionId.HasValue && sessionId.Value != 0u && _activeSessionId != 0u && sessionId.Value != _activeSessionId) {
                    break;
                }
                // TC-01 & TC-12: While Guest is still finishing the current match, defer next-round Prep ConfigSync
                // until Guest enters the Prep Room so next prepGen/score never corrupt active-match abort or MatchEnd!
                if ((IsMatchActive || _finishingMatch) && hostPrepGen.HasValue && hostPrepGen.Value > _prepGen) {
                    _deferredNextPrepConfigSync = (byte[])payload.Clone();
                    break;
                }
                bool isNewSession = sessionId.HasValue && sessionId.Value > _config.SessionId;
                bool configChanged = stocks != _config.MaxStocks || jarTier != _config.JarFrequencyTier ||
                    mask != _config.EnabledBossMask || winsTarget != _config.WinsTarget;
                bool scoreChanged = winsTarget != _series.WinsTarget || hostWins != _series.HostWins || guestWins != _series.GuestWins;
                // PR-06: Session-scoped revision gate prevents prior aborted entries from poisoning next entry.
                if (!_config.ApplySync(stocks, jarTier, mask, winsTarget, rev, sessionId)) break;
                // PR-01 / P1-1: Guest adopts Host's authoritative _prepGen unconditionally for the active session.
                bool prepGenChanged = hostPrepGen.HasValue && hostPrepGen.Value > 0u && hostPrepGen.Value != _prepGen;
                if (hostPrepGen.HasValue && hostPrepGen.Value > 0u) _prepGen = hostPrepGen.Value;
                _partnerArrivedInArena = true;
                _handshake.GuestOnConfigSync(ackedToggleSeq, configChanged);
                // TC-01 & TC-12: Guest ONLY adopts Host's authoritative ScoreSeq & series snapshot.
                _series.SyncFromHost(winsTarget, hostWins, guestWins, hasLastWinner, lastWinnerIsHost,
                    pendingAward: scoreChanged ? pendingAward : _series.PendingAwardAnimation,
                    scoreSeq: scoreSeq, newSession: isNewSession, lastScoredMatchGen: lastScoredGen);
                if (configChanged) {
                    ResetBothReady();
                } else if (prepGenChanged && _localReady && IsPrepPhase && _handshake.CanGuestReady) {
                    // PR-07: Only re-stamp Ready when no Guest toggle is still pending acknowledgment!
                    SendReadyState(true);
                }
                _prepRoom?.SyncConfig(_config, _series, playClack: configChanged);
                break;
            }

            case TrialEvent.MatchStart: {
                // PR-01 & PR-04: 3-step handshake — Guest sends MatchStartAck and STAYS in Prep until MatchStartCommit!
                if (_transport.IsHost) break;
                uint pktMatchGen = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : _matchGen + 1u;
                uint pktPrepGen = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : _prepGen;
                uint pktRev = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : _config.Revision;
                uint pktSession = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : _activeSessionId;
                uint proposalId = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : pktMatchGen;
                bool guestReadyAndFree = IsPrepPhase && _localReady &&
                    (_prepRoom == null || !_prepRoom.IsSeatedOnBench) && !IsPrepSkinPickerOpen() &&
                    (pktSession == 0u || pktSession == _activeSessionId);
                if (!_handshake.GuestTryAckProposal(proposalId, pktMatchGen, pktPrepGen, pktRev,
                    _prepGen, _config.Revision, guestReadyAndFree, Time.unscaledTime, 4.0f)) {
                    SendPacket(TrialEvent.MatchAbort, w => w.Write(pktMatchGen));
                    SendReadyState(false);
                    break;
                }
                SendPacket(TrialEvent.MatchStartAck, w => {
                    w.Write(_activeSessionId);
                    w.Write(pktMatchGen);
                    w.Write(_prepGen);
                    w.Write(proposalId);
                });
                break;
            }

            case TrialEvent.MatchStartAck: {
                // PR-01: Host re-verifies ALL guards (same proposalId, prepGen, rev, both still ready & free)
                // and emits MatchStartCommit (or MatchStartCancel if Host changed rules/un-readied mid-flight!).
                if (!_transport.IsHost || ms.Position + 12 > ms.Length) break;
                uint ackSession = r.ReadUInt32();
                uint ackMatchGen = r.ReadUInt32();
                uint ackPrepGen = r.ReadUInt32();
                uint ackProposalId = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : ackMatchGen;
                bool hostReadyAndFree = IsPrepPhase && _localReady &&
                    (_prepRoom == null || !_prepRoom.IsSeatedOnBench) && !IsPrepSkinPickerOpen() &&
                    (ackSession == 0u || ackSession == _activeSessionId);
                if (_handshake.HostTryCommitOnAck(ackProposalId, ackMatchGen, ackPrepGen,
                    _prepGen, _config.Revision, hostReadyAndFree, _remoteReady, out uint commitMatchGen)) {
                    _matchGen = commitMatchGen;
                    SendPacket(TrialEvent.MatchStartCommit, w => {
                        w.Write(ackProposalId);
                        w.Write(commitMatchGen);
                        w.Write(_activeSessionId);
                    });
                    BeginActiveCombat();
                } else {
                    SendPacket(TrialEvent.MatchStartCancel, w => w.Write(ackProposalId));
                }
                break;
            }

            case TrialEvent.MatchStartCommit: {
                if (_transport.IsHost || ms.Position + 12 > ms.Length) break;
                uint proposalId = r.ReadUInt32();
                uint commitMatchGen = r.ReadUInt32();
                uint sessionId = r.ReadUInt32();
                if (IsPrepPhase && (sessionId == 0u || sessionId == _activeSessionId) &&
                    _handshake.GuestTryCommit(proposalId, commitMatchGen, out uint committedGen)) {
                    _matchGen = committedGen;
                    BeginActiveCombat();
                }
                break;
            }

            case TrialEvent.MatchStartCancel: {
                if (_transport.IsHost || ms.Position + 4 > ms.Length) break;
                uint proposalId = r.ReadUInt32();
                _handshake.GuestCancelProposal(proposalId);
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
                if (_transport.IsHost && stocks == 0 && IsMatchActive && !_inCountdown && !_finishingMatch) {
                    _lastFinishedMatchGen = _matchGen;
                    _series.RecordRoundWin(hostWon: true, _matchGen);
                    SendAuthoritativeMatchEnd(_matchGen, _transport.LocalPlayerId);
                    _finishCoroutine = StartCoroutine(MatchFinishRoutine(localWon: true));
                }
                break;
            }

            case TrialEvent.JarSpawn: {
                if (!IsMatchActive || ms.Position + 17 > ms.Length) break;
                uint gen = r.ReadUInt32();
                if (gen != _matchGen) break;
                int jarId = r.ReadInt32();
                float spawnX = r.ReadSingle();
                float floorY = r.ReadSingle();
                var bossKind = (BrawlBossKind)r.ReadByte();
                // TC-13: Never resurrect a jar whose shatter/despawn arrived ahead of JarSpawn!
                if (_endedJarIds.Contains(jarId)) break;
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
                if (!IsMatchActive || ms.Position + 9 > ms.Length) break;
                uint gen = r.ReadUInt32();
                if (gen != _matchGen) break;
                int jarId = r.ReadInt32();
                byte rem = r.ReadByte();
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
                if (!IsMatchActive || ms.Position + 11 > ms.Length) break;
                uint gen = r.ReadUInt32();
                if (gen != _matchGen) break;
                uint tGen = r.ReadUInt32();
                ushort ownerId = r.ReadUInt16();
                var kind = (BrawlBossKind)r.ReadByte();
                int brokenJarId = ms.Position + 4 <= ms.Length ? r.ReadInt32() : 0;
                if (brokenJarId != 0) {
                    _endedJarIds.Add(brokenJarId);
                    _pendingJarMinHits.Remove(brokenJarId);
                }
                if (_activeJar) {
                    _activeJar.Shatter(ownerId == _transport.LocalPlayerId
                        ? HeroController.SilentInstance?.transform : FindRemotePlayerTransform(ownerId));
                    _activeJar = null;
                }
                StartBossTransform(ownerId, kind, tGen);
                break;
            }

            case TrialEvent.BossAction: {
                if (!IsMatchActive || ms.Position + 21 > ms.Length) break;
                uint gen = r.ReadUInt32();
                uint tGen = r.ReadUInt32();
                if (gen != _matchGen || tGen != _transformGen) break;
                var slot = (BossAttackSlot)r.ReadByte();
                float x = r.ReadSingle();
                float y = r.ReadSingle();
                float facing = r.ReadSingle();
                uint actionId = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : 0u;
                float ownerRemaining = ms.Position + 4 <= ms.Length ? Max(0f, r.ReadSingle()) : Max(0f, _bossEndsAt - Time.unscaledTime);
                if (!IsLocalBoss && _activeBoss != null && _activeBoss.IsActive) {
                    // B09: Align remote expiry cutoff to the boss owner's authoritative remaining time.
                    _bossEndsAt = Min(_bossEndsAt, Time.unscaledTime + ownerRemaining);
                    _activeBoss.PlayRemoteAction(slot, new Vector2(x, y), facing, actionId, ownerRemaining);
                }
                break;
            }

            case TrialEvent.BossActionEnd: {
                if (!IsMatchActive || ms.Position + 9 > ms.Length) break;
                uint gen = r.ReadUInt32();
                uint tGen = r.ReadUInt32();
                if (gen != _matchGen || tGen != _transformGen) break;
                var slot = (BossAttackSlot)r.ReadByte();
                uint actionId = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : 0u;
                bool landed = ms.Position < ms.Length && r.ReadBoolean();
                float lx = ms.Position + 4 <= ms.Length ? r.ReadSingle() : 0f;
                float ly = ms.Position + 4 <= ms.Length ? r.ReadSingle() : 0f;
                float lFacing = ms.Position + 4 <= ms.Length ? r.ReadSingle() : 1f;
                if (!IsLocalBoss && _activeBoss != null && _activeBoss.IsActive) {
                    _activeBoss.OnRemoteActionEnd(slot, actionId, landed, new Vector2(lx, ly), lFacing);
                }
                break;
            }

            case TrialEvent.BossApexOrbs: {
                if (!IsMatchActive || ms.Position + 16 > ms.Length) break;
                uint gen = r.ReadUInt32();
                uint tGen = r.ReadUInt32();
                if (gen != _matchGen || tGen != _transformGen) break;
                float x = r.ReadSingle();
                float y = r.ReadSingle();
                if (!IsLocalBoss && _activeBoss != null && _activeBoss.IsActive) {
                    _activeBoss.OnRemoteApexOrbs(new Vector2(x, y));
                }
                break;
            }

            case TrialEvent.BossLandImpact: {
                if (!IsMatchActive || ms.Position + 24 > ms.Length) break;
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
                if (!IsMatchActive || !IsLocalBoss || IsRoarLocked || ms.Position + 19 > ms.Length) break;
                uint gen = r.ReadUInt32();
                uint tGen = r.ReadUInt32();
                if (gen != _matchGen || tGen != _transformGen) break;
                int raw = r.ReadUInt16();
                uint burstId = r.ReadUInt32();
                bool isSpell = r.ReadBoolean();
                float senderNow = r.ReadSingle();
                int applied = _armorBucket.ApplyDamage(raw, Time.unscaledTime, burstId, isSpell, senderNow);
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
                if (!IsMatchActive || ms.Position + 12 > ms.Length) break;
                uint gen = r.ReadUInt32();
                uint tGen = r.ReadUInt32();
                if (gen != _matchGen || tGen != _transformGen) break;
                float nextRatio = Clamp01(r.ReadSingle());
                // TC-05: Monotonic armor decrease so stale out-of-order packets never heal visual armor cracks.
                if (nextRatio > _remoteArmorRatio) break;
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
                        ? Max(0.25f, GroggySeconds - Max(0f, Time.unscaledTime - _bossEndsAt))
                        : GroggySeconds;
                    SpawnRemoteGroggyHurtbox(sender, groggyWindow);
                }
                break;
            }

            case TrialEvent.BossExpire: {
                if (!IsMatchActive || ms.Position + 8 > ms.Length) break;
                uint gen = r.ReadUInt32();
                uint tGen = r.ReadUInt32();
                if (gen != _matchGen || tGen != _transformGen) break;
                _endedTransformGens.Add(tGen);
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

            case TrialEvent.MatchAbort: {
                if (sender != _transport.PartnerPlayerId) break;
                uint gen = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : _matchGen;
                // PR-01: If Host was still waiting for MatchStartAck, cancel proposal and stay on the EXACT SAME _prepGen!
                if (_transport.IsHost && _handshake.IsHostProposalPending && gen == _handshake.PendingMatchGen) {
                    HostCancelPendingMatchStart();
                    ResetBothReady();
                    BroadcastConfigSync();
                    break;
                }
                // TC-01: Host ALWAYS honors MatchAbort for any scored round in the current session (even if next round
                // already opened!) so a 3s timeout void can never leave a phantom win on the scoreboard.
                bool validActive = (IsMatchActive || _finishingMatch) && gen == _matchGen;
                bool hostVoidedPrior = _transport.IsHost && _series.VoidMatch(gen);
                bool validLateGap = (IsPrepPhase || _beginArenaCoroutine != null) && (gen == _matchGen || gen == _lastFinishedMatchGen);
                if (!validActive && !validLateGap && !hostVoidedPrior) break;
                _awaitingHostMatchEnd = false;
                if (_transport.IsHost) {
                    BroadcastConfigSync();
                }
                if (validActive) {
                    if (UnitySceneManager.GetActiveScene().name == ArenaScene) {
                        ReturnToPrepForRematch();
                    } else {
                        ReturnToOriginScene();
                    }
                } else {
                    _prepRoom?.SyncConfig(_config, _series, playClack: false);
                }
                break;
            }

            case TrialEvent.MatchEnd: {
                // TC-02 & TC-12: Only Host is authoritative for MatchEnd & series score; Guest NEVER locally increments!
                if (_transport.IsHost || !IsMatchActive || _finishingMatch || sender != _transport.PartnerPlayerId ||
                    ms.Position + 6 > ms.Length) break;
                uint gen = r.ReadUInt32();
                ushort winnerId = r.ReadUInt16();
                if (gen != _matchGen) break;
                if (winnerId != _transport.LocalPlayerId && winnerId != _transport.PartnerPlayerId) break;
                _awaitingHostMatchEnd = false;
                _lastFinishedMatchGen = gen;
                bool localWon = winnerId == _transport.LocalPlayerId;
                if (ms.Position + 14 <= ms.Length) {
                    byte winsTarget = r.ReadByte();
                    byte hostWins = r.ReadByte();
                    byte guestWins = r.ReadByte();
                    bool hasLastWinner = r.ReadBoolean();
                    bool lastWinnerIsHost = r.ReadBoolean();
                    bool pendingAward = r.ReadBoolean();
                    uint scoreSeq = r.ReadUInt32();
                    uint lastScoredGen = r.ReadUInt32();
                    _series.SyncFromHost(winsTarget, hostWins, guestWins, hasLastWinner, lastWinnerIsHost,
                        pendingAward, scoreSeq: scoreSeq, newSession: false, lastScoredMatchGen: lastScoredGen);
                }
                _finishCoroutine = StartCoroutine(MatchFinishRoutine(localWon));
                break;
            }

            case TrialEvent.LeaveTrial: {
                // TE-03 & TE-04: Remember closed session IDs (so out-of-order LeaveTrial -> AcceptEntry -> PrepArrived
                // never strands requester) AND never abort a vanilla Colosseum run or mismatched session!
                uint sessionId = ms.Position + 4 <= ms.Length ? r.ReadUInt32() : 0u;
                RememberClosedSession(sessionId);
                if (_outgoingOffer && sessionId != 0u && sessionId == _outgoingInviteId) {
                    _outgoingOffer = false;
                    _outgoingInviteId = 0u;
                    _hud.PrepPrompt = null;
                    break;
                }
                bool activeInTrial = IsMatchActive || IsPrepPhase || _pendingStartAfterWarp ||
                    _beginArenaCoroutine != null || _loadout.IsActive;
                if (!activeInTrial) break;
                if (sessionId != 0u && _activeSessionId != 0u && sessionId != _activeSessionId) break;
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
            if (_incomingOffer || _outgoingOffer) {
                _incomingOffer = false;
                _outgoingOffer = false;
                _hud.PrepPrompt = null;
            }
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
