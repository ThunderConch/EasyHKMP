using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

// Some wiring needs the real game classes and cannot run here. These checks read the production source without its
// comments, so that removing one of those calls is noticed. They do not prove how the game behaves.
internal static class SourceContract {
    private static string Code(string name) {
        using var stream = typeof(SourceContract).Assembly.GetManifestResourceStream(name);
        using var reader = new StreamReader(stream ?? throw new FileNotFoundException(name));
        string text = Regex.Replace(reader.ReadToEnd(), @"(?<!:)//[^\n]*|/\*.*?\*/", " ", RegexOptions.Singleline);
        return Regex.Replace(text, @"\s+", "");
    }

    private static int Count(string file, string code) {
        string part = Regex.Replace(code, @"\s+", "");
        return Code(file).Split(part).Length - 1;
    }

    public static void Run(Action<bool, string> check) {
        void Has(string file, string code, string name, int times = 1) => check(Count(file, code) == times, name);
        // Both share one Steam lobby type. Only this text keeps the two editions apart.
        Has("EasyHKMPTransportAdapter.cs", "private const string ProtocolVersion = \"trial-", "SRC: this edition has its own protocol name");
        Has("EasyHKMPTransportAdapter.cs", "protected override string Version => ProtocolVersion;", "SRC: both addons announce the protocol", 2);
        Has("BossArenaDetector.cs", "if (refresh || scene.handle != _cachedSceneHandle || now >= _nextScan)", "B-01: a requested boss scan always bypasses same-frame cache");
        Has("BossArenaDetector.cs", "\"Ruins2_03\" => !IsSavedAsDone(\"Battle Control\", sceneName)", "R7-09: one dead Watcher Knight does not close the room");
        Has("BossArenaDetector.cs", "\"Ruins1_23\" => !IsSavedAsDone(\"Battle Scene v2\", sceneName)", "R7-09: the other Soul Warrior does not close the room");
        Has("BossSummonManager.cs", "!BossArenaDetector.CanSummonInto(gate.targetScene)", "R7-09: the gate asks for the state of the room");
        Has("CoopSaveManager.cs", "CoopSlotMetadataStore.ReadOrSetAside(path, text => ParseSnapshot(text, slotId)", "R7-02: a damaged record is set aside on load");

        const string trial = "TrialOfRivalsManager.cs";
        Has("NpcVoteManager.cs", "!EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession &&", "SRC: a Trial-only session starts no NPC vote");
        Has("DownedController.cs", "if (HybridCoopManager.Instance?.TrialOfRivals?.IsEnteringFromLobby == true) return;", "SRC: the awakening waits for a duel picked in the lobby");
        Has("TrialOfRivalsManager.Cleanup.cs", "_entry.Clear();", "SRC: cleanup forgets the invite");
        Has(trial, "if (IsSceneSettled() && CanStartTransition()) _entry.Arrive(now);", "SRC: the entry time starts only for a player who can act");
        Has(trial, "SendPacket(TrialEvent.EntryConfirmed, w => w.Write(inviteId));", "SRC: an accepted invite is confirmed");
        Has(trial, "if (_entry.AwaitingConfirmation) SendPacket(TrialEvent.LeaveTrial, w => w.Write(expired)); else if (_entry.OwesDecline) SendPacket(TrialEvent.DeclineEntry, w => w.Write(expired));",
            "SRC: every expired invite tells the partner", 2);
        Has(trial, "if (_entry.AwaitingConfirmation && Time.unscaledTime < _entry.ExpiresAt)", "R7-12: an expired acceptance cannot decline a new invite");
        Has(trial, "PauseManager.ImmediateUnpauseIfPaused(); return BeginEntry(maxStocks, sessionId);", "R7-10: entering the arena closes the pause menu first");
        Has(trial, "PauseManager.ImmediateUnpauseIfPaused(); yield return WaitUntilSceneSettled();", "R7-11: the next round closes the pause menu");
        Has(trial, "PauseManager.ImmediateUnpauseIfPaused(); if (clock.Expired(now)", "R7-11: the countdown closes the pause menu");
        Has("PauseManager.cs", "gm.isPaused = false; TimeController.GenericTimeScale = 1f;", "R7-10: closing the menu also restarts local time");
        Has(trial, "public bool BlocksSaving => _loadout.BlocksSaving();", "R7-13: the save gate asks the loadout");
        Has("CoopSaveManager.cs", "TrialOfRivals?.BlocksSaving", "R7-13: all six save paths use the same gate", 6);
        Has(trial, "On.HeroController.Jump += OnJump;", "R7-15: the False Knight leap is kept during the held jump");
        Has(trial, "On.HeroController.Jump -= OnJump;", "R7-15: the leap hook is removed");
        Has(trial, "On.HeroController.JumpReleased += OnJumpReleased;", "R7-16: the rise of an attack is kept without the jump key");
        Has(trial, "On.HeroController.JumpReleased -= OnJumpReleased;", "R7-16: the rise hook is removed");
        Has("GrimmBrawlBoss.cs", "_actionDuration = TrialBossMotion.UppercutEnd(_actionDuration, _actionTimer, curVy, _actionPhaseFired);", "R7-16: the uppercut lasts to its top");
        Has("FalseKnightBrawlBoss.cs", "landPos.y + TrialBossMotion.FloorShockTop - 1.05f), size: new Vector2(4.8f, 2.1f)", "R7-14: the landing shock starts at the floor");
    }
}
