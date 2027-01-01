using System;
using System.Collections.Generic;
using System.IO;
using EasyHKMP.HybridCoop.Core;

internal static class SaveRegression {
    public static void Run(Action<bool, string> check) {
        var folder = Directory.CreateTempSubdirectory("EasyHKMP-save-");
        try {
            string path = Path.Combine(folder.FullName, "hybrid_coop_slot1.json");
            const string original = "{\"SlotId\":1,\"SharedBoolFlags\":[\"hasSlykey\"]}";
            File.WriteAllText(path, original);
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                check(!CoopSlotMetadataStore.TryPrepareFreshProfile(path) && File.ReadAllText(path) == original,
                    "N14: locked orphan metadata rejects new profile without removing the old JSON");
            }
            check(CoopSlotMetadataStore.TryPrepareFreshProfile(path) && !File.Exists(path) &&
                File.ReadAllText(Directory.GetFiles(folder.FullName, "*.orphan.*").Single()) == original,
                "N14: retry moves orphan metadata out of the active slot and preserves its bytes");
            check(CoopSlotMetadataStore.TryPrepareFreshProfile(path),
                "N14: an empty slot permits creation");

            File.WriteAllText(path, original);
            int failures = 0, errors = 0;
            void Complete(bool ok) {
                if (ok) throw new InvalidOperationException("Locked metadata cannot be saved.");
                failures++;
            }
            string Read() => File.ReadAllText(path);
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None)) {
                check(!CoopSlotMetadataStore.TryReadText(path, out string lockedText, attempts: 2, waitMs: 1) && lockedText == null,
                    "P2-8: TryReadText reports a locked co-op file as unreadable rather than missing");
                check(!CoopSlotMetadataStore.TryCaptureForSave(Read, Complete, _ => errors++, out string rejected)
                        && rejected == null && failures == 1 && errors == 1,
                    "N17: exclusive read lock blocks native save and signals failure exactly once");
                check(!CoopSlotMetadataStore.TryCaptureForSave(Read, null, _ => errors++, out string _)
                        && failures == 1 && errors == 2,
                    "N17: locked bench-only snapshot fails without throwing or overwriting metadata");
            }
            check(CoopSlotMetadataStore.TryReadText(path, out string readable, attempts: 2, waitMs: 1) && readable == original,
                "P2-8: TryReadText succeeds once the transient lock clears");
            check(CoopSlotMetadataStore.TryReadText(path + ".absent", out string missing, attempts: 2, waitMs: 1) && missing == null,
                "P2-8: TryReadText returns (true, null) when a slot genuinely has no co-op metadata yet");
            check(CoopSlotMetadataStore.TryCaptureForSave(Read, Complete, _ => errors++, out string snapshot)
                    && snapshot == original && failures == 1 && errors == 2,
                "N17: unlocked retry hands the original data and callback to the native save");
            check(!CoopSlotMetadataStore.TryCaptureForSave<string>(() => null, Complete, null, out _)
                    && failures == 2,
                "N17: an incomplete capture also finishes once without a native save");
        } finally {
            foreach (var file in folder.GetFiles()) file.Delete();
            folder.Delete();
        }

        var shared = new Dictionary<string, int> { ["fireballLevel"] = 1, ["quakeLevel"] = 2 };
        CoopProgressPolicy.MergeDedicatedSpells(shared, key => key == "quakeLevel" ? 1 : 2);
        check(shared.Count == 3 && shared["fireballLevel"] == 2 && shared["quakeLevel"] == 2 &&
              shared["screamLevel"] == 2, "N18: dedicated spell history retains the higher DAT or JSON level");
        shared.Clear();
        CoopProgressPolicy.MergeDedicatedSpells(shared, key => key == "quakeLevel" ? 0 : 3);
        check(shared.Count == 0, "N18: no invalid spell levels, consumables or other stats enter the snapshot");

        var given = new Dictionary<string, string> {
            ["hasSlykey"] = "gaveSlykey", ["gotCharm_23"] = "gaveFragileHeart",
            ["gotCharm_24"] = "gaveFragileGreed", ["gotCharm_25"] = "gaveFragileStrength"
        };
        var history = new HashSet<string>();
        foreach (var entry in given) {
            check(!CoopProgressPolicy.RecordAcquisition(history, entry.Key, given, key => key == entry.Value)
                    && history.Contains(entry.Key),
                "N19: retain shared history without a local regrant for " + entry.Key);
        }
        var partner = new HashSet<string>();
        check(history.All(key => CoopProgressPolicy.RecordAcquisition(partner, key, given, _ => false))
                && partner.SetEquals(history), "N19: a partner who did not give items away still receives all four");
    }
}
