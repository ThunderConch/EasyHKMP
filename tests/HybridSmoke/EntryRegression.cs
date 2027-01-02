using System;
using EasyHKMP.HybridCoop.Core;
using EasyHKMP.HybridCoop.TrialOfRivals;

internal static class EntryRegression {
    public static void Run(Action<bool, string> check) {
        foreach (bool hostTrial in new[] { false, true }) {
            foreach (bool guestTrial in new[] { false, true }) {
                var (host, guest) = Peer.Pair();
                host.Link(guest);
                var hostRouter = new HybridPacketRouter(host);
                var guestRouter = new HybridPacketRouter(guest);
                using var h = new HybridReadyLobby(host, hostRouter);
                using var g = new HybridReadyLobby(guest, guestRouter);
                var hostEntry = new TrialEntry();
                var guestEntry = new TrialEntry();
                h.Open(true, hostTrial);
                g.Open(false, guestTrial);
                h.SetReady(() => {
                    if (h.LocalWantsTrial) hostEntry.BeginLobbyLaunch(true, h.PartnerWantsTrial, 2f);
                });
                g.SetReady(() => {
                    if (g.LocalWantsTrial) guestEntry.BeginLobbyLaunch(false, g.PartnerWantsTrial, 2f);
                });
                g.Tick(1f); // Host can send Start before its own Ready.
                h.TryStartGame();
                hostEntry.Arrive(2f);
                guestEntry.Arrive(2f);
                check(!h.IsOpen && !g.IsOpen && h.PartnerWantsTrial == guestTrial &&
                    g.PartnerWantsTrial == hostTrial && hostEntry.ShouldOffer(2f) == hostTrial &&
                    guestEntry.ShouldOffer(2f) == (guestTrial && !hostTrial),
                    $"TE-12: lobby consent selects one inviter (host trial={hostTrial}, guest trial={guestTrial})");
                guestEntry.Open(17, true, true, 3f);
                check(guestEntry.ShouldAutoAccept(3f) == (guestTrial && hostTrial) &&
                    !guestEntry.ShouldAutoAccept(17f),
                    $"TE-12: auto-accept requires both launch choices and expires (host={hostTrial}, guest={guestTrial})");
                guest.Unlink();
                check(!h.LocalWantsTrial && !h.PartnerWantsTrial, "TE-12: a returning partner cannot inherit launch consent");
                hostRouter.Dispose();
                guestRouter.Dispose();
            }
        }

        var entry = new TrialEntry();
        entry.BeginLobbyLaunch(false, true, 0f);
        entry.Arrive(0f);
        check(entry.ExpireLaunch(15f) && !entry.Pending(15f) && !entry.ExpireLaunch(16f),
            "TE-12: even if no offer arrives, pending launch expires exactly once");
        entry.Open(7, true, true, 1f);
        entry.BeginLobbyLaunch(false, true, 2f);
        check(entry.ShouldAutoAccept(3f), "TE-12: an initial offer can overtake the host's lobby start");
        entry.Clear();
        entry.BeginLobbyLaunch(false, true, 0f);
        entry.Open(1, true, false, 1f);
        check(!entry.ShouldAutoAccept(2f), "TE-12: even within the launch window a manual invite needs explicit consent");
        check(!entry.CheckInput(false, false, false, false) && !entry.CheckInput(false, false, true, true) &&
              !entry.CheckInput(true, false, true, true),
            "5-12: a summon combo pressed before the first visible prompt and held into it cannot accept");
        check(!entry.CheckInput(true, false, false, false) && entry.CheckInput(true, false, true, true),
            "5-12: release after a rendered whisper arms a subsequent intentional press");
        check(!entry.CheckInput(true, true, false, false) && !entry.CheckInput(true, false, true, true),
            "5-12: closing another modal while holding the combination cannot accept");
        entry.Clear();
        entry.Open(19, false, false, 10f);
        check(!entry.TakeOutgoing(1, 11f) && entry.Pending(11f) && entry.TakeOutgoing(19, 11f) &&
              !entry.Pending(11f) && !entry.TakeOutgoing(19, 11f),
            "TE-14: valid acceptance consumes the request once, before any transition can fail");
        check(!TrialEntry.MatchesSession(1, 19) && !TrialEntry.MatchesSession(0, 19) &&
              TrialEntry.MatchesSession(19, 19),
            "TE-13: an old incoming decline cannot close the new reverse session");
        entry.Open(20, false, false, 11f);
        check(!entry.TakeOutgoing(20, 26f) && !entry.Pending(26f),
            "TE-02: an outgoing offer expires at the exact deadline, even before the next Update");

        CheckLoading(check);
    }

    // R6-01: The lobby starts both games before their saves load. A new profile also plays the opening first.
    private static void CheckLoading(Action<bool, string> check) {
        foreach (float load in new[] { 4f, 40f, 180f }) {
            foreach (bool hostFirst in new[] { true, false }) {
                var host = new TrialEntry();
                var guest = new TrialEntry();
                host.BeginLobbyLaunch(true, true, 0f);
                guest.BeginLobbyLaunch(false, true, 0f);
                float hostAt = hostFirst ? 3f : load, guestAt = hostFirst ? load : load - 2f;
                if (!hostFirst) guest.Arrive(guestAt);
                check(!host.ExpireLaunch(hostAt) && !guest.ExpireLaunch(hostAt),
                    $"R6-01: loading does not use up the entry time (load={load}, host first={hostFirst})");
                host.Arrive(hostAt);
                bool offered = host.ShouldOffer(hostAt);
                host.Open(21, false, true, hostAt);
                guest.Open(21, true, true, hostAt + 0.1f);
                check(offered && !guest.ExpireLaunch(guestAt) && guest.Pending(Math.Max(hostAt, guestAt)),
                    $"R6-01: the offer waits for a player who is still loading (load={load}, host first={hostFirst})");
                float now = Math.Max(hostAt, guestAt) + 0.2f;
                guest.Arrive(now);
                check(guest.ShouldAutoAccept(now) && guest.BeginAcceptance(now) &&
                      guest.EnteringFromLobby(now + 0.05f) && !guest.OwesDecline &&
                      host.TakeOutgoing(21, now + 0.1f) && guest.TakeConfirmation(21, now + 0.2f) &&
                      !guest.EnteringFromLobby(now + 0.2f),
                    $"R6-01/TE-16: both lobby choices still complete two-phase entry on arrival (load={load}, host first={hostFirst})");
            }
        }

        var late = new TrialEntry();
        late.BeginLobbyLaunch(false, true, 10f);
        late.Arrive(308f);
        check(late.ExpireLaunch(310f) && !late.EnteringFromLobby(310f),
            "R7: exhausting the load budget does not start another five minutes of shell suppression");
        late.BeginLobbyLaunch(false, true, 400f);
        late.Arrive(401f);
        check(late.ExpireLaunch(416f) && late.EnteringFromLobby(699f) && !late.EnteringFromLobby(700f),
            "R7: a late host can still ask, but only inside the original lobby budget");

        var waiting = new TrialEntry();
        waiting.BeginLobbyLaunch(false, true, 0f);
        waiting.Arrive(20f);
        waiting.Arrive(30f);
        check(waiting.WaitingForHost && waiting.EnteringFromLobby(34.9f) && waiting.ExpireLaunch(35f) &&
              !waiting.WaitingForHost && !waiting.Pending(35f),
            "R6-01: the entry time starts once on arrival and is never extended");
        check(waiting.EnteringFromLobby(89f),
            "R6-01: the King's Pass shell stays away until the late host has asked");
        waiting.Open(22, true, true, 90f);
        waiting.Arrive(90f);
        check(waiting.EnteringFromLobby(104.9f) && !waiting.EnteringFromLobby(105f),
            "R6-01: the King's Pass shell can appear once that invite has ended");
        check(!waiting.ShouldAutoAccept(91f) && waiting.Pending(104.9f) && !waiting.Pending(105f) &&
              waiting.OwesDecline,
            "R6-01: a host who loads much longer needs a fresh yes, and an unanswered offer is declined");

        var lateR7 = new TrialEntry();
        lateR7.BeginLobbyLaunch(false, true, 0f);
        lateR7.Arrive(20f);
        lateR7.ExpireLaunch(35f);
        check(lateR7.EnteringFromLobby(299f) && !lateR7.EnteringFromLobby(300f),
            "R7-17: the shell is held back no longer than the host's own loading limit");
        lateR7.Clear();
        lateR7.Open(26, true, true, 400f);
        lateR7.Arrive(405f);
        lateR7.Arrive(415f);
        check(lateR7.Pending(419.9f) && !lateR7.Pending(420f), "R6-01: arriving twice does not renew an invite");

        var seated = new TrialEntry();
        seated.BeginLobbyLaunch(false, true, 0f);
        check(!seated.TakeSeatHint(false) && seated.TakeSeatHint(true) && !seated.TakeSeatHint(true),
            "R7-18: a seated player is told once how to enter");
        seated.BeginLobbyLaunch(false, true, 1f);
        seated.Arrive(2f);
        check(!seated.TakeSeatHint(true), "R7-18: no bench hint after the player has arrived");
        seated.BeginLobbyLaunch(false, true, 3f);
        seated.Open(27, true, true, 4f);
        check(!seated.TakeSeatHint(true), "R7-18: a visible invite carries its own bench text");

        waiting.Clear();
        waiting.BeginLobbyLaunch(false, true, 200f);
        waiting.Arrive(200f);
        waiting.ExpireLaunch(215f);
        bool held = waiting.EnteringFromLobby(216f);
        waiting.Clear();
        check(held && !waiting.EnteringFromLobby(216f), "R6-01: a partner who leaves no longer holds back the shell");

        var absent = new TrialEntry();
        absent.BeginLobbyLaunch(true, true, 0f);
        check(absent.ShouldOffer(299f) && !absent.ShouldOffer(300f) && absent.ExpireLaunch(300f) &&
              !absent.EnteringFromLobby(300f),
            "R6-01: a game that never finishes loading still gives up");
        absent.Open(23, false, true, 10f);
        check(absent.EnteringFromLobby(309f) && !absent.Pending(310f) && !absent.OwesDecline,
            "R6-01: an unanswered lobby offer ends even if no decline arrives");

        var manual = new TrialEntry();
        manual.Open(24, true, false, 0f);
        manual.Arrive(5f);
        check(manual.Pending(14.9f) && !manual.Pending(15f) && !manual.OwesDecline && !manual.EnteringFromLobby(1f),
            "R6-01: an invite from the signpost keeps its own 15 seconds");

        check(manual.AnswersInvite(fromLobby: false, 1f) && !manual.AnswersInvite(fromLobby: true, 1f) &&
              !manual.AnswersInvite(fromLobby: false, 15f),
            "R6-02: striking the signpost answers a live invite instead of doing nothing");
        manual.Open(25, false, false, 20f);
        check(!manual.AnswersInvite(fromLobby: false, 21f), "R6-02: a player cannot answer their own invite");
    }
}
