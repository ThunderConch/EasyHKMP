using System;
using System.Collections.Generic;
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
              host.HostTryActivate(id, 1, 30.4f) && !guest.Countdown.CanFight(30.4f) &&
              guest.GuestTryActivate(id, 1) &&
              !guest.GuestTryActivate(id, 1) && !host.IsHostProposalPending && !guest.GuestInputLocked,
            "PR-01: matching receipt and activation start exactly once after retry");

        var h = host.Countdown;
        var g = guest.Countdown;
        h.Begin(id, 100);
        g.Begin(id, 700);
        uint sample = h.Probe(id, 100);
        check(!h.ReceivePulse(id, 1, 0, 100.1f) && !g.Stamp(id - 1, sample, 700.1f) &&
              g.Stamp(id, sample, 700.05f) && !g.Stamp(id, sample, 700.06f),
            "PR-01: activation alone, stale proposals and duplicate probes cannot unlock controls");
        check(!h.Measure(id, sample, 102.1f, out _, out bool retry) && retry,
            "PR-01: asymmetric two-second delay on a clock sample requires a fresh probe");
        uint fresh = h.Probe(id, 102.1f);
        check(g.Stamp(id, fresh, 702.15f) && !h.Measure(id, sample, 102.16f, out _, out _) &&
              !g.Schedule(id, sample, .1f, 702.17f) && !g.Schedule(id, fresh, float.NaN, 702.17f),
            "PR-01: a retried probe rejects stale and invalid schedules");
        bool measured = h.Measure(id, fresh, 102.2f, out float rtt, out _);
        check(measured && g.Schedule(id, fresh, rtt, 702.25f) &&
              Exchange(h, g, 104.25f, 704.25f) && !h.CanFight(104.25f) && !g.CanFight(704.25f) &&
              !h.CanFight(104.59f) && !g.CanFight(704.59f) &&
              h.CanFight(104.61f) && g.CanFight(704.61f),
            "PR-01: delaying one completion by two seconds still opens at the same tick on unrelated clocks");
        h.Begin(id, 0);
        g.Begin(id, 0);
        sample = h.Probe(id, 0);
        check(g.Stamp(id, sample, .05f) && h.Measure(id, sample, .1f, out rtt, out _) &&
              g.Schedule(id, sample, rtt, .15f) && Exchange(g, h, 2.2f, 2.2f) &&
              !h.CanFight(2.21f) && !g.CanFight(2.21f) && g.CanFight(2.51f) && h.CanFight(2.51f),
            "PR-01: delaying the return confirmation also cannot unlock the host early");
        h.Begin(id, 0);
        g.Begin(id, 0);
        sample = h.Probe(id, 0);
        check(g.Stamp(id, sample, .05f) && h.Measure(id, sample, .1f, out rtt, out _) &&
              !g.Schedule(id, sample, rtt, 2.51f) && !h.ReceivePulse(id, 1, 0, 2.51f) &&
              h.Expired(2.51f) && !h.CanFight(2.51f) && g.Expired(12) && !g.CanFight(12),
            "PR-01: a missed start tick cannot be reactivated by stale schedule or confirmation");
        h.Begin(id, 0);
        check(h.Probe(id, 10) == 0 && h.Expired(12) && !h.CanFight(12) && !h.ReceivePulse(id, 1, 0, 12),
            "PR-01: no usable RTT within the twelve-second window prevents a start");
        CheckCountdownLink(check);
        var unscheduled = new TrialCountdown();
        unscheduled.Begin(9, 0f);
        check(!unscheduled.CanFight(1f), "R7-19: a countdown without a start time never opens combat");
        var busy = new TrialPrepHandshake();
        busy.Reset(false);
        busy.GuestOnConfigSync(0, true);
        check(!busy.GuestTryAckProposal(1, 1, 1, 1, 1, 1, false, 0f) && !busy.GuestInputLocked &&
              busy.GuestTryAckProposal(1, 1, 1, 1, 1, 1, true, 0f) && busy.GuestInputLocked,
            "R7-19: a guest who is not ready or still changing rules cannot be locked into a start");
        guest.Reset(false);
        check(!g.CanFight(20) && !g.Stamp(id, fresh, 20),
            "PR-01: next prep forgets the prior countdown");
        check(!guest.PrepTimedOut(true, 35, 34.9f) && guest.PrepTimedOut(true, 35, 35) &&
              host.PrepTimedOut(false, 35, 35) && !host.PrepTimedOut(true, 35, 35),
            "PR-11: a rematch arrival without its initial config cannot strand the guest");
        guest.GuestOnConfigSync(1, false);
        check(!guest.PrepTimedOut(true, 35, 36) && !guest.GuestTryAckProposal(1, 0, 2, 1, 2, 1, true, 36) &&
              !guest.GuestTryAckProposal(1, 1, 0, 1, 0, 1, true, 36),
            "PR-11: valid config enables rematch, zero match and prep are refused");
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

    private static bool Exchange(TrialCountdown a, TrialCountdown b, float ta, float tb) =>
        a.TryPulse(ta, out uint id, out byte ai, out byte ae) &&
        b.ReceivePulse(id, ai, ae, tb + .025f) &&
        b.TryPulse(tb + .025f, out uint other, out byte bi, out byte be) &&
        a.ReceivePulse(other, bi, be, ta + .05f) &&
        a.TryPulse(ta + .05f, out id, out ai, out ae) &&
        b.ReceivePulse(id, ai, ae, tb + .075f);

    private static void CheckCountdownLink(Action<bool, string> check) {
        const uint id = 9;
        var host = new TrialCountdown();
        var guest = new TrialCountdown();
        bool Schedule() {
            host.Begin(id, 100);
            guest.Begin(id, 700);
            uint sample = host.Probe(id, 100);
            return guest.Stamp(id, sample, 700.05f) &&
                   host.Measure(id, sample, 100.1f, out float rtt, out _) &&
                   guest.Schedule(id, sample, rtt, 700.15f);
        }

        check(Schedule() && Exchange(host, guest, 100.2f, 700.2f) &&
              host.ReceivePulse(id, 2, 2, 102.4f) &&
              !host.CanFight(102.51f) && !guest.CanFight(702.51f),
            "PR-01: stale echo arriving just before launch cannot renew proof of a live peer");
        check(Schedule() && !host.ReceivePulse(id + 1, 1, 0, 102) &&
              !host.ReceivePulse(id, 1, 1, 102) && !host.ReceivePulse(id, 255, 0, 102) &&
              Exchange(host, guest, 102, 702) && !guest.ReceivePulse(id, 1, 0, 702.1f) &&
              !host.ReceivePulse(id, 1, 1, 102.1f) && !host.ReceivePulse(id, 2, 0, 102.1f) &&
              !host.TryPulse(102.1f, out _, out _, out _) &&
              host.CanFight(102.51f) && guest.CanFight(702.51f) && !host.CanFight(102.8f),
            "PR-01: refuse foreign, impossible, reordered and duplicate pulses, and missed release after stall");

        foreach (int fps in new[] { 30, 60, 120 }) {
            for (int outage = 0; outage <= 3; ++outage) {
                bool ok = Schedule();
                var wire = new List<(int frame, bool toGuest, uint proposal, byte sequence, byte echo)>();
                int delivered = 0;
                int limit = fps * 5 / 2;
                for (int frame = (int)Math.Ceiling(.15 * fps); frame < limit; ++frame) {
                    float t = (float)frame / fps;
                    for (int i = wire.Count - 1; i >= 0; --i) {
                        var packet = wire[i];
                        if (packet.frame > frame) continue;
                        wire.RemoveAt(i);
                        TrialCountdown target = packet.toGuest ? guest : host;
                        float now = (packet.toGuest ? 700 : 100) + t;
                        if (target.ReceivePulse(packet.proposal, packet.sequence, packet.echo, now)) ++delivered;
                    }
                    void Send(TrialCountdown from, bool toGuest, float now) {
                        if (!from.TryPulse(now, out uint proposal, out byte sequence, out byte echo)) return;
                        if ((outage == 1 && toGuest) || (outage == 2 && !toGuest) ||
                            (outage == 3 && toGuest && t > 1f)) return;
                        // Delay the first message two seconds, lose the fourth, duplicate the rest.
                        if (sequence == 4) return;
                        int at = frame + (sequence == 1 ? 2 * fps : (int)Math.Ceiling(.05 * fps));
                        wire.Add((at, toGuest, proposal, sequence, echo));
                        wire.Add((at + 1, toGuest, proposal, sequence, echo));
                    }
                    Send(host, true, 100 + t);
                    Send(guest, false, 700 + t);
                    ok &= !host.CanFight(100 + t) && !guest.CanFight(700 + t);
                }
                bool shouldStart = outage == 0;
                check(ok && delivered > 0 && host.CanFight(102.51f) == shouldStart &&
                      guest.CanFight(702.51f) == shouldStart && host.Expired(102.51f) != shouldStart &&
                      guest.Expired(702.51f) != shouldStart,
                    $"PR-01: two clocks at {fps} fps, one-way outage case {outage}, both start={shouldStart}");
            }
        }
    }
}
