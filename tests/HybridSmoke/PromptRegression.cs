using System;
using EasyHKMP.HybridCoop.Core;
using UnityEngine;

internal static class PromptRegression {
    public static void Run(Action<bool, string> check) {
        var originalGame = GameManager.instance;
        var originalKey = Input.key;
        int originalFrame = Time.frameCount;
        try {
            CoopInput.ResetForTests();
            var gm = new GameManager();
            GameManager.instance = gm;
            var actions = gm.inputActions;
            Input.key = default;
            Time.frameCount = 100;
            bool summon = true;
            CoopInput.SummonPromptActiveProvider = () => summon;
            var gate = new CoopInput.SummonAcceptGate();
            actions.up.IsPressed = actions.quickMap.IsPressed = actions.quickMap.WasPressed = true;
            check(!CoopInput.CarryPressed() && !gate.TryAccept(KeyCode.Y),
                "5-15: a pending summon owns the combo without accepting an unseen invite");
            gate.OnHintPainted(3.6f);
            actions.up.IsPressed = actions.quickMap.IsPressed = actions.quickMap.WasPressed = false;
            gate.TryAccept(KeyCode.Y);
            actions.up.IsPressed = actions.quickMap.IsPressed = actions.quickMap.WasPressed = true;
            check(!gate.TryAccept(KeyCode.Y), "5-15: first faint hint cannot arm acceptance");
            gate.OnHintPainted(4f);
            check(!gate.TryAccept(KeyCode.Y), "5-15: held carry combo cannot become summon consent");
            actions.quickMap.IsPressed = actions.quickMap.WasPressed = false;
            gate.TryAccept(KeyCode.Y);
            actions.quickMap.IsPressed = actions.quickMap.WasPressed = true;
            check(!gate.TryAccept(KeyCode.Y), "5-15: releasing only Map leaves the old Up input held");
            actions.up.IsPressed = actions.quickMap.IsPressed = actions.quickMap.WasPressed = false;
            gate.TryAccept(KeyCode.Y);
            Time.frameCount++;
            actions.up.IsPressed = actions.quickMap.IsPressed = actions.quickMap.WasPressed = true;
            check(gate.TryAccept(KeyCode.Y), "5-15: a fresh combo after visible prompt accepts");
            CoopInput.ConsumeAccept();
            summon = false;
            check(!CoopInput.CarryPressed(), "5-15: accepting a summon cannot start a carry later in that frame");

            Time.frameCount++;
            actions.up.IsPressed = actions.quickMap.IsPressed = actions.quickMap.WasPressed = false;
            gate = default;
            gate.OnHintPainted(5f);
            gate.TryAccept(KeyCode.Y);
            Input.key = KeyCode.Y;
            CoopInput.TextInputActiveProvider = () => true;
            bool chat = gate.TryAccept(KeyCode.Y);
            CoopInput.TextInputActiveProvider = null;
            check(!chat && !gate.TryAccept(KeyCode.Y), "5-15: chat requires fresh release before keyboard consent");
            Input.key = default;
            gate.TryAccept(KeyCode.Y);
            Input.key = KeyCode.Y;
            check(gate.TryAccept(KeyCode.Y), "5-15: keyboard acceptance survives chat after a fresh press");

            Time.frameCount++;
            Input.key = KeyCode.N;
            summon = true;
            check(CoopInput.IsVoteInputBlocked && CoopInput.DeclinePressed(KeyCode.N),
                "5-16: outgoing summon gets cancel before the vote can decline");
            CoopInput.ConsumeDecline();
            summon = false;
            check(CoopInput.IsVoteInputBlocked && !CoopInput.DeclinePressed(KeyCode.N),
                "5-16: after cancel an NPC vote cannot reuse the same press");
            Time.frameCount++;
            Input.key = default;
            actions.down.IsPressed = actions.quickMap.WasPressed = true;
            check(!CoopInput.IsVoteInputBlocked && CoopInput.DeclinePressed(KeyCode.N),
                "5-16: the next independent decline belongs to the NPC vote");
            actions.quickMap.IsPressed = true;
            CoopInput.ExclusivePromptActiveProvider = () => true;
            check(!CoopInput.WarpPressed(KeyCode.G) && !CoopInput.WarpHeld(KeyCode.G, out _),
                "5-17: the vote owns Down + Map when the warp controller runs first");
            CoopInput.ExclusivePromptActiveProvider = null;
            summon = true;
            check(!CoopInput.WarpPressed(KeyCode.G) && !CoopInput.WarpHeld(KeyCode.G, out _),
                "5-17: the summon owns Down + Map before the decline is consumed");
            summon = false;
            CoopInput.ConsumeDecline();
            check(!CoopInput.WarpPressed(KeyCode.G) && !CoopInput.WarpHeld(KeyCode.G, out _),
                "5-17: declining a prompt cannot start a warp later in the same frame");
            Time.frameCount++;
            check(CoopInput.WarpPressed(KeyCode.G) && CoopInput.WarpHeld(KeyCode.G, out bool pad) && pad,
                "5-17: an independent Down + Map press still starts a warp");
            CheckShopOrdering(check);
        } finally {
            CoopInput.ResetForTests();
            GameManager.instance = originalGame;
            Input.key = originalKey;
            Time.frameCount = originalFrame;
        }
    }

    private static void CheckShopOrdering(Action<bool, string> check) {
        var book = new ShopReservationBook();
        const string item = "slyNotch1";
        book.Abort(item, 0, 4);
        check(!book.TryReserve(item, 0, 4, 5f, out _) && book.TryReserve(item, 1, 4, 5f, out _),
            "N27: an abort before its initial request cannot create a phantom reservation or block the other buyer");
        book.Abort(item, 0, 3);
        check(book.Release(item, 1, 4) && !book.TryReserve(item, 1, 4, 5f, out _) &&
              !book.TryReserve(item, 0, 4, 5f, out _) && book.TryReserve(item, 0, 5, 5f, out _),
            "N27: delayed abort cannot rewind the closed sequence, reopen a purchase or prevent a retry");
        check(!book.TryReserve(item, 1, 6, 13f, out var probe) && probe.Owner == 0 && probe.Request == 5 &&
              !book.TryReserve(item, 1, 6, 13.01f, out var duplicate) && duplicate.Request == 0 &&
              book.Release(item, 0, 5), "N27: at exactly eight seconds only the old buyer is queried once");
        book.Clear();
        book.Abort(item, 0, int.MaxValue);
        check(book.TryReserve(item, 0, 1, 15f, out _), "N27: the first request after sequence wrap is valid");
        book.Clear();
        check(book.TryReserve(item, 0, 1, 16f, out _), "N27: a new session starts with no closed requests");
        check(!ShopReservationBook.CanCheckout(1, 2, item, item, 3f, 4f) &&
              !ShopReservationBook.CanCheckout(1, 1, item, "slyNotch2", 3f, 4f) &&
              !ShopReservationBook.CanCheckout(1, 1, item, item, 4f, 4f) &&
              ShopReservationBook.CanCheckout(1, 1, item, item, 3.99f, 4f),
            "N28: only the live checkout for the selected stock may debit before its four-second deadline");
    }
}
