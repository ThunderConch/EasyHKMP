using System;
using System.Collections.Generic;
using System.Reflection;
using EasyHKMP.HybridCoop;
using EasyHKMP.HybridCoop.BossInstance;
using EasyHKMP.HybridCoop.Core;
using EasyHKMP.HybridCoop.Infra;
using UnityEngine;
using UnityEngine.SceneManagement;

internal static class SummonRegression {
    private const string Arena = "Crossroads_10";
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

    private sealed class Peer : IDisposable {
        internal readonly EasyHKMPTransportAdapter Net;
        internal readonly GameManager Game = new();
        internal readonly BossSummonManager Boss = new();
        internal readonly BossSummonUI Ui = new();
        internal readonly HybridCoopManager Coop = new();
        private readonly HeroController _hero = new();
        internal string Room = "Town";
        internal float Scale = 1;
        internal bool Fighting, Defeated;

        internal Peer(bool host) {
            Net = new(host);
            Coop.Router = new(Net);
            Boss.Initialize(Net, Coop.Router, Ui, Coop.Downed);
        }

        internal Queue<Action> Inbox => (Queue<Action>)typeof(EasyHKMPTransportAdapter)
            .GetField("inbox", Private).GetValue(Net);
        internal string Whisper => (string)typeof(BossSummonManager).GetField("_statusWhisper", Private).GetValue(Boss);

        internal void Step(Action action = null) {
            HeroController.instance = _hero;
            GameManager.instance = Game;
            HybridCoopManager.Instance = Coop;
            SceneManager.current = new Scene { name = Room };
            BossArenaDetector.InReviveRuleScene = Fighting;
            BossArenaDetector.BossDefeatedHere = Defeated;
            Time.timeScale = Scale;
            Time.frameCount++;
            Net.Read();
            action?.Invoke();
            typeof(BossSummonManager).GetMethod("Update", Private).Invoke(Boss, null);
            Scale = Time.timeScale;
        }

        internal void WalkAway() => _hero.transform.position = new Vector3(7f, 0, 0);

        internal void Offer(Peer receiver) {
            Net.other = receiver.Net;
            receiver.Net.other = Net;
            Step(() => Boss.SendBossSummonRequest(Arena, "left1"));
            receiver.Step();
        }

        public void Dispose() {
            typeof(BossSummonManager).GetMethod("OnDestroy", Private).Invoke(Boss, null);
        }
    }

    public static void Run(Action<bool, string> check) {
        var saved = (HeroController.instance, GameManager.instance, HybridCoopManager.Instance,
            PlayerData.instance, SceneManager.current, Time.timeScale, Time.realtimeSinceStartup, Input.key);
        CoopInput.ResetForTests();
        PlayerData.instance = new();
        Input.key = KeyCode.None;
        try {
            CheckLateSummons(check);
            CheckVoteOrdering(check);
            foreach (bool cancel in new[] { false, true }) {
                using var host = new Peer(true);
                using var guest = new Peer(false);
                guest.Offer(host);
                host.Step(host.Ui.accept);
                Action lateAccept = guest.Inbox.Dequeue();
                Time.realtimeSinceStartup += 1.1f;
                host.Step();
                host.Room = Arena;
                host.Step();
                guest.Step();
                check(guest.Boss.HasOutgoingOffer && guest.Game.pending == null && guest.Coop.ascents == 0,
                    "M2-14: an early ready packet alone cannot move the requester");
                if (cancel) {
                    Input.key = KeyCode.N;
                    guest.Step();
                    Input.key = KeyCode.None;
                }
                guest.Inbox.Enqueue(lateAccept);
                guest.Step();
                if (cancel) {
                    host.Step();
                    check(!guest.Boss.HasPendingSummon && !host.Boss.HasPendingSummon &&
                          guest.Coop.ascents == 0 && host.Scale == 1,
                        "M2-14: late acceptance cannot revive a cancelled early-ready summon");
                    continue;
                }
                Time.realtimeSinceStartup += 1.1f;
                guest.Step();
                check(guest.Game.pending?.SceneName == Arena, "M2-14: accepted guest uses the buffered host ready");
                guest.Room = Arena;
                guest.Step(); host.Step(); guest.Step();
                Time.realtimeSinceStartup += 1f;
                host.Step(); guest.Step();
                check(guest.Boss.HasActiveEncounter && guest.Scale == 1, "M2-14: guest starts and unpauses");
                host.Step();
                check(host.Boss.HasActiveEncounter && host.Scale == 1, "M2-14: host starts and unpauses");
            }

            foreach (bool sameRoom in new[] { false, true }) {
                using var host = new Peer(true);
                using var guest = new Peer(false);
                host.Offer(guest);
                guest.Room = sameRoom ? Arena : "Fungus1_04";
                guest.Fighting = true;
                guest.Step(guest.Ui.accept);
                host.Step();
                check(host.Boss.HasPendingSummon == sameRoom && guest.Boss.HasPendingSummon == sameRoom &&
                      host.Coop.ascents == (sameRoom ? 1 : 0),
                    $"M2-15: accepting during another encounter is blocked, same room allowed (same={sameRoom})");
            }

            {
                using var host = new Peer(true);
                using var guest = new Peer(false);
                guest.Offer(host);
                host.Step(host.Ui.accept);
                host.Fighting = true;
                Time.realtimeSinceStartup += 1.1f;
                host.Step(); guest.Step();
                check(!guest.Boss.HasPendingSummon && !host.Boss.HasPendingSummon &&
                      host.Game.pending == null && host.Scale == 1,
                    "M2-15: encounter beginning during ascent cancels departure and restores time");
            }

            foreach (bool hostWon in new[] { false, true }) {
                using var host = new Peer(true);
                using var guest = new Peer(false);
                host.Offer(guest);
                guest.Step(guest.Ui.accept);
                host.Step();
                Time.realtimeSinceStartup += 1.1f;
                host.Step();
                host.Room = Arena;
                host.Defeated = hostWon;
                host.Step(); guest.Step();
                if (!hostWon) {
                    Time.realtimeSinceStartup += 1.1f;
                    guest.Step();
                    guest.Room = Arena;
                    guest.Defeated = true;
                    guest.Step(); host.Step();
                }
                check(!host.Boss.HasPendingSummon && !guest.Boss.HasPendingSummon &&
                      !string.IsNullOrEmpty(host.Whisper) && !string.IsNullOrEmpty(guest.Whisper) &&
                      host.Whisper != guest.Whisper && host.Scale == 1 && guest.Scale == 1,
                    $"M2-16: both players see who already defeated the boss (host={hostWon})");
            }
        } finally {
            (HeroController.instance, GameManager.instance, HybridCoopManager.Instance, PlayerData.instance,
                SceneManager.current, Time.timeScale, Time.realtimeSinceStartup, Input.key) = saved;
            BossArenaDetector.InReviveRuleScene = BossArenaDetector.BossDefeatedHere = false;
        }
    }

    private static void CheckLateSummons(Action<bool, string> check) {
        foreach (string cause in new[] { "timeout", "distance", "cancel" }) {
            using var host = new Peer(true);
            using var guest = new Peer(false);
            host.Offer(guest);
            guest.Step(guest.Ui.accept);
            // Read the acceptance before the requesting player's Update can see the changed state.
            if (cause == "timeout") Time.realtimeSinceStartup += 15f;
            if (cause == "distance") host.WalkAway();
            if (cause == "cancel") Input.key = KeyCode.N;
            host.Step();
            Input.key = KeyCode.None;
            guest.Step();
            check(!host.Boss.HasPendingSummon && !guest.Boss.HasPendingSummon &&
                  host.Coop.ascents == 0 && host.Scale == 1 && guest.Scale == 1,
                $"M2-18: {cause} wins against acceptance arriving before Update");
        }
        {
            using var host = new Peer(true);
            using var guest = new Peer(false);
            guest.Offer(host);
            Time.realtimeSinceStartup += 15f;
            host.Step(host.Ui.accept);
            guest.Step();
            check(!host.Boss.HasPendingSummon && host.Coop.ascents == 0 && !guest.Boss.HasPendingSummon,
                "M2-18: UI accept before Update cannot restart an expired offer");
        }
        {
            using var host = new Peer(true);
            using var guest = new Peer(false);
            host.Offer(guest);
            guest.Step(guest.Ui.accept);
            host.Step();
            Time.realtimeSinceStartup += 1.1f;
            host.Step();
            host.Room = Arena;
            host.Step();
            guest.Step();
            Time.realtimeSinceStartup += 1.1f;
            guest.Step();
            guest.Room = Arena;
            guest.Step();
            check(host.Scale < .001f && guest.Scale < .001f && host.Inbox.Count == 1,
                "M2-18: both peers wait with the guest ready message delayed");
            Time.realtimeSinceStartup += 9f;
            host.Step();
            guest.Step();
            check(!host.Boss.HasPendingSummon && !guest.Boss.HasPendingSummon && host.Scale == 1 && guest.Scale == 1,
                "M2-18: expired ready ACK releases both pauses instead of starting the fight");
        }
    }

    private static void CheckVoteOrdering(Action<bool, string> check) {
        using var host = new Peer(true);
        using var guest = new Peer(false);
        host.Net.other = guest.Net;
        guest.Net.other = host.Net;
        var local = new NpcVoteManager();
        var remote = new NpcVoteManager();
        var ui = new NpcVoteToastUI();
        var hostData = new PlayerData();
        var guestData = new PlayerData();
        const string branch = nameof(PlayerData.nailsmithKilled);
        const string other = nameof(PlayerData.nailsmithSpared);
        void Host(Action act = null) { PlayerData.instance = hostData; host.Step(act); }
        void Guest(Action act = null) { PlayerData.instance = guestData; guest.Step(act); }
        void Call(NpcVoteManager target, string method, params object[] args) =>
            typeof(NpcVoteManager).GetMethod(method, Private).Invoke(target, args);
        local.Initialize(host.Net, host.Coop.Router, new NpcVoteToastUI(), host.Coop.Config);
        remote.Initialize(guest.Net, guest.Coop.Router, ui, guest.Coop.Config);
        try {
            int commits = 0, cancels = 0;
            void Ask() => local.RequestBranchAgreement(branch, branch, () => commits++, () => cancels++);
            Host(Ask);
            Guest(() => ui.accept());
            Time.realtimeSinceStartup += 30f;
            Host();
            Guest();
            check(commits == 0 && cancels == 1 && !remote.HasActiveVote && !local.HasActiveVote,
                "M2-19: Accept at the 30-second boundary cannot execute an irreversible choice before Update");

            Host(Ask);
            Guest();
            Time.realtimeSinceStartup += 30f;
            Guest(() => ui.accept());
            Host();
            check(commits == 0 && cancels == 2 && !remote.HasActiveVote,
                "M2-19: the recipient also refuses a click at the exact timeout");

            Host(Ask);
            Guest(() => ui.accept());
            host.Inbox.Enqueue(host.Inbox.Peek());
            Host();
            check(commits == 1 && guest.Inbox.Count == 0,
                "M2-20: duplicated acceptance cannot revoke the permit while the choice is running");

            Host(() => Call(local, "OnFlagWritten", branch, true));
            guest.Game.IsInSceneTransition = true;
            Guest();
            check(!guestData.nailsmithKilled, "M2-21: Commit waits for a stable scene, just like SyncDecision");
            bool rejected = false;
            Guest(() => remote.RequestBranchAgreement(other, other, null, () => rejected = true));
            check(rejected && !remote.HasActiveVote,
                "M2-21: the pending decision blocks the conflicting choice while loading");
            guest.Game.IsInSceneTransition = false;
            Guest(() => Call(remote, "Update"));
            check(guestData.nailsmithKilled && !guestData.nailsmithSpared && remote.Decisions.Count == 1,
                "M2-21: the delayed Commit is applied after loading and only on the recipient");
        } finally {
            Call(local, "OnDestroy");
            Call(remote, "OnDestroy");
        }
    }
}
