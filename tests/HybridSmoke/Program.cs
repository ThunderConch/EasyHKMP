
using System;
using EasyHKMP.HybridCoop.Core;

using EasyHKMP.HybridCoop.Exploration;

var firstSeat = new BenchVisit { Scene = "White_Palace_01", Marker = "RestBench", X = 17, Y = 9 };
var otherSeat = new BenchVisit { Scene = firstSeat.Scene, Marker = firstSeat.Marker, X = 38, Y = 9 };
var visits = new HashSet<string> { firstSeat.Key };
var session = new BenchSession();
Check(!session.Matches(null, 0), "standing on safe ground cannot enable a warp");
session.Observe(firstSeat.Key);
uint startSit = session.Generation;
session.Observe(firstSeat.Key);
Check(visits.Contains(session.Key) && session.Matches(firstSeat.Key, startSit), "continuous rest on the visited palace bench");
session.Observe(otherSeat.Key);
Check(!visits.Contains(session.Key) && !session.Matches(firstSeat.Key, startSit), "even identically named benches in one room are distinct");
session.Observe(firstSeat.Key);
startSit = session.Generation;
session.Observe(null);
session.Observe(firstSeat.Key);
Check(!session.Matches(firstSeat.Key, startSit), "standing up and sitting back down invalidates the channel");
firstSeat.Scene = "Town";
Check(!visits.Contains(firstSeat.Key), "same marker in another scene is not a visit");

var (host, guest) = Peer.Pair();
var hostRouter = new HybridPacketRouter(host);
var guestRouter = new HybridPacketRouter(guest);
using var hostLobby = new HybridReadyLobby(host, hostRouter);
using var guestLobby = new HybridReadyLobby(guest, guestRouter);
int hostEntries = 0, guestEntries = 0;

hostLobby.Open(true);
hostLobby.SetReady(() => hostEntries++);
hostLobby.Tick(1);
hostLobby.TryStartGame();
Check(hostEntries == 0 && !hostLobby.CanStart && hostLobby.LocalReady, "a solo lobby with a selected profile stays at the menu");

guestLobby.Open(false);
host.Link(guest);
hostLobby.Tick(2);
guestLobby.Tick(2);
host.SendReliable((byte)HybridPacketId.Lobby, new byte[] { 2 });
Check(!hostLobby.CanStart && guestEntries == 0, "a connected guest must select a profile");

guest.DropOne = true;
guestLobby.SetReady(() => guestEntries++);
guestLobby.Tick(2.1f);
Check(!hostLobby.CanStart, "a lost readiness packet never starts the host");
guestLobby.Tick(3.2f);
Check(hostLobby.CanStart && guestLobby.PartnerReady, "readiness is retried and received on both sides");
guestLobby.TryStartGame();
Check(hostEntries == 0 && guestEntries == 0, "only the host can start");

guest.Unlink();
Check(!hostLobby.CanStart && !hostLobby.PartnerReady, "a departing guest clears readiness");
hostLobby.TryStartGame();
Check(hostEntries == 0, "the host cannot start after the guest leaves");
guestLobby.Reset();
guestLobby.Open(false);
host.Link(guest);
guestLobby.SetReady(() => guestEntries++);
hostLobby.Tick(4.3f);
guestLobby.Tick(4.3f);
hostLobby.TryStartGame();
host.SendReliable((byte)HybridPacketId.Lobby, new byte[] { 2 });
Check(hostEntries == 1 && guestEntries == 1 && !hostLobby.IsOpen && !guestLobby.IsOpen,
    "start releases both deferred loads, once each");

guest.Unlink();
guestLobby.Reset();
guestLobby.Open(false);
host.Link(guest);
guestLobby.SetReady(() => guestEntries++);
guestLobby.Tick(6f);
Check(hostEntries == 1 && guestEntries == 2, "a reconnecting guest can enter the active host game");
Gameplay.Run(Check);

// 4-stage Boss Aggro Evaluator deterministic unit tests
{
    var aggro = new EasyHKMP.HybridCoop.BossInstance.BossAggroEvaluator();

    // Stage 1: Minimum 2.0s lock prevents unfair mid-telegraph snapping unless target goes down
    var init = new[] {
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(1, 2.0f, false, false, false),
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(2, 6.0f, false, false, false)
    };
    Check(aggro.SelectTarget(0.0f, init) == 1, "boss aggro picks closer player initially");

    var closerP2 = new[] {
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(1, 8.0f, false, false, false),
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(2, 1.5f, false, false, false)
    };
    Check(aggro.SelectTarget(1.2f, closerP2) == 1, "stage 1: 2.0s minimum lock holds current target during windup");

    var downedP1 = new[] {
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(1, 2.0f, true, false, false),
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(2, 6.0f, false, false, false)
    };
    Check(aggro.SelectTarget(1.4f, downedP1) == 2, "stage 1: breaks 2.0s lock immediately if current target goes down");

    // Stage 2: Recent 3s burst damage pulls aggro from a passive closer player
    var aggro2 = new EasyHKMP.HybridCoop.BossInstance.BossAggroEvaluator();
    var equalStart = new[] {
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(1, 3.0f, false, false, false),
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(2, 5.5f, false, false, false)
    };
    Check(aggro2.SelectTarget(0.0f, equalStart) == 1, "stage 2: initial lock on closer player 1");
    aggro2.RecordDamage(2, 95, 2.1f); // Backstab / Abyss Shriek burst from player 2
    Check(aggro2.SelectTarget(2.3f, equalStart) == 2, "stage 2: recent 3s burst damage pulls boss aggro to player 2");

    // Stage 3: Continuous target fatigue after 6~8s rotates boss to the other alive partner
    var aggro3 = new EasyHKMP.HybridCoop.BossInstance.BossAggroEvaluator();
    var tankPair = new[] {
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(1, 3.0f, false, false, false),
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(2, 4.5f, false, false, false)
    };
    Check(aggro3.SelectTarget(0.0f, tankPair) == 1, "stage 3: initial target player 1");
    Check(aggro3.SelectTarget(4.0f, tankPair) == 1, "stage 3: still tracks player 1 before 6s fatigue");
    Check(aggro3.SelectTarget(8.0f, tankPair) == 2, "stage 3: continuous fatigue after 6-8s rotates aggro to partner");

    // Stage 4a: Heal pressure punishes distant solo heal when both are far, but close tanking ally holds aggro
    var aggro4 = new EasyHKMP.HybridCoop.BossInstance.BossAggroEvaluator();
    var bothFarHeal = new[] {
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(1, 10.0f, false, false, false),
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(2, 11.0f, false, false, true)
    };
    Check(aggro4.SelectTarget(0.0f, bothFarHeal) == 2, "stage 4: pressures distant focusing player when both are far");

    var tankProtectsHeal = new[] {
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(1, 1.5f, false, false, false),
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(2, 12.0f, false, false, true)
    };
    aggro4.RecordDamage(1, 42, 2.2f);
    Check(aggro4.SelectTarget(2.5f, tankProtectsHeal) == 1, "stage 4: nearby active tank holds aggro so distant ally can heal");

    // Stage 4b: 2s post-revive protection drops player to lowest aggro priority (both local & remote)
    var reviveProtected = new[] {
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(1, 1.0f, false, true, false),
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(2, 12.0f, false, false, false)
    };
    Check(aggro4.SelectTarget(5.0f, reviveProtected) == 2, "stage 4: post-revive 2s invulnerability deprioritizes revived player");

    // Stage 3b: Solo survival time before partner revives must NOT carry over as instant fatigue
    var aggroSolo = new EasyHKMP.HybridCoop.BossInstance.BossAggroEvaluator();
    var p1Solo = new[] {
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(1, 2.0f, false, false, false),
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(2, 2.0f, true, false, false)
    };
    Check(aggroSolo.SelectTarget(0.0f, p1Solo) == 1, "stage 3b: solo survivor holds target");
    Check(aggroSolo.SelectTarget(10.0f, p1Solo) == 1, "stage 3b: solo survivor keeps target after 10s alone");
    var p2Revived = new[] {
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(1, 2.0f, false, false, false),
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(2, 5.0f, false, false, false)
    };
    Check(aggroSolo.SelectTarget(10.5f, p2Revived) == 1, "stage 3b: fatigue resets on 1->2 revive transition");

    // Stage 3c: Late-game Pure Nail threat cap (25) cannot permanently lock out fatigue (36),
    // and after switching, fatigue recovers gradually (-8/s) instead of snapping to 0 (prevents 2s ping-pong).
    var aggroLate = new EasyHKMP.HybridCoop.BossInstance.BossAggroEvaluator();
    var latePair = new[] {
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(1, 3.0f, false, false, false),
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(2, 3.5f, false, false, false)
    };
    Check(aggroLate.SelectTarget(0.0f, latePair) == 1, "stage 3c: initial lock on p1");
    aggroLate.RecordDamage(1, 120, 8.0f); // Max threat cap (25)
    Check(aggroLate.SelectTarget(9.0f, latePair) == 2, "stage 3c: fatigue (36) rotates aggro even at max threat cap (25)");
    Check(aggroLate.GetFatiguePenalty(1) > 30f, "stage 3c: old target fatigue remains high immediately after switch");
    Check(aggroLate.SelectTarget(11.1f, latePair) == 2, "stage 3c: gradual -8/s fatigue decay prevents instant 2s ping-pong back to p1");
    Check(aggroLate.GetFatiguePenalty(1) < 25f && aggroLate.GetFatiguePenalty(1) > 10f,
        "stage 3c: old target fatigue decays smoothly at -8/s after switch");
}

static void Check(bool condition, string name) {
    if (!condition) throw new Exception(name);
    Console.WriteLine("PASS: " + name);
}
sealed class Peer(bool isHost, ushort id) : IHybridTransport {
    private Peer? _peer;
    public bool DropOne { get; set; }
    public bool IsConnected => _peer != null;
    public bool IsHost => isHost;
    public ushort LocalPlayerId => id;
    public ushort PartnerPlayerId => _peer?.LocalPlayerId ?? ushort.MaxValue;
    public string LocalSteamId => id.ToString();
    public event Action<byte, ushort, byte[]>? OnPacketReceived;
    public event Action<ushort>? OnPartnerDisconnected;
    public static (Peer, Peer) Pair() => (new Peer(true, 0), new Peer(false, 1));
    public void Link(Peer peer) { _peer = peer; peer._peer = this; }
    public void Unlink() {
        var previous = _peer!;
        _peer = null;
        previous._peer = null;
        previous.OnPartnerDisconnected?.Invoke(id);
    }
    public void SendReliable(byte type, byte[] payload) {
        if (DropOne) { DropOne = false; return; }
        _peer?.OnPacketReceived?.Invoke(type, id, (byte[])payload.Clone());
    }
    public void SendUnreliable(byte type, byte[] payload) => SendReliable(type, payload);
}
namespace Modding {
    public static class Logger {
        public static void LogError(string message) => throw new Exception(message);
    }
}
