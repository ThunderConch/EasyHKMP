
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

// Trial of Rivals Phase 1 pure-C# deterministic state machine tests
{
    // 1. 2-float leaky bucket (0.14s hold) 40% single-cast burst cap + Quick Slash unclipped drain
    var bucket = new EasyHKMP.HybridCoop.TrialOfRivals.TrialArmorBucket();
    bucket.Reset(136); // Pure Nail 21 * 6.5 (Hornet) -> 40% cap = 54.4 -> 54 max per burst
    int t1 = bucket.ApplyDamage(30, 1.00f);
    int t2 = bucket.ApplyDamage(30, 1.04f);
    int t3 = bucket.ApplyDamage(30, 1.08f);
    int t4 = bucket.ApplyDamage(30, 1.12f); // Abyss Shriek 4-hit burst within 0.14s
    Check(t1 + t2 + t3 + t4 == 54 && bucket.CurrentHp == 82,
        "boss armor leaky bucket caps a 120-dmg Abyss Shriek burst at 40% (54 dmg)");
    int later = bucket.ApplyDamage(32, 1.50f); // After 0.14s hold + drain
    Check(later == 32 && bucket.CurrentHp == 50,
        "boss armor leaky bucket drains cleanly after 0.14s hold for follow-up hits");

    // Quick Slash + Unbreakable Strength (32 dmg every 0.25s) must never be clipped
    var qsBucket = new EasyHKMP.HybridCoop.TrialOfRivals.TrialArmorBucket();
    qsBucket.Reset(136);
    int q1 = qsBucket.ApplyDamage(32, 1.00f);
    int q2 = qsBucket.ApplyDamage(32, 1.25f);
    int q3 = qsBucket.ApplyDamage(32, 1.50f);
    int q4 = qsBucket.ApplyDamage(32, 1.75f);
    Check(q1 == 32 && q2 == 32 && q3 == 32 && q4 == 32 && qsBucket.CurrentHp == 8,
        "Quick Slash + Strength (32 dmg / 0.25s) is never clipped by leaky bucket");

    // 2. Host-authoritative 4-hit Boss Soul Glass Jar with per-player cooldown & steal support
    var jar = new EasyHKMP.HybridCoop.TrialOfRivals.TrialJarState();
    jar.ScheduleNext(0f, 20f);
    Check(!jar.TrySpawn(22f, bossActive: true, 100f), "boss jar pauses while a boss is active");
    Check(jar.TrySpawn(22f, bossActive: false, 100f) && jar.HitsRemaining == 4,
        "boss jar spawns with 4 hits once timer elapses and no boss is active");
    bool broke1 = jar.TryRegisterHit(jar.JarId, 1, 23.00f, out bool acc1);
    bool brokeSpam = jar.TryRegisterHit(jar.JarId, 1, 23.10f, out bool accSpam); // Same player < 0.25s
    Check(acc1 && !broke1 && !accSpam && !brokeSpam && jar.HitsRemaining == 3,
        "boss jar enforces 0.25s hit cooldown per player against multi-hit spam");
    jar.TryRegisterHit(jar.JarId, 1, 23.30f, out _);
    jar.TryRegisterHit(jar.JarId, 1, 23.60f, out _);
    // Player 2 steals 4th hit just 0.05s after Player 1's 3rd hit -> must succeed!
    bool brokeSteal = jar.TryRegisterHit(jar.JarId, 2, 23.65f, out bool accSteal);
    Check(accSteal && brokeSteal && !jar.Active,
        "boss jar allows Player B to steal the 4th hit immediately after Player A's 3rd hit");

    // 3. 3-stock consumption and final finish detection
    var stocks = new EasyHKMP.HybridCoop.TrialOfRivals.TrialStockState();
    stocks.Reset(3);
    Check(stocks.ConsumeLocalStock() && stocks.LocalStocks == 2, "first stock loss triggers refill");
    Check(stocks.ConsumeLocalStock() && stocks.LocalStocks == 1, "second stock loss triggers refill");
    Check(!stocks.ConsumeLocalStock() && stocks.LocalStocks == 0, "final stock loss triggers match finish");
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
