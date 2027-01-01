using System;
using System.Collections.Generic;
using System.Reflection;
using EasyHKMP.HybridCoop;
using EasyHKMP.HybridCoop.BossInstance;
using EasyHKMP.HybridCoop.Core;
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
}
