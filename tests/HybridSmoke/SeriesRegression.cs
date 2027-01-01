using System;
using EasyHKMP.HybridCoop.TrialOfRivals;

internal static class SeriesRegression {
    public static void Run(Action<bool, string> check) {
        foreach (bool hostWon in new[] { true, false }) {
            var host = new TrialSeriesState();
            host.SetTarget(2);
            host.RecordRoundWin(hostWon, 1u, 0f);
            check(host.ConfirmOutcome(1u), "TC-01: the first round receipt settles that round");
            host.RecordRoundWin(hostWon, 2u, 20f);
            uint provisionalScoreSeq = host.ScoreSeq;
            host.SetTarget(3);
            check(!host.ResetIfCompletedForNewMatch() && host.IsSeriesComplete && host.WinsTarget == 2 &&
                  host.AwaitingOutcomeReceipt && !host.ConfirmOutcome(1u),
                "TC-01: stale receipt, rules change and quick rematch cannot clear a pending championship");
            check(host.TryAbortPlayedMatch(2u, 2u, playing: false) && !host.AwaitingOutcomeReceipt &&
                  !host.IsSeriesComplete && (hostWon ? host.HostWins : host.GuestWins) == 1 &&
                  host.SettledMatchGen == 2u && host.ScoreSeq > provisionalScoreSeq &&
                  !host.TryAbortPlayedMatch(2u, 2u, playing: false) && !host.ConfirmOutcome(2u),
                "TC-01: delayed abort restores the valid first win, duplicate decisions do nothing");
            host.RecordRoundWin(hostWon, 3u, 30f);
            check(host.ConfirmOutcome(3u) && !host.TryAbortPlayedMatch(3u, 3u, playing: true) && !host.VoidMatch(3u) &&
                  host.ResetIfCompletedForNewMatch() && host.HostWins == 0 && host.GuestWins == 0,
                "TC-01: acknowledged final round permits exactly one fresh set");
        }

        var cancelled = new TrialSeriesState();
        cancelled.SetTarget(2);
        check(!cancelled.VoidMatch(1u) && !cancelled.TryAbortPlayedMatch(1u, 0u, playing: false) &&
              !cancelled.TryAbortPlayedMatch(1u, 1u, playing: false),
            "TC-14: cancelling an unplayed proposal does not void a future generation");
        cancelled.RecordRoundWin(true, 1u, 0f);
        check(cancelled.HostWins == 1 && cancelled.ConfirmOutcome(1u),
            "TC-14: the first real match scores after a cancelled proposal");
        check(cancelled.TryAbortPlayedMatch(2u, 2u, playing: true) &&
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
        check(!guest.ConfirmOutcome(3u) && !guest.OutcomeReceiptExpired(24.99f) &&
              guest.OutcomeReceiptExpired(25f) && guest.ConfirmOutcome(4u) && !guest.OutcomeReceiptExpired(26f),
            "TC-01: guest waits for this round's resolution and the wait is bounded");
        guest.AwaitOutcomeReceipt(5u, 30f);
        guest.ResetForSession();
        check(!guest.AwaitingOutcomeReceipt && guest.SettledMatchGen == 0u && !guest.ConfirmOutcome(5u),
            "TC-01: leaving clears pending and settled outcome generations");

        check(!TrialJarState.HasLandedFromHitCount(4) && TrialJarState.HasLandedFromHitCount(3) &&
              TrialJarState.HasLandedFromHitCount(2) && TrialJarState.HasLandedFromHitCount(1) &&
              !TrialJarState.HasLandedFromHitCount(0) && !TrialJarState.HasLandedFromHitCount(255),
            "TC-16: only a live host-confirmed crack skips the delayed jar's drop and bounce");
    }
}
