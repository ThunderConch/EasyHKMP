using System;
using EasyHKMP.HybridCoop.Core;

internal static class ShadeRegression {
    public static void Run(Action<bool, string> check) {
        var tracker = new RescueHitTracker();
        uint first = tracker.RecordHit(7, 5, out _);
        uint second = tracker.RecordHit(7, 5, out _);
        check(tracker.AcknowledgeHit(7, second) == 5 &&
              tracker.AcknowledgeHit(7, second) == 5,
            "S2: hit 2 and its duplicate only acknowledge hit 2");
        uint third = tracker.RecordHit(7, 5, out int inFlight);
        check(inFlight == 10 && tracker.IsWipeGraceActive(7, 10, 1f),
            "S2: delayed first hit plus third hit cover the remaining 10 HP and defer the wipe");
        tracker.AcknowledgeHit(6, first);
        check(tracker.SumUnacked() == 10 && tracker.AcknowledgeHit(7, 0) == 10 &&
              tracker.AcknowledgeHit(7, third) == 5 && tracker.AcknowledgeHit(7, first) == 0,
            "S2: stale episodes and zero IDs leave hits intact, and reordered replies drain them individually");
        check(!tracker.IsWipeGraceActive(7, 10, 2.5f) && !tracker.IsWipeGraceActive(7, 10, 4f),
            "S2: reordered confirmations never restart the episode's wipe timer");

        foreach (string scene in new[] { "GG_False_Knight", "GG_Hornet_1" }) {
            check(ReviveEncounterRules.GodhomeEncounter(scene, false) == EncounterType.DreamBoss &&
                  ReviveEncounterRules.GodhomeEncounter(scene, true) == EncounterType.Pantheon,
                $"S11: {scene} uses an independent down count outside a live Pantheon sequence");
        }
        check(ReviveEncounterRules.GodhomeEncounter("GG_Spa", true) == null &&
              ReviveEncounterRules.GodhomeEncounter("GG_Workshop", false) == null &&
              ReviveEncounterRules.GodhomeEncounter("Crossroads_10", true) == null,
            "S11: neither rest rooms nor ordinary arenas use the Pantheon down counter");

        check(!ReviveEncounterRules.CanHitShell(true, true, true, false) &&
              ReviveEncounterRules.CanHitShell(true, false, true, false) &&
              !ReviveEncounterRules.CanHitShell(true, false, false, false),
            "S12: the shell only accepts a fallback hit when a downed partner has no escaped Shade");
        check(ReviveEncounterRules.CanAttack(3, 3, true, false, false) &&
              !ReviveEncounterRules.CanAttack(3, 3, true, false, true) &&
              !ReviveEncounterRules.CanAttack(3, 4, true, false, false) &&
              !ReviveEncounterRules.CanAttack(3, 3, false, false, false) &&
              !ReviveEncounterRules.CanAttack(3, 3, true, true, false),
            "S13: attacks and orbs stop on victory, episode change, revival, or the rescuer's down");
    }
}
