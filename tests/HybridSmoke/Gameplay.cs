using System.Reflection;
using EasyHKMP.HybridCoop;
using EasyHKMP.HybridCoop.Core;
using EasyHKMP.HybridCoop.Exploration;
using EasyHKMP.HybridCoop.BossInstance;
using UnityEngine;
using UnityEngine.SceneManagement;
using Hkmp.Api.Client;

namespace EasyHKMP.HybridCoop {
    class EasyHKMPTransportAdapter(bool host) : IHybridTransport {
        public EasyHKMPTransportAdapter other;
        public bool IsHost=>host;
        public bool IsConnected=>other!=null;
        public ushort LocalPlayerId=>(ushort)(host?1:2);
        public ushort PartnerPlayerId=>other.LocalPlayerId;
        public string LocalSteamId=>LocalPlayerId.ToString();
        public bool SharesHkmpEnemies=>true;
        public bool IsSceneHost=true;
        public bool TrialPvpOverride;
        public void SetTrialPvpOverride(bool enabled)=>TrialPvpOverride=enabled;
        public EasyHKMPTransportAdapter ClientManager=>this;
        public IClientPlayer remote=new();
        public IClientPlayer GetPlayer(ushort id)=>remote;
        public event Action<byte,ushort,byte[]> OnPacketReceived;
        public event Action<ushort> OnPartnerDisconnected;
        readonly Queue<Action> inbox=new();
        public void SendReliable(byte id,byte[] bytes){
            var target=other;
            target.inbox.Enqueue(()=>target.OnPacketReceived(id,LocalPlayerId,bytes));
        }
        public void SendUnreliable(byte id,byte[] bytes)=>SendReliable(id,bytes);
        public void Read(){while(inbox.Count>0)inbox.Dequeue()();}
        public void Disconnect(){var id=PartnerPlayerId;other=null;OnPartnerDisconnected?.Invoke(id);}
    }
}

class Gameplay {
    readonly HeroController hero=new();
    readonly GameManager game=new();
    readonly HybridCoopManager coop=new();
    readonly CarryController carry=new();
    readonly BossSummonManager boss=new();
    readonly BossSummonUI ui=new();
    readonly EasyHKMPTransportAdapter net;
    string scene="Town";
    float scale=1;
    Gameplay(bool host){
        net=new(host);
        coop.Router=new(net);
        carry.Initialize(coop,net);
        boss.Initialize(net,coop.Router,ui,coop.Downed);
    }
    void Select(){
        HeroController.instance=hero;
        GameManager.instance=game;
        HybridCoopManager.Instance=coop;
        SceneManager.current=new Scene{name=scene};
        Time.timeScale=scale;
    }
    static void Call(object target,string method,params object[] args)=>
        target.GetType().GetMethod(method,BindingFlags.NonPublic|BindingFlags.Instance).Invoke(target,args);
    void Tick(KeyCode key=KeyCode.None,float dt=0){
        Select();
        Time.frameCount++;
        Input.key=key;
        Time.deltaTime=dt;
        net.Read();
        Call(carry,"Update");
        Call(carry,"LateUpdate");
        Call(boss,"Update");
        scale=Time.timeScale;
    }
    public static void Run(Action<bool,string> check){
        Gameplay h=new(true),g=new(false);
        h.net.other=g.net;g.net.other=h.net;
        void Mount(){h.Tick(KeyCode.G);g.Tick(KeyCode.G);h.Tick();g.Tick();}
        h.net.remote.PlayerObject.transform.position=new(5,0,0);
        Mount();
        check(h.coop.mounts==0 && !g.hero.controlReqlinquished,"cannot mount at a distance");
        h.net.remote.PlayerObject.transform.position=default;
        Mount();
        check(h.coop.mounts==1 && g.coop.mounts==1 && g.hero.controlReqlinquished &&
            !g.hero.gameObject.body.simulated && g.hero.transform.position.y==0.75f,"G offer, accept, rider lock, offset and mount effects");
        h.Tick(dt:11);check(h.hero.damage==0,"no early damage");
        check(h.coop.pressure <= 1f && h.coop.bursts == 0, "pressure rises before damage");
        h.Tick(dt:1);h.Tick(dt:5);g.Tick(dt:17);
        check(h.coop.bursts == 2 && g.coop.bursts == 2, "both peers show both timed bursts");
        check(h.hero.damage==2 && g.hero.damage==0,"only carrier takes damage at 12 and 17 seconds");
        h.hero.onGround=false;g.Tick(KeyCode.G);h.Tick();g.Tick();
        check(g.hero.controlReqlinquished && h.coop.drops==0,"airborne dismount waits");
        h.hero.onGround=true;h.Tick();g.Tick();
        check(!g.hero.controlReqlinquished && g.hero.gameObject.body.simulated && h.coop.drops==1 && g.coop.drops==1,"landing releases rider with both effects");
        check(Math.Abs(g.hero.transform.position.x - 0.83f) < 0.01f && g.hero.transform.position.y == 0,
            "rider lands beside the carrier at the measured tutorial floor depth");
        Mount();h.Tick(KeyCode.G);g.Tick();
        check(g.coop.drops==2 && !g.hero.controlReqlinquished,"carrier can dismount too");
        Mount();h.hero.hazardDeath=true;h.Tick();h.hero.hazardDeath=false;
        h.hero.transform.position=new(7,0,0);h.Tick();g.Tick();
        check(g.hero.damage==1 && g.hero.transform.position.x==7 && !g.hero.controlReqlinquished,"hazard sends rider to carrier platform with damage");
        h.hero.transform.position=g.hero.transform.position=default;h.net.remote.PlayerObject.transform.position=default;
        Mount();
        TransitionPoint.TransitionPoints.Add(new(){targetScene="Next",entryPoint="left1"});
        h.Select();
        On.GameManager.orig_BeginSceneTransition begin=(gm,i)=>gm.BeginSceneTransition(i);
        Call(h.carry,"OnBeginSceneTransition",begin,h.game,new GameManager.SceneLoadInfo{SceneName="Next",EntryGateName="left1"});
        g.Tick();
        check(g.game.pending?.SceneName=="Next" && g.game.pending.EntryGateName=="left1","rider follows a nearby valid gate");
        h.scene=g.scene="Next";h.Tick();g.Tick();
        check(g.hero.controlReqlinquished,"ride resumes on arrival");
        g.net.Disconnect();h.net.Disconnect();
        check(!g.hero.controlReqlinquished && g.hero.gameObject.body.simulated,"disconnect restores rider physics");

        h=new(true);g=new(false);h.net.other=g.net;g.net.other=h.net;
        h.Tick(KeyCode.B);g.Tick();
        check(g.ui.accept==null,"ordinary exit cannot offer a summon");
        var gate=new TransitionPoint{targetScene="Crossroads_10",entryPoint="left1"};
        TransitionPoint.TransitionPoints.Add(gate);
        gate.transform.position=new(6,0,0);
        h.Tick(KeyCode.B);g.Tick();check(g.ui.accept==null,"distant boss door ignored");
        gate.transform.position=default;
        h.Tick(KeyCode.B);g.Tick();g.ui.decline();h.Tick();
        check(h.game.pending==null && g.game.pending==null,"declining prevents travel");
        h.Tick(KeyCode.B);g.Tick();g.ui.accept();h.Tick();
        h.boss.CancelPendingRequest("cancel during ascent");h.scale=Time.timeScale;
        g.Select();g.boss.CancelPendingRequest("partner left");h.Tick();
        check(h.game.pending==null && h.scale==1 && !h.boss.HasActiveEncounter,"cancel during ascent restores time");
        h.Tick(KeyCode.B);g.Tick();g.ui.accept();h.Tick();
        check(h.coop.ascents==2 && h.game.pending==null && h.scale<0.001f,"ascent precedes teleport");
        Time.realtimeSinceStartup+=1.1f;h.Tick();
        check(h.game.pending?.SceneName==gate.targetScene && g.game.pending==null,"host enters first");
        h.scene=gate.targetScene;h.net.IsSceneHost=false;h.Tick();g.Tick();
        check(g.game.pending==null && h.coop.arrivals==0,"waits for scene authority");
        h.net.IsSceneHost=true;h.Tick();g.Tick();
        check(g.coop.ascents==1 && g.game.pending==null,"partner rises after host readiness");
        Time.realtimeSinceStartup+=1.1f;g.Tick();
        h.Select();
        check(g.game.pending?.EntryGateName=="left1" && h.scale<0.001f && !h.boss.HasActiveEncounter,"host waits for guest loading");
        g.scene=gate.targetScene;g.Tick();
        check(g.scale<0.001f && !g.boss.HasActiveEncounter,"guest waits for start message");
        h.Tick();g.Tick();
        check(!g.boss.HasActiveEncounter && g.scale<0.001f && h.scale<0.001f,"descent holds boss AI");
        Time.realtimeSinceStartup+=1;h.Tick();g.Tick();
        check(g.boss.HasActiveEncounter && g.scale==1 && h.scale==1 && h.coop.arrivals==2 && g.coop.arrivals==2,"both ready releases fight and triggers each arrival effect");
        h.Select();check(h.boss.HasActiveEncounter,"host fighting");
        h=new(true);g=new(false);h.net.other=g.net;g.net.other=h.net;
        g.Tick(KeyCode.B);h.Tick();h.ui.accept();g.Tick();
        Time.realtimeSinceStartup+=1.1f;h.Tick();
        h.scene=gate.targetScene;h.Tick();g.Tick();
        Time.realtimeSinceStartup+=1.1f;g.Tick();
        check(h.scale<0.001f && g.game.pending?.SceneName==gate.targetScene,"guest can initiate too");
        Time.realtimeSinceStartup+=11;h.Tick();g.Tick();
        check(h.scale==1 && !g.boss.HasActiveEncounter && g.coop.arrivals==0,"loading timeout releases pause and cancels");

        // Regression 1: Guest StartedInRoom summon must not deadlock when Host has IsSceneHost=false.
        TransitionPoint.TransitionPoints.Clear();
        TransitionPoint.TransitionPoints.Add(new TransitionPoint{name="left1",targetScene="Town",entryPoint="right1"});
        h=new(true);g=new(false);h.net.other=g.net;g.net.other=h.net;
        h.scene="Town";g.scene="Crossroads_10";
        h.net.remote.IsInLocalScene=false;g.net.remote.IsInLocalScene=false;
        h.net.IsSceneHost=false;
        g.Tick(KeyCode.B);h.Tick();
        check(h.ui.accept!=null,"guest inside boss room entrance can offer summon");
        h.ui.accept();g.Tick();
        Time.realtimeSinceStartup+=1.1f;h.Tick();
        check(h.game.pending?.SceneName=="Crossroads_10" && g.game.pending==null,"host travels to guest boss room without guest reloading");
        h.scene="Crossroads_10";h.net.remote.IsInLocalScene=true;g.net.remote.IsInLocalScene=true;
        h.Tick();g.Tick();h.Tick();g.Tick();
        Time.realtimeSinceStartup+=1.0f;h.Tick();g.Tick();
        h.Select();
        check(h.boss.HasActiveEncounter && h.scale==1,"guest-initiated in-room summon completes without host IsSceneHost deadlock");
        g.Select();
        check(g.boss.HasActiveEncounter && g.scale==1,"guest enters fighting state after host arrival");

        // Regression 2: Carry auto-cancels upon entering a boss revive-rule scene.
        h=new(true);g=new(false);h.net.other=g.net;g.net.other=h.net;
        h.Tick(KeyCode.G);g.Tick(KeyCode.G);h.Tick();g.Tick();
        check(g.hero.controlReqlinquished,"mounted before boss room check");
        BossArenaDetector.InReviveRuleScene=true;
        h.Tick();g.Tick();
        BossArenaDetector.InReviveRuleScene=false;
        check(!g.hero.controlReqlinquished && g.hero.gameObject.body.simulated,"carry auto-cancels in boss arena");

        // Regression 3: Airborne HopOff (Jump while riding) dismounts immediately without waiting for landing.
        h=new(true);g=new(false);h.net.other=g.net;g.net.other=h.net;
        h.Tick(KeyCode.G);g.Tick(KeyCode.G);h.Tick();g.Tick();
        Time.unscaledTime+=0.3f;
        h.hero.onGround=false;
        g.game.inputActions.jump.WasPressed=true;
        g.Tick();
        g.game.inputActions.jump.WasPressed=false;
        h.Tick();g.Tick();
        check(!g.hero.controlReqlinquished && g.hero.gameObject.body.simulated && h.coop.drops==1 && g.coop.drops==1,
            "airborne HopOff dismounts immediately without waiting for landing");

        // Regression 4 (R2-P1-14): Accepting Boss Summon while seated on a bench blocks warp without declining,
        // and lets the player accept cleanly once they stand up (atBench = false).
        TransitionPoint.TransitionPoints.Clear();
        TransitionPoint.TransitionPoints.Add(new TransitionPoint{name="left1",targetScene="Town",entryPoint="right1"});
        h=new(true);g=new(false);h.net.other=g.net;g.net.other=h.net;
        h.scene="Crossroads_10";g.scene="Town";
        h.net.remote.IsInLocalScene=false;g.net.remote.IsInLocalScene=false;
        PlayerData.instance.atBench=false;
        h.Tick(KeyCode.B);
        PlayerData.instance.atBench=true;
        g.Tick();
        check(g.ui.accept!=null,"bench-seated partner still receives boss summon offer");
        g.Select();g.ui.accept();
        PlayerData.instance.atBench=false;
        h.Tick();
        PlayerData.instance.atBench=true;
        g.Tick();
        check(g.game.pending==null && g.ui.accept!=null,"accepting boss summon while seated on bench blocks travel and keeps offer open");
        PlayerData.instance.atBench=false;
        g.Select();g.ui.accept();h.Tick();g.Tick();
        Time.realtimeSinceStartup+=1.1f;g.Tick();
        check(g.game.pending?.SceneName=="Crossroads_10","standing up from bench lets player cleanly accept and travel to boss");

        // Regression 5 (M2-04): Walk-away cancels OutgoingOffer measured from the selected GATE position (gate=0, start=3.5, end=9.5 -> dist=9.5 > 6.5)!
        TransitionPoint.TransitionPoints.Clear();
        var extGate = new TransitionPoint { targetScene = "Crossroads_10", entryPoint = "left1" };
        extGate.transform.position = new(0f, 0f, 0f);
        TransitionPoint.TransitionPoints.Add(extGate);
        h=new(true);g=new(false);h.net.other=g.net;g.net.other=h.net;
        h.scene="Crossroads_04";g.scene="Town";
        h.hero.transform.position=new(3.5f,0,0); // Inside GateRange (4.0)
        h.Tick(KeyCode.B);g.Tick();
        check(g.ui.accept!=null,"external boss door sends summon offer from x=3.5");
        h.hero.transform.position=new(9.5f,0,0); // Only 6.0 from start (<= 6.5), but 9.5 from gate (> 6.5)!
        h.Tick();g.Tick();
        check(g.ui.accept==null,"M2-04: walking to x=9.5 from gate=0 cancels OutgoingOffer even when delta from start=6.0");

        // Regression 5b (M2-10): Out-of-order Cancel arriving before SummonRequest drops late offer, and late SummonAccept gets Cancel reply!
        h=new(true);g=new(false);h.net.other=g.net;g.net.other=h.net;
        h.scene="Crossroads_04";g.scene="Town";
        h.Select();
        using (var ms = new MemoryStream())
        using (var bw = new BinaryWriter(ms)) {
            bw.Write((byte)BossInstanceEvent.Cancel);
            bw.Write(42);
            g.Select();
            g.coop.Router.SendReliable(HybridPacketId.BossInstance, ms.ToArray());
        }
        using (var ms = new MemoryStream())
        using (var bw = new BinaryWriter(ms)) {
            bw.Write((byte)BossInstanceEvent.SummonRequest);
            bw.Write(42);
            bw.Write("Crossroads_10");
            bw.Write("left1");
            bw.Write("Town");
            bw.Write("b1");
            bw.Write(0);
            bw.Write(true);
            bw.Write(false);
            g.coop.Router.SendReliable(HybridPacketId.BossInstance, ms.ToArray());
        }
        h.Tick();
        check(h.ui.accept == null, "M2-10: out-of-order Cancel before SummonRequest drops late offer");
        // Late SummonAccept for an unknown/expired ID causes receiver to send Cancel back so partner never travels alone!
        h.Tick(KeyCode.B); g.Tick();
        h.boss.CancelPendingRequest("expired");
        g.Select(); g.ui.accept();
        h.Tick(); g.Tick();
        Time.realtimeSinceStartup += 1.2f; h.Tick(); g.Tick();
        check(h.game.pending == null && g.game.pending == null && g.scale == 1,
            "M2-10: late SummonAccept for cancelled request receives Cancel reply so neither peer travels alone");

        // Regression 5c (M2-11): Guest already inside an active ordinary boss room (InReviveRuleScene=true) still accepts same-room summon, while rejecting different-boss summon!
        TransitionPoint.TransitionPoints.Clear();
        TransitionPoint.TransitionPoints.Add(new TransitionPoint { targetScene = "Crossroads_10", entryPoint = "left1" });
        h=new(true);g=new(false);h.net.other=g.net;g.net.other=h.net;
        h.scene="Crossroads_04";g.scene="Crossroads_10";
        BossArenaDetector.InReviveRuleScene = true;
        h.Tick(KeyCode.B);
        g.Tick();
        check(g.ui.accept != null, "M2-11: pre-entered guest in active ordinary boss room accepts same-room join offer");
        g.ui.decline(); h.Tick(); g.Tick();
        TransitionPoint.TransitionPoints.Clear();
        TransitionPoint.TransitionPoints.Add(new TransitionPoint { targetScene = "Fungus1_04", entryPoint = "left1" });
        h.Tick(KeyCode.B);
        g.Tick();
        BossArenaDetector.InReviveRuleScene = false;
        check(g.ui.accept == null, "M2-11: pre-entered guest in active boss room still rejects summon to a different boss");

        // Regression 6 (M2-08): Host requests from outside, Guest walks into boss room before accepting -> no IsSceneHost deadlock and Guest doesn't reload!
        TransitionPoint.TransitionPoints.Clear();
        TransitionPoint.TransitionPoints.Add(new TransitionPoint { targetScene = "Crossroads_10", entryPoint = "left1" });
        h=new(true);g=new(false);h.net.other=g.net;g.net.other=h.net;
        h.scene="Crossroads_04";g.scene="Town";
        h.net.IsSceneHost=false; // Guest holds scene host authority after entering boss room first
        h.Tick(KeyCode.B);g.Tick();
        check(g.ui.accept!=null,"host external offer reaches guest");
        g.scene="Crossroads_10"; // Guest walks straight into boss room BEFORE clicking accept
        g.Select();g.ui.accept();
        h.Tick();g.Tick();
        Time.realtimeSinceStartup+=1.1f;h.Tick();
        check(h.game.pending?.SceneName=="Crossroads_10" && g.game.pending==null,
            "M2-08: host travels to boss room while pre-entered guest does not reload");
        h.scene="Crossroads_10";
        h.Tick();g.Tick();h.Tick();g.Tick();
        Time.realtimeSinceStartup+=1.0f;h.Tick();g.Tick();
        h.Select();
        check(h.boss.HasActiveEncounter && h.scale==1,
            "M2-08: host completes summon without IsSceneHost deadlock when guest entered room first");
        g.Select();
        check(g.boss.HasActiveEncounter && g.scale==1,
            "M2-08: pre-entered guest enters fighting state cleanly");

        RunSummonOverlapTests(check);
        RunVoteHoldTests(check);

        // Regression 7 (M9 / N10 / N11 / M2-09 / 5-11): Real production NpcVoteManager tests!
        RunNpcVoteProductionTests(check);
    }

    static void RunSummonOverlapTests(Action<bool,string> check) {
        static (Gameplay host, Gameplay guest) Pair() {
            var h = new Gameplay(true) { scene = "Crossroads_04" };
            var g = new Gameplay(false) { scene = "Crossroads_04" };
            h.net.other = g.net;
            g.net.other = h.net;
            return (h, g);
        }
        TransitionPoint.TransitionPoints.Clear();
        TransitionPoint.TransitionPoints.Add(new TransitionPoint { targetScene = "Crossroads_10", entryPoint = "left1" });
        foreach (bool enterDuringAscent in new[] { true, false }) {
            var (h, g) = Pair();
            h.net.IsSceneHost = false;
            h.Tick(KeyCode.B); g.Tick(); g.ui.accept();
            h.Tick();
            if (enterDuringAscent) {
                g.scene = "Crossroads_10";
                g.Tick();
            }
            Time.realtimeSinceStartup += 1.1f;
            h.Tick();
            h.scene = "Crossroads_10";
            h.Tick();
            if (!enterDuringAscent) {
                check(h.scale == 1 && g.coop.ascents == 0,
                    "M2-12: host waits for scene authority while guest is still outside");
                g.scene = "Crossroads_10";
                g.game.IsInSceneTransition = true;
                g.Tick(); h.Tick(); g.Tick();
                check(g.boss.HasPendingSummon && g.game.pending == null,
                    "M2-12: host readiness during the guest's manual transition is deferred");
                g.game.IsInSceneTransition = false;
            }
            g.Tick(); h.Tick(); g.Tick();
            Time.realtimeSinceStartup += 1f;
            h.Tick(); g.Tick();
            check(h.boss.HasActiveEncounter && g.boss.HasActiveEncounter && h.scale == 1 && g.scale == 1 &&
                  g.coop.ascents == 0 && g.game.pending == null,
                $"M2-12: guest walking in after acceptance joins without reloading (during ascent={enterDuringAscent})");
        }

        foreach (bool cancelToo in new[] { false, true }) {
            var (h, g) = Pair();
            h.Tick(KeyCode.B); g.Tick();
            if (cancelToo) h.Tick(KeyCode.N);
            g.Select(); g.ui.decline();
            h.Tick(); g.Tick();
            check(!h.boss.HasPendingSummon && !g.boss.HasPendingSummon,
                $"M2-13: both offers close after decline (simultaneous cancel={cancelToo})");
            g.Tick(KeyCode.B); h.Tick();
            check(h.ui.accept != null, $"M2-13: reverse first offer arrives (simultaneous cancel={cancelToo})");
        }

        foreach (bool hostCancels in new[] { true, false }) {
            // The first offers of both players cross on the wire; the late cancel of one must not touch the other.
            var (h, g) = Pair();
            var (early, late) = hostCancels ? (h, g) : (g, h);
            early.net.other = new EasyHKMP.HybridCoop.EasyHKMPTransportAdapter(!hostCancels);
            late.net.other = new EasyHKMP.HybridCoop.EasyHKMPTransportAdapter(hostCancels);
            early.Tick(KeyCode.B);
            late.Tick(KeyCode.B);
            early.net.other = late.net;
            late.net.other = early.net;
            early.Tick(KeyCode.N);
            late.Tick();
            check(!early.boss.HasPendingSummon && late.boss.HasPendingSummon,
                $"R6-06: a late cancel leaves the partner's own first offer alone (host cancels={hostCancels})");
        }

        var (host, guest) = Pair();
        CoopInput.ExclusivePromptActiveProvider = () => HybridCoopManager.Instance == guest.coop;
        try {
            guest.Select();
            guest.boss.SendBossSummonRequest("Crossroads_10", "left1");
            check(!guest.boss.HasPendingSummon, "5-12: exclusive invitation blocks direct summon initiation");
            host.Tick(KeyCode.B);
            check(host.boss.HasPendingSummon, "5-12: summon owns the invitation slot while pending");
            guest.Tick(); host.Tick();
            check(!host.boss.HasPendingSummon && !guest.boss.HasPendingSummon && guest.ui.accept == null,
                "5-12: a conflicting incoming summon is declined without opening a second prompt");
        } finally {
            CoopInput.ExclusivePromptActiveProvider = null;
        }
    }

    static void RunVoteHoldTests(Action<bool,string> check) {
        var hold = new CoopInput.VoteAcceptHold();
        var actions = GameManager.instance.inputActions;
        bool blocked = false;
        float previousTime = Time.unscaledTime;
        CoopInput.TextInputActiveProvider = () => blocked;
        bool Sample(float time, bool held) {
            Time.frameCount++;
            Time.unscaledTime = time;
            actions.up.IsPressed = actions.quickMap.IsPressed = held;
            return hold.Sample();
        }
        try {
            hold.Open();
            check(!Sample(0f, false) && !Sample(0.65f, true) && hold.Seconds == 0f && !Sample(0.67f, false),
                "5-14: first held sample after a 650 ms frame does not turn a tap into consent");
            Sample(1f, true);
            hold.Open();
            blocked = true;
            bool acceptedWhileBlocked = Sample(1.1f, true);
            blocked = false;
            check(!acceptedWhileBlocked && !Sample(1.2f, true) && !Sample(2f, true) && hold.Seconds == 0f,
                "5-14: holding through chat or pause does not count as release and a new press");
            check(!Sample(2.1f, false) && !Sample(2.2f, true) && !Sample(2.79f, true) && Sample(2.81f, true),
                "5-14: fresh 590 ms hold is rejected and 610 ms hold is accepted");
        } finally {
            CoopInput.TextInputActiveProvider = null;
            actions.up.IsPressed = actions.quickMap.IsPressed = false;
            Time.unscaledTime = previousTime;
        }
    }

    static void RunNpcVoteProductionTests(Action<bool,string> check) {
        var hostNet = new EasyHKMPTransportAdapter(true);
        var guestNet = new EasyHKMPTransportAdapter(false);
        hostNet.other = guestNet; guestNet.other = hostNet;
        var hostCoop = new HybridCoopManager { Router = new HybridPacketRouter(hostNet) };
        var guestCoop = new HybridCoopManager { Router = new HybridPacketRouter(guestNet) };
        var hostVote = new EasyHKMP.HybridCoop.Infra.NpcVoteManager();
        var guestVote = new EasyHKMP.HybridCoop.Infra.NpcVoteManager();
        var hostVoteUi = new EasyHKMP.HybridCoop.Infra.NpcVoteToastUI();
        var guestVoteUi = new EasyHKMP.HybridCoop.Infra.NpcVoteToastUI();
        var guestCarry = new CarryController();
        guestCoop.Carry = guestCarry;
        guestCarry.Initialize(guestCoop, guestNet);
        hostVote.Initialize(hostNet, hostCoop.Router, hostVoteUi, hostCoop.Config);
        guestVote.Initialize(guestNet, guestCoop.Router, guestVoteUi, guestCoop.Config);
        var gm = new GameManager { gameState = GlobalEnums.GameState.PLAYING };
        var hero = new HeroController();

        void SelectHost() { GameManager.instance = gm; HeroController.instance = hero; HybridCoopManager.Instance = hostCoop; }
        void SelectGuest() { GameManager.instance = gm; HeroController.instance = hero; HybridCoopManager.Instance = guestCoop; }

        // M9 + N11: Real NpcVoteManager.RestoreDecisions preserves Carefree Melody (level 5) and removes Grimmchild (level 3) + SharedBoolFlags["gotCharm_40"]!
        SelectHost();
        PlayerData.instance = new PlayerData { gotCharm_40 = true, equippedCharm_40 = true, grimmChildLevel = 5 };
        PlayerData.instance.equippedCharms.Add(40);
        hostCoop.ItemSync.SharedBoolFlags.Add("gotCharm_40");
        hostVote.RestoreDecisions(new[] { nameof(PlayerData.destroyedNightmareLantern) });
        check(PlayerData.instance.gotCharm_40 && PlayerData.instance.equippedCharm_40 &&
              PlayerData.instance.equippedCharms.Contains(40) &&
              hostCoop.ItemSync.SharedBoolFlags.Contains("gotCharm_40"),
            "M9 real NpcVoteManager.ApplyDecision preserves Carefree Melody (grimmChildLevel == 5)");

        PlayerData.instance = new PlayerData { gotCharm_40 = true, equippedCharm_40 = true, grimmChildLevel = 3 };
        PlayerData.instance.equippedCharms.Add(40);
        hostCoop.ItemSync.SharedBoolFlags.Add("gotCharm_40");
        hostVote.RestoreDecisions(new[] { nameof(PlayerData.destroyedNightmareLantern) });
        check(!PlayerData.instance.gotCharm_40 && !PlayerData.instance.equippedCharm_40 &&
              !PlayerData.instance.equippedCharms.Contains(40) &&
              !hostCoop.ItemSync.SharedBoolFlags.Contains("gotCharm_40") &&
              PlayerData.instance.notchesRecalculated == 1 && hero.charmUpdates == 1,
            "M9/N11 real NpcVoteManager.ApplyDecision removes Grimmchild (level <= 4) and strips gotCharm_40 from SharedBoolFlags");

        // N10: SyncDecision received during IsInSceneTransition queues and auto-applies in Update() once transition finishes!
        SelectHost();
        hostVote.RestoreDecisions(new[] { nameof(PlayerData.nailsmithSpared) });
        hostVote.BroadcastDecisions();
        SelectGuest();
        PlayerData.instance = new PlayerData();
        gm.IsInSceneTransition = true;
        guestNet.Read();
        check(!PlayerData.instance.nailsmithSpared, "N10: SyncDecision defers while IsInSceneTransition is true");
        gm.IsInSceneTransition = false;
        Call(guestVote, "Update");
        check(PlayerData.instance.nailsmithSpared, "N10: real NpcVoteManager.Update flushes pending SyncDecision once scene settles");

        // N10b: CancelPendingVote clears queued decisions so disconnect never leaks into next session
        SelectHost();
        hostVote.RestoreDecisions(new[] { nameof(PlayerData.zoteRescuedDeepnest) });
        hostVote.BroadcastDecisions();
        SelectGuest();
        PlayerData.instance = new PlayerData();
        gm.IsInSceneTransition = true;
        guestNet.Read();
        guestVote.CancelPendingVote("disconnect");
        gm.IsInSceneTransition = false;
        Call(guestVote, "Update");
        check(!PlayerData.instance.zoteRescuedDeepnest, "N10: CancelPendingVote clears pending SyncDecision queue on disconnect");

        // M2-09: Out-of-order Cancel arriving before Propose drops late Propose (cannot orphan _remotePermits)!
        SelectHost(); hostVote.RestoreDecisions(Array.Empty<string>());
        SelectGuest(); guestVote.RestoreDecisions(Array.Empty<string>());
        var sentPayloads = new List<byte[]>();
        using (var ms = new MemoryStream())
        using (var bw = new BinaryWriter(ms)) {
            bw.Write((byte)EasyHKMP.HybridCoop.Infra.NpcVoteEvent.Cancel);
            bw.Write(77);
            bw.Write(nameof(PlayerData.nailsmithKilled));
            sentPayloads.Add(ms.ToArray());
        }
        using (var ms = new MemoryStream())
        using (var bw = new BinaryWriter(ms)) {
            bw.Write((byte)EasyHKMP.HybridCoop.Infra.NpcVoteEvent.Propose);
            bw.Write(77);
            bw.Write(nameof(PlayerData.nailsmithKilled));
            sentPayloads.Add(ms.ToArray());
        }
        SelectHost();
        hostCoop.Router.SendReliable(HybridPacketId.NpcVote, sentPayloads[0]); // Cancel #77 first
        hostCoop.Router.SendReliable(HybridPacketId.NpcVote, sentPayloads[1]); // Late Propose #77 second
        SelectGuest();
        guestNet.Read();
        check(!guestVote.HasActiveVote && !guestVoteUi.visible,
            "M2-09: real NpcVoteManager drops out-of-order Propose after Cancel arrived");

        // 5-11: Opening or receiving an NPC proposal cancels pending Carry offer on BOTH peers!
        var hostCarry = new CarryController();
        hostCoop.Carry = hostCarry;
        hostCarry.Initialize(hostCoop, hostNet);
        SceneManager.current = new Scene { name = "Town" };
        SelectHost();
        using (var ms = new MemoryStream())
        using (var bw = new BinaryWriter(ms)) {
            bw.Write((byte)0); // CarryController.Event.Offer
            bw.Write(1);
            bw.Write("Town");
            hostCoop.Router.SendReliable(HybridPacketId.Carry, ms.ToArray());
        }
        SelectGuest();
        guestNet.Read();
        var carryStateField = typeof(CarryController).GetField("_state", BindingFlags.NonPublic | BindingFlags.Instance);
        check(carryStateField.GetValue(guestCarry).ToString() == "Offered",
            "5-11: guest holds active Carry offer before NPC vote arrives");
        SelectHost();
        hostVote.RequestBranchAgreement(nameof(PlayerData.nailsmithKilled), "Kill", null, null);
        SelectGuest();
        guestNet.Read();
        check(guestVote.HasActiveVote && guestVoteUi.visible, "5-11: NPC vote opens on receiver");
        check(carryStateField.GetValue(guestCarry).ToString() == "Idle",
            "5-11: receiving an NPC proposal cancels any pending Carry offer so prompts never overlap");
        guestVote.CancelPendingVote("cleanup");
        hostVote.CancelPendingVote("cleanup");

        // R5-05 (N1/S5): a dropped connection forgets old vote numbers and permits, because a restarted partner counts from 1 again.
        SelectHost(); hostVote.RestoreDecisions(Array.Empty<string>());
        SelectGuest(); guestVote.RestoreDecisions(Array.Empty<string>());
        guestVote.CancelPendingVote("disconnect");
        SelectHost();
        hostCoop.Router.SendReliable(HybridPacketId.NpcVote, sentPayloads[1]);
        SelectGuest();
        guestNet.Read();
        check(guestVote.HasActiveVote, "R5-05: vote numbers closed in the old session do not block the same number after a reconnect");
        guestVote.CancelPendingVote("cleanup");
        SelectHost(); hostNet.Read(); hostVote.CancelPendingVote("cleanup");

        bool agreed = false;
        hostVote.RequestBranchAgreement(nameof(PlayerData.nailsmithKilled), "Kill", () => agreed = true, null);
        SelectGuest(); guestNet.Read(); guestVoteUi.accept();
        SelectHost(); hostNet.Read();
        check(agreed, "R5-05: partner approval grants the local permit");
        hostVote.CancelPendingVote("disconnect");
        hostVote.RequestBranchAgreement(nameof(PlayerData.nailsmithSpared), "Spare", null, null);
        check(hostVote.HasActiveVote, "R5-05: a permit from the old session does not block the opposite choice after a reconnect");
        hostVote.CancelPendingVote("cleanup");
        SelectGuest(); guestVote.CancelPendingVote("cleanup");

        // R5-02 (P3-2): when one player already defeated the boss, both peers display a clear status whisper explaining why the summon ended.
        TransitionPoint.TransitionPoints.Clear();
        TransitionPoint.TransitionPoints.Add(new TransitionPoint { targetScene = "Crossroads_10", entryPoint = "left1" });
        var whisperField = typeof(BossSummonManager).GetField("_statusWhisper", BindingFlags.NonPublic | BindingFlags.Instance);
        foreach (bool hostAlreadyWon in new[] { true, false }) {
            Gameplay sh = new(true), sg = new(false);
            sh.net.other = sg.net; sg.net.other = sh.net;
            sh.scene = sg.scene = "Crossroads_04";
            sh.Tick(KeyCode.B); sg.Tick();
            sg.Select(); sg.ui.accept(); sh.Tick(); sg.Tick();
            Time.realtimeSinceStartup += 1.1f; sh.Tick();
            sh.scene = "Crossroads_10";
            BossArenaDetector.BossDefeatedHere = hostAlreadyWon;
            sh.Tick();
            BossArenaDetector.BossDefeatedHere = false;
            sg.Tick();
            if (!hostAlreadyWon) {
                Time.realtimeSinceStartup += 1.1f; sg.Tick();
                sg.scene = "Crossroads_10";
                BossArenaDetector.BossDefeatedHere = true;
                sg.Tick();
                BossArenaDetector.BossDefeatedHere = false;
                sh.Tick();
            }
            string hostText = (string)whisperField.GetValue(sh.boss), guestText = (string)whisperField.GetValue(sg.boss);
            check(!string.IsNullOrEmpty(hostText) && !string.IsNullOrEmpty(guestText) && hostText != guestText && sh.scale == 1 && sg.scale == 1,
                $"R5-02: both peers display why summon ended when {(hostAlreadyWon ? "host" : "guest")} already beat the boss");
        }
        TransitionPoint.TransitionPoints.Clear();
    }
}
