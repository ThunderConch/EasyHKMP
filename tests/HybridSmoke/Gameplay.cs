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
    }
}
