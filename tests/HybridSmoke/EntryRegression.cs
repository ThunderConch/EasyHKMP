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
    }
}
