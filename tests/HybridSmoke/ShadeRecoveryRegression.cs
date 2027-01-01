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

        var profile = new ShadeProfile();
        object loaded = new object();
        profile.Bind(2, loaded);
        check(profile.Matches(2, loaded) && !profile.Matches(3, loaded) &&
              !profile.Matches(2, new object()) && !profile.Matches(2, null),
            "S17: shade recovery requires both the published slot and the original PlayerData");
        profile.Bind(0, null);
        check(!profile.Matches(2, loaded) && !profile.Matches(0, null),
            "S17: disconnect drops the owner, including when the profile ID is unknown");

        var early = new ReviveStatePacket {
            EventType = ReviveEventType.Revived, TargetPlayerId = 0, Episode = 4, Scene = scene
        };
        check(early.CompletesBeforeEntry(0, true, 3, 2) && !early.CompletesBeforeEntry(0, true, 4, 3)
            && !early.CompletesBeforeEntry(0, true, 5, 3) && !early.CompletesBeforeEntry(0, false, 3, 4)
            && !early.CompletesBeforeEntry(1, true, 3, 2),
            "S18: early completion retires an older active episode, never the current or a newer one");

        SimulateLastStrikes(check, scene);
        float nextHit = 0;
        check(ReviveEncounterRules.TryReserveHit(4, 1f, 0.2f, ref nextHit) &&
              !ReviveEncounterRules.TryReserveHit(4, 1.1f, 0.2f, ref nextHit) &&
              !ReviveEncounterRules.TryReserveHit(0, 1.2f, 0.2f, ref nextHit) &&
              ReviveEncounterRules.TryReserveHit(5, 1.2f, 0.2f, ref nextHit),
            "S20: only valid shade strikes consume a fluke, even at the cooldown boundary");
    }

    private static void SimulateLastStrikes(Action<bool, string> check, string scene) {
        ReviveStatePacket Wire(ReviveStatePacket packet) => ReviveStatePacket.Deserialize(packet.Serialize());
        const uint ownerEpisode = 3, rescuerEpisode = 17;
        var sender = new RescueHitTracker();
        var owner = new RescueHitTracker();
        var credit = new RescueCredit();
        var down = new ReviveStatePacket {
            EventType = ReviveEventType.EnteredDowned, Episode = rescuerEpisode, Scene = scene,
            RemainingHits = 15, DownCount = 1
        };
        var strike = new ReviveStatePacket {
            EventType = ReviveEventType.ReviveHit, Episode = ownerEpisode, Scene = scene, RemainingHits = 5
        };
        strike.HitSeq = sender.RecordHit(ownerEpisode, 5, out _);
        down.IncludeRescue(sender, ownerEpisode, 15, strike.HitSeq, 1f);
        check(Wire(down).RescueEpisode == 0, "S19: a nonlethal pending strike cannot postpone a wipe");
        uint first = strike.HitSeq;
        uint middle = sender.RecordHit(ownerEpisode, 5, out _);
        uint last = sender.RecordHit(ownerEpisode, 5, out _);
        sender.ArmGraceOnce(ownerEpisode, 1.4f);
        down.IncludeRescue(sender, ownerEpisode, 15, last, 1.45f);
        var received = Wire(down);
        check(received.AllowPriorStrikes(owner, ownerEpisode + 1, 1.5f) == 0 &&
              !owner.IsWipeGraceActive(rescuerEpisode, 15, 1.5f),
            "S19: a crossed rescue for another owner episode cannot arm a grace period");
        uint cutoff = received.AllowPriorStrikes(owner, ownerEpisode, 1.5f);
        check(cutoff == last && owner.IsWipeGraceActive(rescuerEpisode, 15, 1.5f),
            "S19: EnteredDowned overtaking three lethal hits delays the owner's wipe");
        int hp = 15;
        foreach (uint sequence in new[] { last + 1, middle, middle, last, first }) {
            strike.HitSeq = sequence;
            var hit = Wire(strike);
            if (hit.IsPriorStrike(cutoff, owner, rescuerEpisode, 1.8f) && credit.Record(hit.HitSeq))
                hp -= hit.RemainingHits;
        }
        check(hp == 0 && credit.AcceptedHits == 3,
            "S19: reordering, duplicating, and appending a post-down hit still gives exactly three strikes");
        received.AllowPriorStrikes(owner, ownerEpisode, 2.95f);
        check(Wire(strike).IsPriorStrike(cutoff, owner, rescuerEpisode, 2.99f) &&
            !Wire(strike).IsPriorStrike(cutoff, owner, rescuerEpisode, 3f) &&
            !owner.IsWipeGraceActive(rescuerEpisode, 15, 3.01f),
            "S19: duplicate entry cannot restart the 1.5s deadline, even when a strike arrives before Update");
        var expired = new ReviveStatePacket { EventType = ReviveEventType.EnteredDowned, DownCount = 1 };
        expired.IncludeRescue(sender, ownerEpisode, 15, last, 3f);
        check(expired.RescueEpisode == 0, "S19: a sender cannot advertise an expired rescue attempt");

    }
}
