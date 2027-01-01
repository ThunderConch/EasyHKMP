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
        } finally {
            CoopInput.ResetForTests();
            GameManager.instance = originalGame;
            Input.key = originalKey;
            Time.frameCount = originalFrame;
        }
    }
}
