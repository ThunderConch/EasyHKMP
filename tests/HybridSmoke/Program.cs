
using System;
using EasyHKMP.HybridCoop.Core;

using EasyHKMP.HybridCoop.Exploration;

// These Unity entry points have doubles in this assembly. Check their wiring separately.
static string RuntimeSource(string name) {
    using var stream = typeof(Program).Assembly.GetManifestResourceStream(name);
    using var reader = new System.IO.StreamReader(stream!);
    return reader.ReadToEnd();
}
Check(RuntimeSource("EasyHKMPTransportAdapter.cs").Contains("const string ProtocolVersion = \"shade-13\";"),
    "R7: client and server must use this release channel");
string arenaSource = RuntimeSource("BossArenaDetector.cs");
Check(arenaSource.Contains("return !HasLiveRegularBoss(scene, refresh: true);") &&
      arenaSource.Contains("if (refresh || scene.handle != _cachedSceneHandle"),
    "R7: victory bypasses cached boss scans even on the same frame");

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

    // ---- Zero-Base Audit Shared Regression Tests ----
    foreach (HybridPacketId pid in Enum.GetValues<HybridPacketId>()) {
        Check(HybridTransportRelay.ShouldAcceptPacketType((byte)pid),
            $"transport relay accepts {pid} ({(byte)pid})");
    }
    Check(!HybridTransportRelay.ShouldAcceptPacketType(208),
        "shade branch transport relay rejects unallocated 208");

    // GrimmBanish Carefree Melody preservation
    Check(GrimmBanishPolicy.ShouldRemoveGrimmchild(1) && GrimmBanishPolicy.ShouldRemoveGrimmchild(4),
        "grimm banish policy: removes Grimmchild at levels 1-4");
    Check(!GrimmBanishPolicy.ShouldRemoveGrimmchild(5),
        "grimm banish policy: preserves Carefree Melody (grimmChildLevel == 5) on restore");

    // PickupRewardResolver persisted reward kind
    var storedRewards = new Dictionary<string, int> { ["Room/Item"] = 3 };
    Check(PickupRewardResolver.Resolve("Room/Item", storedRewards, 4, r => r == 0 || r == 3) == 3 &&
          PickupRewardResolver.Resolve("Room/Legacy", storedRewards, 4, r => r == 2) == 2 &&
          PickupRewardResolver.Resolve("Room/Ambiguous", storedRewards, 4, _ => true) == -1,
        "pickup reward resolver: uses persisted reward kind (3), single legacy match (2), and returns -1 on ambiguous multi-match (N02)");

    // RoyalCharmPolicy (N03) & GivenAwayItemPolicy (N06)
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

    // AudioRevivePolicies parity (FallenMaskPolicy + HitHeadroomState)
    Check(!FallenMaskPolicy.ShouldResetPose(visible: true, targetMatches: true, down: true, arriving: true, rising: true),
        "FallenMaskPolicy: preserves rising pose during local 0.45s SoulReturn arrival");
    Check(FallenMaskPolicy.ShouldResetPose(visible: true, targetMatches: true, down: true, arriving: false, rising: true),
        "FallenMaskPolicy: resets stale rising pose on fresh downed episode");
    var hr = new HitHeadroomState();
    Check(hr.TryAttenuate(isConnected: true, sameVoice: false, currentVolume: 1.0f, out float att) &&
          Math.Abs(att - HitHeadroomState.Headroom) < 1e-4f &&
          hr.TryRestore(att, out float rest) && Math.Abs(rest - 1.0f) < 1e-4f,
        "HitHeadroomState: attenuates 0.54f while connected and restores original gain cleanly");

    // MonotonicSequenceGate (HostConfig / RoomNotice)
    var seqGate = new MonotonicSequenceGate();
    Check(seqGate.TryAccept(2) && !seqGate.TryAccept(1) && !seqGate.TryAccept(2) && seqGate.TryAccept(3),
        "host config sequence gate: drops stale/duplicate sequence numbers cleanly");
    seqGate.Reset();
    Check(seqGate.TryAccept(1), "host config sequence gate: accepts fresh sequence after disconnect reset");

    // ShadeEpisodeTracker same-scene re-death
    var shadeTracker = new ShadeEpisodeTracker();
    uint firstShadeId = shadeTracker.Observe("Crossroads_10", 10f, 5f);
    shadeTracker.NotifyLocalDeath();
    uint secondShadeId = shadeTracker.Observe("Crossroads_10", 10.1f, 5.0f);
    Check(secondShadeId > firstShadeId && !shadeTracker.MatchesActiveShade("Crossroads_10", firstShadeId) &&
          shadeTracker.MatchesActiveShade("Crossroads_10", secondShadeId),
        "shade episode tracker: rejects stale clear packet after same-scene re-death");

    // CoopInput chat gating, exclusive prompt arbitration, same-frame dedupe, tap-vs-hold G cache, Down+QuickMap suppression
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

        CoopInput.UseTapReleaseForCarryKey = true;
        UnityEngine.Time.frameCount = 44;
        UnityEngine.Time.unscaledTime = 10.0f;
        UnityEngine.Input.key = UnityEngine.KeyCode.G;
        UnityEngine.Input.keyUp = UnityEngine.KeyCode.None;
        Check(!CoopInput.CarryPressed(), "CoopInput: initial G press does not immediately trigger Carry in tap mode");
        UnityEngine.Time.frameCount = 45;
        UnityEngine.Time.unscaledTime = 10.30f;
        UnityEngine.Input.key = UnityEngine.KeyCode.None;
        UnityEngine.Input.keyUp = UnityEngine.KeyCode.G;
        Check(!CoopInput.CarryPressed(), "CoopInput: G held >= 0.22s does not trigger Carry");
        UnityEngine.Time.frameCount = 46;
        UnityEngine.Time.unscaledTime = 11.0f;
        UnityEngine.Input.key = UnityEngine.KeyCode.G;
        UnityEngine.Input.keyUp = UnityEngine.KeyCode.None;
        CoopInput.CarryPressed();
        UnityEngine.Time.frameCount = 47;
        UnityEngine.Time.unscaledTime = 11.10f;
        UnityEngine.Input.key = UnityEngine.KeyCode.None;
        UnityEngine.Input.keyUp = UnityEngine.KeyCode.G;
        bool tapFirst = CoopInput.CarryPressed();
        bool tapSecond = CoopInput.CarryPressed();
        CoopInput.ConsumeCarry();
        bool tapAfterConsume = CoopInput.CarryPressed();
        Check(tapFirst && tapSecond && !tapAfterConsume,
            "CoopInput: short G tap (<0.22s) caches across same-frame readers and clears on ConsumeCarry (5-02)");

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

    // ---- 4th Audit (325471d) Shared Regression Suite ----
    Check(GrimmBanishPolicy.ShouldSkipCharm40Grant(destroyedNightmareLantern: true, grimmChildLevel: 3) &&
          !GrimmBanishPolicy.ShouldSkipCharm40Grant(destroyedNightmareLantern: true, grimmChildLevel: 5) &&
          !GrimmBanishPolicy.ShouldSkipCharm40Grant(destroyedNightmareLantern: false, grimmChildLevel: 3),
        "N11: GrimmBanishPolicy blocks late gotCharm_40 grant only when banished without Carefree Melody");

    var mergedBenches = new List<string> { "Town|bench" };
    var untouchedPickups = new List<string> { "Crossroads_01|SavedMask" };
    CoopBenchMergePolicy.ApplyBenchOnly(mergedBenches, new[] { "Town|bench", "Crossroads_04|Bench" });
    Check(mergedBenches.Count == 2 && mergedBenches[1] == "Crossroads_04|Bench" && untouchedPickups.Count == 1,
        "N13: CoopBenchMergePolicy updates bench visits without touching uncommitted pickups");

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

    int dispatchedCount = 0;
    foreach (HybridPacketId pid in Enum.GetValues(typeof(HybridPacketId))) {
        byte raw = (byte)pid;
        Check(EasyHKMP.HybridCoop.EasyHKMPTransportDispatch.ShouldSendOutgoing(true, raw) &&
              EasyHKMP.HybridCoop.EasyHKMPTransportDispatch.ShouldRelayPacket(raw) &&
              EasyHKMP.HybridCoop.EasyHKMPTransportDispatch.DispatchIncoming(true, 1, 1, raw, new byte[] { raw }, (_, _, _) => dispatchedCount++),
            $"R8: EasyHKMPTransportDispatch accepts {pid} ({raw}) across send/relay/incoming");
    }
    Check(dispatchedCount == Enum.GetValues(typeof(HybridPacketId)).Length &&
          !EasyHKMP.HybridCoop.EasyHKMPTransportDispatch.ShouldSendOutgoing(true, 209) &&
          !EasyHKMP.HybridCoop.EasyHKMPTransportDispatch.ShouldRelayPacket(209) &&
          !EasyHKMP.HybridCoop.EasyHKMPTransportDispatch.DispatchIncoming(true, 1, 1, 209, new byte[] { 1 }, (_, _, _) => dispatchedCount++),
        "R8: EasyHKMPTransportDispatch rejects unallocated packet ID 209");

    // ---- 68e404e Re-Audit Shared Regression Suite (D20/M15, N14, N15, N16, S2, I-19/I-20) ----
    TransportHarness.Verify(Check);
    foreach (HybridPacketId pid in Enum.GetValues(typeof(HybridPacketId))) {
        byte raw = (byte)pid;
        int relayed = 0, incoming = 0;
        bool okRelay = EasyHKMP.HybridCoop.EasyHKMPTransportDispatch.RelayPacket(raw, true, () => relayed++);
        bool okIn = EasyHKMP.HybridCoop.EasyHKMPTransportDispatch.DispatchIncoming(
            true, 7, 7, raw, new byte[] { 4 }, (_, _, _) => incoming++);
        Check(okRelay && okIn && relayed == 1 && incoming == 1,
            $"R8: EasyHKMPTransportDispatch enqueues exactly once for {pid} ({raw}) across relay/incoming");
    }
    int rejectedEnqueues = 0;
    foreach (byte badId in new byte[] { 199, 208, 209 }) {
        bool r1 = EasyHKMP.HybridCoop.EasyHKMPTransportDispatch.RelayPacket(badId, true, () => rejectedEnqueues++);
        bool i1 = EasyHKMP.HybridCoop.EasyHKMPTransportDispatch.DispatchIncoming(
            true, 7, 7, badId, new byte[] { 1 }, (_, _, _) => rejectedEnqueues++);
        Check(!r1 && !i1, $"R8: EasyHKMPTransportDispatch drops unallocated ID {badId}");
    }
    EasyHKMP.HybridCoop.EasyHKMPTransportDispatch.RelayPacket(200, false, () => rejectedEnqueues++);
    EasyHKMP.HybridCoop.EasyHKMPTransportDispatch.DispatchIncoming(true, 7, 8, 200, new byte[] { 1 }, (_, _, _) => rejectedEnqueues++);
    Check(rejectedEnqueues == 0, "R8: EasyHKMPTransportDispatch rejects invalid pairs, wrong senders and bad IDs");

    // N15: BossSettings server-side monotonic seq extraction (seq 12 accepted, stale seq 11 rejected, [0xFF, 0xFE] room notice ignored)
    byte[] MakeBossSettings(bool share, uint seq) {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        bw.Write(1.5f); bw.Write(1.0f); bw.Write(false); bw.Write(false); bw.Write(share); bw.Write(seq);
        return ms.ToArray();
    }
    var n15Gate = new MonotonicSequenceGate();
    bool ex12 = EasyHKMP.HybridCoop.EasyHKMPTransportDispatch.TryExtractHostShareFieldEnemies(
        (byte)HybridPacketId.BossSettings, MakeBossSettings(true, 12u), out bool share12, out uint seq12);
    Check(ex12 && share12 && seq12 == 12u && n15Gate.TryAccept(seq12),
        "N15: server extracts and accepts newer seq=12 ShareFieldEnemies=ON");
    bool ex11 = EasyHKMP.HybridCoop.EasyHKMPTransportDispatch.TryExtractHostShareFieldEnemies(
        (byte)HybridPacketId.BossSettings, MakeBossSettings(false, 11u), out bool share11, out uint seq11);
    Check(ex11 && !share11 && seq11 == 11u && !n15Gate.TryAccept(seq11),
        "N15: server rejects stale out-of-order seq=11 ShareFieldEnemies=OFF");
    Check(!EasyHKMP.HybridCoop.EasyHKMPTransportDispatch.TryExtractHostShareFieldEnemies(
        (byte)HybridPacketId.BossSettings, new byte[] { 0xFF, 0xFE, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }, out _, out _),
        "N15: server ignores [0xFF, 0xFE] room-latch notices when syncing HybridShareFieldEnemies");

    // N14: CoopSlotMetadataStore quarantines JSON before native clear, aborts if locked, restores on native fail, deletes on native success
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

    // N16: CoopBenchMergePolicy.MergeMissingBenches preserves benches discovered during in-flight async save
    var capturedBenches = new List<BenchVisit> { new() { Scene = "Town", Marker = "b1", X = 10f, Y = 5f } };
    var liveBenches = new List<BenchVisit> {
        new() { Scene = "Town", Marker = "b1", X = 10f, Y = 5f },
        new() { Scene = "Crossroads_04", Marker = "b2", X = 20f, Y = 5f }
    };
    CoopBenchMergePolicy.MergeMissingBenches(capturedBenches, liveBenches, b => b.Key);
    Check(capturedBenches.Count == 2 && capturedBenches.Exists(b => b.Scene == "Crossroads_04"),
        "N16: MergeMissingBenches merges benches discovered during in-flight async save without duplicating existing ones");

    // S2: Finite one-shot wipe grace per episode NEVER loops infinitely across 20x 1.5s ticks and never re-arms
    var s2Tracker = new RescueHitTracker();
    s2Tracker.RecordHit(episode: 7u, damage: 9, out _);
    s2Tracker.RecordHit(episode: 7u, damage: 9, out _);
    Check(s2Tracker.IsWipeGraceActive(7u, 18, now: 0.0f, graceSeconds: 1.5f), "S2: grace arms once at t=0.0s");
    Check(s2Tracker.IsWipeGraceActive(7u, 18, now: 1.4f, graceSeconds: 1.5f), "S2: grace remains active at t=1.4s");
    int wipes = 0;
    for (int step = 1; step <= 20; step++) {
        if (!s2Tracker.IsWipeGraceActive(7u, 18, now: step * 1.5f, graceSeconds: 1.5f)) wipes++;
    }
    Check(wipes == 20 && s2Tracker.SumUnacked() == 0 && !s2Tracker.HasExpiredGrace(7u, 31.5f),
        "S2: one-shot episode grace permanently expires at t=1.5s, clears unacked hits, and never re-arms across t=1.5..30.0s");
    s2Tracker.RecordHit(episode: 7u, damage: 18, out _);
    Check(!s2Tracker.IsWipeGraceActive(7u, 18, now: 32.0f, graceSeconds: 1.5f),
        "S2: expired episode never re-arms wipe grace even if another hit is recorded on the same episode");

    // I-19 / I-20: UpdaterFileSwap rolls back HKMP.dll when manifest update fails and writes strict LF when succeeding
    string updRoot = Path.Combine(Path.GetTempPath(), "EasyHKMP-updtest-" + Guid.NewGuid().ToString("N"));
    string updManaged = Path.Combine(updRoot, "Managed");
    string updMod = Path.Combine(updManaged, "Mods", "HKMP");
    Directory.CreateDirectory(updMod);
    try {
        byte[] oldDllBytes = System.Text.Encoding.ASCII.GetBytes("OLD-HKMP-DLL-CONTENT");
        byte[] newDllBytes = System.Text.Encoding.ASCII.GetBytes("NEW-HKMP-DLL-CONTENT");
        string dllPath = Path.Combine(updMod, "HKMP.dll");
        string mfPath = Path.Combine(updManaged, "EasyHKMP-install-manifest.tsv");
        File.WriteAllBytes(dllPath, oldDllBytes);
        File.WriteAllText(mfPath, "# manifest\nMOD_FILE\tMods/HKMP/HKMP.dll\t-\toldsha\t-\n");
        // Two records for one file cannot be updated.
        string mfGood = File.ReadAllText(mfPath);
        File.AppendAllText(mfPath, "MOD_FILE\tMods/HKMP/HKMP.dll\t-\tduplicate\t-\n");
        bool threw = false;
        try {
            Hkmp.Util.UpdaterFileSwap.ReplaceFiles(new Dictionary<string, byte[]> { ["HKMP.dll"] = newDllBytes }, updMod);
        } catch (InvalidDataException) {
            threw = true;
        }
        Check(threw && File.ReadAllBytes(dllPath).SequenceEqual(oldDllBytes) && File.ReadAllText(mfPath).Contains("oldsha"),
            "I-20: UpdaterFileSwap.ReplaceFiles throws and rolls back HKMP.dll when manifest update fails");
        File.WriteAllText(mfPath, mfGood);
        Hkmp.Util.UpdaterFileSwap.ReplaceFiles(new Dictionary<string, byte[]> { ["HKMP.dll"] = newDllBytes }, updMod);
        byte[] mfBytes = File.ReadAllBytes(mfPath);
        bool hasCr = Array.IndexOf(mfBytes, (byte)'\r') >= 0;
        string expectedNewSha;
        using (var sha = System.Security.Cryptography.SHA256.Create())
            expectedNewSha = BitConverter.ToString(sha.ComputeHash(newDllBytes)).Replace("-", "").ToLowerInvariant();
        Check(!hasCr && File.ReadAllBytes(dllPath).SequenceEqual(newDllBytes) &&
              System.Text.Encoding.UTF8.GetString(mfBytes).Contains(expectedNewSha),
            "I-19/I-20: UpdaterFileSwap writes strict LF manifest matching updated HKMP.dll SHA-256");
    } finally {
        try { Directory.Delete(updRoot, true); } catch { }
    }
}

SourceContract.Run(Check);
SaveRegression.Run(Check);
ShadeRegression.Run(Check);
PromptRegression.Run(Check);
ShadeRecoveryRegression.Run(Check);
SummonRegression.Run(Check);
UpdateChannelRegression.Run(Check);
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
        if (!HybridTransportRelay.ShouldAcceptPacketType(type)) return;
        _peer?.OnPacketReceived?.Invoke(type, id, (byte[])payload.Clone());
    }
    public void SendUnreliable(byte type, byte[] payload) => SendReliable(type, payload);
}
