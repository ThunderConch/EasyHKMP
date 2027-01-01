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

        var operation = new CoopSlotOperation();
        object player = new object();
        bool started = operation.TryBegin(out var first);
        check(started && !operation.TryBegin(out _) && operation.Busy,
            "N23: overlapping native save or clear cannot enter the active slot");
        check(operation.Finish(first) && operation.TryBegin(out var next) && !operation.Finish(first) &&
              operation.Busy && operation.Finish(next) && !operation.Busy,
            "N23: a duplicate callback cannot release the next operation");
        check(CoopSlotOperation.CanCommit(1, 1, 17, 17, player, player) &&
              !CoopSlotOperation.CanCommit(1, 1, 17, 17, player, new object()) &&
              !CoopSlotOperation.CanCommit(1, 2, 17, 17, player, player) &&
              !CoopSlotOperation.CanCommit(1, 1, 17, 18, player, player),
            "N23: stale callback cannot publish into another slot, profile instance or epoch");

        static bool Rejected(Action action) {
            try { action(); return false; }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) {
                return true;
            }
        }
        static void Validate(int slot, params string[] players) =>
            CoopSaveJournal.CheckProfile(1, slot, players, p => p);
        Validate(1, "local", "partner");
        check(Rejected(() => Validate(0)) && Rejected(() => Validate(2, "local")) &&
              Rejected(() => Validate(1, "local", null)) && Rejected(() => Validate(1, "local", "local")),
            "N24: a missing or foreign slot, null player and duplicate owner cannot be applied");

        var fixture = Directory.CreateTempSubdirectory("EasyHKMP-journal-");
        try {
            string json = Path.Combine(fixture.FullName, "hybrid_coop_slot1.json");
            string datPath = Path.Combine(fixture.FullName, "user1.dat");
            string pending = json + ".pending";
            const string old = "prior JSON", draft = "save started", final = "save with late bench";
            File.WriteAllText(json, old);
            File.WriteAllText(datPath, "DAT 1");
            void Recover() => CoopSaveJournal.Recover(json, datPath, text => {
                if (text != final) throw new InvalidDataException("Unexpected payload.");
            });
            using (File.Open(json, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                check(Rejected(() => CoopSaveJournal.Begin(json, datPath, draft)) && !File.Exists(pending),
                    "N25: a shared read lock blocks the DAT save before staging");
            }
            var tx = CoopSaveJournal.Begin(json, datPath, draft);
            check(Rejected(() => CoopSaveJournal.Begin(json, datPath, "another draft")) &&
                  File.ReadAllText(json) == old, "N25: an existing journal is never overwritten by another save");
            tx.Cancel(false);
            check(!File.Exists(pending) && File.ReadAllText(json) == old,
                "N25: native save failure does not commit any captured progress");

            tx = CoopSaveJournal.Begin(json, datPath, draft);
            File.WriteAllText(datPath, "DAT 2");
            using (File.Open(json, FileMode.Open, FileAccess.Read, FileShare.None)) {
                check(Rejected(() => tx.Commit(final)) && File.Exists(pending),
                    "N25: a post-DAT metadata lock leaves the confirmed snapshot recoverable");
            }
            string record = File.ReadAllText(pending);
            // A journal that cannot be replayed is kept beside the profile. It must never lock the profile.
            bool SetAside(string bytes) {
                var kept = fixture.GetFiles("*.pending.unconfirmed.*");
                bool ok = !File.Exists(pending) && kept.Length == 1 && File.ReadAllText(kept[0].FullName) == bytes;
                foreach (var file in kept) file.Delete();
                return ok;
            }
            File.WriteAllText(pending, record + "x");
            check(!Rejected(Recover) && File.ReadAllText(json) == old && SetAside(record + "x"),
                "N25: a damaged journal cannot overwrite a prior profile or lock it");
            File.WriteAllText(pending, record);
            File.WriteAllText(datPath, "DAT 3");
            check(!Rejected(Recover) && File.ReadAllText(json) == old && SetAside(record),
                "N25: recovery cannot attach to a different DAT generation or block its profile");
            File.WriteAllText(pending, record);
            File.WriteAllText(datPath, "DAT 2");
            File.WriteAllText(json, "external edit");
            check(!Rejected(Recover) && File.ReadAllText(json) == "external edit" && SetAside(record),
                "N25: external metadata changes preserve both versions and stay playable");
            File.WriteAllText(json, old);
            File.WriteAllText(pending, record);
            check(!Rejected(() => CoopSaveJournal.Recover(json, datPath, _ => throw new InvalidDataException())) &&
                  File.ReadAllText(json) == old && SetAside(record),
                "N25: recovery validates the snapshot before replacing the old JSON");
            File.WriteAllText(pending, record);
            Recover();
            check(!File.Exists(pending) && File.ReadAllText(json) == final,
                "N25: unlocked retry replays the exact confirmed generation including late benches");
            File.WriteAllText(pending, record);
            Recover();
            check(!File.Exists(pending) && File.ReadAllText(json) == final,
                "N25: replay after the final rename is idempotent");

            tx = CoopSaveJournal.Begin(json, datPath, draft);
            check(!Rejected(() => CoopSaveJournal.Recover(json, datPath, _ => { })) &&
                  File.ReadAllText(json) == final && !File.Exists(pending) &&
                  fixture.GetFiles("*.pending.unconfirmed.*").Length == 1,
                "N25: a save killed before the DAT was replaced keeps the old profile and its draft");
            foreach (var file in fixture.GetFiles("*.pending.unconfirmed.*")) file.Delete();

            // The game replaces the DAT first and reports success one frame later. A crash in between
            // must not guess that the save finished, and must not refuse the profile on every later start.
            CoopSaveJournal.Begin(json, datPath, draft);
            string interrupted = File.ReadAllText(pending);
            File.WriteAllText(datPath, "DAT 4");
            check(!Rejected(Recover) && File.ReadAllText(json) == final && SetAside(interrupted),
                "R7-01: a crash between the DAT write and its callback leaves the co-op profile playable");
            check(!Rejected(Recover) && !Rejected(() => CoopSaveJournal.Begin(json, datPath, draft).Cancel(false)),
                "R7-01: the next start and the next save both work after that crash");
            tx = CoopSaveJournal.Begin(json, datPath, draft);
            File.WriteAllText(datPath, "DAT 4b");
            using (File.Open(pending, FileMode.Open, FileAccess.Read, FileShare.None)) {
                check(Rejected(() => tx.Commit(final)), "R7-01: a lock on the journal fails only this save");
            }
            check(!Rejected(Recover) && File.ReadAllText(json) == final,
                "R7-01: one failed commit does not refuse every later save in the session");
            foreach (var file in fixture.GetFiles("*.pending.unconfirmed.*")) file.Delete();

            tx = CoopSaveJournal.Begin(json, datPath, draft);
            File.WriteAllText(datPath, "DAT 4c");
            File.WriteAllText(json, "external edit");
            check(Rejected(() => tx.Commit(final)) && File.ReadAllText(json) == "external edit" && File.Exists(pending),
                "R7-01: metadata changed during the DAT write is not overwritten by the commit");
            File.Delete(pending);
            File.WriteAllText(json, final);

            // On Windows a reader that forbids writing also stops the rename. On Linux it does not.
            tx = CoopSaveJournal.Begin(json, datPath, draft);
            var scan = File.Open(pending, FileMode.Open, FileAccess.Read, FileShare.Read);
            var release = new System.Threading.Thread(() => { System.Threading.Thread.Sleep(60); scan.Dispose(); });
            release.Start();
            check(!Rejected(() => tx.Commit(final)) && !File.Exists(pending) && File.ReadAllText(json) == final,
                "R7-01: a short virus scan does not cost the co-op data of a finished save");
            release.Join();

            File.WriteAllText(json, "{ damaged");
            string aside = null;
            check(CoopSlotMetadataStore.ReadOrSetAside<string>(json, _ => throw new FormatException(), p => aside = p) == null &&
                  aside != null && File.ReadAllText(aside) == "{ damaged" && !File.Exists(json),
                "R7-02: damaged metadata is kept under another name while the intact DAT stays playable");
            File.Delete(aside);
            File.WriteAllText(json, final);
            aside = null;
            using (File.Open(json, FileMode.Open, FileAccess.Read, FileShare.None)) {
                check(Rejected(() => CoopSlotMetadataStore.ReadOrSetAside(json, t => t, p => aside = p)) && aside == null,
                    "R7-02: a locked metadata file is not mistaken for a damaged one");
            }
            check(CoopSlotMetadataStore.ReadOrSetAside(json, t => t, p => aside = p) == final && aside == null &&
                  CoopSlotMetadataStore.ReadOrSetAside(json + ".absent", t => t, p => aside = p) == null && aside == null,
                "R7-02: readable and missing metadata pass through unchanged");

            tx = CoopSaveJournal.Begin(json, datPath, draft);
            tx.Cancel(true);
            check(!File.Exists(pending) && fixture.GetFiles("*.stale.*").Length == 1 &&
                  File.ReadAllText(json) == final, "N25: stale callbacks preserve drafts outside the active path");
            File.Delete(json);
            File.Delete(datPath);
            tx = CoopSaveJournal.Begin(json, datPath, draft);
            File.WriteAllText(datPath, "DAT 5");
            tx.Commit(final);
            check(!File.Exists(pending) && File.ReadAllText(json) == final,
                "N25: first save publishes both the new DAT and co-op metadata");
        } finally {
            foreach (var file in fixture.GetFiles()) file.Delete();
            fixture.Delete();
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
