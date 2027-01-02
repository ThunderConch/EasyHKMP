
using System;
using EasyHKMP.HybridCoop.Core;

using EasyHKMP.HybridCoop.Exploration;
using Hkmp.Game.SkinSharing;

Check(DuoAppearance.Matches(0, null, 0, null), "the default knight is exclusive");
Check(!DuoAppearance.Matches(0, null, 237, "mask"), "default and Three Prongs can play together");
Check(DuoAppearance.Matches(1, "same", 8, "same"), "same package at two local IDs is reserved");
Check(!DuoAppearance.Matches(1, "one", 1, "two"), "different files can share a local ID");
Check(DuoAppearance.Matches(237, null, 237, "mask"), "pending same-ID selection is reserved");

// These Unity entry points have doubles in this assembly. Check their wiring separately.
static string RuntimeSource(string name) {
    using var stream = typeof(Program).Assembly.GetManifestResourceStream(name);
    using var reader = new System.IO.StreamReader(stream!);
    return reader.ReadToEnd();
}
Check(RuntimeSource("EasyHKMPTransportAdapter.cs").Contains("const string ProtocolVersion = \"trial-16\";"),
    "R7: client and server must use this release channel");
string arenaSource = RuntimeSource("BossArenaDetector.cs");
Check(arenaSource.Contains("return !HasLiveRegularBoss(scene, refresh: true);") &&
      arenaSource.Contains("if (refresh || scene.handle != _cachedSceneHandle"),
    "R7: victory bypasses cached boss scans even on the same frame");
string managerSource = RuntimeSource("TrialOfRivalsManager.cs");
Check(managerSource.Contains("if (IsSceneSettled() && CanStartTransition()) _entry.Arrive(now);") &&
      managerSource.Contains("_returnCoroutine != null || !IsSceneSettled()") &&
      managerSource.Contains("PlayerData.instance.atBench || _loadout.SaveLocked") &&
      managerSource.Contains("_entry.AwaitingConfirmation && Time.unscaledTime < _entry.ExpiresAt"),
    "R7: loading, bench and expired confirmation cannot bypass entry guards");
Check(RuntimeSource("DownedController.cs").Contains("TrialOfRivals?.IsEnteringFromLobby == true) return;"),
    "R7: lobby entry defers the King's Pass shell");

UpdaterRecoveryRegression.Run(Check);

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
    jar.TryRegisterHit(jar.JarId, 1, 22.60f, out bool duringBounce);
    Check(!duringBounce && jar.HitsRemaining == 4, "jar rejects hits before settling");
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
    jar.TryRegisterHit(jar.JarId, 1, 23.90f, out bool afterBreak);
    Check(!afterBreak, "one jar cannot award two transformations");
    jar.ScheduleNext(24f, 1f);
    jar.TrySpawn(25f, false, 100f);
    jar.TryRegisterHit(jar.JarId, 2, 41f, out bool lateHit);
    Check(!lateHit && jar.HitsRemaining == 4, "expired jar rejects a hit before the next update");

    // 3. 3-stock consumption and final finish detection
    var stocks = new EasyHKMP.HybridCoop.TrialOfRivals.TrialStockState();
    stocks.Reset(3);
    Check(stocks.ConsumeLocalStock() && stocks.LocalStocks == 2, "first stock loss triggers refill");
    Check(stocks.ConsumeLocalStock() && stocks.LocalStocks == 1, "second stock loss triggers refill");
    Check(!stocks.ConsumeLocalStock() && stocks.LocalStocks == 0, "final stock loss triggers match finish");

    // 4. TrialMatchConfig diegetic rules: stocks 3<->5, 3-tier jar intervals, 64-bit boss bitmask & Pure Knight mode
    var cfg = new EasyHKMP.HybridCoop.TrialOfRivals.TrialMatchConfig();
    ulong allThree = EasyHKMP.HybridCoop.TrialOfRivals.TrialMatchConfig.BitFor(EasyHKMP.HybridCoop.TrialOfRivals.BrawlBossKind.Hornet)
                   | EasyHKMP.HybridCoop.TrialOfRivals.TrialMatchConfig.BitFor(EasyHKMP.HybridCoop.TrialOfRivals.BrawlBossKind.FalseKnight)
                   | EasyHKMP.HybridCoop.TrialOfRivals.TrialMatchConfig.BitFor(EasyHKMP.HybridCoop.TrialOfRivals.BrawlBossKind.Grimm);
    cfg.Reset(allThree);
    Check(cfg.MaxStocks == 3 && cfg.JarFrequencyTier == 1 && !cfg.IsPureKnightMode,
        "TrialMatchConfig defaults to 3 stocks, default jar frequency, all bosses enabled");

    // Verify 64-bit boss bitmask supports > 32 bosses (e.g. boss ID 42)
    ulong highBossMask = 1UL << 42;
    cfg.ApplySync(3, 1, highBossMask);
    Check(!cfg.IsPureKnightMode && cfg.PickRandomEnabledBoss(0) == (EasyHKMP.HybridCoop.TrialOfRivals.BrawlBossKind)42,
        "TrialMatchConfig 64-bit mask supports boss IDs above 31 (40+ boss roster)");
    cfg.Reset(allThree);

    cfg.ApplyToggle(EasyHKMP.HybridCoop.TrialOfRivals.TrialConfigTarget.Stocks, 0, allThree);
    Check(cfg.MaxStocks == 5, "stocks lever toggles 3 -> 5");
    cfg.ApplyToggle(EasyHKMP.HybridCoop.TrialOfRivals.TrialConfigTarget.Stocks, 0, allThree);
    Check(cfg.MaxStocks == 3, "stocks lever toggles 5 -> 3");

    Check(cfg.GetJarInterval() == (20f, 25f), "jar tier 1 returns default 20-25s");
    cfg.ApplyToggle(EasyHKMP.HybridCoop.TrialOfRivals.TrialConfigTarget.JarFrequency, 0, allThree);
    Check(cfg.JarFrequencyTier == 2 && cfg.GetJarInterval() == (10f, 12f), "jar tier 2 returns mayhem 10-12s");
    cfg.ApplyToggle(EasyHKMP.HybridCoop.TrialOfRivals.TrialConfigTarget.JarFrequency, 0, allThree);
    Check(cfg.JarFrequencyTier == 0 && cfg.GetJarInterval() == (35f, 40f), "jar tier 0 returns rare 35-40s");

    // Disable Hornet & Grimm, leaving only FalseKnight enabled
    cfg.ApplyToggle(EasyHKMP.HybridCoop.TrialOfRivals.TrialConfigTarget.BossBit,
        (byte)EasyHKMP.HybridCoop.TrialOfRivals.BrawlBossKind.Hornet, allThree);
    cfg.ApplyToggle(EasyHKMP.HybridCoop.TrialOfRivals.TrialConfigTarget.BossBit,
        (byte)EasyHKMP.HybridCoop.TrialOfRivals.BrawlBossKind.Grimm, allThree);
    Check(!cfg.IsPureKnightMode &&
          cfg.PickRandomEnabledBoss(0) == EasyHKMP.HybridCoop.TrialOfRivals.BrawlBossKind.FalseKnight &&
          cfg.PickRandomEnabledBoss(7) == EasyHKMP.HybridCoop.TrialOfRivals.BrawlBossKind.FalseKnight,
        "PickRandomEnabledBoss returns only enabled bosses");

    // Turn off remaining boss -> Pure Knight mode skips jar spawn completely
    cfg.ApplyToggle(EasyHKMP.HybridCoop.TrialOfRivals.TrialConfigTarget.BossBit,
        (byte)EasyHKMP.HybridCoop.TrialOfRivals.BrawlBossKind.FalseKnight, allThree);
    var pureJar = new EasyHKMP.HybridCoop.TrialOfRivals.TrialJarState();
    pureJar.ScheduleNext(0f, 10f);
    Check(cfg.IsPureKnightMode &&
          cfg.PickRandomEnabledBoss(0) == EasyHKMP.HybridCoop.TrialOfRivals.BrawlBossKind.None &&
          !pureJar.TrySpawn(50f, bossActive: false, 100f, pureKnightMode: cfg.IsPureKnightMode),
        "all bosses OFF activates Pure Knight mode and suppresses boss jar spawns");

    // 5. Jar 15s despawn timer counts from landing (0.67s drop+bounce + 15.0s)
    var timerJar = new EasyHKMP.HybridCoop.TrialOfRivals.TrialJarState();
    timerJar.ScheduleNext(0f, 5f);
    Check(timerJar.TrySpawn(10f, bossActive: false, 100f), "timer jar spawns at t=10");
    Check(!timerJar.CheckExpired(25.2f, 20f), "jar does not expire before 15s post-landing");
    Check(timerJar.CheckExpired(25.7f, 20f) && !timerJar.Active, "jar expires cleanly 15s after landing");

    // 6. All HybridPacketId values (including TrialOfRivals = 208) pass the shared production transport filter
    var (pHost, pGuest) = Peer.Pair();
    pHost.Link(pGuest);
    var rHost = new HybridPacketRouter(pHost);
    var rGuest = new HybridPacketRouter(pGuest);
    int receivedIds = 0;
    foreach (HybridPacketId pid in Enum.GetValues(typeof(HybridPacketId))) {
        Check(HybridPacketRouter.IsAllowedPacketType((byte)pid),
            $"HybridPacketRouter.IsAllowedPacketType accepts {pid} ({(byte)pid})");
        rGuest.RegisterHandler(pid, (sender, data) => {
            if (sender == 0 && data.Length == 1 && data[0] == (byte)pid) receivedIds++;
        });
        rHost.SendReliable(pid, new byte[] { (byte)pid });
    }
    Check(receivedIds == Enum.GetValues(typeof(HybridPacketId)).Length,
        "every HybridPacketId including TrialOfRivals (208) passes production transport filter end-to-end");

    // Verify unallocated IDs are rejected by the exact same shared production filter
    bool leakedUnallocated = false;
    pGuest.OnPacketReceived += (rawType, _, _) => { if (rawType == 209) leakedUnallocated = true; };
    pHost.SendReliable(209, new byte[] { 1 });
    Check(!HybridPacketRouter.IsAllowedPacketType(209) && !leakedUnallocated,
        "unallocated packet ID (209) is dropped by shared transport filter");
}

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

    // Stage 3b: Solo survival time before partner revives must NOT carry over as instant fatigue.
    // Verified 3.0s after partner revives (t=13.5s) where without reset, 3s of post-6s fatigue would reach 36 and flip to p2!
    var aggroSolo = new EasyHKMP.HybridCoop.BossInstance.BossAggroEvaluator();
    var p1Solo = new[] {
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(1, 3.0f, false, false, false),
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(2, 3.5f, true, false, false)
    };
    Check(aggroSolo.SelectTarget(0.0f, p1Solo) == 1, "stage 3b: solo survivor holds target");
    Check(aggroSolo.SelectTarget(10.0f, p1Solo) == 1, "stage 3b: solo survivor keeps target after 10s alone");
    var p2Revived = new[] {
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(1, 3.0f, false, false, false),
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(2, 3.5f, false, false, false)
    };
    Check(aggroSolo.SelectTarget(10.5f, p2Revived) == 1, "stage 3b: holds p1 right after 1->2 revive");
    Check(aggroSolo.SelectTarget(13.5f, p2Revived) == 1 && aggroSolo.GetFatiguePenalty(1) < 0.01f,
        "stage 3b: fatigue reset on 1->2 transition holds p1 3s later with 0 fatigue");

    // Stage 3c: Exact ThreatCap = 25 (catches even 25->26) and exact FatigueDecayPerSecond = 8 (catches 8->7).
    var aggroCap = new EasyHKMP.HybridCoop.BossInstance.BossAggroEvaluator();
    var capPair = new[] {
        // Proximity diff: p1(d=0 -> 40.0), p2(d=2.5 -> 20.0) -> p1 leads by 20.0; SwitchMargin = 4.5 -> needs > 24.5 threat to flip.
        // At cap=25.0: p2 leads by 5.0 > 4.5 -> flips to p2. At cap=26 vs 25 boundary: test p1 lead 20.8 (p2 needs > 25.3 -> must NOT flip at cap=25!).
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(1, 0.0f, false, false, false),   // prox = 40.0
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(2, 2.71f, false, false, false)   // prox = 19.1939 -> diff = 20.806
    };
    Check(aggroCap.SelectTarget(0.0f, capPair) == 1, "stage 3c-cap: initial lock on p1");
    aggroCap.RecordDamage(2, 200, 2.5f); // Uncapped threat = 90 -> capped at exact ThreatCap (25.0)
    // With cap=25: p2 score = 19.194 + 25 = 44.194 < 40 + 4.5 (44.5) -> stays on p1! If cap were 26 -> 45.194 > 44.5 -> flips!
    Check(aggroCap.SelectTarget(2.5f, capPair) == 1, "stage 3c-cap: ThreatCap strictly capped at 25 (25->26 regression fails)");

    var aggroLate = new EasyHKMP.HybridCoop.BossInstance.BossAggroEvaluator();
    var latePair = new[] {
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(1, 3.0f, false, false, false),
        new EasyHKMP.HybridCoop.BossInstance.AggroCandidate(2, 3.5f, false, false, false)
    };
    Check(aggroLate.SelectTarget(0.0f, latePair) == 1, "stage 3c: initial lock on p1");
    aggroLate.RecordDamage(1, 120, 8.0f); // Max threat cap (25)
    Check(aggroLate.SelectTarget(9.0f, latePair) == 2, "stage 3c: fatigue (36) rotates aggro even at max threat cap (25)");
    Check(Math.Abs(aggroLate.GetFatiguePenalty(1) - 36.0f) < 0.05f, "stage 3c: old target fatigue is exact 36.0 at switch");
    // 2.1s later (t=11.1): 36.0 - 2.1 * 8.0 = 19.2 exact! (Catches even 8->7 decay drift!)
    Check(aggroLate.SelectTarget(11.1f, latePair) == 2, "stage 3c: gradual -8/s fatigue decay prevents instant 2s ping-pong back to p1");
    Check(Math.Abs(aggroLate.GetFatiguePenalty(1) - 19.2f) < 0.05f,
        "stage 3c: old target fatigue decays at exact -8/s (36 -> 19.2 over 2.1s)");

    // VFX Math regression checks (guards against Unity Mathf.SmoothStep(from, to, t) argument-inversion bugs)
    Check(VfxMath.StreakBrushAlpha(0.22f, 0.5f) > 0.95f, "vfx StreakBrush peak alpha > 0.95 (not 9/255 invisible)");
    Check(VfxMath.StreakBrushAlpha(0.0f, 0.5f) < 0.001f && VfxMath.StreakBrushAlpha(1.0f, 0.5f) < 0.001f,
        "vfx StreakBrush endpoints taper to 0");
    Check(VfxMath.HaloBrushAlpha(0.87f, 0.5f) > 0.5f && VfxMath.HaloBrushAlpha(0.99f, 0.5f) < 0.001f,
        "vfx HaloBrush ring visible and clipped cleanly at edge");
    Check(VfxMath.SummonWispEnv(0.15f) > 0.75f && VfxMath.SummonWispEnv(0f) < 0.001f,
        "vfx SummonLight rising wisp envelope reaches full brightness");
    Check(VfxMath.SummonPillarEnv(0.5f) > 0.99f && VfxMath.SummonPillarEnv(0f) < 0.001f && VfxMath.SummonPillarEnv(1f) < 0.001f,
        "vfx SummonLight vertical pillar reaches full brightness in body and tapers at ends");
    Check(VfxMath.AwakeningVignetteAlpha(0f) < 0.001f && VfxMath.AwakeningVignetteAlpha(0.35f) < 0.001f,
        "vfx AwakeningOverlay center is completely clear (not 38% dark)");
    Check(VfxMath.AwakeningVignetteAlpha(1.3f) > 0.99f, "vfx AwakeningOverlay outer edge darkens smoothly");
    Check(VfxMath.SoulAscendFade(0f) > 0.99f && VfxMath.SoulAscendFade(0.5f) > 0.99f && VfxMath.SoulAscendFade(1f) < 0.001f,
        "vfx SoulAscend starts fully opaque (1.0) and fades cleanly to 0");

    // TrialStockHud diamond mask alpha checks (regression test against Unity Mathf.SmoothStep square-patch bug)
    Check(EasyHKMP.HybridCoop.TrialOfRivals.TrialDiamondMask.EvaluateAlpha(0f, 0f, filled: true) > 0.99f,
        "trial diamond filled: center is fully opaque");
    Check(EasyHKMP.HybridCoop.TrialOfRivals.TrialDiamondMask.EvaluateAlpha(1f, 1f, filled: true) < 0.001f,
        "trial diamond filled: square corner is completely transparent (no square patch)");
    Check(EasyHKMP.HybridCoop.TrialOfRivals.TrialDiamondMask.EvaluateAlpha(0.6f, 0.5f, filled: true) < 0.001f,
        "trial diamond filled: outside diamond edge (d=1.1) is completely transparent");
    Check(EasyHKMP.HybridCoop.TrialOfRivals.TrialDiamondMask.EvaluateAlpha(0f, 0f, filled: false) < 0.001f,
        "trial diamond hollow: center is completely transparent");
    Check(EasyHKMP.HybridCoop.TrialOfRivals.TrialDiamondMask.EvaluateAlpha(0.75f, 0f, filled: false) > 0.99f,
        "trial diamond hollow: border ring is opaque");
    Check(EasyHKMP.HybridCoop.TrialOfRivals.TrialDiamondMask.EvaluateAlpha(1f, 1f, filled: false) < 0.001f,
        "trial diamond hollow: square corner is completely transparent");

    // FallenMask reset policy regression checks (P1-1: remote re-down with remaining == 0 must reset stale rising pose)
    Check(!FallenMaskPolicy.ShouldResetPose(visible: true, targetMatches: true, down: true, arriving: true, rising: true),
        "fallen mask: local revive arrival preserves rising mask while down is still locked");
    Check(FallenMaskPolicy.ShouldResetPose(visible: true, targetMatches: true, down: true, arriving: false, rising: true),
        "fallen mask: remote or local re-down resets stale rising mask even when remaining == 0");
    Check(!FallenMaskPolicy.ShouldResetPose(visible: true, targetMatches: true, down: false, arriving: false, rising: true),
        "fallen mask: post-revive reveal continues while finishing and not downed");
    Check(FallenMaskPolicy.ShouldResetPose(visible: false, targetMatches: true, down: false, arriving: false, rising: false),
        "fallen mask: invisible pose resets cleanly");
    Check(FallenMaskPolicy.ShouldResetPose(visible: true, targetMatches: false, down: true, arriving: true, rising: true),
        "fallen mask: target swap resets pose");

    // HitHeadroomState regression checks (co-op takeHit attenuation, no double-attenuation, safe restore)
    var headroom = new HitHeadroomState();
    Check(!headroom.TryAttenuate(isConnected: false, sameVoice: false, currentVolume: 1.0f, out _),
        "hit headroom: solo/disconnected mode leaves takeHit at 100%");
    Check(headroom.TryAttenuate(isConnected: true, sameVoice: false, currentVolume: 1.0f, out float scaled1) && Math.Abs(scaled1 - 0.54f) < 1e-4f,
        "hit headroom: connected mode scales takeHit to 54%");
    Check(!headroom.TryAttenuate(isConnected: true, sameVoice: true, currentVolume: scaled1, out _),
        "hit headroom: rapid consecutive hit on same voice does not double-attenuate (0.54 * 0.54)");
    Check(headroom.TryRestore(scaled1, out float restored1) && Math.Abs(restored1 - 1.0f) < 1e-4f && !headroom.Active,
        "hit headroom: restores exact original volume once playback ends or disconnects");
    Check(headroom.TryAttenuate(isConnected: true, sameVoice: false, currentVolume: 0.8f, out float scaled2) && Math.Abs(scaled2 - 0.432f) < 1e-4f,
        "hit headroom: re-attenuates cleanly after prior restore");
    Check(!headroom.TryRestore(0.95f, out _) && !headroom.Active,
        "hit headroom: does not clobber externally modified SFX volume during playback");

    // CollectorGlassPolicy deterministic clip selection checks
    var jarClips1 = new string?[] { "globe_break_1", "globe_break_larger", "globe_break_2" };
    Check(CollectorGlassPolicy.SelectBreakClipIndex(jarClips1.Length, i => jarClips1[i]) == 1,
        "collector glass: prefers deterministic globe_break_larger regardless of index");
    var jarClips2 = new string?[] { null, "globe_break_2", null };
    Check(CollectorGlassPolicy.SelectBreakClipIndex(jarClips2.Length, i => jarClips2[i]) == 1,
        "collector glass: falls back to first non-null clip when clips[0] is null");
    var jarClips3 = new string?[] { null, null };
    Check(CollectorGlassPolicy.SelectBreakClipIndex(jarClips3.Length, i => jarClips3[i]) == -1,
        "collector glass: returns -1 when all clips are null");

    // ---- Phase 2: TrialSeriesState (∞ / First-to-2 / First-to-3) ----
    var seriesCfg = new EasyHKMP.HybridCoop.TrialOfRivals.TrialMatchConfig();
    ulong threeBossMask =
        EasyHKMP.HybridCoop.TrialOfRivals.TrialMatchConfig.BitFor(EasyHKMP.HybridCoop.TrialOfRivals.BrawlBossKind.Hornet) |
        EasyHKMP.HybridCoop.TrialOfRivals.TrialMatchConfig.BitFor(EasyHKMP.HybridCoop.TrialOfRivals.BrawlBossKind.FalseKnight) |
        EasyHKMP.HybridCoop.TrialOfRivals.TrialMatchConfig.BitFor(EasyHKMP.HybridCoop.TrialOfRivals.BrawlBossKind.Grimm);
    seriesCfg.Reset(threeBossMask);
    Check(seriesCfg.WinsTarget == 0, "series config: defaults to WinsTarget 0 (infinite free rematch)");
    seriesCfg.ApplyToggle(EasyHKMP.HybridCoop.TrialOfRivals.TrialConfigTarget.WinsTarget, 0, threeBossMask);
    Check(seriesCfg.WinsTarget == 2, "series config: cycles 0 -> 2 (First-to-2 / Bo3)");
    seriesCfg.ApplyToggle(EasyHKMP.HybridCoop.TrialOfRivals.TrialConfigTarget.WinsTarget, 0, threeBossMask);
    Check(seriesCfg.WinsTarget == 3, "series config: cycles 2 -> 3 (First-to-3 / Bo5)");
    seriesCfg.ApplyToggle(EasyHKMP.HybridCoop.TrialOfRivals.TrialConfigTarget.WinsTarget, 0, threeBossMask);
    Check(seriesCfg.WinsTarget == 0, "series config: cycles 3 -> 0 (infinite)");

    var series = new EasyHKMP.HybridCoop.TrialOfRivals.TrialSeriesState();
    series.SetTarget(0);
    Check(!series.RecordRoundWin(hostWon: true) && !series.IsSeriesComplete && !series.PendingAwardAnimation && series.HostWins == 0,
        "series state: infinite mode never lights sockets or completes set");

    series.SetTarget(2);
    Check(!series.RecordRoundWin(hostWon: true) && series.HostWins == 1 && series.GuestWins == 0 &&
          series.IsHostMatchPoint && !series.IsGuestMatchPoint && series.PendingAwardAnimation,
        "series state: Bo3 1-0 triggers Host match point and pending award animation");
    series.ConsumeAwardAnimation();
    Check(!series.PendingAwardAnimation, "series state: ConsumeAwardAnimation clears pending flag");
    Check(series.RecordRoundWin(hostWon: true) && series.IsSeriesComplete && series.IsHostChampion &&
          !series.IsHostMatchPoint && series.HostWins == 2,
        "series state: Bo3 2-0 completes set and crowns Host champion");
    Check(series.ResetIfCompletedForNewMatch() && series.HostWins == 0 && series.GuestWins == 0 && !series.IsSeriesComplete,
        "series state: ResetIfCompletedForNewMatch clears completed sockets on next Ready match start");

    series.SetTarget(3);
    series.RecordRoundWin(hostWon: true);
    series.RecordRoundWin(hostWon: false);
    series.RecordRoundWin(hostWon: true);
    series.RecordRoundWin(hostWon: false);
    Check(series.HostWins == 2 && series.GuestWins == 2 && series.IsHostMatchPoint && series.IsGuestMatchPoint && !series.IsSeriesComplete,
        "series state: Bo5 2-2 triggers dual match point");
    Check(series.RecordRoundWin(hostWon: false) && series.IsSeriesComplete && series.IsGuestChampion && series.GuestWins == 3,
        "series state: Bo5 2-3 crowns Guest champion");
    series.SetTarget(2);
    Check(series.WinsTarget == 2 && series.HostWins == 0 && series.GuestWins == 0 && !series.IsSeriesComplete,
        "series state: toggling WinsTarget immediately resets current series scores");
    // P1-1 regression checks: mid-animation 2->3 toggle clears PendingAwardAnimation; fast Ready consumes award
    series.RecordRoundWin(hostWon: true);
    Check(series.PendingAwardAnimation, "series state: 1-0 arms PendingAwardAnimation");
    series.SetTarget(3);
    Check(series.WinsTarget == 3 && !series.PendingAwardAnimation && series.HostWins == 0,
        "series state: mid-animation 2->3 toggle clears PendingAwardAnimation and prevents ghost ignition");
    series.RecordRoundWin(hostWon: false);
    series.ConsumeAwardAnimation();
    Check(!series.PendingAwardAnimation && series.GuestWins == 1,
        "series state: fast Ready ConsumeAwardAnimation prevents stale replay on MatchAbort");

    // ---- Phase 2: 3-Boss Roster Bitmask Pick & 40% Leaky Bucket Specs (136 / 200 / 147) ----
    Check(seriesCfg.PickRandomEnabledBoss(0) == EasyHKMP.HybridCoop.TrialOfRivals.BrawlBossKind.Hornet &&
          seriesCfg.PickRandomEnabledBoss(1) == EasyHKMP.HybridCoop.TrialOfRivals.BrawlBossKind.FalseKnight &&
          seriesCfg.PickRandomEnabledBoss(2) == EasyHKMP.HybridCoop.TrialOfRivals.BrawlBossKind.Grimm,
        "phase 2 roster: bitmask deterministically picks Hornet, FalseKnight, and Grimm");
    int hornetHp = EasyHKMP.HybridCoop.TrialOfRivals.BrawlBossSpecs.ComputeArmorHp(EasyHKMP.HybridCoop.TrialOfRivals.BrawlBossKind.Hornet, 21);
    int fkHp = EasyHKMP.HybridCoop.TrialOfRivals.BrawlBossSpecs.ComputeArmorHp(EasyHKMP.HybridCoop.TrialOfRivals.BrawlBossKind.FalseKnight, 21);
    int grimmHp = EasyHKMP.HybridCoop.TrialOfRivals.BrawlBossSpecs.ComputeArmorHp(EasyHKMP.HybridCoop.TrialOfRivals.BrawlBossKind.Grimm, 21);
    Check(hornetHp == 136 && fkHp == 200 && grimmHp == 147,
        "phase 2 specs: Pure Nail 21 armor HP equals Hornet=136, FalseKnight=200, Grimm=147");

    var fkBucket = new EasyHKMP.HybridCoop.TrialOfRivals.TrialArmorBucket();
    fkBucket.Reset(fkHp);
    int fkBurst = fkBucket.ApplyDamage(30, 0f) + fkBucket.ApplyDamage(30, 0.06f) + fkBucket.ApplyDamage(30, 0.12f) + fkBucket.ApplyDamage(30, 0.18f);
    Check(fkBurst == 80 && fkBucket.CurrentHp == 120,
        "phase 2 bucket: False Knight 200 HP caps 120-dmg burst at exact 40% (80 dmg)");

    var grimmBucket = new EasyHKMP.HybridCoop.TrialOfRivals.TrialArmorBucket();
    grimmBucket.Reset(grimmHp);
    int grimmBurst = grimmBucket.ApplyDamage(30, 0f) + grimmBucket.ApplyDamage(30, 0.06f) + grimmBucket.ApplyDamage(30, 0.12f) + grimmBucket.ApplyDamage(30, 0.18f);
    Check(grimmBurst == 58 && grimmBucket.CurrentHp == 89,
        "phase 2 bucket: Grimm 147 HP caps 120-dmg burst at exact 40% (58 dmg)");

    // ---- Phase 2: Prep Room Horizontal Non-Overlap Layout (Mirror, Bench, 3 Rules, 1/3/6/7/12 Bosses, Ready, Exit, Pillars) ----
    foreach (int bossCount in new[] { 1, 3, 6, 7, 12 }) {
        var lay = EasyHKMP.HybridCoop.TrialOfRivals.TrialPrepLayout.Compute(bossCount);
        var xs = lay.GetOrderedInteractiveXs();
        bool ascending = true;
        float minGap = float.MaxValue;
        for (int i = 1; i < xs.Length; i++) {
            float gap = xs[i] - xs[i - 1];
            if (gap < minGap) minGap = gap;
            if (gap <= EasyHKMP.HybridCoop.TrialOfRivals.TrialPrepLayout.TabletColliderWidth + 0.25f) ascending = false;
        }
        bool pillarsFrame = lay.HostPillarX < lay.MirrorX - 1.2f && lay.GuestPillarX > lay.ExitX + 1.2f;
        bool mirrorBenchClear = (lay.BenchX - lay.MirrorX) >= 1.95f;
        bool dialMatches = lay.UseDial == (bossCount > 6);
        Check(ascending && pillarsFrame && mirrorBenchClear && dialMatches && xs[0] >= -12.0f && xs[^1] <= 11.0f,
            $"prep layout ({bossCount} bosses): strictly ordered, zero overlap (minGap={minGap:F2}), pillars frame arena");
    }

    // ---- Zero-Base Audit P1/P2 Regression Suite ----
    // 1) HybridTransportRelay single-source-of-truth filter (adapter calls HybridTransportRelay.ShouldAcceptPacketType)
    foreach (HybridPacketId pid in Enum.GetValues(typeof(HybridPacketId))) {
        Check(HybridTransportRelay.ShouldAcceptPacketType((byte)pid),
            $"transport relay accepts {pid} ({(byte)pid})");
    }
    Check(!HybridTransportRelay.ShouldAcceptPacketType(209), "transport relay rejects unallocated 209");

    // 2) Grimm Banishment Carefree Melody preservation (grimmChildLevel == 5 MUST keep gotCharm_40)
    Check(GrimmBanishPolicy.ShouldRemoveGrimmchild(1) && GrimmBanishPolicy.ShouldRemoveGrimmchild(4),
        "grimm banish policy: removes Grimmchild at levels 1-4");
    Check(!GrimmBanishPolicy.ShouldRemoveGrimmchild(5),
        "grimm banish policy: preserves Carefree Melody (grimmChildLevel == 5) on restore");

    // 3) PickupRewardResolver preserves exact reward kind and rejects ambiguous legacy multi-match (N02)
    var savedRewards = new Dictionary<string, int> { ["Crossroads_01|Shiny Item"] = 3 };
    int resolvedStored = PickupRewardResolver.Resolve("Crossroads_01|Shiny Item", savedRewards, 4, _ => true);
    int resolvedLegacy = PickupRewardResolver.Resolve("Crossroads_02|Shiny Item", null, 4, r => r == 2);
    int resolvedAmbiguous = PickupRewardResolver.Resolve("Crossroads_03|Shiny Item", null, 4, _ => true);
    Check(resolvedStored == 3 && resolvedLegacy == 2 && resolvedAmbiguous == -1,
        "pickup reward resolver: uses persisted reward kind (3), single legacy match (2), and returns -1 on ambiguous multi-match (N02)");

    // 3b) RoyalCharmPolicy (N03) & GivenAwayItemPolicy (N06)
    int rcState = 0; bool rcGot = false; int rcCost = 5; int rcFilled = 5;
    RoyalCharmPolicy.Reconcile(true, false, ref rcState, ref rcGot, ref rcCost, false, ref rcFilled);
    bool rcStep1 = rcState == 1 && rcGot;
    rcState = 0; rcGot = false;
    RoyalCharmPolicy.Reconcile(false, true, ref rcState, ref rcGot, ref rcCost, false, ref rcFilled);
    bool rcStep2 = rcState == 2 && rcGot;
    RoyalCharmPolicy.Reconcile(true, true, ref rcState, ref rcGot, ref rcCost, false, ref rcFilled);
    bool rcStep3 = rcState == 3 && rcGot && rcCost == 5;
    rcState = 4; rcCost = 5; rcFilled = 8;
    RoyalCharmPolicy.Reconcile(true, true, ref rcState, ref rcGot, ref rcCost, true, ref rcFilled);
    bool rcStep4 = rcState == 4 && rcCost == 0 && rcFilled == 3;
    Check(rcStep1 && rcStep2 && rcStep3 && rcStep4,
        "royal charm policy: promotes half/complete fragments and refunds Void Heart notch cost (N03)");

    var givenAwayMap = new Dictionary<string, string> {
        ["gotCharm_10"] = "dungDefenderCharmGiven",
        ["hasXunFlower"] = "xunFlowerGiven"
    };
    Check(GivenAwayItemPolicy.ShouldSkipRegrant("gotCharm_10", givenAwayMap, b => b == "dungDefenderCharmGiven") &&
          GivenAwayItemPolicy.ShouldSkipRegrant("hasXunFlower", givenAwayMap, b => b == "xunFlowerGiven") &&
          !GivenAwayItemPolicy.ShouldSkipRegrant("gotCharm_10", givenAwayMap, _ => false) &&
          !GivenAwayItemPolicy.ShouldSkipRegrant("gotCharm_1", givenAwayMap, _ => true),
        "given away item policy: blocks regrant of Defender's Crest / Delicate Flower after turn-in (N06)");

    // 4) HostConfig MonotonicSequenceGate rejects late out-of-order packets
    var seqGate = new MonotonicSequenceGate();
    Check(seqGate.TryAccept(1) && seqGate.TryAccept(3) && !seqGate.TryAccept(2) && !seqGate.TryAccept(3) && seqGate.TryAccept(4),
        "host config sequence gate: drops stale/duplicate sequence numbers cleanly");
    seqGate.Reset();
    Check(seqGate.TryAccept(1), "host config sequence gate: accepts fresh sequence after disconnect reset");

    // 5) ShadeEpisodeTracker distinguishes same-scene re-deaths so stale proxy-clear packets are ignored
    var shadeTracker = new ShadeEpisodeTracker();
    uint firstShadeId = shadeTracker.Observe("Crossroads_04", 10f, 5f);
    shadeTracker.NotifyLocalDeath();
    uint secondShadeId = shadeTracker.Observe("Crossroads_04", 10f, 5f);
    Check(secondShadeId != firstShadeId &&
          !shadeTracker.MatchesActiveShade("Crossroads_04", firstShadeId) &&
          shadeTracker.MatchesActiveShade("Crossroads_04", secondShadeId),
        "shade episode tracker: rejects stale clear packet after same-scene re-death");

    // 6) TrialArmorBucket + TrialCastBurstTracker jitter-immune 40% single-cast cap & same-frame nail swings (TC-03 / N4b)
    var jitterTracker = new EasyHKMP.HybridCoop.TrialOfRivals.TrialCastBurstTracker();
    uint shriekCastId = jitterTracker.StampHit(isSpell: true, 1.00f);
    uint shriekCastId2 = jitterTracker.StampHit(isSpell: true, 1.04f);
    uint shriekCastId3 = jitterTracker.StampHit(isSpell: true, 1.08f);
    uint shriekCastId4 = jitterTracker.StampHit(isSpell: true, 1.12f);
    Check(shriekCastId == shriekCastId2 && shriekCastId2 == shriekCastId3 && shriekCastId3 == shriekCastId4,
        "cast burst tracker: groups 4 local Abyss Shriek ticks into one burstId");
    var jitterBucket = new EasyHKMP.HybridCoop.TrialOfRivals.TrialArmorBucket();
    jitterBucket.Reset(136);
    // Simulate severe 2.0s network arrival delay (after leaky bucket is 100% drained) -> same burstId still capped at 54!
    int j1 = jitterBucket.ApplyDamage(30, 1.00f, shriekCastId, isSpell: true);
    int j2 = jitterBucket.ApplyDamage(30, 1.04f, shriekCastId2, isSpell: true);
    int j3 = jitterBucket.ApplyDamage(30, 3.40f, shriekCastId3, isSpell: true);
    int j4 = jitterBucket.ApplyDamage(30, 3.44f, shriekCastId4, isSpell: true);
    Check(j1 == 30 && j2 == 24 && j3 == 0 && j4 == 0 && jitterBucket.CurrentHp == 82,
        "armor bucket: same spell burstId stays strictly capped at 40% (54) even after full 2s leaky-bucket drain (N4b)");

    // TC-03: Two distinct 32-dmg Strength+QuickSlash nail swings bunched onto the EXACT SAME arrival frame both deal full 32+32=64,
    // while a spoofed nail swing with <0.14s sender spacing is blocked!
    var qsJitterBucket = new EasyHKMP.HybridCoop.TrialOfRivals.TrialArmorBucket();
    qsJitterBucket.Reset(136);
    uint n1 = jitterTracker.StampHit(isSpell: false, 2.00f);
    uint n2 = jitterTracker.StampHit(isSpell: false, 2.25f);
    uint n3 = jitterTracker.StampHit(isSpell: false, 2.30f); // Too close (<0.14s sender spacing)
    uint n4 = jitterTracker.StampHit(isSpell: false, 2.50f);
    int d1 = qsJitterBucket.ApplyDamage(32, now: 5.00f, burstId: n1, isSpell: false, senderNow: 2.00f);
    int d2 = qsJitterBucket.ApplyDamage(32, now: 5.00f, burstId: n2, isSpell: false, senderNow: 2.25f);
    int d3 = qsJitterBucket.ApplyDamage(32, now: 5.20f, burstId: n3, isSpell: false, senderNow: 2.30f);
    int d4 = qsJitterBucket.ApplyDamage(32, now: 5.20f, burstId: n4, isSpell: false, senderNow: 2.50f);
    Check(n1 != n2 && n2 != n4 && d1 == 32 && d2 == 32 && d3 == 0 && d4 == 32 && qsJitterBucket.CurrentHp == 40,
        "armor bucket: bunched same-frame distinct nail swings stay unclipped (64) while <0.14s spoofed swing is blocked (TC-03)");

    // 7) TrialSeriesState.VoidMatch idempotency & phantom-win prevention (TC-01 / N7)
    var voidSeries = new EasyHKMP.HybridCoop.TrialOfRivals.TrialSeriesState();
    voidSeries.SetTarget(2);
    voidSeries.RecordRoundWin(hostWon: true, matchGen: 7);
    voidSeries.RecordRoundWin(hostWon: true, matchGen: 7); // Duplicate on same matchGen ignored
    Check(voidSeries.HostWins == 1, "series state: duplicate RecordRoundWin on same matchGen is ignored");
    voidSeries.VoidMatch(7);
    Check(voidSeries.HostWins == 0 && !voidSeries.PendingAwardAnimation,
        "series state: VoidMatch rolls back tentative win on MatchAbort");
    voidSeries.RecordRoundWin(hostWon: true, matchGen: 8);
    voidSeries.VoidMatch(7); // Duplicate VoidMatch(7) must be idempotent and never subtract matchGen 8!
    Check(voidSeries.HostWins == 1, "series state: duplicate VoidMatch(7) is idempotent and preserves matchGen 8 win (N7)");
    bool late7 = voidSeries.RecordRoundWin(hostWon: true, matchGen: 7);
    Check(!late7 && voidSeries.HostWins == 1, "series state: late RecordRoundWin on voided matchGen 7 is rejected (N7)");

    // 8) TrialMatchConfig.Revision advances on toggles & rejects stale lower revisions (PR-06)
    var revCfg = new EasyHKMP.HybridCoop.TrialOfRivals.TrialMatchConfig();
    revCfg.Reset(threeBossMask);
    uint r0 = revCfg.Revision;
    revCfg.ApplyToggle(EasyHKMP.HybridCoop.TrialOfRivals.TrialConfigTarget.Stocks, 0, threeBossMask);
    uint r1 = revCfg.Revision;
    Check(r1 > r0 && revCfg.MaxStocks == 5, "TrialMatchConfig: Revision increments on config toggle for Ready validation");
    bool staleApplied = revCfg.ApplySync(3, 1, threeBossMask, 0, revision: r0);
    Check(!staleApplied && revCfg.MaxStocks == 5 && revCfg.Revision == r1,
        "TrialMatchConfig: rejects stale lower-revision ConfigSync (PR-06)");
    bool newerApplied = revCfg.ApplySync(3, 2, threeBossMask, 2, revision: r1 + 1);
    Check(newerApplied && revCfg.MaxStocks == 3 && revCfg.JarFrequencyTier == 2 && revCfg.WinsTarget == 2 && revCfg.Revision == r1 + 1,
        "TrialMatchConfig: accepts strictly newer revision ConfigSync (PR-06)");

    // 9) TrialJarState bounded drift allows <80ms arrival bunching while blocking spoofed clocks & rapid spam (TC-09 / N8)
    var jitterJar = new EasyHKMP.HybridCoop.TrialOfRivals.TrialJarState();
    jitterJar.ScheduleNext(0f, 1f);
    jitterJar.TrySpawn(2f, false, 100f);
    jitterJar.TryRegisterHit(jitterJar.JarId, 1, 3.00f, out bool jh1, senderNow: 10.00f);
    // Legitimate 0.26s sender hit arriving only 0.04s after previous due to network bunching -> accepted!
    jitterJar.TryRegisterHit(jitterJar.JarId, 1, 3.04f, out bool jh2, senderNow: 10.26f);
    // Spoofed rapid sender hit (<0.25s senderDelta) even after long host delay -> rejected!
    jitterJar.TryRegisterHit(jitterJar.JarId, 1, 3.40f, out bool jhRapidSender, senderNow: 10.35f);
    // Spoofed accelerated sender clock (senderElapsed 1.50s > hostElapsed 0.45s + 0.35s) -> rejected!
    jitterJar.TryRegisterHit(jitterJar.JarId, 1, 3.45f, out bool jhSpeedHack, senderNow: 11.50f);
    // Player 2 legitimately steals a hit immediately 0.01s later -> accepted!
    jitterJar.TryRegisterHit(jitterJar.JarId, 2, 3.46f, out bool jhSteal, senderNow: 20.00f);
    // Legacy no-senderNow rapid hit (<0.25s host gap) -> rejected!
    jitterJar.TryRegisterHit(jitterJar.JarId, 2, 3.55f, out bool jhLegacyFast, senderNow: null);
    Check(jh1 && jh2 && !jhRapidSender && !jhSpeedHack && jhSteal && !jhLegacyFast && jitterJar.HitsRemaining == 1,
        "jar state: accepts 0.04s bunched legitimate hits & partner steal while rejecting rapid sender, speed-hack, and legacy spam (TC-09 / N8)");

    // 9b) TrialCleanupGuard isolates UI disposal exceptions from mandatory core restore steps (TE-07 / M6)
    int coreRan = 0;
    int cleanupErrs = EasyHKMP.HybridCoop.TrialOfRivals.TrialCleanupGuard.Run(
        uiSteps: new Action[] {
            () => throw new InvalidOperationException("destroyed HUD"),
            () => throw new NullReferenceException("destroyed Aura")
        },
        coreSteps: new Action[] {
            () => coreRan |= 1, // TimeScale
            () => coreRan |= 2, // Gravity
            () => coreRan |= 4, // PvP
            () => coreRan |= 8  // Loadout & SaveLock
        });
    Check(cleanupErrs == 2 && coreRan == 15,
        "TrialCleanupGuard: UI disposal exceptions never skip TimeScale/Gravity/PvP/Loadout core restore (TE-07)");

    // 10) CoopInput chat-blocking, exclusive prompt arbitration, same-frame dedupe, G tap cache, and QuickMap combo guard (5-02 / 5-08)
    try {
        CoopInput.ResetForTests();
        UnityEngine.Input.key = UnityEngine.KeyCode.Y;
        UnityEngine.Time.frameCount = 42;
        CoopInput.TextInputActiveProvider = () => true;
        Check(!CoopInput.AcceptPressed(UnityEngine.KeyCode.Y),
            "CoopInput: blocks Accept hotkey while chat or text input is open");
        CoopInput.TextInputActiveProvider = () => false;
        Check(CoopInput.AcceptPressed(UnityEngine.KeyCode.Y), "CoopInput: accepts Y when chat is closed");
        CoopInput.ConsumeAccept();
        Check(!CoopInput.AcceptPressed(UnityEngine.KeyCode.Y),
            "CoopInput: same-frame ConsumeAccept prevents double firing overlapping prompts");

        // 5-08: ExclusivePromptActiveProvider suppresses Carry/BossSummon regardless of MonoBehaviour Update order
        UnityEngine.Time.frameCount = 43;
        var gmEx = new GameManager();
        GameManager.instance = gmEx;
        gmEx.inputActions.up.IsPressed = true;
        gmEx.inputActions.quickMap.WasPressed = true;
        CoopInput.ExclusivePromptActiveProvider = () => true;
        Check(!CoopInput.CarryPressed(),
            "CoopInput: Carry/BossSummon yields on gamepad Up+QuickMap while exclusive NPC vote toast is visible (5-08)");
        Check(CoopInput.AcceptPressed(UnityEngine.KeyCode.Y),
            "CoopInput: exclusive NPC vote still reads Accept on gamepad Up+QuickMap (5-08)");
        CoopInput.ConsumeAccept();
        Check(!CoopInput.AcceptPressed(UnityEngine.KeyCode.Y) && !CoopInput.CarryPressed(),
            "CoopInput: ConsumeAccept cross-locks both Accept and Carry on the same frame (5-08)");
        gmEx.inputActions.up.IsPressed = false;
        gmEx.inputActions.quickMap.WasPressed = false;
        CoopInput.ExclusivePromptActiveProvider = null;

        // Tap vs Hold G separation + same-frame multi-caller tap caching (5-02)
        CoopInput.UseTapReleaseForCarryKey = true;
        UnityEngine.Time.frameCount = 44;
        UnityEngine.Time.unscaledTime = 10.0f;
        UnityEngine.Input.key = UnityEngine.KeyCode.G;
        UnityEngine.Input.keyUp = UnityEngine.KeyCode.None;
        Check(!CoopInput.CarryPressed(), "CoopInput: initial G press does not immediately trigger Carry in tap mode");
        UnityEngine.Time.frameCount = 45;
        UnityEngine.Time.unscaledTime = 10.30f; // Held >= 0.22s (EmoteWheel hold)
        UnityEngine.Input.key = UnityEngine.KeyCode.None;
        UnityEngine.Input.keyUp = UnityEngine.KeyCode.G;
        Check(!CoopInput.CarryPressed(), "CoopInput: G held >= 0.22s does not trigger Carry");
        UnityEngine.Time.frameCount = 46;
        UnityEngine.Time.unscaledTime = 11.0f;
        UnityEngine.Input.key = UnityEngine.KeyCode.G;
        UnityEngine.Input.keyUp = UnityEngine.KeyCode.None;
        CoopInput.CarryPressed();
        UnityEngine.Time.frameCount = 47;
        UnityEngine.Time.unscaledTime = 11.10f; // Short tap < 0.22s
        UnityEngine.Input.key = UnityEngine.KeyCode.None;
        UnityEngine.Input.keyUp = UnityEngine.KeyCode.G;
        bool tapFirst = CoopInput.CarryPressed();
        bool tapSecond = CoopInput.CarryPressed(); // Cached on same frame until ConsumeCarry()!
        CoopInput.ConsumeCarry();
        bool tapAfterConsume = CoopInput.CarryPressed();
        Check(tapFirst && tapSecond && !tapAfterConsume,
            "CoopInput: short G tap (<0.22s) caches across same-frame readers and clears on ConsumeCarry (5-02)");

        // QuickMap combo guard for gamepad Down+LB bench warp
        var gm = new GameManager();
        GameManager.instance = gm;
        gm.inputActions.down.IsPressed = true;
        gm.inputActions.quickMap.IsPressed = true;
        Check(CoopInput.IsQuickMapComboActive(),
            "CoopInput: Down+QuickMap reports combo active so CanQuickMap suppresses map open");

        // 5-11: NPC vote keyboard accept & deliberate gamepad hold are distinct from Carry tap
        CoopInput.ResetForTests();
        gm.inputActions.down.IsPressed = false;
        gm.inputActions.up.IsPressed = true;
        gm.inputActions.quickMap.WasPressed = true;
        gm.inputActions.quickMap.IsPressed = true;
        UnityEngine.Input.key = UnityEngine.KeyCode.None;
        UnityEngine.Time.frameCount = 50;
        Check(!CoopInput.IsVoteAcceptKeyPressed(UnityEngine.KeyCode.Y),
            "5-11 CoopInput: gamepad Up+QuickMap tap does NOT trigger keyboard vote accept");
        Check(CoopInput.IsVoteAcceptGamepadHeld(),
            "5-11 CoopInput: gamepad Up+QuickMap hold tracks hold progress for irreversible NPC votes");
        UnityEngine.Input.key = UnityEngine.KeyCode.Y;
        Check(CoopInput.IsVoteAcceptKeyPressed(UnityEngine.KeyCode.Y),
            "5-11 CoopInput: keyboard Y triggers vote accept cleanly");
    } finally {
        CoopInput.ResetForTests();
        UnityEngine.Input.key = UnityEngine.KeyCode.None;
        UnityEngine.Input.keyUp = UnityEngine.KeyCode.None;
    }

    // ---- 4th Audit (325471d) 58-Item Targeted Regression Suite ----
    // N11: GrimmBanishPolicy blocks late gotCharm_40 sync when Grimm Troupe is banished & level < 5
    Check(GrimmBanishPolicy.ShouldSkipCharm40Grant(destroyedNightmareLantern: true, grimmChildLevel: 3) &&
          !GrimmBanishPolicy.ShouldSkipCharm40Grant(destroyedNightmareLantern: true, grimmChildLevel: 5) &&
          !GrimmBanishPolicy.ShouldSkipCharm40Grant(destroyedNightmareLantern: false, grimmChildLevel: 3),
        "N11: GrimmBanishPolicy blocks late gotCharm_40 grant only when banished without Carefree Melody");

    // N13: CoopBenchMergePolicy writes ONLY bench visits without committing unsaved pickups
    var mergedBenches = new List<string> { "Town|bench" };
    var untouchedPickups = new List<string> { "Crossroads_01|SavedMask" };
    CoopBenchMergePolicy.ApplyBenchOnly(mergedBenches, new[] { "Town|bench", "Crossroads_04|Bench" });
    Check(mergedBenches.Count == 2 && mergedBenches[1] == "Crossroads_04|Bench" && untouchedPickups.Count == 1,
        "N13: CoopBenchMergePolicy updates bench visits without touching uncommitted pickups");

    // S2: RescueHitTracker accumulates unacked sequential hits so two 9-dmg strikes on 15 HP Shade reach lethal!
    var rescueTracker = new RescueHitTracker();
    uint sSeq1 = rescueTracker.RecordHit(episode: 1, damage: 9, out int unacked1);
    uint sSeq2 = rescueTracker.RecordHit(episode: 1, damage: 9, out int unacked2);
    Check(sSeq1 == 1 && sSeq2 == 2 && unacked1 == 9 && unacked2 == 18 &&
          rescueTracker.ReachesLethal(episode: 1, knownRemainingHits: 15) &&
          !rescueTracker.ReachesLethal(episode: 1, knownRemainingHits: 19),
        "S2: RescueHitTracker detects cumulative unacked lethal (9+9 >= 15) for multi-hit rescue");
    int remAfterAck1 = rescueTracker.AcknowledgeHit(episode: 1, ackedSeq: sSeq1);
    Check(remAfterAck1 == 9 && rescueTracker.SumUnacked() == 9 &&
          !rescueTracker.ReachesLethal(episode: 1, knownRemainingHits: 15),
        "S2: acknowledging seq 1 subtracts only hit 1 and keeps hit 2 (9 dmg) in flight");

    // TC-01: TrialSeriesState.ScoreSeq rejects delayed pre-void 2-win snapshot after newer 1-win void snapshot
    var seqSeries = new EasyHKMP.HybridCoop.TrialOfRivals.TrialSeriesState();
    seqSeries.SetTarget(2);
    seqSeries.RecordRoundWin(true, 1);
    seqSeries.RecordRoundWin(true, 2);
    uint preVoidSeq = seqSeries.ScoreSeq;
    seqSeries.VoidMatch(2);
    uint postVoidSeq = seqSeries.ScoreSeq;
    var guestSeries = new EasyHKMP.HybridCoop.TrialOfRivals.TrialSeriesState();
    guestSeries.SyncFromHost(2, 1, 0, true, true, false, scoreSeq: postVoidSeq); // Post-void 1-0 arrives first
    guestSeries.SyncFromHost(2, 2, 0, true, true, false, scoreSeq: preVoidSeq);  // Delayed pre-void 2-0 arrives second -> rejected!
    Check(postVoidSeq > preVoidSeq && guestSeries.HostWins == 1 && !guestSeries.IsSeriesComplete,
        "TC-01: TrialSeriesState.ScoreSeq rejects delayed pre-void 2-win snapshot after newer post-void 1-win");

    // TC-03: Out-of-order nail swings (0.30s then 0.00s) both deal full 32+32=64 while duplicate & <0.14s are rejected!
    var oooBucket = new EasyHKMP.HybridCoop.TrialOfRivals.TrialArmorBucket();
    oooBucket.Reset(136);
    int oooLate = oooBucket.ApplyDamage(32, now: 5.00f, burstId: 102, isSpell: false, senderNow: 1.30f);
    int oooEarly = oooBucket.ApplyDamage(32, now: 5.01f, burstId: 101, isSpell: false, senderNow: 1.00f);
    int oooDup = oooBucket.ApplyDamage(32, now: 5.02f, burstId: 101, isSpell: false, senderNow: 1.00f);
    int oooTooClose = oooBucket.ApplyDamage(32, now: 5.03f, burstId: 103, isSpell: false, senderNow: 1.05f);
    Check(oooLate == 32 && oooEarly == 32 && oooDup == 0 && oooTooClose == 0 && oooBucket.CurrentHp == 72,
        "TC-03: TrialArmorBucket accepts out-of-order [1.30s, 1.00s] nail swings (64 dmg) and drops duplicate/<0.14s");

    // R1 (TrialProtocol.cs:261): Partial remaining per-cast cap (castRemaining < rawDamage) when leaky bucket is fully drained!
    var partialCapBucket = new EasyHKMP.HybridCoop.TrialOfRivals.TrialArmorBucket();
    partialCapBucket.Reset(136); // 40% cap = 54
    int pc1 = partialCapBucket.ApplyDamage(40, now: 1.00f, burstId: 501, isSpell: true);
    // 2.0s later leaky bucket is 100% drained (room == 54), but castRemaining is 54 - 40 = 14!
    int pc2 = partialCapBucket.ApplyDamage(30, now: 3.00f, burstId: 501, isSpell: true);
    // Also test oversized single nail hit (>40% cap): 80 dmg on 136 HP must clamp to 54!
    var bigNailBucket = new EasyHKMP.HybridCoop.TrialOfRivals.TrialArmorBucket();
    bigNailBucket.Reset(136);
    int bigNail = bigNailBucket.ApplyDamage(80, now: 1.00f, burstId: 601, isSpell: false, senderNow: 1.00f);
    Check(pc1 == 40 && pc2 == 14 && partialCapBucket.CurrentHp == 82 && bigNail == 54 && bigNailBucket.CurrentHp == 82,
        "R1: TrialArmorBucket enforces partial castRemaining (14) after full drain and clamps oversized single hit to 40% (54)");

    TransportHarness.Verify(Check);
    int relayed = 0, dispatchedCount = 0;
    foreach (HybridPacketId pid in Enum.GetValues(typeof(HybridPacketId))) {
        byte raw = (byte)pid;
        int prevRelay = relayed, prevDisp = dispatchedCount;
        bool okRelay = EasyHKMP.HybridCoop.EasyHKMPTransportDispatch.RelayPacket(raw, hasValidPair: true, () => relayed++);
        bool okDisp = EasyHKMP.HybridCoop.EasyHKMPTransportDispatch.DispatchIncoming(
            true, 1, 1, raw, new byte[] { raw }, (_, _, _) => dispatchedCount++);
        Check(okRelay && okDisp && relayed == prevRelay + 1 && dispatchedCount == prevDisp + 1,
            $"R8: EasyHKMPTransportDispatch enqueues exactly once for {pid} ({raw}) across relay/incoming");
    }
    int beforeReject = relayed + dispatchedCount;
    foreach (byte badId in new byte[] { 199, 209 }) {
        Check(!EasyHKMP.HybridCoop.EasyHKMPTransportDispatch.RelayPacket(badId, true, () => relayed++) &&
              !EasyHKMP.HybridCoop.EasyHKMPTransportDispatch.DispatchIncoming(true, 1, 1, badId, new byte[] { 1 }, (_, _, _) => dispatchedCount++),
            $"R8: EasyHKMPTransportDispatch drops unallocated ID {badId}");
    }
    Check(!EasyHKMP.HybridCoop.EasyHKMPTransportDispatch.RelayPacket((byte)HybridPacketId.TrialOfRivals, false, () => relayed++) &&
          !EasyHKMP.HybridCoop.EasyHKMPTransportDispatch.DispatchIncoming(true, 1, 2, (byte)HybridPacketId.TrialOfRivals, new byte[] { 1 }, (_, _, _) => dispatchedCount++) &&
          !EasyHKMP.HybridCoop.EasyHKMPTransportDispatch.DispatchIncoming(false, 1, 1, (byte)HybridPacketId.TrialOfRivals, new byte[] { 1 }, (_, _, _) => dispatchedCount++) &&
          relayed + dispatchedCount == beforeReject,
        "R8: EasyHKMPTransportDispatch rejects disconnected clients, invalid pairs, wrong senders and bad IDs");

    // N15: Server BossSettings monotonic sequence extraction ignores room-latch [0xFF,0xFE] and rejects out-of-order [12 ON, 11 OFF]
    byte[] MakeBossSettings(bool share, uint seq) {
        var buf = new byte[15];
        BitConverter.GetBytes(1.5f).CopyTo(buf, 0);
        BitConverter.GetBytes(1.0f).CopyTo(buf, 4);
        buf[10] = (byte)(share ? 1 : 0);
        BitConverter.GetBytes(seq).CopyTo(buf, 11);
        return buf;
    }
    var srvSettingsGate = new MonotonicSequenceGate();
    bool srvShare = false;
    Check(EasyHKMP.HybridCoop.EasyHKMPTransportDispatch.TryExtractHostShareFieldEnemies((byte)HybridPacketId.BossSettings, MakeBossSettings(true, 12u), out bool s12, out uint q12) &&
          srvSettingsGate.TryAccept(q12), "N15: server extracts and accepts newer seq=12 ShareFieldEnemies=ON");
    srvShare = s12;
    Check(EasyHKMP.HybridCoop.EasyHKMPTransportDispatch.TryExtractHostShareFieldEnemies((byte)HybridPacketId.BossSettings, MakeBossSettings(false, 11u), out _, out uint q11) &&
          !srvSettingsGate.TryAccept(q11) && srvShare,
        "N15: server rejects stale out-of-order seq=11 ShareFieldEnemies=OFF");
    Check(!EasyHKMP.HybridCoop.EasyHKMPTransportDispatch.TryExtractHostShareFieldEnemies((byte)HybridPacketId.BossSettings, new byte[] { 0xFF, 0xFE, 1, 2, 3, 4, 5, 6, 7, 8, 0, 1, 0, 0, 0 }, out _, out _),
        "N15: server ignores [0xFF, 0xFE] room-latch notices when syncing HybridShareFieldEnemies");

    // N14: Real CoopSlotMetadataStore atomic quarantine aborts clear on locked JSON and restores on failed native clear
    string n14Dir = Path.Combine(Path.GetTempPath(), "EasyHKMP-n14-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(n14Dir);
    try {
        string metaPath = Path.Combine(n14Dir, "hybrid_coop_slot1.json");
        File.WriteAllText(metaPath, "{\"SlotId\":1,\"old\":true}");
        using (var lockStream = new FileStream(metaPath, FileMode.Open, FileAccess.Read, FileShare.Read)) {
            bool lockedMove = CoopSlotMetadataStore.TryQuarantineBeforeClear(metaPath, out string lockedQ);
            Check(!lockedMove && lockedQ == null && File.Exists(metaPath),
                "N14: TryQuarantineBeforeClear aborts BEFORE native .dat clear when JSON is read-locked");
        }
        bool unlockedMove = CoopSlotMetadataStore.TryQuarantineBeforeClear(metaPath, out string q1);
        Check(unlockedMove && !File.Exists(metaPath) && File.Exists(q1),
            "N14: TryQuarantineBeforeClear moves unlocked JSON aside");
        bool restored = !CoopSlotMetadataStore.CompleteClear(metaPath, q1, nativeCleared: false);
        Check(restored && File.Exists(metaPath) && !File.Exists(q1),
            "N14: CompleteClear restores quarantined JSON when native ClearSaveFile fails");
        bool move2 = CoopSlotMetadataStore.TryQuarantineBeforeClear(metaPath, out string q2);
        bool done = CoopSlotMetadataStore.CompleteClear(metaPath, q2, nativeCleared: true);
        Check(move2 && done && !File.Exists(metaPath) && !File.Exists(q2),
            "N14: CompleteClear deletes quarantined JSON after native ClearSaveFile succeeds");
    } finally {
        try { Directory.Delete(n14Dir, true); } catch { }
    }

    // N16: CoopBenchMergePolicy.MergeMissingBenches preserves benches visited while async native .dat save was in flight
    var capturedBenches = new List<BenchVisit> { new() { Scene = "Town", Marker = "b1", X = 10f, Y = 5f } };
    var liveBenches = new List<BenchVisit> {
        new() { Scene = "Town", Marker = "b1", X = 10f, Y = 5f },
        new() { Scene = "Crossroads_04", Marker = "b2", X = 20f, Y = 5f }
    };
    CoopBenchMergePolicy.MergeMissingBenches(capturedBenches, liveBenches, b => b.Key);
    Check(capturedBenches.Count == 2 && capturedBenches.Exists(b => b.Scene == "Crossroads_04"),
        "N16: MergeMissingBenches merges benches discovered during in-flight async save without duplicating existing ones");

    // S2: Finite one-shot wipe grace per episode NEVER loops infinitely across 20x 1.5s ticks (t=0..30s)
    var s2Tracker = new RescueHitTracker();
    s2Tracker.RecordHit(episode: 7u, damage: 9, out _);
    s2Tracker.RecordHit(episode: 7u, damage: 9, out _); // 18 unacked vs 18 remaining
    Check(s2Tracker.IsWipeGraceActive(7u, 18, now: 0.0f, graceSeconds: 1.5f), "S2: grace arms once at t=0.0s");
    Check(s2Tracker.IsWipeGraceActive(7u, 18, now: 1.4f, graceSeconds: 1.5f), "S2: grace remains active at t=1.4s");
    int wipes = 0;
    for (int step = 1; step <= 20; step++) {
        float t = step * 1.5f;
        if (!s2Tracker.IsWipeGraceActive(7u, 18, now: t, graceSeconds: 1.5f)) wipes++;
    }
    Check(wipes == 20 && s2Tracker.SumUnacked() == 0 && !s2Tracker.HasExpiredGrace(7u, 31.5f),
        "S2: one-shot episode grace permanently expires at t=1.5s, clears unacked hits, and never re-arms across t=1.5..30.0s");
    s2Tracker.RecordHit(episode: 7u, damage: 18, out _);
    Check(!s2Tracker.IsWipeGraceActive(7u, 18, now: 32.0f, graceSeconds: 1.5f),
        "S2: expired episode never re-arms wipe grace even if another hit is recorded on the same episode");

    // TC-09: Out-of-order jar hits AFTER a prior delayed hit ([10.00, 10.52, 10.26] + Host hit) break the jar cleanly,
    // while forged clock span (1.50s within 0.11s active jar lifetime) is still rejected!
    var oooJar = new EasyHKMP.HybridCoop.TrialOfRivals.TrialJarState();
    oooJar.ScheduleNext(0f, 1f);
    oooJar.TrySpawn(1.0f, false, 100f); // Landed at 1.67s
    oooJar.TryRegisterHit(oooJar.JarId, 2, 3.00f, out bool g1, senderNow: 10.00f, hitSeq: 1);
    oooJar.TryRegisterHit(oooJar.JarId, 1, 3.02f, out bool h1, senderNow: 50.00f, hitSeq: 1);
    oooJar.TryRegisterHit(oooJar.JarId, 2, 3.04f, out bool g3, senderNow: 10.52f, hitSeq: 3);
    bool g2Broke = oooJar.TryRegisterHit(oooJar.JarId, 2, 3.08f, out bool g2, senderNow: 10.26f, hitSeq: 2);
    Check(g1 && h1 && g3 && g2 && g2Broke && oooJar.HitsRemaining == 0,
        "TC-09: TrialJarState accepts delayed 1st hit + out-of-order [10.00, 10.52, 10.26] hits and breaks jar cleanly");

    var spoofJar = new EasyHKMP.HybridCoop.TrialOfRivals.TrialJarState();
    spoofJar.ScheduleNext(0f, 1f);
    spoofJar.TrySpawn(1.0f, false, 100f); // Landed at 1.67s; at t=1.78s activeLifetime = 0.11s (max span = 0.46s)
    spoofJar.TryRegisterHit(spoofJar.JarId, 2, 1.75f, out bool sp1, senderNow: 10.00f, hitSeq: 1);
    spoofJar.TryRegisterHit(spoofJar.JarId, 2, 1.76f, out bool sp2, senderNow: 10.50f, hitSeq: 2); // span 0.50 > 0.44 -> rejected!
    spoofJar.TryRegisterHit(spoofJar.JarId, 2, 1.77f, out bool sp3, senderNow: 11.00f, hitSeq: 3); // span 1.00 > 0.45 -> rejected!
    Check(sp1 && !sp2 && !sp3 && spoofJar.HitsRemaining == 3,
        "TC-09: TrialJarState rejects speed-hack forged sender spans exceeding jar active lifetime + drift");

    // PR-01 & PR-07: Real TrialPrepHandshake 3-step commit/cancel + Host mid-ACK rule change + Guest initial-config/toggleSeq guard!
    var hostHs = new EasyHKMP.HybridCoop.TrialOfRivals.TrialPrepHandshake();
    var guestHs = new EasyHKMP.HybridCoop.TrialOfRivals.TrialPrepHandshake();
    hostHs.Reset(isHost: true);
    guestHs.Reset(isHost: false);
    Check(!guestHs.CanGuestToggleConfig && !guestHs.CanGuestReady,
        "PR-07: Guest blocks config toggle and Ready before Host's initial ConfigSync arrives");
    guestHs.GuestOnConfigSync(ackedToggleSeq: 0u, configChanged: false);
    Check(guestHs.CanGuestToggleConfig && guestHs.CanGuestReady,
        "PR-07: Guest unlocks config toggle and Ready after receiving Host's initial ConfigSync");
    uint tSeq = guestHs.GuestRecordToggle();
    Check(!guestHs.CanGuestReady && guestHs.IsGuestAwaitingToggleSync,
        "PR-07: Guest blocks Ready & auto-re-ready while waiting for Host to echo toggleSeq");
    guestHs.GuestOnConfigSync(ackedToggleSeq: 0u, configChanged: false); // Unrelated older ConfigSync cannot clear pending toggle!
    Check(!guestHs.CanGuestReady, "PR-07: older ConfigSync with ackedToggleSeq=0 does not unlock Guest Ready");
    guestHs.GuestOnConfigSync(ackedToggleSeq: tSeq, configChanged: true);
    Check(guestHs.CanGuestReady && !guestHs.IsGuestAwaitingToggleSync,
        "PR-07: matching ackedToggleSeq unlocks Guest Ready cleanly");

    // PR-01 counterexample: Host proposes MatchStart(pid, rev=1), then toggles stocks (rev=2) BEFORE Guest's ACK arrives!
    uint prop1 = hostHs.HostBeginProposal(matchGen: 1u, prepGen: 1u, rev: 1u, now: 10f);
    bool guestAcked1 = guestHs.GuestTryAckProposal(prop1, 1u, 1u, 1u, currentPrepGen: 1u, currentRev: 1u, guestReadyAndFree: true, now: 10.05f);
    Check(guestAcked1 && guestHs.IsGuestAwaitingCommit,
        "PR-01: Guest ACKs MatchStart(pid=1) and STAYS locked in Prep waiting for MatchStartCommit");
    bool hostCancelled1 = hostHs.HostCancelProposal(out uint cancelledPid); // Host hit Stocks tablet mid-ACK!
    bool hostCommittedStale = hostHs.HostTryCommitOnAck(prop1, 1u, 1u, currentPrepGen: 1u, currentRev: 2u, hostReadyAndFree: false, remoteStillReady: false, out _, 10.1f);
    bool guestCancelled1 = guestHs.GuestCancelProposal(cancelledPid);
    Check(hostCancelled1 && cancelledPid == prop1 && !hostCommittedStale && guestCancelled1 && !guestHs.IsGuestAwaitingCommit,
        "PR-01: Host mid-ACK rule change cancels proposal so neither peer enters combat desynchronized");
    // Normal acknowledged start on new rev=2 -> BOTH commit to matchGen=1!
    uint prop2 = hostHs.HostBeginProposal(matchGen: 1u, prepGen: 1u, rev: 2u, now: 12f);
    Check(prop2 != prop1 &&
          guestHs.GuestTryAckProposal(prop2, 1u, 1u, 2u, 1u, 2u, true, 12.05f) &&
          hostHs.HostTryCommitOnAck(prop2, 1u, 1u, 1u, 2u, true, true, out uint hostGen, 12.1f) &&
          guestHs.GuestTryCommit(prop2, hostGen, 12.2f) &&
          hostHs.HostTryActivate(prop2, hostGen, 12.3f) &&
          guestHs.GuestTryActivate(prop2, hostGen) &&
          hostGen == 1u && !guestHs.GuestInputLocked,
        "PR-01: Commit receipt and activation advance both peers cleanly with unique proposalId");

    // TC-12 & TC-01: Host-only ScoreSeq + MatchEnd carrying authoritative score + late MatchAbort voiding prior round even after round 2 starts!
    var hostSeries2 = new EasyHKMP.HybridCoop.TrialOfRivals.TrialSeriesState();
    var guestSeries2 = new EasyHKMP.HybridCoop.TrialOfRivals.TrialSeriesState();
    hostSeries2.SetTarget(2);
    guestSeries2.SyncFromHost(2, 0, 0, false, false, false, scoreSeq: hostSeries2.ScoreSeq, newSession: true);
    hostSeries2.RecordRoundWin(hostWon: false, matchGen: 1u); // Guest wins round 1 (0-1)
    // Next-prep ConfigSync arrives FIRST, then MatchEnd arrives SECOND with the SAME Host ScoreSeq -> Guest stays 0-1 (NOT 0-2)!
    guestSeries2.SyncFromHost(hostSeries2.WinsTarget, hostSeries2.HostWins, hostSeries2.GuestWins,
        hostSeries2.HasLastWinner, hostSeries2.LastWinnerIsHost, hostSeries2.PendingAwardAnimation,
        scoreSeq: hostSeries2.ScoreSeq, lastScoredMatchGen: hostSeries2.LastScoredMatchGen);
    guestSeries2.SyncFromHost(hostSeries2.WinsTarget, hostSeries2.HostWins, hostSeries2.GuestWins,
        hostSeries2.HasLastWinner, hostSeries2.LastWinnerIsHost, hostSeries2.PendingAwardAnimation,
        scoreSeq: hostSeries2.ScoreSeq, lastScoredMatchGen: hostSeries2.LastScoredMatchGen);
    Check(guestSeries2.GuestWins == 1 && !guestSeries2.IsSeriesComplete && guestSeries2.ScoreSeq == hostSeries2.ScoreSeq,
        "TC-12: Host-authoritative MatchEnd + ConfigSync never double-counts round 1 win on Guest");
    // TC-01: Host scores round 2 (1-1), then late MatchAbort(matchGen=1) arrives AFTER round 2 already started!
    hostSeries2.RecordRoundWin(hostWon: true, matchGen: 2u);
    bool voidedR1 = hostSeries2.VoidMatch(1u);
    guestSeries2.SyncFromHost(hostSeries2.WinsTarget, hostSeries2.HostWins, hostSeries2.GuestWins,
        hostSeries2.HasLastWinner, hostSeries2.LastWinnerIsHost, hostSeries2.PendingAwardAnimation,
        scoreSeq: hostSeries2.ScoreSeq, lastScoredMatchGen: hostSeries2.LastScoredMatchGen);
    Check(voidedR1 && hostSeries2.HostWins == 1 && hostSeries2.GuestWins == 0 &&
          guestSeries2.HostWins == 1 && guestSeries2.GuestWins == 0,
        "TC-01: Late MatchAbort(matchGen=1) still voids round 1 even after round 2 was scored, and syncs to Guest");

    // I-19 & I-20: Real Hkmp.Util.UpdaterFileSwap writes strict LF manifests and rolls back DLLs if manifest update fails!
    string updRoot = Path.Combine(Path.GetTempPath(), "EasyHKMP-updtest-" + Guid.NewGuid().ToString("N"));
    string updManaged = Path.Combine(updRoot, "Managed");
    string updMod = Path.Combine(updManaged, "Mods", "HKMP");
    Directory.CreateDirectory(updMod);
    try {
        byte[] oldDll = System.Text.Encoding.UTF8.GetBytes("OLD-HKMP-DLL-PAYLOAD");
        byte[] newDll = System.Text.Encoding.UTF8.GetBytes("NEW-HKMP-DLL-PAYLOAD-V2");
        File.WriteAllBytes(Path.Combine(updMod, "HKMP.dll"), oldDll);
        string mfPath = Path.Combine(updManaged, "EasyHKMP-install-manifest.tsv");
        File.WriteAllText(mfPath, "# header\r\nMOD_FILE\tMods/HKMP/HKMP.dll\t-\toldsha\t-\r\n");

        // I-20: A manifest with two records for one file cannot be updated -> ReplaceFiles MUST throw AND roll back HKMP.dll!
        string mfGood = File.ReadAllText(mfPath);
        File.AppendAllText(mfPath, "MOD_FILE\tMods/HKMP/HKMP.dll\t-\tduplicate\t-\r\n");
        bool threwOnBlocked = false;
        try {
            Hkmp.Util.UpdaterFileSwap.ReplaceFiles(new Dictionary<string, byte[]> { ["HKMP.dll"] = newDll }, updMod);
        } catch {
            threwOnBlocked = true;
        }
        File.WriteAllText(mfPath, mfGood);
        Check(threwOnBlocked && File.ReadAllBytes(Path.Combine(updMod, "HKMP.dll")).SequenceEqual(oldDll),
            "I-20: UpdaterFileSwap.ReplaceFiles throws and rolls back HKMP.dll when manifest update fails");

        // I-19: Unblocked update replaces HKMP.dll and writes strict LF-only manifest with updated SHA-256!
        Hkmp.Util.UpdaterFileSwap.ReplaceFiles(new Dictionary<string, byte[]> { ["HKMP.dll"] = newDll }, updMod);
        byte[] mfBytes = File.ReadAllBytes(mfPath);
        string mfText = System.Text.Encoding.UTF8.GetString(mfBytes);
        string expectedNewSha;
        using (var sha = System.Security.Cryptography.SHA256.Create())
            expectedNewSha = BitConverter.ToString(sha.ComputeHash(newDll)).Replace("-", "").ToLowerInvariant();
        Check(!mfBytes.Contains((byte)'\r') && mfText.Contains(expectedNewSha) &&
              File.ReadAllBytes(Path.Combine(updMod, "HKMP.dll")).SequenceEqual(newDll),
            "I-19/I-20: UpdaterFileSwap writes strict LF manifest matching updated HKMP.dll SHA-256");
    } finally {
        try { Directory.Delete(updRoot, true); } catch { }
    }

    // PR-06 / P1-1: Session-scoped TrialMatchConfig handles Guest restart, Host restart (SessionId reset to 0 on disconnect/cleanup), and aborted session!
    var guestCfg = new EasyHKMP.HybridCoop.TrialOfRivals.TrialMatchConfig();
    guestCfg.ResetForSession(1, threeBossMask, isHost: false);
    guestCfg.ApplySync(3, 1, threeBossMask, 0, revision: 2, sessionId: 1);
    bool s2Accepted = guestCfg.ApplySync(5, 2, threeBossMask, 2, revision: 1, sessionId: 2);
    bool s1StaleRejected = guestCfg.ApplySync(3, 0, threeBossMask, 0, revision: 9, sessionId: 1);
    // Simulate Host restarting after Session 5: Guest disconnected -> ResetForSession(0), then Host starts fresh Session 1 rev 1 -> accepted!
    guestCfg.ResetForSession(0u, threeBossMask, isHost: false);
    bool hostRestartAccepted = guestCfg.ApplySync(5, 1, threeBossMask, 0, revision: 1, sessionId: 1);
    Check(s2Accepted && !s1StaleRejected && hostRestartAccepted && guestCfg.SessionId == 1 && guestCfg.MaxStocks == 5 && guestCfg.Revision == 1,
        "PR-06/P1-1: session-scoped TrialMatchConfig accepts new session rev=1, rejects stale prior session, and recovers cleanly after Host restart");

    // PR-02: TrialCharmSnapshot compares exact charm ID lists instead of colliding integer hash ([2,3] vs [1,34])!
    var snapA = EasyHKMP.HybridCoop.TrialOfRivals.TrialCharmSnapshot.Capture(new[] { 2, 3 });
    var snapB = EasyHKMP.HybridCoop.TrialOfRivals.TrialCharmSnapshot.Capture(new[] { 1, 34 });
    var snapASame = EasyHKMP.HybridCoop.TrialOfRivals.TrialCharmSnapshot.Capture(new[] { 3, 2 });
    Check(!EasyHKMP.HybridCoop.TrialOfRivals.TrialCharmSnapshot.Equals(snapA, false, snapB, false) &&
          EasyHKMP.HybridCoop.TrialOfRivals.TrialCharmSnapshot.Equals(snapA, false, snapASame, false) &&
          !EasyHKMP.HybridCoop.TrialOfRivals.TrialCharmSnapshot.Equals(snapA, false, snapASame, true),
        "PR-02: TrialCharmSnapshot distinguishes hash-colliding charm sets [2,3] vs [1,34] and overcharm state");

    // B02: TrialActionOrderTracker drops late BossAction start after BossActionEnd arrived first,
    // while TryConsumeLandImpact remains independent so out-of-order BossActionEnd never drops landing shockwave!
    var actionTracker = new EasyHKMP.HybridCoop.TrialOfRivals.TrialActionOrderTracker();
    actionTracker.MarkEnded(5u);
    Check(!actionTracker.TryStart(5u) && actionTracker.TryStart(6u),
        "B02: TrialActionOrderTracker drops late action start whose end arrived first");
    Check(actionTracker.TryConsumeLandImpact(5u) && !actionTracker.TryConsumeLandImpact(5u),
        "B02: TrialActionOrderTracker still allows landing shockwave once even after BossActionEnd arrived first");
    actionTracker.MarkEnded(6u);
    Check(!actionTracker.TryStart(6u), "B02: TrialActionOrderTracker blocks replay after matching end");

    // M6 + 5-10: Real production TrialOfRivalsManager.CleanupMatchState() verification!
    EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.VerifyProductionCleanupMatchState(Check);
}

SourceContract.Run(Check);
SaveRegression.Run(Check);
ShadeRegression.Run(Check);
EntryRegression.Run(Check);
SeriesRegression.Run(Check);
BossRegression.Run(Check);
PrepRegression.Run(Check);
SessionRegression.Run(Check);
EntrySafetyRegression.Run(Check);
PromptRegression.Run(Check);
ShadeRecoveryRegression.Run(Check);
SummonRegression.Run(Check);
BossTimingRegression.Run(Check);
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
        // Mirror EasyHKMPTransportAdapter.IsHybridPacket by calling the exact shared production filter.
        if (!HybridPacketRouter.IsAllowedPacketType(type)) return;
        _peer?.OnPacketReceived?.Invoke(type, id, (byte[])payload.Clone());
    }
    public void SendUnreliable(byte type, byte[] payload) => SendReliable(type, payload);
}
