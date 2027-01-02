using System.Collections;
using UnityEngine;

namespace UnityEngine {
    public class EngineObject {
        public static implicit operator bool(EngineObject instance) => instance != null;
    }
    public static class Mathf {
        public static int Max(int a, int b) => Math.Max(a, b);
        public static int Clamp(int value, int min, int max) => Math.Clamp(value, min, max);
    }
    public static class Time {
        public static float unscaledTime { get; set; }
        public static float unscaledDeltaTime => 1f;
    }
    public class WaitForSecondsRealtime { public WaitForSecondsRealtime(float seconds) {} }
}
namespace GlobalEnums {
    public enum GameState { PLAYING, MAIN_MENU }
}
public class GameManager : EngineObject {
    public static GameManager UnsafeInstance { get; set; } = new();
    public int profileID = 1;
    public GlobalEnums.GameState gameState { get; set; }
    public bool IsInSceneTransition { get; set; }
}
public class HeroController : EngineObject {
    public static HeroController SilentInstance { get; set; } = new();
    public HeroController cState => this;
    public bool transitioning { get; set; }
    public Action OnCharmUpdate { get; set; }
    public void CharmUpdate() {
        var data = PlayerData.instance;
        data.health = data.maxHealth;
        data.healthBlue = 0;
        OnCharmUpdate?.Invoke();
    }
    public int HitsTaken;
    public void TakeHealth(int amount) {
        HitsTaken += amount;
        var data = PlayerData.instance;
        if (data.healthBlue > 0) data.healthBlue -= amount;
        else data.health -= amount;
    }
    public void SetMPCharge(int amount) => PlayerData.instance.MPCharge = amount;
}
public class PlayerData {
    public static PlayerData instance { get; set; } = new();
    public int maxHealthBase = 5, maxHealth = 5, health = 2, healthBlue = 3, joniHealthBlue = 4;
    public int MPCharge = 49, MPReserve = 18, MPReserveMax = 33, maxMP = 99;
    public int nailDamage = 5, nailSmithUpgrades, charmSlots = 3, charmSlotsFilled = 2;
    public int royalCharmState, charmCost_36 = 5, grimmChildLevel, fireballLevel, quakeLevel, screamLevel;
    public bool hasCharm, hasSpell, brokenCharm_23, brokenCharm_24, brokenCharm_25;
    public bool hasDash, canDash, hasShadowDash, canShadowDash, hasWalljump, canWallJump;
    public bool hasDoubleJump, hasSuperDash, canSuperDash, hasNailArt, hasCyclone, hasDashSlash, hasUpwardSlash;
    public bool hasDreamNail, overcharmed;
    public bool equippedCharm_27 => GetBoolInternal("equippedCharm_27");
    public List<int> equippedCharms = new() { 1, 2 };
    public string ThrowOnRead { get; set; }
    public string ThrowOnWrite { get; set; }
    public int FailingWrites { get; private set; }
    public Dictionary<string, bool> Flags = new() {
        ["gotCharm_1"] = true, ["gotCharm_2"] = true, ["gotCharm_29"] = true,
        ["equippedCharm_1"] = true, ["equippedCharm_2"] = true
    };
    public bool GetBoolInternal(string key) {
        if (key == ThrowOnRead) throw new IOException("read " + key);
        return Flags.GetValueOrDefault(key);
    }
    public void SetBoolInternal(string key, bool value) {
        if (key == ThrowOnWrite) { FailingWrites++; throw new IOException("write " + key); }
        Flags[key] = value;
    }
    public void CalculateNotchesUsed() => charmSlotsFilled = equippedCharms.Count;
}
public class GameCameras {
    public static GameCameras instance => null;
    public PlayMakerFSM hudCanvas, soulOrbFSM, soulVesselFSM;
}
public class PlayMakerFSM : EngineObject {
    public T[] GetComponentsInChildren<T>(bool active) => Array.Empty<T>();
    public bool isActiveAndEnabled => false;
    public string FsmName => "";
    public PlayMakerFSM[] FsmStates => Array.Empty<PlayMakerFSM>();
    public string Name => "";
    public static void BroadcastEvent(string ev) {}
    public void SendEvent(string ev) {}
    public void SetState(string state) {}
}
public static class EventRegister {
    public static void SendEvent(string ev) {
        if (ev == "ADD BLUE HEALTH") PlayerData.instance.healthBlue++;
    }
}
namespace Hkmp.Util {
    public class MonoBehaviourUtil : EngineObject {
        public static MonoBehaviourUtil Instance { get; set; }
        public IEnumerator Routine { get; private set; }
        public object StartCoroutine(IEnumerator routine) {
            Routine = routine;
            routine.MoveNext();
            return routine;
        }
        public void Finish() {
            for (int i = 0; i < 32; i++) if (!Routine.MoveNext()) return;
            throw new Exception("reconciliation never finished");
        }
    }
}
namespace EasyHKMP.HybridCoop.Core {
    public class HybridCoopManager {
        public static HybridCoopManager Instance { get; set; } = new();
        public HybridCoopManager SaveManager => this;
        public HybridCoopManager TrialOfRivals => this;
        public bool IsLoadoutActive { get; set; }
        public void BumpTrialSaveEpoch() {}
    }
}
namespace Modding {
    public static class Logger {
        public static void LogWarn(string message) => Console.WriteLine("OBS " + message);
        public static void LogError(string message) => Console.WriteLine("OBS " + message.Split('\n')[0]);
    }
    public static class ReflectionHelper {
        public static void SetField(object target, string field, bool value) {}
    }
}
