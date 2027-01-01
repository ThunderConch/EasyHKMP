using System;
using EasyHKMP.HybridCoop.Core;
using EasyHKMP.HybridCoop.Revive;

internal static class ShadeRecoveryRegression {
    public static void Run(Action<bool, string> check) {
        const string scene = "Crossroads_04";
        var owner = new ShadeEpisodeTracker();
        uint first = owner.Observe(scene, 4f, 8f);
        owner.NotifyLocalDeath();
        uint second = owner.Observe(scene, 4f, 8f);
        uint pending = 0;
        foreach (uint delivered in new[] { second, first, 0u }) {
            if (ReviveEncounterRules.MatchesProxy(scene, delivered, owner.ActiveScene, owner.CurrentShadeId))
                pending = delivered;
        }
        check(pending == second && owner.MatchesActiveShade(scene, pending),
            "S14: delayed first clear cannot replace a matching second clear while loading");
        check(!ReviveEncounterRules.MatchesProxy("Hive_05", second, scene, second) &&
              !ReviveEncounterRules.MatchesProxy(scene, first, scene, second),
            "S14: finishing an obsolete proxy cannot clear its replacement's pin");
        owner.Clear();
        check(!ReviveEncounterRules.MatchesProxy(scene, second, owner.ActiveScene, owner.CurrentShadeId),
            "S14: a cleared or disconnected owner cannot accept the same recovery twice");

        bool CanDamage(bool enabled, int hp, uint ep) =>
            ReviveEncounterRules.CanProxyAttack(enabled, hp, scene, ep, scene, second);
        check(CanDamage(true, 1, second) && !CanDamage(true, 0, second) &&
              !CanDamage(false, 1, second) && !CanDamage(true, 1, first),
            "S15: a proxy orb has no damage window after its owner dies, retires or is replaced");

        var credit = new RescueCredit();
        check(credit.Record(2) && !credit.Record(2) && credit.Record(1) && credit.Record(3) &&
              credit.AcceptedHits == 3, "S16: uniquely accepted rescue hits count once in any order");
        var reply = new ReviveStatePacket {
            EventType = ReviveEventType.Revived, Scene = scene, HitSeq = 3,
            Episode = 7, AcceptedHits = credit.AcceptedHits
        };
        var bytes = reply.Serialize();
        var final = ReviveStatePacket.Deserialize(bytes);
        check(final.AcceptedHits == 3 && final.HitSeq == 3 && final.Episode == 7 &&
              ReviveStatePacket.Deserialize(bytes[..^1]).AcceptedHits == 0,
            "S16: final payload carries the accepted count independently from the hit ID");
        foreach (byte[] acknowledgements in new[] {
            new byte[] { 1, 2, 3 }, new byte[] { final.AcceptedHits, 2, 1 }, new byte[] { 2, 2, 1, 3 }
        }) {
            int granted = 0;
            foreach (byte count in acknowledgements) granted += RescueCredit.UnpaidSoul(count, granted);
            check(granted == 12, "S16: three hits grant 12 soul for replies " + string.Join(",", acknowledgements));
        }
        credit.Reset();
        check(credit.AcceptedHits == 0 && credit.Record(1) && RescueCredit.UnpaidSoul(9, 12) == 8 &&
              RescueCredit.UnpaidSoul(9, 20) == 0,
            "S16: rescue credit resets for a new down and never exceeds the 20 soul cap");
    }
}
