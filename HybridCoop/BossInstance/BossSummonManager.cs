using System;
using System.Collections.Generic;
using System.IO;
using EasyHKMP.HybridCoop.Core;
using EasyHKMP.HybridCoop.Revive;
using GlobalEnums;
using Hkmp.Game.Client.Entity;
using HutongGames.PlayMaker;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace EasyHKMP.HybridCoop.BossInstance
{
    /// <summary>Wire tags for coordinating a shared boss encounter.</summary>
    public enum BossInstanceEvent : byte
    {
        /// <summary>Offers an encounter with a destination scene and entry gate.</summary>
        SummonRequest,
        /// <summary>Agrees to join the offered encounter.</summary>
        SummonAccept,
        /// <summary>Refuses an incoming offer before entry.</summary>
        SummonDecline,
        /// <summary>Signals that the sender is ready in the destination scene.</summary>
        SceneReadyAck,
        /// <summary>Allows the guest to resume the encounter after the host receives readiness.</summary>
        StartBossAI,
        /// <summary>Abandons the identified summon, including an interrupted transition.</summary>
        Cancel,
        /// <summary>Tells the host that the guest has already entered the destination.</summary>
        GuestEnteredRoom
    }

    /// <summary>Coordinates invitations, arena entry and the readiness pause shared by both players.</summary>
    public class BossSummonManager : MonoBehaviour
    {
        private const float SummonTimeoutSeconds = 15f;
        private const float ReadyTimeoutSeconds = 10f;
        private const float ReadyTimeScale = 0.0001f;
        private const float GateRange = 4f;
        private const float EntranceRange = 6.5f;
        private const byte CancelReasonAlreadyDefeated = 1;
        private static bool _learnedEntranceSummon;

        // Uses BossArenaDetector's single authoritative regular-boss predicate table (M2-04).
        private static bool IsOrdinaryBossDestination(string scene) =>
            BossArenaDetector.IsOrdinaryBossScene(scene);

        private IHybridTransport _transport;
        private HybridPacketRouter _router;
        private BossSummonUI _ui;
        private DownedController _downed;
        private Summon _summon;
        private int _requestSequence;
        private readonly HashSet<int> _cancelledRemoteRequests = new();
        private float? _previousTimeScale;
        private Bench _originalBench;
        private string _wipeScene;
        private bool _showingEntranceSign;
        private float _entranceSignAt;
        private string _statusWhisper;
        private float _statusWhisperUntil;

        private float _fightStartedAt = float.NegativeInfinity;

        internal bool HasPendingSummon => _summon != null;
        internal bool HasOutgoingOffer => _summon?.Phase == Phase.OutgoingOffer;
        internal bool HasActiveEncounter => _summon?.Phase == Phase.Fighting &&
            UnitySceneManager.GetActiveScene().name == _summon.Scene;
        internal bool IsPartnerEntryGraceActive => HasActiveEncounter &&
            Time.realtimeSinceStartup - _fightStartedAt < 4f;

        private enum Phase
        {
            OutgoingOffer,
            IncomingOffer,
            WaitForHost,
            Ascending,
            Descending,
            Loading,
            Ready,
            Fighting
        }

        private sealed class Summon
        {
            public int Id;
            public string Scene;
            public string Gate;
            public Bench RequesterBench;
            public Phase Phase;
            public bool StartedInRoom;
            public bool PartnerStartedInRoom;
            public bool HostReady;
            public string OriginScene;
            public Vector3 OriginPosition;
            public Vector3 OriginGatePosition;
            public float StartedAt;
            public float Deadline;
            public bool PartnerArrivalShown;
            public float FinishAt;
        }

        private sealed class Bench
        {
            public string Scene;
            public string Marker;
            public int Type;
            public bool FacingRight;

            public static Bench Capture(PlayerData player) => new Bench
            {
                Scene = player.respawnScene,
                Marker = player.respawnMarkerName,
                Type = player.respawnType,
                FacingRight = player.respawnFacingRight
            };

            public void Apply(PlayerData player)
            {
                player.respawnScene = Scene;
                player.respawnMarkerName = Marker;
                player.respawnType = Type;
                player.respawnFacingRight = FacingRight;
            }
        }

        /// <summary>Connects the summon handler to the session, prompt and downed-state controller.</summary>
        public void Initialize(IHybridTransport transport, HybridPacketRouter router,
            BossSummonUI ui, DownedController downed)
        {
            _transport = transport;
            _router = router;
            _ui = ui;
            _downed = downed;
            _router.RegisterHandler(HybridPacketId.BossInstance, HandleBossInstancePacket);
            _transport.OnPartnerDisconnected += OnPartnerDisconnected;
            UnitySceneManager.activeSceneChanged += OnSceneChanged;
            On.BossSceneController.EndBossScene += OnBossEnded;
            On.HutongGames.PlayMaker.Fsm.Update += OnBossFsmUpdate;
        }

        private void Update()
        {
            if (_originalBench != null && !_wipeScene.Equals(UnitySceneManager.GetActiveScene().name, StringComparison.Ordinal) &&
                GameManager.instance && !GameManager.instance.IsInSceneTransition &&
                HeroController.instance && !HeroController.instance.cState.transitioning)
            {
                RestoreBench();
            }

            var summon = _summon;
            if (summon != null)
            {
                if (CancelExpiredOrWithdrawn(summon)) return;
                if (summon.Phase == Phase.WaitForHost)
                {
                    CheckGuestArrival(summon, UnitySceneManager.GetActiveScene().name);
                    // A ready packet can arrive while the guest is walking through a gate.
                    if (summon.HostReady && CanTransition())
                        EnterBossScene(summon);
                }
                else if (summon.Phase == Phase.Ascending && Time.realtimeSinceStartup >= summon.FinishAt)
                    Travel(summon);
                else if (summon.Phase == Phase.Descending && Time.realtimeSinceStartup >= summon.FinishAt)
                {
                    summon.Phase = Phase.Fighting;
                    ReleaseReadinessPause();
                }
                else if (summon.Phase == Phase.Loading)
                    CheckLocalReady(summon);
                else if (summon.Phase == Phase.Descending && !summon.PartnerArrivalShown &&
                    Time.realtimeSinceStartup < summon.Deadline)
                    ShowPartnerArrival(summon);
                return;
            }

            if (!_transport.IsConnected || !CanTransition() || CoopInput.IsExclusivePromptActive)
            {
                HideEntranceSign();
                return;
            }

            // Elden Ring-style boss entrance summon: inside an ordinary boss room's safe entry zone
            // (before walking in to wake the boss), show a subtle shimmering Soul sign on the floor.
            TransitionPoint entranceGate = FindBossEntranceGate();
            if (entranceGate != null)
            {
                ShowEntranceSign();
                bool triggeredByB = !CoopInput.IsTextInputActive && Input.GetKeyDown(KeyCode.B);
                bool triggeredByCarry = !triggeredByB && CoopInput.CarryPressed();
                if (triggeredByB || triggeredByCarry)
                {
                    if (triggeredByCarry) CoopInput.ConsumeCarry();
                    _learnedEntranceSummon = true;
                    HideEntranceSign();
                    SendBossSummonRequest(UnitySceneManager.GetActiveScene().name, entranceGate.name, startedInRoom: true,
                        originGatePosition: entranceGate.transform.position);
                }
                return;
            }

            HideEntranceSign();
            if (CoopInput.IsTextInputActive || !Input.GetKeyDown(KeyCode.B))
                return;

            Vector3 position = HeroController.instance.transform.position;
            TransitionPoint nearest = null;
            float distance = GateRange * GateRange;
            foreach (var gate in TransitionPoint.TransitionPoints)
            {
                if (!gate || !gate.isActiveAndEnabled || !IsBossDestination(gate.targetScene))
                    continue;
                if (IsOrdinaryBossDestination(gate.targetScene) &&
                    !BossArenaDetector.CanSummonInto(gate.targetScene))
                    continue;
                float candidateDistance = ((Vector2)(gate.transform.position - position)).sqrMagnitude;
                if (candidateDistance >= distance)
                    continue;
                nearest = gate;
                distance = candidateDistance;
            }

            if (nearest)
                SendBossSummonRequest(nearest.targetScene, nearest.entryPoint, originGatePosition: nearest.transform.position);
        }

        // Packet dispatch and UI callbacks can run before this frame's Update.
        private bool CancelExpiredOrWithdrawn(Summon summon)
        {
            if (summon.Phase != Phase.Fighting && Time.realtimeSinceStartup >= summon.Deadline)
            {
                bool guestRoomTimeout = summon.PartnerStartedInRoom || summon.StartedInRoom;
                SendEvent(BossInstanceEvent.Cancel, summon.Id);
                CancelPendingRequest("Boss summon timed out.");
                ShowStatusWhisper(guestRoomTimeout
                    ? Hkmp.Ui.CoopText.Pick("Boss summon timed out — partner did not arrive in time.", "보스 소환 시간이 초과되었습니다.")
                    : Hkmp.Ui.CoopText.Pick("Boss summon timed out.", "보스 소환 응답 시간이 초과되었습니다."));
                return true;
            }

            if (summon.Phase != Phase.OutgoingOffer) return false;
            var cfg = HybridCoopManager.Instance?.Config;
            float maxDist = (summon.StartedInRoom ? EntranceRange : GateRange) + 2.5f;
            bool leftOriginScene = !string.IsNullOrEmpty(summon.OriginScene) &&
                !string.Equals(UnitySceneManager.GetActiveScene().name, summon.OriginScene, StringComparison.Ordinal);
            bool walkedAway = leftOriginScene || (HeroController.SilentInstance &&
                ((Vector2)(HeroController.SilentInstance.transform.position - summon.OriginGatePosition)).sqrMagnitude
                > maxDist * maxDist);
            bool cancelled = CoopInput.DeclinePressed(cfg != null ? cfg.DeclineKey : KeyCode.N);
            if (!walkedAway && !cancelled) return false;
            if (cancelled) CoopInput.ConsumeDecline();
            SendEvent(BossInstanceEvent.Cancel, summon.Id);
            CancelPendingRequest(walkedAway ? "Walked away from boss entrance." : "Boss summon cancelled.");
            return true;
        }

        private bool IsPartnerInLocalScene()
        {
            if (_transport is not EasyHKMPTransportAdapter adapter) return false;
            return adapter.ClientManager.GetPlayer(_transport.PartnerPlayerId)?.IsInLocalScene == true;
        }

        private TransitionPoint FindBossEntranceGate()
        {
            var activeScene = UnitySceneManager.GetActiveScene();
            string scene = activeScene.name;
            if (!IsOrdinaryBossDestination(scene) || IsPartnerInLocalScene() ||
                !BossArenaDetector.HasUnbeatenRegularBoss(activeScene)) return null;

            Vector3 position = HeroController.instance.transform.position;
            TransitionPoint nearest = null;
            float best = EntranceRange * EntranceRange;
            foreach (var gate in TransitionPoint.TransitionPoints)
            {
                if (!gate || !gate.isActiveAndEnabled || string.IsNullOrEmpty(gate.name)) continue;
                float d = ((Vector2)(gate.transform.position - position)).sqrMagnitude;
                if (d >= best) continue;
                best = d;
                nearest = gate;
            }
            return nearest;
        }

        private void ShowEntranceSign()
        {
            if (_showingEntranceSign) return;
            _showingEntranceSign = true;
            _entranceSignAt = Time.unscaledTime;
            HybridCoopManager.Instance?.Effects?.SummonRing(HeroController.SilentInstance?.gameObject);
        }

        private void HideEntranceSign()
        {
            if (!_showingEntranceSign) return;
            _showingEntranceSign = false;
            if (_summon == null) HybridCoopManager.Instance?.Effects?.EndSummon();
        }

        private bool CanTransition(bool allowBenchSeated = false)
        {
            var game = GameManager.instance;
            var hero = HeroController.SilentInstance;
            return game && hero && PlayerData.instance != null && (allowBenchSeated || !PlayerData.instance.atBench) &&
                !_downed.IsDowned && !hero.cState.dead &&
                !hero.cState.transitioning && game.gameState == GameState.PLAYING && !game.IsInSceneTransition &&
                game.inputHandler != null && game.inputHandler.acceptingInput;
        }

        private void ShowStatusWhisper(string text)
        {
            _statusWhisper = text;
            _statusWhisperUntil = Time.unscaledTime + 2.5f;
        }

        private static bool IsBossDestination(string scene)
        {
            if (string.IsNullOrEmpty(scene)) return false;
            if (BossArenaDetector.IsDreamEncounter(scene) || BossArenaDetector.IsColosseumScene(scene)) return true;
            const string encounterSuffix = "_boss";
            return IsOrdinaryBossDestination(scene) ||
                (scene.EndsWith(encounterSuffix, StringComparison.Ordinal) &&
                    IsOrdinaryBossDestination(scene.Substring(0, scene.Length - encounterSuffix.Length)));
        }

        private static bool IsValidDestination(string scene, string gate) =>
            IsBossDestination(scene) && !string.IsNullOrEmpty(gate) && gate.Length <= 80 &&
            Application.CanStreamedLevelBeLoaded(scene);

        /// <summary>Offers the destination to the partner when connected and able to transition.</summary>
        public void SendBossSummonRequest(string bossSceneName, string entryGateName, bool startedInRoom = false,
            Vector3? originGatePosition = null)
        {
            if (!_transport.IsConnected || _summon != null || CoopInput.IsExclusivePromptActive || !CanTransition() ||
                !IsValidDestination(bossSceneName, entryGateName))
                return;

            HybridCoopManager.Instance?.Carry?.CancelPendingOfferForExclusivePrompt();
            Vector3 heroPos = HeroController.SilentInstance ? HeroController.SilentInstance.transform.position : Vector3.zero;
            var summon = new Summon
            {
                // Host requests are odd, guest requests even. A cancellation identifies its proposer too.
                Id = unchecked(++_requestSequence * 2 - (_transport.IsHost ? 1 : 0)),
                Scene = bossSceneName,
                Gate = entryGateName,
                RequesterBench = Bench.Capture(PlayerData.instance),
                Phase = Phase.OutgoingOffer,
                StartedInRoom = startedInRoom,
                OriginScene = UnitySceneManager.GetActiveScene().name,
                OriginPosition = heroPos,
                OriginGatePosition = originGatePosition ?? heroPos,
                StartedAt = Time.realtimeSinceStartup,
                Deadline = Time.realtimeSinceStartup + SummonTimeoutSeconds
            };
            _summon = summon;
            HybridCoopManager.Instance?.Effects?.SummonRing(HeroController.SilentInstance?.gameObject);

            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write((byte)BossInstanceEvent.SummonRequest);
                writer.Write(summon.Id);
                writer.Write(summon.Scene);
                writer.Write(summon.Gate);
                writer.Write(summon.RequesterBench.Scene ?? string.Empty);
                writer.Write(summon.RequesterBench.Marker ?? string.Empty);
                writer.Write(summon.RequesterBench.Type);
                writer.Write(summon.RequesterBench.FacingRight);
                writer.Write(startedInRoom);
                _router.SendReliable(HybridPacketId.BossInstance, stream.ToArray());
            }
        }

        /// <summary>Clears local summon state, hides its prompt and releases any readiness pause.</summary>
        public void CancelPendingRequest(string reason)
        {
            if (_summon == null && !_previousTimeScale.HasValue)
                return;
            HybridCoopManager.Instance?.Effects?.EndSummon();
            _summon = null;
            _ui.Hide();
            ReleaseReadinessPause();
        }

        private void OnGUI()
        {
            if (!string.IsNullOrEmpty(_statusWhisper) && Time.unscaledTime < _statusWhisperUntil)
            {
                float age = 2.5f - (_statusWhisperUntil - Time.unscaledTime);
                Hkmp.Ui.CoopHud.Whisper(_statusWhisper, age);
            }

            var summon = _summon;
            if (summon != null && summon.Phase == Phase.OutgoingOffer)
            {
                float elapsed = Time.realtimeSinceStartup - summon.StartedAt;
                var cfg = HybridCoopManager.Instance?.Config;
                KeyCode dec = cfg != null ? cfg.DeclineKey : KeyCode.N;
                Hkmp.Ui.CoopHud.DelayedWhisper(
                    Hkmp.Ui.CoopText.Pick($"Waiting for partner · [{dec} / ↓+Map] Cancel", $"동료 응답 대기 중 · [{dec} / ↓+지도] 취소"),
                    elapsed, 4.0f);
                return;
            }

            if (_showingEntranceSign && !_learnedEntranceSummon)
            {
                Hkmp.Ui.CoopHud.DelayedWhisper(
                    Hkmp.Ui.CoopText.Pick("[B / ↑+Map] Summon partner", "[B / ↑+지도] 동료 소환"),
                    Time.unscaledTime - _entranceSignAt, 3.5f);
            }
        }

        private void HandleBossInstancePacket(ushort senderId, byte[] payload)
        {
            if (!_transport.IsConnected || senderId != _transport.PartnerPlayerId)
                return;

            using (var stream = new MemoryStream(payload))
            using (var reader = new BinaryReader(stream))
            {
                var type = (BossInstanceEvent)reader.ReadByte();
                int id = reader.ReadInt32();
                if (type == BossInstanceEvent.SummonRequest)
                {
                    ReceiveOffer(reader, id);
                    return;
                }

                var summon = _summon;
                if (summon == null || summon.Id != id)
                {
                    // Only the proposer's Cancel can precede its own SummonRequest. A decline is
                    // always a response to a local offer, including when both players cancelled.
                    bool partnerProposed = (id & 1) == (_transport.IsHost ? 0 : 1);
                    if (type == BossInstanceEvent.Cancel && partnerProposed)
                    {
                        if (_cancelledRemoteRequests.Count > 128) _cancelledRemoteRequests.Clear();
                        _cancelledRemoteRequests.Add(id);
                    }
                    else if (type == BossInstanceEvent.SummonAccept)
                    {
                        SendEvent(BossInstanceEvent.Cancel, id);
                    }
                    return;
                }

                if (type != BossInstanceEvent.Cancel && type != BossInstanceEvent.SummonDecline &&
                    CancelExpiredOrWithdrawn(summon)) return;
                switch (type)
                {
                    case BossInstanceEvent.SummonAccept when summon.Phase == Phase.OutgoingOffer:
                        // If partner already walked into the destination boss room before accepting,
                        // they hold scene authority — record PartnerStartedInRoom to avoid deadlock (M2-08).
                        if (reader.BaseStream.Position < reader.BaseStream.Length && reader.ReadBoolean())
                            summon.PartnerStartedInRoom = true;
                        StartSummon(summon);
                        break;
                    case BossInstanceEvent.SummonDecline when summon.Phase == Phase.OutgoingOffer:
                    case BossInstanceEvent.Cancel:
                        bool alreadyDefeated = stream.Position < stream.Length && reader.ReadByte() == CancelReasonAlreadyDefeated;
                        CancelPendingRequest("Partner cancelled boss summon.");
                        if (alreadyDefeated)
                            ShowStatusWhisper(Hkmp.Ui.CoopText.Pick("Your partner already defeated this boss.",
                                "동료가 이미 쓰러뜨린 보스라 소환이 끝났습니다."));
                        else if (type == BossInstanceEvent.SummonDecline)
                            ShowStatusWhisper(Hkmp.Ui.CoopText.Pick("Your partner declined the boss summon.",
                                "동료가 보스 소환을 거절했습니다."));
                        break;
                    case BossInstanceEvent.GuestEnteredRoom when _transport.IsHost:
                        // This may even arrive before the guest's original SummonAccept.
                        summon.PartnerStartedInRoom = true;
                        break;
                    // A guest's offer is still outstanding if the host's ready packet overtakes acceptance.
                    // Latch readiness for this ID only. WaitForHost still requires the actual acceptance.
                    case BossInstanceEvent.SceneReadyAck when !_transport.IsHost &&
                        summon.Phase is Phase.OutgoingOffer or Phase.WaitForHost:
                        summon.HostReady = true;
                        break;
                    case BossInstanceEvent.SceneReadyAck when _transport.IsHost && summon.Phase == Phase.Ready:
                        SendEvent(BossInstanceEvent.StartBossAI, summon.Id);
                        BeginFight(summon);
                        break;
                    case BossInstanceEvent.StartBossAI when !_transport.IsHost && summon.Phase == Phase.Ready:
                        BeginFight(summon);
                        break;
                }
            }
        }

        private static bool CanJoinFromCurrentRoom(string destination) =>
            !BossArenaDetector.IsReviveRuleScene() ||
            (UnitySceneManager.GetActiveScene().name == destination && IsOrdinaryBossDestination(destination));

        private void ReceiveOffer(BinaryReader reader, int id)
        {
            string scene = reader.ReadString();
            string gate = reader.ReadString();
            var bench = new Bench
            {
                Scene = reader.ReadString(),
                Marker = reader.ReadString(),
                Type = reader.ReadInt32(),
                FacingRight = reader.ReadBoolean()
            };
            bool partnerStartedInRoom = reader.BaseStream.Position < reader.BaseStream.Length && reader.ReadBoolean();
            // M2-10: Drop a late SummonRequest whose Cancel already arrived out of order.
            if (_cancelledRemoteRequests.Contains(id)) return;
            // M2-11: Allow receiving a same-room join offer when already inside the same ordinary boss room,
            // while still blocking offers to any different boss fight while in a revive-rule encounter.
            if (CoopInput.IsExclusivePromptActive || !IsValidDestination(scene, gate) || !CanTransition(allowBenchSeated: true) ||
                !CanJoinFromCurrentRoom(scene) ||
                (_summon != null && (_summon.Phase != Phase.OutgoingOffer || _transport.IsHost)))
            {
                SendEvent(BossInstanceEvent.SummonDecline, id);
                return;
            }

            HybridCoopManager.Instance?.Carry?.CancelPendingOfferForExclusivePrompt();
            var summon = new Summon
            {
                Id = id,
                Scene = scene,
                Gate = gate,
                RequesterBench = bench,
                Phase = Phase.IncomingOffer,
                PartnerStartedInRoom = partnerStartedInRoom,
                Deadline = Time.realtimeSinceStartup + SummonTimeoutSeconds
            };
            _summon = summon;
            void ShowOfferPrompt()
            {
                float remaining = Mathf.Max(1f, summon.Deadline - Time.realtimeSinceStartup);
                _ui.ShowRequest(scene, remaining, () =>
                {
                    if (_summon != summon)
                    {
                        DeclineOffer(summon);
                        return;
                    }
                    if (CancelExpiredOrWithdrawn(summon)) return;
                    // Block accepting while seated on a bench (bench sets isKinematic=true); keep offer alive so
                    // the player can stand up and immediately accept without zero-gravity/collision corruption!
                    if (PlayerData.instance?.atBench == true)
                    {
                        ShowStatusWhisper(Hkmp.Ui.CoopText.Pick("Stand up from the bench first to join.", "벤치에서 일어난 뒤 합류해 주세요."));
                        ShowOfferPrompt();
                        return;
                    }
                    if (!CanTransition() || !CanJoinFromCurrentRoom(summon.Scene))
                    {
                        DeclineOffer(summon);
                        return;
                    }

                    bool alreadyInRoom = string.Equals(UnitySceneManager.GetActiveScene().name, summon.Scene, StringComparison.Ordinal);
                    if (alreadyInRoom)
                        summon.StartedInRoom = true;
                    SendAccept(id, alreadyInRoom);
                    StartSummon(summon);
                }, () => DeclineOffer(summon));
            }
            ShowOfferPrompt();
        }

        private void DeclineOffer(Summon summon)
        {
            if (_summon != summon)
                return;
            SendEvent(BossInstanceEvent.SummonDecline, summon.Id);
            CancelPendingRequest("Boss summon declined.");
        }

        private void StartSummon(Summon summon)
        {
            summon.Deadline = Time.realtimeSinceStartup + ReadyTimeoutSeconds;
            if (_transport.IsHost)
                EnterBossScene(summon);
            else
            {
                summon.Phase = Phase.WaitForHost;
                HybridCoopManager.Instance?.Effects?.SummonRing(HeroController.SilentInstance?.gameObject);
            }
        }

        private void CheckGuestArrival(Summon summon, string scene)
        {
            // Accepting outside does not prevent walking in while the host ascends or loads.
            // Inform the host once so the first entrant can retain scene authority.
            if (summon.StartedInRoom || scene != summon.Scene) return;
            summon.StartedInRoom = true;
            SendEvent(BossInstanceEvent.GuestEnteredRoom, summon.Id);
        }

        private void EnterBossScene(Summon summon)
        {
            if (!CanTransition() || !CanJoinFromCurrentRoom(summon.Scene))
            {
                SendEvent(BossInstanceEvent.Cancel, summon.Id);
                CancelPendingRequest("Unable to enter the boss room.");
                return;
            }

            // Already waiting inside the boss room's safe entrance: skip ascent & reload!
            if (summon.StartedInRoom && UnitySceneManager.GetActiveScene().name == summon.Scene)
            {
                summon.Phase = Phase.Loading;
                summon.Deadline = Time.realtimeSinceStartup + ReadyTimeoutSeconds;
                CheckLocalReady(summon);
                return;
            }

            summon.Phase = Phase.Ascending;
            summon.FinishAt = Time.realtimeSinceStartup + 1.05f;
            summon.Deadline = summon.FinishAt + ReadyTimeoutSeconds;
            HoldForSummon();
            HybridCoopManager.Instance?.Effects?.Ascend(HeroController.instance.gameObject);
        }

        private void Travel(Summon summon)
        {
            ReleaseReadinessPause();
            if (!CanTransition() || !CanJoinFromCurrentRoom(summon.Scene))
            {
                SendEvent(BossInstanceEvent.Cancel, summon.Id);
                CancelPendingRequest("Departure interrupted.");
                return;
            }

            summon.Phase = Phase.Loading;
            summon.Deadline = Time.realtimeSinceStartup + ReadyTimeoutSeconds;
            if (UnitySceneManager.GetActiveScene().name == summon.Scene)
                return;
            GameManager.instance.BeginSceneTransition(new GameManager.SceneLoadInfo
            {
                SceneName = summon.Scene,
                EntryGateName = summon.Gate,
                PreventCameraFadeOut = false,
                WaitForSceneTransitionCameraFade = true
            });
        }

        private void CheckLocalReady(Summon summon)
        {
            var activeScene = UnitySceneManager.GetActiveScene();
            if (activeScene.name != summon.Scene || !CanTransition())
                return;

            // If an ordinary boss is already defeated upon arrival, cancel cleanly instead of holding an empty room.
            if (IsOrdinaryBossDestination(summon.Scene) && !BossArenaDetector.HasUnbeatenRegularBoss(activeScene))
            {
                SendEvent(BossInstanceEvent.Cancel, summon.Id, CancelReasonAlreadyDefeated);
                CancelPendingRequest("Boss is already defeated.");
                ShowStatusWhisper(Hkmp.Ui.CoopText.Pick("You already defeated this boss.",
                    "이미 쓰러뜨린 보스라 소환이 끝났습니다."));
                return;
            }

            // HKMP gives simulation ownership to the first player whose scene is registered on the server.
            // If the guest already started inside the boss room, they hold scene authority—do not deadlock waiting for host authority.
            if (_transport.IsHost && !summon.PartnerStartedInRoom && _transport is EasyHKMPTransportAdapter adapter &&
                adapter.SharesHkmpEnemies && !adapter.ClientManager.IsSceneHost)
                return;

            summon.Phase = Phase.Ready;
            summon.Deadline = Time.realtimeSinceStartup + ReadyTimeoutSeconds;
            HoldForSummon();
            HybridCoopManager.Instance?.Effects?.SummonRing(HeroController.instance.gameObject);
            SendEvent(BossInstanceEvent.SceneReadyAck, summon.Id);
        }

        private void HoldForSummon()
        {
            if (Time.timeScale > ReadyTimeScale)
            {
                _previousTimeScale = Time.timeScale;
                Time.timeScale = ReadyTimeScale;
            }
        }

        private void BeginFight(Summon summon)
        {
            _fightStartedAt = Time.realtimeSinceStartup;
            summon.Phase = Phase.Descending;
            summon.FinishAt = Time.realtimeSinceStartup + 0.92f;
            summon.Deadline = summon.FinishAt + ReadyTimeoutSeconds;
            if (!summon.StartedInRoom)
                HybridCoopManager.Instance?.Effects?.BossArrival(HeroController.instance.gameObject, false);
            ShowPartnerArrival(summon);
        }

        private void ShowPartnerArrival(Summon summon)
        {
            if (_transport is not EasyHKMPTransportAdapter adapter)
                return;
            var partner = adapter.ClientManager.GetPlayer(_transport.PartnerPlayerId);
            if (partner?.IsInLocalScene != true || !partner.PlayerObject)
                return;
            summon.PartnerArrivalShown = true;
            // If we were already standing at the entrance, play the full arrival pillar on the partner.
            HybridCoopManager.Instance?.Effects?.BossArrival(partner.PlayerObject, !summon.StartedInRoom);
        }

        private void OnBossFsmUpdate(On.HutongGames.PlayMaker.Fsm.orig_Update orig, Fsm fsm)
        {
            var summon = _summon;
            if (summon != null && (summon.Phase is Phase.Loading or Phase.Ready or Phase.Descending ||
                (summon.Phase == Phase.WaitForHost && summon.StartedInRoom)))
            {
                var owner = fsm.GameObject;
                if (owner && (owner.scene.name == summon.Scene ||
                    owner.scene.name.StartsWith(summon.Scene + "_", StringComparison.Ordinal)) && BossHealth.IsBossObject(owner))
                    return;
            }
            orig(fsm);
        }

        private void ReleaseReadinessPause()
        {
            if (_previousTimeScale.HasValue && Mathf.Abs(Time.timeScale - ReadyTimeScale) < 0.00001f)
                Time.timeScale = _previousTimeScale.Value;
            _previousTimeScale = null;
        }

        internal bool PreparePartyWipe()
        {
            string scene = UnitySceneManager.GetActiveScene().name;
            var summon = _summon;
            bool activeFight = HasActiveEncounter;
            CancelPendingRequest("Party wipe.");
            if (BossArenaDetector.IsDreamEncounter(scene) || BossArenaDetector.IsColosseumScene(scene))
                return false; // The game's arena/dream death flow already exits these scenes without spawning a Shade.
            if (!activeFight || PlayerData.instance == null)
                return false;

            Bench bench = summon.RequesterBench;
            if (string.IsNullOrEmpty(bench.Scene) || string.IsNullOrEmpty(bench.Marker) ||
                !Application.CanStreamedLevelBeLoaded(bench.Scene))
                return false;

            _originalBench = Bench.Capture(PlayerData.instance);
            _wipeScene = scene;
            bench.Apply(PlayerData.instance);
            return false;
        }

        private void RestoreBench()
        {
            if (_originalBench != null && PlayerData.instance != null)
                _originalBench.Apply(PlayerData.instance);
            _originalBench = null;
            _wipeScene = null;
        }

        internal void PreserveIndividualBench(Infra.PlayerIndividualSaveData save)
        {
            if (_originalBench == null)
                return;
            save.RespawnScene = _originalBench.Scene;
            save.RespawnMarker = _originalBench.Marker;
            save.RespawnType = _originalBench.Type;
            save.RespawnFacingRight = _originalBench.FacingRight;
        }

        internal void WithPersonalBenchForSave(Action write)
        {
            var player = PlayerData.instance;
            if (_originalBench == null || player == null)
            {
                write();
                return;
            }

            var temporaryBench = Bench.Capture(player);
            _originalBench.Apply(player);
            try { write(); }
            finally { temporaryBench.Apply(player); }
        }

        private void OnSceneChanged(Scene previous, Scene next)
        {
            HideEntranceSign();
            var summon = _summon;
            if (summon == null)
                return;
            if (summon.Phase == Phase.OutgoingOffer)
            {
                SendEvent(BossInstanceEvent.Cancel, summon.Id);
                CancelPendingRequest("Left room while summon offer was pending.");
            }
            else if (summon.Phase == Phase.WaitForHost && next.name == summon.Scene)
            {
                CheckGuestArrival(summon, next.name);
            }
            else if ((summon.Phase == Phase.Fighting || (summon.Phase == Phase.WaitForHost && summon.StartedInRoom))
                     && next.name != summon.Scene)
            {
                SendEvent(BossInstanceEvent.Cancel, summon.Id);
                CancelPendingRequest("Left the boss room.");
            }
            else if (summon.Phase == Phase.Ascending || (summon.Phase is Phase.Ready or Phase.Descending && next.name != summon.Scene))
            {
                SendEvent(BossInstanceEvent.Cancel, summon.Id);
                CancelPendingRequest("Left before the boss room was ready.");
            }
        }

        private void OnBossEnded(On.BossSceneController.orig_EndBossScene orig, BossSceneController self)
        {
            orig(self);
            if (HasActiveEncounter)
                CancelPendingRequest("Boss encounter ended.");
        }

        private void SendAccept(int id, bool alreadyInRoom)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write((byte)BossInstanceEvent.SummonAccept);
                writer.Write(id);
                writer.Write(alreadyInRoom);
                _router.SendReliable(HybridPacketId.BossInstance, stream.ToArray());
            }
        }

        private void SendEvent(BossInstanceEvent type, int id, byte reason = 0)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write((byte)type);
                writer.Write(id);
                if (reason != 0) writer.Write(reason);
                _router.SendReliable(HybridPacketId.BossInstance, stream.ToArray());
            }
        }

        private void OnPartnerDisconnected(ushort _)
        {
            _cancelledRemoteRequests.Clear();
            CancelPendingRequest("Partner disconnected.");
        }

        private void OnDestroy()
        {
            HybridCoopManager.Instance?.Effects?.EndSummon();
            if (_transport != null) _transport.OnPartnerDisconnected -= OnPartnerDisconnected;
            UnitySceneManager.activeSceneChanged -= OnSceneChanged;
            On.BossSceneController.EndBossScene -= OnBossEnded;
            On.HutongGames.PlayMaker.Fsm.Update -= OnBossFsmUpdate;
            ReleaseReadinessPause();
            RestoreBench();
        }
    }
}
