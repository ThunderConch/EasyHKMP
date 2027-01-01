using System;
using EasyHKMP.HybridCoop.TrialOfRivals;

internal static class SeriesRegression {
    public static void Run(Action<bool, string> check) {
        foreach (bool hostWon in new[] { true, false }) {
            var host = new TrialSeriesState();
            host.SetTarget(2);
            host.RecordRoundWin(hostWon, 1u, 0f);
            check(host.ConfirmOutcome(1u, 1f), "TC-01: the first round receipt settles that round");
            host.RecordRoundWin(hostWon, 2u, 20f);
            check(!host.CanShowChampion && !host.CanPlayAward &&
                  host.VisibleWins(hostWon) == 1 && host.VisibleWins(!hostWon) == 0,
                "TC-17: provisional championship leaves the previous score lit without crown or cheer");
            uint provisionalScoreSeq = host.ScoreSeq;
            host.SetTarget(3);
            check(!host.ResetIfCompletedForNewMatch() && host.IsSeriesComplete && host.WinsTarget == 2 &&
                  host.AwaitingOutcomeReceipt && !host.ConfirmOutcome(1u, 21f),
                "TC-01: stale receipt, rules change and quick rematch cannot clear a pending championship");
            check(host.TryAbortPlayedMatch(2u, 2u, playing: false, now: 22f) && !host.AwaitingOutcomeReceipt &&
                  !host.IsSeriesComplete && (hostWon ? host.HostWins : host.GuestWins) == 1 &&
                  host.SettledMatchGen == 2u && host.ScoreSeq > provisionalScoreSeq &&
                  !host.TryAbortPlayedMatch(2u, 2u, playing: false, now: 22f) && !host.ConfirmOutcome(2u, 22f),
                "TC-01: delayed abort restores the valid first win, duplicate decisions do nothing");
            host.RecordRoundWin(hostWon, 3u, 30f);
            check(host.ConfirmOutcome(3u, 31f) && host.CanShowChampion && host.CanPlayAward &&
                  host.VisibleWins(hostWon) == 2, "TC-17: confirmation releases both the new socket and the award");
            host.ConsumeAwardAnimation();
            check(!host.CanPlayAward && host.CanShowChampion && !host.TryAbortPlayedMatch(3u, 3u, playing: true, now: 31f) && !host.VoidMatch(3u) &&
                  host.ResetIfCompletedForNewMatch() && host.HostWins == 0 && host.GuestWins == 0,
                "TC-01: acknowledged final round permits exactly one fresh set");
        }

        var champion = new TrialSeriesState();
        champion.SetTarget(2);
        champion.RecordRoundWin(true, 1u, 0f);
        champion.ConfirmOutcome(1u, 1f);
        champion.RecordRoundWin(true, 2u, 20f);
        uint championSeq = champion.ScoreSeq;
        check(!champion.RecordRoundWin(false, 3u, 21f) && champion.IsHostChampion && champion.HostWins == 2 &&
              champion.GuestWins == 0 && champion.PendingOutcomeGen == 2u && champion.ScoreSeq == championSeq,
            "R6-06: a result cannot replace a championship whose receipt is still pending");

        var cancelled = new TrialSeriesState();
        cancelled.SetTarget(2);
        check(!cancelled.VoidMatch(1u) && !cancelled.TryAbortPlayedMatch(1u, 0u, playing: false, now: 0f) &&
              !cancelled.TryAbortPlayedMatch(1u, 1u, playing: false, now: 0f),
            "TC-14: cancelling an unplayed proposal does not void a future generation");
        cancelled.RecordRoundWin(true, 1u, 0f);
        check(cancelled.HostWins == 1 && cancelled.ConfirmOutcome(1u, 1f),
            "TC-14: the first real match scores after a cancelled proposal");
        check(cancelled.TryAbortPlayedMatch(2u, 2u, playing: true, now: 9f) &&
              !cancelled.RecordRoundWin(true, 2u, 10f) && cancelled.HostWins == 1 &&
              !cancelled.AwaitingOutcomeReceipt && cancelled.SettledMatchGen == 2u,
            "TC-14: an active round may be cancelled before its delayed final stock reaches the host");

        bool waiting = false;
        float deadline = 0f;
        TrialSeriesState.ObserveMatchEnd(10f, ref waiting, ref deadline);
        TrialSeriesState.ObserveMatchEnd(12.99f, ref waiting, ref deadline);
        check(waiting && deadline == 13f,
            "TC-15: initial terminal signal starts a single 3s wait independent of who lost the last stock");
        var guest = new TrialSeriesState();
        guest.AwaitOutcomeReceipt(4u, deadline);
        guest.AwaitOutcomeReceipt(4u, deadline + 8f);
        check(!guest.CanApplyOutcomeSnapshot(3u) && guest.CanApplyOutcomeSnapshot(4u),
            "TC-01: a delayed next-prep snapshot cannot apply the provisional championship after a void request");
        check(!guest.ConfirmOutcome(3u, 24f) && !guest.OutcomeReceiptExpired(24.99f) &&
              guest.OutcomeReceiptExpired(25f) && !guest.ConfirmOutcome(4u, 25f) && guest.OutcomeReceiptExpired(26f),
            "TC-01/19: a packet arriving before Update cannot clear an expired wait");
        guest.AwaitOutcomeReceipt(5u, 30f);
        guest.ResetForSession();
        check(!guest.AwaitingOutcomeReceipt && guest.SettledMatchGen == 0u && !guest.ConfirmOutcome(5u, 31f),
            "TC-01: leaving clears pending and settled outcome generations");

        var timeout = new TrialSeriesState();
        timeout.SetTarget(2);
        timeout.RecordRoundWin(true, 1u, 8f);
        check(!timeout.TryAbortPlayedMatch(1u, 1u, playing: false, now: 20f) &&
              !timeout.ConfirmOutcome(1u, 20.02f) && timeout.OutcomeReceiptExpired(20.02f) &&
              timeout.VisibleWins(true) == 0 && !timeout.CanPlayAward,
            "TC-19: a late abort or receipt cannot override the exit deadline");
        guest.SyncFromHost(2, 2, 1, true, true, true, lastScoredMatchGen: 6u);
        guest.AwaitOutcomeReceipt(6u, 4f);
        check(guest.VisibleWins(true) == 1 && guest.VisibleWins(false) == 1 && !guest.CanShowChampion &&
              guest.ConfirmOutcome(6u, 15.99f) && guest.VisibleWins(true) == 2 && guest.CanPlayAward,
            "TC-17/19: a mirrored score becomes visible just before timeout");

        foreach (int fps in new[] { 30, 60, 120 }) {
            foreach (int masks in new[] { 1, 9, 17, 21 }) {
                int lit = 0;
                bool ordered = true;
                for (int frame = 0; frame < fps * 3 / 2; frame++) {
                    int due = TrialStockRefill.MasksDue((float)frame / fps, masks);
                    ordered &= due >= lit && due < masks;
                    lit = due;
                }
                check(ordered && TrialStockRefill.MasksDue(1.50f, masks) == masks &&
                      TrialStockRefill.Descent(1.50f, masks) == 1f,
                    $"TC-18: {masks} masks at {fps} fps land at 1.50s, never one frame per missed beat");
            }
        }
        check(TrialStockRefill.MasksDue(0.34f, 17) == 0 && TrialStockRefill.MasksDue(0.35f, 17) == 1 &&
              TrialStockRefill.MasksDue(0.60f, 17) == 4 && TrialStockRefill.Descent(1.4f, 17) > 0f &&
              TrialStockRefill.Descent(1.4f, 17) < 1f && TrialStockRefill.MasksDue(1.8f, 17) == 17,
            "TC-18: missed beats catch up and the descent moves between mask updates");

        var armor = new TrialArmorBucket();
        armor.Reset(1);
        check(armor.ApplyDamage(1, 15f, expiresAt: 15f) == 0 &&
              armor.ApplyDamage(1, 15.01f, expiresAt: 15f) == 0 && !armor.IsBroken,
            "TC-20: queued armor damage at or after expiration never creates a break");
        check(armor.ApplyDamage(1, 14.99f, expiresAt: 15f) == 1 && armor.IsBroken,
            "TC-20: last valid pre-expiry hit still breaks armor");

        check(!TrialJarState.HasLandedFromHitCount(4) && TrialJarState.HasLandedFromHitCount(3) &&
              TrialJarState.HasLandedFromHitCount(2) && TrialJarState.HasLandedFromHitCount(1) &&
              !TrialJarState.HasLandedFromHitCount(0) && !TrialJarState.HasLandedFromHitCount(255),
            "TC-16: only a live host-confirmed crack skips the delayed jar's drop and bounce");
    }
}
