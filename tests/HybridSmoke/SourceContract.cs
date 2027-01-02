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
        Has("EasyHKMPTransportAdapter.cs", "private const string ProtocolVersion = \"shade-", "SRC: this edition has its own protocol name");
        Has("EasyHKMPTransportAdapter.cs", "protected override string Version => ProtocolVersion;", "SRC: both addons announce the protocol", 2);
        Has("BossArenaDetector.cs", "if (refresh || scene.handle != _cachedSceneHandle || now >= _nextScan)", "B-01: a requested boss scan always bypasses same-frame cache");
        Has("BossArenaDetector.cs", "\"Ruins2_03\" => !IsSavedAsDone(\"Battle Control\", sceneName)", "R7-09: one dead Watcher Knight does not close the room");
        Has("BossArenaDetector.cs", "\"Ruins1_23\" => !IsSavedAsDone(\"Battle Scene v2\", sceneName)", "R7-09: the other Soul Warrior does not close the room");
        Has("BossSummonManager.cs", "!BossArenaDetector.CanSummonInto(gate.targetScene)", "R7-09: the gate asks for the state of the room");
        Has("CoopSaveManager.cs", "CoopSlotMetadataStore.ReadOrSetAside(path, text => ParseSnapshot(text, slotId)", "R7-02: a damaged record is set aside on load");
    }
}
