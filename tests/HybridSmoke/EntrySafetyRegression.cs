using System;
using System.IO;
using EasyHKMP.HybridCoop.TrialOfRivals;

internal static class EntrySafetyRegression {
    public static void Run(Action<bool, string> check) {
        var unlock = new TrialUnlockState(false);
        int writes = 0;
        try {
            unlock.Visit(() => {
                writes++;
                throw new IOException("Temporarily locked flag");
            });
        } catch (IOException) { }
        check(unlock.Unlocked && writes == 1, "TE-15: a failed write retains the unlock for this run");
        unlock.Visit(() => writes++);
        unlock.Visit(() => writes++);
        new TrialUnlockState(true).Visit(() => writes++);
        check(writes == 2, "TE-15: the next visit retries once, existing unlocks need no more writes");

        var sender = new TrialEntry();
        var receiver = new TrialEntry();
        sender.Open(11, false, false, 0f);
        receiver.Open(11, true, false, 0.4f);
        check(!receiver.TakeConfirmation(11, 0.5f) && receiver.BeginAcceptance(15.1f) &&
              !sender.TakeOutgoing(11, 15.2f) && receiver.AwaitingConfirmation &&
              !receiver.Incoming && !receiver.Outgoing && !receiver.BeginAcceptance(15.3f),
            "TE-16: accepting during network skew waits for confirmation, not immediate warp");
        receiver.Clear(); // DeclineEntry
        check(!receiver.TakeConfirmation(11, 15.4f) && !receiver.Pending(15.4f),
            "TE-16: even a delayed confirmation cannot undo a decline");

        sender.Open(12, false, false, 16f);
        receiver.Open(0x8000000c, false, false, 16f);
        receiver.Open(12, true, false, 16.2f); // Guest yields a crossed offer to host.
        check(receiver.BeginAcceptance(16.2f) && receiver.Pending(16.3f) &&
              !receiver.TakeConfirmation(0x8000000c, 16.3f) && receiver.AwaitingConfirmation &&
              sender.TakeOutgoing(12, 16.4f) && receiver.TakeConfirmation(12, 16.6f) &&
              !receiver.TakeConfirmation(12, 16.7f) && !receiver.Pending(16.7f),
            "TE-16: only the winning crossed invite can be confirmed and consumed once");
        receiver.Open(13, true, true, 18f);
        receiver.BeginLobbyLaunch(false, true, 18f);
        check(receiver.ShouldAutoAccept(19f) && receiver.BeginAcceptance(19f) &&
              !receiver.ShouldAutoAccept(19.1f) && !receiver.TakeConfirmation(13, 34f) &&
              !receiver.Pending(34f), "TE-16: a missing confirmation expires without renewing lobby consent");

        var current = new object();
        check(TrialProfileIdentity.Check(current, 1, null, 1) == TrialRestoreTarget.Wait &&
              TrialProfileIdentity.Check(current, 1, current, 0) == TrialRestoreTarget.Wait,
            "TE-17: missing PlayerData or indeterminate profile defers restoration");
        check(TrialProfileIdentity.Check(current, 1, new object(), 1) == TrialRestoreTarget.Replaced &&
              TrialProfileIdentity.Check(current, 1, current, 2) == TrialRestoreTarget.Replaced,
            "TE-17: do not apply an old loadout to a replacement object or another slot");
        check(TrialProfileIdentity.Check(current, 1, current, 1) == TrialRestoreTarget.Same,
            "TE-17: the original object and slot may still restore after a transient gap");

        receiver.Clear();
        receiver.Open(15, true, false, 0);
        check(!receiver.CanBufferArrival(15, 0, false) && !receiver.CanBufferArrival(0, 0, true),
            "TE-21: no early arrival without consent and no zero session");
        check(receiver.BeginAcceptance(1) && receiver.CanBufferArrival(15, 0, false) &&
              !receiver.CanBufferArrival(16, 0, false),
            "TE-21: only a matching arrival may overtake EntryConfirmed");
        check(receiver.TakeConfirmation(15, 2) && receiver.CanBufferArrival(15, 15, true) &&
              !receiver.CanBufferArrival(15, 16, true) && !receiver.CanBufferArrival(15, 15, false),
            "TE-21: a closed session cannot acknowledge the next arena");
        sender.Open(16, false, false, 0);
        check(sender.CanBufferArrival(16, 0, false) && !sender.CanBufferArrival(15, 0, false),
            "TE-21: sender accepts a matching early arrival only");

        static System.Collections.IEnumerator ExitSteps(bool broken) {
            yield return null;
            if (broken) throw new InvalidOperationException("exit HUD was destroyed");
        }
        int unlocked = 0;
        var failed = TrialEntry.GuardReturn(ExitSteps(true), () => unlocked++);
        bool began = failed.MoveNext();
        bool threw = false;
        try { failed.MoveNext(); } catch (InvalidOperationException) { threw = true; }
        check(began && threw && unlocked == 1, "TE-22: exit exception releases the pending return handle");
        var retry = TrialEntry.GuardReturn(ExitSteps(false), () => unlocked++);
        check(retry.MoveNext() && unlocked == 1 && !retry.MoveNext() && !retry.MoveNext() && unlocked == 2,
            "TE-22: a healthy retry finishes exactly once");
        var stopped = TrialEntry.GuardReturn(ExitSteps(false), () => unlocked++);
        stopped.MoveNext();
        ((IDisposable)stopped).Dispose();
        check(unlocked == 3, "TE-22: disposing a suspended return also releases its handle");
    }
}
