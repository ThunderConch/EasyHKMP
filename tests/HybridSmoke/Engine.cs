// Minimal deterministic engine doubles. Production controllers and serializers are linked in the project.
using UnityEngine;
using UnityEngine.SceneManagement;
using EasyHKMP.HybridCoop.Core;
using Hkmp.Api.Client;
namespace UnityEngine {
    public class Obj {
        public string name;
        public static implicit operator bool(Obj o) => o != null;
        public static void Destroy(Obj o) {}
    }
    public class MonoBehaviour : Obj {
        public GameObject gameObject = new();
        public bool isActiveAndEnabled = true;
        public Transform transform => gameObject.transform;
        public bool TryGetComponent<T>(out T value) => gameObject.TryGetComponent(out value);
    }
    public class GameObject : Obj {
        public Scene scene;
        public Transform transform = new();
        public Rigidbody2D body = new();
        public bool TryGetComponent<T>(out T value) {
            value = body is T result ? result : default;
            return value != null;
        }
    }
    public class Rigidbody2D : Obj { public bool simulated = true; public Vector2 velocity; }
    public class Transform : Obj {
        public Vector3 position, localPosition, localScale = new(1,1,1);
        public Vector3 lossyScale => localScale;
    }
    public struct Vector2(float a,float b) {
        public float x=a,y=b;
        public float sqrMagnitude => x*x+y*y;
        public static Vector2 up => new(0,1);
        public static implicit operator Vector2(Vector3 v)=>new(v.x,v.y);
        public static implicit operator Vector3(Vector2 v)=>new(v.x,v.y,0);
        public static Vector2 operator +(Vector2 a,Vector2 b)=>new(a.x+b.x,a.y+b.y);
        public static Vector2 operator -(Vector2 a,Vector2 b)=>new(a.x-b.x,a.y-b.y);
        public static Vector2 operator *(Vector2 a,float b)=>new(a.x*b,a.y*b);
    }
    public struct Vector3(float a,float b,float c) {
        public float x=a,y=b,z=c;
        public static Vector3 zero => new(0,0,0);
        public static Vector3 operator -(Vector3 a,Vector3 b)=>new(a.x-b.x,a.y-b.y,a.z-b.z);
    }
    public static class Mathf {
        public static float Abs(float a)=>Math.Abs(a);
        public static float Sign(float a)=>Math.Sign(a);
        public static float Max(float a,float b)=>Math.Max(a,b);
    }
    public static class Time {
        public static float unscaledTime,deltaTime,realtimeSinceStartup,timeScale=1;
        public static int frameCount;
    }
    public enum KeyCode { None,G,B,N,Y }
    public static class Input {
        public static KeyCode key;
        public static KeyCode keyUp;
        public static bool GetKey(KeyCode k)=>key==k;
        public static bool GetKeyDown(KeyCode k)=>key==k;
        public static bool GetKeyUp(KeyCode k)=>keyUp==k;
    }
    public static class Application { public static bool CanStreamedLevelBeLoaded(string s)=>true; }
    public static class Screen { public static int width,height; }
    public record Rect(float x,float y,float w,float h);
}
namespace UnityEngine.SceneManagement {
    public struct Scene { public string name; }
    public static class SceneManager {
        public static event Action<Scene,Scene> activeSceneChanged;
        public static Scene current;
        public static Scene GetActiveScene()=>current;
    }
}
namespace GlobalEnums {
    public enum GameState { PLAYING }
    public enum HazardType { Spike }
    public enum CollisionSide { other }
}
public class HeroActions {
    public class Button { public bool IsPressed, WasPressed; }
    public Button up = new(), down = new(), quickMap = new(), jump = new(), dash = new();
}
public class GameManager : MonoBehaviour {
    public static GameManager instance;
    public static GameManager UnsafeInstance => instance;
    public bool isPaused,IsInSceneTransition,acceptingInput=true;
    public GameManager inputHandler=>this;
    public HeroActions inputActions = new();
    public GlobalEnums.GameState gameState;
    public bool IsGameplayScene()=>true;
    public class SceneLoadInfo {
        public string SceneName, EntryGateName;
        public bool WaitForSceneTransitionCameraFade,PreventCameraFadeOut;
    }
    public SceneLoadInfo pending;
    public void BeginSceneTransition(SceneLoadInfo info)=>pending=info;
}
public class HeroController : MonoBehaviour {
    public static HeroController instance;
    public static HeroController SilentInstance => instance;
    public HeroController cState=>this;
    public bool onGround=true,dead,controlReqlinquished,hazardDeath,hazardRespawning,transitioning,facingRight;
    public int damage, charmUpdates;
    public void FaceRight()=>facingRight=true;
    public void FaceLeft()=>facingRight=false;
    public void RelinquishControl()=>controlReqlinquished=true;
    public void RegainControl()=>controlReqlinquished=false;
    public void TakeDamage(GameObject obj,GlobalEnums.CollisionSide side,int amount,int type)=>damage+=amount;
    public void CharmUpdate()=>charmUpdates++;
}
public class PlayerData {
    public static PlayerData instance=new();
    public bool atBench,respawnFacingRight;
    public string respawnScene="Town",respawnMarkerName="bench";
    public int respawnType;
    public bool nailsmithKilled,nailsmithSpared,destroyedNightmareLantern,defeatedNightmareGrimm,zoteRescuedDeepnest;
    public bool nymmInTown,troupeInTown,divineInTown,gotCharm_40,equippedCharm_40;
    public int grimmChildLevel,notchesRecalculated;
    public List<int> equippedCharms=new();
    public void SetBoolInternal(string key,bool value){
        switch(key){
            case nameof(nailsmithKilled): nailsmithKilled=value; break;
            case nameof(nailsmithSpared): nailsmithSpared=value; break;
            case nameof(destroyedNightmareLantern): destroyedNightmareLantern=value; break;
            case nameof(defeatedNightmareGrimm): defeatedNightmareGrimm=value; break;
            case nameof(zoteRescuedDeepnest): zoteRescuedDeepnest=value; break;
            case nameof(equippedCharm_40): equippedCharm_40=value; break;
        }
    }
    public void CalculateNotchesUsed()=>notchesRecalculated++;
}
public class TransitionPoint : MonoBehaviour {
    public static List<TransitionPoint> TransitionPoints=new();
    public bool isActiveAndEnabled=true;
    public string targetScene,entryPoint;
}
public class tk2dSpriteAnimator {
    public tk2dSpriteAnimator[] frames;
    public int spriteId,spriteCollection;
    public tk2dSpriteAnimator GetClipByName(string name)=>null;
    public void SetSprite(int collection,int id){}
}
public class BossSceneController {}
namespace HutongGames.PlayMaker {
    public class FsmEvent { public string Name; }
    public class FsmEventData {}
    public class Fsm {
        public GameObject GameObject=new();
        public string OwnerName,Name,ActiveStateName;
        public MonoBehaviour FsmComponent;
        public bool isActiveAndEnabled=true;
        public void ProcessEvent(FsmEvent ev){}
    }
}
namespace Modding {
    public static class ModHooks {
        public static event Func<string,bool,bool> SetPlayerBoolHook;
    }
    public static class Logger {
        public static readonly List<string> Warnings=new();
        public static void LogError(string message)=>throw new Exception(message);
        public static void LogWarn(string message)=>Warnings.Add(message);
    }
}
namespace On {
    public class GameManager {
        public delegate void orig_BeginSceneTransition(global::GameManager game,global::GameManager.SceneLoadInfo info);
        public static event Action<orig_BeginSceneTransition,global::GameManager,global::GameManager.SceneLoadInfo> BeginSceneTransition;
    }
    public class HeroController {
        public delegate System.Collections.IEnumerator orig_DieFromHazard(global::HeroController hero,GlobalEnums.HazardType type,float angle);
        public static event Func<orig_DieFromHazard,global::HeroController,GlobalEnums.HazardType,float,System.Collections.IEnumerator> DieFromHazard;
    }
    public class BossSceneController {
        public delegate void orig_EndBossScene(global::BossSceneController boss);
        public static event Action<orig_EndBossScene,global::BossSceneController> EndBossScene;
    }
}
namespace On.HutongGames.PlayMaker {
    public class Fsm {
        public delegate void orig_Update(global::HutongGames.PlayMaker.Fsm fsm);
        public static event Action<orig_Update,global::HutongGames.PlayMaker.Fsm> Update;
        public delegate void orig_ProcessEvent(global::HutongGames.PlayMaker.Fsm fsm,global::HutongGames.PlayMaker.FsmEvent fsmEvent,global::HutongGames.PlayMaker.FsmEventData eventData);
        public static event Action<orig_ProcessEvent,global::HutongGames.PlayMaker.Fsm,global::HutongGames.PlayMaker.FsmEvent,global::HutongGames.PlayMaker.FsmEventData> ProcessEvent;
    }
}
namespace Hkmp.Ui { static class CoopHud { public static void Whisper(string hint,float age){} public static void DelayedWhisper(string hint,float elapsed,float delay=3.5f){} } static class CoopText { public static string Pick(string en,string ko)=>en; } }
namespace Hkmp.Util { static class SceneUtil { public static bool IsNonGameplayScene(string s)=>false; } }
namespace Hkmp.Game.Client.Entity { static class BossHealth { public static bool IsBossObject(GameObject obj)=>true; } }
namespace Hkmp.Api.Client {
    public class IClientPlayer {
        public bool IsInLocalScene=true;
        public GameObject PlayerObject=new();
    }
}
namespace EasyHKMP.HybridCoop.Infra {
    public class HostConfigSettings { public KeyCode DeclineKey = KeyCode.N; }
    public class CoopSaveManager { public bool HasLoadedSlot = true; }
    public class NpcVoteToastUI {
        public Action accept, decline;
        public string lastOutcome;
        public bool visible;
        public void ShowVote(string text, float duration, Action yes, Action no) { visible = true; accept = yes; decline = no; }
        public void ShowOutcome(string text) { lastOutcome = text; }
        public void Hide() { visible = false; accept = null; decline = null; }
    }
}
namespace EasyHKMP.HybridCoop.Exploration {
    public class ItemFlagSyncManager {
        public readonly HashSet<string> SharedBoolFlags = new(StringComparer.Ordinal);
    }
}
namespace EasyHKMP.HybridCoop.Core {
    public class HybridEffectsStub {
        public int mounts,drops,arrivals,bursts,ascents;
        public float pressure;
        public void Pressure(float left,bool local)=>pressure=left;
        public void Burst()=>bursts++;
        public void Carry(GameObject carrier,GameObject rider,bool animate){ if(animate) mounts++; }
        public void ReleaseSoul(Vector2 point)=>drops++;
        public void Invite(GameObject from,GameObject to){}
        public void InviteChime(){}
        public void HopOffSfx(){}
        public void EndInvite(){}
        public void StopSoul(){}
        public void Ascend(GameObject obj)=>ascents++;
        public void SummonRing(GameObject obj){}
        public void EndSummon(){}
        public void BossArrival(GameObject obj,bool partner)=>arrivals++;
    }
    public class HybridCoopManager {
        public static HybridCoopManager Instance;
        public HybridPacketRouter Router;
        public Infra.HostConfigSettings Config = new();
        public Infra.CoopSaveManager SaveManager = new();
        public Exploration.ItemFlagSyncManager ItemSync = new();
        internal Exploration.CarryController Carry;
        public TrialOfRivals.TrialOfRivalsManager TrialOfRivals;
        public Revive.DownedController Downed=new();
        public HybridEffectsStub Effects = new();
        public int mounts => Effects.mounts;
        public int drops => Effects.drops;
        public int arrivals => Effects.arrivals;
        public int bursts => Effects.bursts;
        public int ascents => Effects.ascents;
        public float pressure => Effects.pressure;
    }
    public static class BossArenaDetector {
        public static bool InReviveRuleScene;
        public static bool IsReviveRuleScene()=>InReviveRuleScene;
        public static bool IsBossCandidateScene(Scene s)=>InReviveRuleScene;
        public static bool HasLiveRegularBoss(Scene s)=>true;
        public static bool BossDefeatedHere;
        public static bool HasUnbeatenRegularBoss(Scene s)=>!BossDefeatedHere;
        public static bool IsOrdinaryBossScene(string sceneName)=>sceneName=="Crossroads_10"||sceneName=="Fungus1_04";
        public static bool IsRegularBossSceneUnbeaten(string sceneName)=>sceneName=="Crossroads_10"||sceneName=="Fungus1_04";
        public static bool IsDreamEncounter(string s)=>false;
        public static bool IsColosseumScene(string s)=>false;
    }
}
namespace EasyHKMP.HybridCoop.Revive {
    public class DownedController {
        public bool IsDowned,IsPartnerDowned;
        public static bool TryGroundedPosition(HeroController hero,Vector2 p,float r,out Vector2 safe){
            // Tutorial_01 has a flat floor 1.408 units below the grounded hero pivot.
            const float floor = -1.408f;
            safe = new(p.x, 0);
            return p.y >= floor && p.y - floor <= r;
        }
        public static void PlaceHero(HeroController h,Vector2 p)=>h.transform.position=p;
    }
}
namespace EasyHKMP.HybridCoop.Infra {
    public class PlayerIndividualSaveData {
        public string RespawnScene,RespawnMarker;
        public int RespawnType;
        public bool RespawnFacingRight;
    }
}
namespace EasyHKMP.HybridCoop.BossInstance {
    public class BossSummonUI {
        public Action accept,decline;
        public void ShowRequest(string scene,float duration,Action yes,Action no){accept=yes;decline=no;}
        public void Hide(){accept=null;decline=null;}
    }
}
