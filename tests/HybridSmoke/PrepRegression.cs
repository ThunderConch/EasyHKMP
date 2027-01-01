using System;
using EasyHKMP.HybridCoop.TrialOfRivals;

internal static class PrepRegression {
    public static void Run(Action<bool, string> check) {
        var host = new TrialPrepHandshake();
        var guest = new TrialPrepHandshake();
        host.Reset(true);
        guest.Reset(false);
        guest.GuestOnConfigSync(0, false);
        uint id = host.HostBeginProposal(1, 1, 3, 0f);
        check(guest.GuestTryAckProposal(id, 1, 1, 3, 1, 3, true, .2f) &&
              guest.GuestInputLocked && !guest.CanGuestReady && !guest.CanGuestToggleConfig,
            "PR-09: ACK locks stations, ready and rules together");
        check(host.HostTryCommitOnAck(id, 1, 1, 1, 3, true, true, out uint match, 3.9f) &&
              match == 1 && host.HostAwaitingReceipt && host.IsHostProposalPending,
            "PR-01: a late ACK cannot start the host countdown");
        check(guest.GuestCheckCommitTimeout(4.21f) && !guest.GuestTryCommit(id, 1, 4.4f) &&
              !guest.GuestInputLocked && !guest.GuestTryAckProposal(id, 1, 1, 3, 1, 3, true, 4.5f),
            "PR-01: expired guest rejects the delayed commit and replay");
        check(host.HostCancelProposal(out uint cancelled) && cancelled == id &&
              !host.HostTryActivate(id, 1, 4.6f), "PR-01: rejection leaves the match number available");
        id = host.HostBeginProposal(1, 1, 3, 5f);
        check(!guest.GuestCancelProposal(id) &&
              !guest.GuestTryAckProposal(id, 1, 1, 3, 1, 3, true, 5.2f),
            "PR-01: cancellation outrunning its proposal prevents re-locking");
        check(host.HostCheckTimeout(9f, out _) && !host.IsHostProposalPending,
            "PR-01: silent peer releases the proposal on deadline");
        id = host.HostBeginProposal(1, 1, 3, 10f);
        check(guest.GuestTryAckProposal(id, 1, 1, 3, 1, 3, true, 10.1f) &&
              !guest.GuestTryActivate(id, 1) && !host.HostTryActivate(id, 1, 10.1f) &&
              !guest.GuestCancelProposal(id - 1) && guest.GuestInputLocked,
            "PR-01: early activation and stale cancellation have no effect");
        check(host.HostTryCommitOnAck(id, 1, 1, 1, 3, true, true, out _, 10.2f) &&
              !guest.GuestTryCommit(id, 2, 10.3f) && guest.GuestTryCommit(id, 1, 10.3f) &&
              guest.GuestInputLocked && !guest.GuestCheckCommitTimeout(15f),
            "PR-09: receipt keeps guest locked until matching activation");
        check(!host.HostTryActivate(id, 1, 14.3f) && host.HostCheckTimeout(14.3f, out _) &&
              guest.GuestActivationExpired(22.4f) && guest.GuestCancelProposal(id),
            "PR-01: no receipt or activation never silently advances a match");
        id = host.HostBeginProposal(1, 1, 3, 30f);
        check(guest.GuestTryAckProposal(id, 1, 1, 3, 1, 3, true, 30.1f) &&
              host.HostTryCommitOnAck(id, 1, 1, 1, 3, true, true, out _, 30.2f) &&
              guest.GuestTryCommit(id, 1, 30.3f) && !host.HostTryActivate(id - 1, 1, 30.4f) &&
              host.HostTryActivate(id, 1, 30.4f) && !guest.PeerCountdownDone &&
              guest.FinishPeerCountdown(id) && guest.GuestTryActivate(id, 1) &&
              !guest.GuestTryActivate(id, 1) && !host.IsHostProposalPending && !guest.GuestInputLocked,
            "PR-01: matching receipt and activation start exactly once after retry");

        check(!host.FinishPeerCountdown(id - 1) && !host.PeerCountdownDone &&
              guest.PeerCountdownDone && host.FinishPeerCountdown(id) && host.PeerCountdownDone,
            "PR-01: activation alone cannot enable PvP until the matching peer countdown ends");
        guest.Reset(false);
        check(!guest.PeerCountdownDone && !guest.FinishPeerCountdown(id),
            "PR-01: next prep forgets the prior countdown");
        guest.GuestOnConfigSync(1, false);
        check(guest.LastAckedToggleSeq == 0 && guest.GuestRecordToggle() == 1 && !guest.CanGuestReady,
            "PR-07: last round's ACK cannot prepay this round's first request");
        guest.GuestOnConfigSync(1, false);
        check(guest.CanGuestReady, "PR-07: current response permits ready");
        string order = "";
        bool Apply(uint seq, byte arg) => host.HostApplyToggles(seq, TrialConfigTarget.WinsTarget, arg,
            (_, value) => order += value.ToString());
        check(!Apply(2, 2) && !Apply(2, 3) && host.AppliedToggleSeq == 0 && order == "",
            "PR-07: a gap holds the later toggle without ACK");
        check(Apply(1, 1) && host.AppliedToggleSeq == 2 && order == "12" && !Apply(1, 1),
            "PR-07: filling the gap applies each toggle once in order");
        host.Reset(true);
        check(host.AppliedToggleSeq == 0 && !Apply(65, 4) && Apply(1, 3) && order == "123",
            "PR-07: host resets per prep and bounds queued toggles");

        var ready = new TrialReadySequence();
        check(!ready.Receive(2, 1, 1, 3, 10, true) && ready.Receive(1, 1, 1, 3, 1, true) &&
              ready.Receive(1, 1, 1, 3, 3, true) && !ready.Receive(1, 1, 1, 3, 2, false) &&
              ready.Matches(1, 3), "PR-10: ON OFF ON survives delivery order 1 3 2");
        check(ready.Receive(1, 1, 2, 4, 4, true) && !ready.Matches(1, 3) &&
              !ready.Matches(2, 3) && ready.Matches(2, 4) && !ready.Receive(1, 1, 1, 3, 5, false),
            "PR-10: retain early ready only for matching prep and revision");
        ready.Invalidate();
        check(!ready.Matches(2, 4) && !ready.Receive(1, 1, 2, 4, 4, true),
            "PR-10: invalidation never resurrects an older packet");

        // R5-03 (T1/T3/T5/T6): explicit guard tests killing mutations in HostTryCommitOnAck and GuestTryAckProposal/GuestTryCommit.
        var gHost = new TrialPrepHandshake();
        var gGuest = new TrialPrepHandshake();
        gHost.Reset(true); gGuest.Reset(false);
        uint gp = gHost.HostBeginProposal(1u, 1u, 1u, 0f);
        check(!gGuest.GuestTryAckProposal(gp, 1u, 1u, 1u, 1u, 1u, true, 0f),
            "R5-03 (T3): guest without initial ConfigSync refuses MatchStart");
        gGuest.GuestOnConfigSync(0u, false);
        gGuest.GuestRecordToggle();
        check(!gGuest.GuestTryAckProposal(gp, 1u, 1u, 1u, 1u, 1u, true, 0f),
            "R5-03 (T3): guest awaiting toggle echo refuses MatchStart");
        gGuest.GuestOnConfigSync(gGuest.LastSentToggleSeq, false);
        check(gGuest.GuestTryAckProposal(gp, 1u, 1u, 1u, 1u, 1u, true, 0f) &&
              !gGuest.GuestTryCommit(gp + 1u, 1u, 0.1f) && !gGuest.GuestTryCommit(gp, 2u, 0.1f) &&
              gGuest.IsGuestAwaitingCommit,
            "R5-03 (T6): guest rejects commit for mismatched proposalId or matchGen");
        check(!gHost.HostTryCommitOnAck(gp, 1u, 1u, 1u, currentRev: 2u, true, true, out _, 0.2f) && !gHost.HostAwaitingReceipt,
            "R5-03 (T1): changed config revision stops Host commit");
        gHost.HostCancelProposal(out _);
        gp = gHost.HostBeginProposal(1u, 1u, 1u, 1f);
        check(!gHost.HostTryCommitOnAck(gp, 1u, 1u, 1u, 1u, hostReadyAndFree: false, remoteStillReady: true, out _, 1.1f) && !gHost.HostAwaitingReceipt,
            "R5-03 (T5): unready Host stops commit");
        gHost.HostCancelProposal(out _);
        gp = gHost.HostBeginProposal(1u, 1u, 1u, 2f);
        check(!gHost.HostTryCommitOnAck(gp, 1u, 1u, 1u, 1u, hostReadyAndFree: true, remoteStillReady: false, out _, 2.1f) && !gHost.HostAwaitingReceipt,
            "R5-03 (T5): unready Guest stops commit");
    }
}
