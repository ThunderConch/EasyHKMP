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
            string Read() => CoopSlotMetadataStore.ReadOptionalText(path);
            check(CoopSlotMetadataStore.ReadOptionalText(path + ".absent") == null,
                "N17: an absent metadata file is different from a locked file");
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None)) {
                check(!CoopSlotMetadataStore.TryCaptureForSave(Read, Complete, _ => errors++, out string rejected)
                        && rejected == null && failures == 1 && errors == 1,
                    "N17: exclusive read lock blocks native save and signals failure exactly once");
                check(!CoopSlotMetadataStore.TryCaptureForSave(Read, null, _ => errors++, out string _)
                        && failures == 1 && errors == 2,
                    "N17: locked bench-only snapshot fails without throwing or overwriting metadata");
            }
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
        var recovered = new HashSet<string>();
        var dat = new HashSet<string> {
            "hasDash", "hasDoubleJump", "gotCharm_2", "gaveSlykey", "gaveFragileHeart", "gotCharm_40",
            "gotQueenFragment", "gotKingFragment", "gotCharm_36", "equippedCharm_2", "simpleKeys", "geo"
        };
        var known = dat.Concat(new[] { "hasSlykey", "gotCharm_23", "hasWalljump" });
        CoopProgressPolicy.MergeDedicatedAcquisitions(recovered, shared, known, given, dat.Contains, 4, true, 3);
        check(recovered.SetEquals(new[] { "hasDash", "hasDoubleJump", "gotCharm_2", "hasSlykey",
              "gotCharm_23", "gotQueenFragment", "gotKingFragment" }) && shared["royalCharmState"] == 4,
            "N20: a newer DAT recovers permanent abilities, donated items and fragments only");
        CoopProgressPolicy.MergeDedicatedAcquisitions(recovered, shared, known, given, dat.Contains, 0, true, 5);
        check(recovered.Contains("gotCharm_40") && shared["royalCharmState"] == 4,
            "N20: preserve Carefree Melody after banishment and never downgrade Void Heart");

        var book = new ShopReservationBook();
        const string item = "slyNotch1";
        check(book.TryReserve(item, 0, 1, 0f, out _) && book.TryReserve(item, 0, 1, 1f, out _),
            "N21: player zero may repeat the same reservation");
        check(!book.TryReserve(item, 1, 1, 7.99f, out var early) && early.Request == 0 &&
              !book.TryReserve(item, 1, 1, 8.1f, out var query) && query.Owner == 0 && query.Request == 1,
            "N21: expired guest confirmation triggers a query, never a second charge");
        check(!book.Release(item, 1, 1) && !book.Release(item, 0, 2) && book.Release(item, 0, 1) &&
              !book.Release(item, 0, 1), "N21: late decision resolves only the original reservation once");
        check(book.TryReserve(item, 1, 2, 9f, out _) && !book.Release(item, 0, 1),
            "N21: prior cancellation cannot release a retry");
        book.Clear();
        check(book.TryReserve(item, 0, 3, 10f, out _), "N21: disconnect releases pending reservations");

        var partner = new HashSet<string>();
        check(history.All(key => CoopProgressPolicy.RecordAcquisition(partner, key, given, _ => false))
                && partner.SetEquals(history), "N19: a partner who did not give items away still receives all four");
    }
}
