using EasyHKMP.HybridCoop.TrialOfRivals;
using Hkmp.Util;
using UnityEngine;

int failures = 0, passes = 0;
void Check(bool ok, string name) {
    if (ok) passes++; else failures++;
    Console.WriteLine((ok ? "PASS: " : "FAIL: ") + name);
}
void Case(string name, Action<TrialLoadoutSnapshot, PlayerData> exercise) {
    GameManager.UnsafeInstance = new GameManager();
    HeroController.SilentInstance = new HeroController();
    PlayerData.instance = new PlayerData();
    MonoBehaviourUtil.Instance = null;
    Time.unscaledTime = 0;
    try { exercise(new TrialLoadoutSnapshot(), PlayerData.instance); }
    catch (Exception ex) { Check(false, name + " threw " + ex.Message); }
}
static bool Restored(PlayerData p) =>
    p.maxHealth == 5 && p.health == 2 && p.healthBlue == 3 && p.MPCharge == 49 &&
    p.MPReserve == 18 && p.nailDamage == 5 && p.charmCost_36 == 5 && p.charmSlots == 3 &&
    p.equippedCharms.SequenceEqual(new[] { 1, 2 }) && p.GetBoolInternal("gotCharm_29") &&
    !p.GetBoolInternal("gotCharm_24") && !p.hasDash && !p.hasSpell;

Case("round trip", (s, p) => {
    Check(!s.SaveLocked && !s.BlocksSaving(), "saving is free before a duel");
    s.ApplyStandardizedLoadout();
    Check(s.SaveLocked && s.BlocksSaving(), "saving is refused during the whole duel");
    Check(s.IsActive && p.nailDamage == 21 && p.charmSlots == 11 && p.maxHealth == 9 &&
        p.hasDash && p.hasSpell && p.charmCost_36 == 0, "actual loadout applied under save lock");
    p.equippedCharms = new List<int> { 24 };
    p.health = 1;
    p.MPReserve = 0;
    s.Restore();
    Check(!s.IsActive && Restored(p), "ordinary restore preserves vitals, charms and soul");
});
Case("progress levels", (s, p) => {
    (p.grimmChildLevel, p.fireballLevel, p.quakeLevel, p.screamLevel) = (2, 1, 0, 2);
    s.ApplyStandardizedLoadout();
    (p.grimmChildLevel, p.fireballLevel, p.quakeLevel, p.screamLevel) = (4, 2, 2, 1);
    s.Restore();
    Check((p.grimmChildLevel, p.fireballLevel, p.quakeLevel, p.screamLevel) == (2, 1, 0, 2),
        "R7-19 Grimmchild and spell levels return to the player's own");
});
foreach (string mode in new[] { "same frame", "unknown slot", "other profile" }) {
    Case("Joni closing " + mode, (s, p) => {
        MonoBehaviourUtil.Instance = new();
        p.Flags["equippedCharm_27"] = true;
        p.equippedCharms.Add(27);
        s.ApplyStandardizedLoadout();
        s.Restore();
        if (mode == "unknown slot") GameManager.UnsafeInstance.profileID = 0;
        if (mode == "other profile") p = PlayerData.instance = new PlayerData { healthBlue = 8 };
        bool blocked = s.BlocksSaving();
        Check(s.SaveLocked && blocked == (mode == "unknown slot") &&
              (mode == "unknown slot" || p.healthBlue == (mode == "same frame" ? 3 : 8)),
            "R7-13 Joni save when the room closes mid-duel: " + mode);
    });
}
Case("read failure", (s, p) => {
    p.ThrowOnRead = "gotCharm_12";
    bool injected = false;
    try { s.ApplyStandardizedLoadout(); } catch (IOException) { injected = true; }
    p.ThrowOnRead = null;
    Check(injected && !s.IsActive, "TE-18 capture read failure never publishes an incomplete snapshot");
    s.Restore();
    Check(Restored(p), "TE-18 cleanup after failed read cannot erase later charms or equipment");
});
Case("setter failure", (s, p) => {
    s.ApplyStandardizedLoadout();
    p.ThrowOnWrite = "gotCharm_12";
    try { s.Restore(); } catch (IOException) { }
    Check(p.FailingWrites == 1 && s.IsActive && s.NeedsDeferredRestore,
        "TE-19 failed core setter keeps saving blocked and schedules retry");
    try { s.Restore(); } catch (IOException) { }
    Check(p.FailingWrites == 1, "TE-19 no repeated setter in the same frame");
    Time.unscaledTime = 1;
    p.ThrowOnWrite = null;
    if (s.NeedsDeferredRestore) s.Restore();
    Check(!s.IsActive && !s.NeedsDeferredRestore && Restored(p), "TE-19 retry restores profile and releases save lock");
});
Case("rollback setter", (s, p) => {
    p.ThrowOnWrite = "gotCharm_12";
    try { s.ApplyStandardizedLoadout(); } catch (IOException) { }
    Check(s.IsActive && s.NeedsDeferredRestore && p.FailingWrites == 2,
        "TE-19 setter failure in both application and rollback schedules recovery");
    Time.unscaledTime = 1;
    p.ThrowOnWrite = null;
    if (s.NeedsDeferredRestore) s.Restore();
    Check(!s.IsActive && Restored(p), "TE-19 retry after failed rollback uses the original snapshot");
});
Case("optional HUD callback", (s, p) => {
    s.ApplyStandardizedLoadout();
    bool blocked = false;
    HeroController.SilentInstance.OnCharmUpdate = () => {
        blocked = s.IsActive;
        p.MPCharge = 0;
        p.MPReserve = 0;
        throw new InvalidOperationException("destroyed HUD");
    };
    try { s.Restore(); } catch (InvalidOperationException) { }
    Check(blocked, "TE-20 nested save stays blocked during charm refresh");
    Check(!s.IsActive && Restored(p), "TE-20 HUD exception cannot leave healed masks or drained soul");
});
Case("external values", (s, p) => {
    p.maxMP = 150;
    p.MPCharge = 113;
    p.Flags["equippedCharm_36"] = true;
    s.ApplyStandardizedLoadout();
    p.equippedCharms = null;
    s.Restore();
    Check(!s.IsActive && p.maxMP == 150 && p.MPCharge == 113 && p.GetBoolInternal("equippedCharm_36") &&
          p.equippedCharms.SequenceEqual(new[] {1, 2}), "TE-20 original soul capacity, independent equip flags and list survive");
});
Case("missing data", (s, p) => {
    s.ApplyStandardizedLoadout();
    PlayerData.instance = null;
    s.Restore();
    Check(s.IsActive && s.NeedsDeferredRestore, "TE-17 missing PlayerData retains lock");
    PlayerData.instance = p;
    s.Restore();
    Check(!s.IsActive && Restored(p), "TE-17 matching PlayerData recovers after temporary absence");
});
Case("replaced object", (s, p) => {
    s.ApplyStandardizedLoadout();
    var other = PlayerData.instance = new PlayerData { nailDamage = 18 };
    s.Restore();
    Check(!s.IsActive && other.nailDamage == 18, "TE-17 reused slot does not overwrite replacement object");
});
Case("reloaded in place", (s, p) => {
    s.ApplyStandardizedLoadout();
    s.OnProfileLoaded(1);
    p.nailDamage = 7;
    s.Restore();
    Check(!s.IsActive && p.nailDamage == 7, "TE-17 reload invalidates old snapshot even on the same instance");
});
const System.Reflection.BindingFlags privateInstance =
    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
var tick = typeof(TrialLoadoutSnapshot).GetMethod("ReconcileBlue", privateInstance);
var gate = typeof(TrialLoadoutSnapshot).GetProperty("SaveLocked", privateInstance);
bool Locked(TrialLoadoutSnapshot s) => (bool?)gate?.GetValue(s) ?? s.IsActive;
Case("Joni save during HUD refresh", (s, p) => {
    MonoBehaviourUtil.Instance = new();
    p.Flags["equippedCharm_27"] = true;
    p.equippedCharms.Add(27);
    s.ApplyStandardizedLoadout();
    s.Restore();
    p.healthBlue = 6; // The HUD has drawn part of the full Joni set.
    Check(!s.BlocksSaving() && p.healthBlue == 3, "R7-13 a save during the HUD refresh stores the real blue masks");
    p.healthBlue += 2; // It draws the rest after the save.
    s.BlocksSaving();
    int before = HeroController.SilentInstance.HitsTaken;
    tick?.Invoke(s, new object[] { .16f, false });
    Check(HeroController.SilentInstance.HitsTaken - before == 5 && p.healthBlue == 3,
        "R7-13 a save never leaves extra blue masks on the HUD");
});
foreach (string mode in new[] { "settled", "transition", "unknown slot", "no runner", "reloaded", "shutdown" }) {
    Case("Joni " + mode, (s, p) => {
        if (mode != "no runner") MonoBehaviourUtil.Instance = new();
        p.Flags["equippedCharm_27"] = true;
        p.equippedCharms.Add(27);
        s.ApplyStandardizedLoadout();
        s.Restore();
        if (mode == "transition") GameManager.UnsafeInstance.IsInSceneTransition = true;
        if (mode == "unknown slot") GameManager.UnsafeInstance.profileID = 0;
        if (mode == "reloaded") s.OnProfileLoaded(1);
        bool different = mode == "unknown slot" || mode == "reloaded";
        if (different) p.healthBlue = 8;
        if (mode == "settled") {
            tick?.Invoke(s, new object[] { .14f, false });
            Check(Locked(s), "TE-20 no save or new entry while Joni is still refreshing");
        }
        if (tick == null) MonoBehaviourUtil.Instance?.Finish();
        else tick.Invoke(s, new object[] { .16f, mode == "shutdown" });
        if (mode == "transition") {
            Check(Locked(s), "TE-20 in-flight scene transition keeps Joni save gate");
            tick?.Invoke(s, new object[] { 10.16f, false });
        }
        Check((mode == "unknown slot" || !Locked(s)) && p.healthBlue == (different ? 8 : 3),
            "TE-20 Joni reconciliation " + mode);
        if (mode == "unknown slot") {
            GameManager.UnsafeInstance.profileID = 1;
            tick?.Invoke(s, new object[] { 1f, false });
            Check(!Locked(s) && p.healthBlue == 3, "TE-20 resume only after the original slot is known");
        }
    });
}
Console.WriteLine($"RESULT passes={passes} failures={failures}");
return failures == 0 ? 0 : 1;
