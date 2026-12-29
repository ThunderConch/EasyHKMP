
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
