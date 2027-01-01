using CoopText = Hkmp.Ui.CoopText;
using System;
using System.Collections.Generic;
using System.IO;
using EasyHKMP.HybridCoop.Core;
using HutongGames.PlayMaker;
using Modding;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace EasyHKMP.HybridCoop.Infra
{
    /// <summary>Identifies the message exchanged for a shared NPC story choice.</summary>
    public enum NpcVoteEvent : byte
    {
        /// <summary>Requests the partner's consent to a particular branch.</summary>
        Propose,
        /// <summary>Grants permission for the proposer to proceed with the requested choice.</summary>
        Accept,
        /// <summary>Refuses the proposed choice before it takes effect.</summary>
        Decline,
        /// <summary>Withdraws a pending vote or the permission previously granted for it.</summary>
        Cancel,
        /// <summary>Reports that the proposer has set the approved story flag.</summary>
        Commit,
        /// <summary>Replays a previously committed choice when synchronizing progress.</summary>
        SyncDecision
    }

    /// <summary>Gates irreversible story choices on partner consent and synchronizes committed flags.</summary>
    public class NpcVoteManager : MonoBehaviour
    {
        private const float VoteTimeoutSeconds = 30f;
        private const string NailsmithKill = nameof(PlayerData.nailsmithKilled);
        private const string NailsmithSpare = nameof(PlayerData.nailsmithSpared);
        private const string GrimmBanish = nameof(PlayerData.destroyedNightmareLantern);
        private const string GrimmRitual = nameof(PlayerData.defeatedNightmareGrimm);
        private const string ZoteDeepnest = nameof(PlayerData.zoteRescuedDeepnest);

        private static readonly Dictionary<string, string> Choices = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [NailsmithKill] = CoopText.Pick("Grant the Nailsmith's request.", "대못 제작자의 요청을 들어줍니다."),
            [NailsmithSpare] = CoopText.Pick("Spare the Nailsmith.", "대못 제작자를 살려줍니다."),
            [GrimmBanish] = CoopText.Pick("Banish the Grimm Troupe.", "그림 극단을 추방합니다."),
            [GrimmRitual] = CoopText.Pick("Continue the Grimm Troupe ritual.", "그림 극단의 의식을 계속합니다."),
            [ZoteDeepnest] = CoopText.Pick("Rescue Zote in Deepnest.", "깊은둥지에서 조트를 구합니다.")
        };

        private sealed class Vote
        {
            public int Number;
            public string Branch;
            public Action Commit;
            public Action Cancel;
            public float Deadline;
        }

        private IHybridTransport _transport;
        private HybridPacketRouter _router;
        private NpcVoteToastUI _ui;
        private Vote _outgoing;
        private Vote _incoming;
        private int _nextVote;
        private readonly Dictionary<string, int> _localPermits = new Dictionary<string, int>();
        private readonly Dictionary<string, int> _remotePermits = new Dictionary<string, int>();
        private readonly HashSet<string> _decisions = new HashSet<string>();
        private readonly HashSet<int> _closedRemoteVotes = new HashSet<int>();

        internal IReadOnlyCollection<string> Decisions => _decisions;
        internal bool HasActiveVote => _outgoing != null || _incoming != null;

        /// <summary>Registers the vote receiver and hooks story events, flag writes and scene changes.</summary>
        public void Initialize(IHybridTransport transport, HybridPacketRouter router,
            NpcVoteToastUI ui, HostConfigSettings config)
        {
            _transport = transport;
            _router = router;
            _ui = ui;
            _router.RegisterHandler(HybridPacketId.NpcVote, HandleVotePacket);
            On.HutongGames.PlayMaker.Fsm.ProcessEvent += OnFsmEvent;
            ModHooks.SetPlayerBoolHook += OnFlagWritten;
            UnitySceneManager.activeSceneChanged += OnSceneChanged;
        }

        private void Update()
        {
            if (_pendingSyncedDecisions.Count > 0 && CanApplyDecisions)
                FlushPendingDecisions();

            if (_outgoing != null && Time.realtimeSinceStartup >= _outgoing.Deadline)
            {
                Send(NpcVoteEvent.Cancel, _outgoing);
                ClearOutgoing(false);
            }
            if (_incoming != null && Time.realtimeSinceStartup >= _incoming.Deadline)
            {
                Answer(_incoming, false);
                _ui?.Hide();
            }
        }

        private static string IdentifyBranch(Fsm fsm, string eventName)
        {
            if (fsm.OwnerName == "Nailsmith Cliff NPC" && fsm.Name == "Kill" && fsm.ActiveStateName == "Idle" &&
                (eventName == "NAIL KILL" || eventName == "SPELL KILL"))
                return NailsmithKill;
            if (fsm.OwnerName == "Set Nailsmith Spared" && fsm.Name == "Set" && fsm.ActiveStateName == "Check" &&
                eventName == "SET")
                return NailsmithSpare;
            if (fsm.OwnerName == "grimm_brazier" && fsm.Name == "grimm_brazier" && eventName == "HIT" &&
                (fsm.ActiveStateName == "Idle C" || fsm.ActiveStateName == "Level 2"))
                return GrimmBanish;
            if (fsm.OwnerName == "Dream Enter Grimm" && fsm.Name == "Control" && fsm.ActiveStateName == "Idle" &&
                eventName == "DREAM HIT")
                return GrimmRitual;
            if (fsm.OwnerName == "Zote Deepnest" && fsm.Name == "Cut Down" && fsm.ActiveStateName == "Idle" &&
                eventName == "CUT")
                return ZoteDeepnest;
            return null;
        }

        private bool _bypassFsmHook;
        private readonly HashSet<string> _pendingSyncedDecisions = new(StringComparer.Ordinal);

        private bool CanApplyDecisions =>
            !EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession &&
            HybridCoopManager.Instance?.TrialOfRivals?.IsLoadoutActive != true &&
            (_transport is not EasyHKMPTransportAdapter ||
                (HybridCoopManager.Instance?.SaveManager?.HasLoadedSlot == true &&
                 PlayerData.instance != null &&
                 GameManager.UnsafeInstance && GameManager.instance.gameState == GlobalEnums.GameState.PLAYING &&
                 !GameManager.instance.IsInSceneTransition));

        private void OnFsmEvent(On.HutongGames.PlayMaker.Fsm.orig_ProcessEvent orig, Fsm fsm,
            FsmEvent fsmEvent, FsmEventData eventData)
        {
            if (_bypassFsmHook || EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession)
            {
                orig(fsm, fsmEvent, eventData);
                return;
            }
            string branch = _transport.IsConnected && fsmEvent != null ? IdentifyBranch(fsm, fsmEvent.Name) : null;
            if (branch == null || _decisions.Contains(branch) || _localPermits.ContainsKey(branch))
            {
                orig(fsm, fsmEvent, eventData);
                return;
            }

            if (ConflictsWithDecision(branch) || _remotePermits.ContainsKey(branch))
                return;

            string state = fsm.ActiveStateName;
            var owner = fsm.FsmComponent;
            RequestBranchAgreement(branch, Choices[branch], () =>
            {
                if (owner && owner.isActiveAndEnabled && fsm.ActiveStateName == state)
                {
                    // Bypass our own hook once so DREAM HIT / kill / spare events pass straight through
                    // while keeping _localPermits[GrimmRitual] intact until NKG is defeated or the fight is exited.
                    _bypassFsmHook = true;
                    try { fsm.ProcessEvent(fsmEvent); }
                    finally { _bypassFsmHook = false; }
                }
                else if (_localPermits.TryGetValue(branch, out int vote))
                {
                    _localPermits.Remove(branch);
                    Send(NpcVoteEvent.Cancel, new Vote { Number = vote, Branch = branch });
                }
            }, null);
        }

        private bool OnFlagWritten(string key, bool value)
        {
            if (value && _localPermits.TryGetValue(key, out int vote))
            {
                _localPermits.Remove(key);
                _decisions.Add(key);
                Send(NpcVoteEvent.Commit, new Vote { Number = vote, Branch = key });
            }
            return value;
        }

        /// <summary>Commits immediately offline, otherwise requests consent or cancels a conflicting choice.</summary>
        public void RequestBranchAgreement(string branchId, string displayText, Action onCommit, Action onCancel)
        {
            if (!_transport.IsConnected)
            {
                onCommit?.Invoke();
                return;
            }

            if (_outgoing != null || _incoming != null || !Choices.ContainsKey(branchId) ||
                !CanPropose(branchId))
            {
                onCancel?.Invoke();
                return;
            }

            // Cancel any pending Carry invite/whisper before opening an irreversible NPC branch vote (5-11).
            HybridCoopManager.Instance?.Carry?.CancelPendingOfferForExclusivePrompt();

            _outgoing = new Vote
            {
                Number = ++_nextVote,
                Branch = branchId,
                Commit = onCommit,
                Cancel = onCancel,
                Deadline = Time.realtimeSinceStartup + VoteTimeoutSeconds
            };
            Send(NpcVoteEvent.Propose, _outgoing);
        }

        /// <summary>Dismisses both sides' pending choices and clears outstanding permissions locally.</summary>
        public void CancelPendingVote(string reason)
        {
            ClearOutgoing(false);
            _incoming = null;
            _localPermits.Clear();
            _remotePermits.Clear();
            _pendingSyncedDecisions.Clear();
            _closedRemoteVotes.Clear();
            _ui?.Hide();
        }

        private void ClearOutgoing(bool accepted)
        {
            var vote = _outgoing;
            _outgoing = null;
            if (vote == null)
                return;

            if (accepted)
            {
                _localPermits[vote.Branch] = vote.Number;
                _ui?.ShowOutcome(CoopText.Pick("Partner agreed.", "동료가 동의했습니다."));
                vote.Commit?.Invoke();
            }
            else
            {
                _ui?.ShowOutcome(CoopText.Pick("Partner declined.", "동료가 거절했습니다."));
                vote.Cancel?.Invoke();
            }
        }

        private bool CanPropose(string branch)
        {
            string other = Alternative(branch);
            return !_localPermits.ContainsKey(branch) && !_remotePermits.ContainsKey(branch) &&
                !_decisions.Contains(branch) && !_pendingSyncedDecisions.Contains(branch) &&
                (other == null || !_pendingSyncedDecisions.Contains(other)) && !ConflictsWithDecision(branch);
        }

        private static string Alternative(string branch) => branch switch
        {
            NailsmithKill => NailsmithSpare,
            NailsmithSpare => NailsmithKill,
            GrimmBanish => GrimmRitual,
            GrimmRitual => GrimmBanish,
            _ => null
        };

        private bool ConflictsWithDecision(string branch)
        {
            string other = Alternative(branch);
            return other != null && (_decisions.Contains(other) || _localPermits.ContainsKey(other) ||
                _remotePermits.ContainsKey(other));
        }

        private void HandleVotePacket(ushort senderId, byte[] payload)
        {
            if (EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession)
                return;
            if (!_transport.IsConnected || senderId != _transport.PartnerPlayerId)
                return;
            using (var stream = new MemoryStream(payload))
            using (var reader = new BinaryReader(stream))
            {
                var type = (NpcVoteEvent)reader.ReadByte();
                var vote = new Vote { Number = reader.ReadInt32(), Branch = reader.ReadString() };
                if (!Choices.ContainsKey(vote.Branch))
                    return;

                switch (type)
                {
                    case NpcVoteEvent.Propose:
                        ReceiveProposal(vote);
                        break;
                    case NpcVoteEvent.Accept:
                        if (Matches(_outgoing, vote))
                        {
                            bool valid = Time.realtimeSinceStartup < _outgoing.Deadline && CanPropose(vote.Branch);
                            if (!valid) Send(NpcVoteEvent.Cancel, vote);
                            ClearOutgoing(valid);
                        }
                        else if (_localPermits.TryGetValue(vote.Branch, out int active) && active == vote.Number)
                        {
                            // Duplicate acceptance must not revoke the other peer's permit during a long ritual.
                        }
                        else
                            Send(_decisions.Contains(vote.Branch) ? NpcVoteEvent.Commit : NpcVoteEvent.Cancel, vote);
                        break;
                    case NpcVoteEvent.Decline when Matches(_outgoing, vote):
                        ClearOutgoing(false);
                        break;
                    case NpcVoteEvent.Cancel:
                        _closedRemoteVotes.Add(vote.Number);
                        if (Matches(_incoming, vote))
                        {
                            _incoming = null;
                            _ui?.Hide();
                        }
                        if (_remotePermits.TryGetValue(vote.Branch, out int cancelled) && cancelled == vote.Number)
                            _remotePermits.Remove(vote.Branch);
                        break;
                    case NpcVoteEvent.Commit:
                        _closedRemoteVotes.Add(vote.Number);
                        if (_remotePermits.TryGetValue(vote.Branch, out int accepted) && accepted == vote.Number)
                        {
                            _remotePermits.Remove(vote.Branch);
                            ReceiveDecision(vote.Branch);
                        }
                        break;
                    case NpcVoteEvent.SyncDecision:
                        ReceiveDecision(vote.Branch);
                        break;
                }
            }
        }

        private void ReceiveDecision(string branch)
        {
            if (ConflictsWithDecision(branch)) return;
            if (CanApplyDecisions)
                ApplyDecision(branch);
            else if (!_pendingSyncedDecisions.Contains(branch))
                _pendingSyncedDecisions.Add(branch);
        }

        private void ReceiveProposal(Vote vote)
        {
            // Ignore late out-of-order Propose whose Cancel/Commit already arrived (M2-09).
            if (_closedRemoteVotes.Contains(vote.Number) || Matches(_incoming, vote) ||
                (_remotePermits.TryGetValue(vote.Branch, out int active) && active == vote.Number))
                return;

            if (_incoming != null || !CanPropose(vote.Branch) ||
                (_outgoing != null && _transport.IsHost))
            {
                Send(NpcVoteEvent.Decline, vote);
                return;
            }

            if (_outgoing != null)
            {
                Send(NpcVoteEvent.Cancel, _outgoing);
                ClearOutgoing(false);
            }
            // Cancel any active Carry offer/whisper on receiver before presenting an irreversible vote (5-11).
            HybridCoopManager.Instance?.Carry?.CancelPendingOfferForExclusivePrompt();
            vote.Deadline = Time.realtimeSinceStartup + VoteTimeoutSeconds;
            _incoming = vote;
            _ui?.ShowVote(Choices[vote.Branch], VoteTimeoutSeconds,
                () => Answer(vote, true), () => Answer(vote, false));
        }

        private void Answer(Vote vote, bool yes)
        {
            if (_incoming != vote)
                return;
            _incoming = null;
            yes = yes && Time.realtimeSinceStartup < vote.Deadline && CanPropose(vote.Branch);
            if (yes)
                _remotePermits[vote.Branch] = vote.Number;
            else
                _closedRemoteVotes.Add(vote.Number);
            Send(yes ? NpcVoteEvent.Accept : NpcVoteEvent.Decline, vote);
        }

        private static bool Matches(Vote current, Vote reply) =>
            current != null && current.Number == reply.Number && current.Branch == reply.Branch;

        private void Send(NpcVoteEvent type, Vote vote)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write((byte)type);
                writer.Write(vote.Number);
                writer.Write(vote.Branch);
                _router.SendReliable(HybridPacketId.NpcVote, stream.ToArray());
            }
        }

        internal void BroadcastDecisions()
        {
            if (!_transport.IsConnected || EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession)
                return;
            foreach (string branch in _decisions)
            {
                if (Choices.ContainsKey(branch))
                    Send(NpcVoteEvent.SyncDecision, new Vote { Number = 0, Branch = branch });
            }
        }

        internal void FlushPendingDecisions()
        {
            if (_pendingSyncedDecisions.Count == 0 || !CanApplyDecisions)
                return;
            var batch = new List<string>(_pendingSyncedDecisions);
            _pendingSyncedDecisions.Clear();
            foreach (string branch in batch)
            {
                if (Choices.ContainsKey(branch) && !ConflictsWithDecision(branch))
                    ApplyDecision(branch);
            }
        }

        internal void RestoreDecisions(IEnumerable<string> branches, bool keepPending = false)
        {
            _decisions.Clear();
            if (!keepPending) _pendingSyncedDecisions.Clear();
            if (branches != null)
            {
                foreach (string branch in branches)
                {
                    if (Choices.ContainsKey(branch) && !ConflictsWithDecision(branch))
                        ApplyDecision(branch);
                }
            }
            if (keepPending) FlushPendingDecisions();
        }

        private void ApplyDecision(string branch)
        {
            _decisions.Add(branch);
            var player = PlayerData.instance;
            if (player == null)
                return;

            player.SetBoolInternal(branch, true);
            if (branch == GrimmBanish)
            {
                player.nymmInTown = true;
                player.troupeInTown = false;
                player.divineInTown = false;
                // Only remove Grimmchild (levels 1-4); preserve Carefree Melody (grimmChildLevel == 5) earned from Nymm!
                if (GrimmBanishPolicy.ShouldRemoveGrimmchild(player.grimmChildLevel))
                {
                    player.gotCharm_40 = false;
                    HybridCoopManager.Instance?.ItemSync?.SharedBoolFlags.Remove("gotCharm_40");
                    if (player.equippedCharm_40)
                    {
                        player.SetBoolInternal("equippedCharm_40", false);
                        player.equippedCharms?.Remove(40);
                        player.CalculateNotchesUsed();
                        HeroController.SilentInstance?.CharmUpdate();
                    }
                }
            }
            else if (branch == GrimmRitual)
            {
                player.troupeInTown = false;
                player.grimmChildLevel = Math.Max(player.grimmChildLevel, 4);
            }
        }

        private void OnSceneChanged(Scene previous, Scene next)
        {
            if (_outgoing != null)
            {
                Send(NpcVoteEvent.Cancel, _outgoing);
                ClearOutgoing(false);
            }
            // Cancel GrimmRitual permit on BOTH sides if the ritual fight is abandoned/lost without victory.
            if (_localPermits.TryGetValue(GrimmRitual, out int grimmVote) &&
                next.name != "Grimm_Nightmare" && next.name != "Grimm_Main_Tent")
            {
                _localPermits.Remove(GrimmRitual);
                Send(NpcVoteEvent.Cancel, new Vote { Number = grimmVote, Branch = GrimmRitual });
            }
            else if (_localPermits.TryGetValue(GrimmRitual, out int returningVote) &&
                     previous.name == "Grimm_Nightmare" && next.name == "Grimm_Main_Tent" &&
                     !_decisions.Contains(GrimmRitual))
            {
                _localPermits.Remove(GrimmRitual);
                Send(NpcVoteEvent.Cancel, new Vote { Number = returningVote, Branch = GrimmRitual });
            }
        }

        private void OnDestroy()
        {
            On.HutongGames.PlayMaker.Fsm.ProcessEvent -= OnFsmEvent;
            ModHooks.SetPlayerBoolHook -= OnFlagWritten;
            UnitySceneManager.activeSceneChanged -= OnSceneChanged;
        }
    }
}
