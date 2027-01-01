using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace EasyHKMP.HybridCoop.Core;

// The game owns the DAT write. Only a positive callback can turn a prepared
// snapshot into one eligible for replay. No guesses based on file timestamps.
internal sealed class CoopSaveJournal {
    private readonly string _path;
    private readonly string _dat;
    private readonly string _original;
    private readonly string _prepared;

    private CoopSaveJournal(string path, string dat, string snapshot) {
        _path = path;
        _dat = dat;
        _original = Fingerprint(path);
        _prepared = Record("prepared", Fingerprint(dat), snapshot);
        WriteAtomic(path + ".pending", _prepared, createOnly: true);
    }

    internal static CoopSaveJournal Begin(string path, string dat, string snapshot) {
        // A shared read handle can allow loading, yet prevent the later rename.
        try {
            using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        } catch (FileNotFoundException) { }
        return new CoopSaveJournal(path, dat, snapshot);
    }

    private static string Fingerprint(string path) {
        try {
            using var file = File.OpenRead(path);
            using var hash = SHA256.Create();
            return Convert.ToBase64String(hash.ComputeHash(file));
        } catch (FileNotFoundException) {
            return "-";
        }
    }

    private static string Digest(string value) {
        using var hash = SHA256.Create();
        return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(value)));
    }

    private string Record(string state, string dat, string text) {
        string body = state + "\n" + dat + "\n" + _original + "\n" + text;
        return Digest(body) + "\n" + body;
    }

    private void ExpectOwnRecord() {
        if (CoopSlotMetadataStore.ReadOptionalText(_path + ".pending") != _prepared)
            throw new IOException("The co-op save in progress has changed.");
    }

    internal void Cancel(bool keepDraft) {
        ExpectOwnRecord();
        string pending = _path + ".pending";
        if (keepDraft) File.Move(pending, pending + ".stale." + Guid.NewGuid().ToString("N"));
        else File.Delete(pending);
    }

    internal void Commit(string snapshot) {
        ExpectOwnRecord();
        string dat = Fingerprint(_dat);
        WriteAtomic(_path + ".pending", Record("confirmed", dat, snapshot));
        Publish(_path, _original, snapshot);
    }

    private static void Publish(string path, string original, string snapshot) {
        string current = Fingerprint(path);
        if (current != Digest(snapshot)) {
            if (current != original)
                throw new IOException("Co-op metadata changed during the native save. Preserved both copies.");
            WriteAtomic(path, snapshot, createOnly: original == "-");
        }
        File.Delete(path + ".pending");
    }

    internal static void Recover(string path, string datPath, Action<string> validate) {
        string pending = path + ".pending";
        string record = CoopSlotMetadataStore.ReadOptionalText(pending);
        if (record == null) return;
        int start = record.IndexOf('\n');
        if (start <= 0 || record.Substring(0, start) != Digest(record.Substring(start + 1)))
            throw new InvalidDataException("Damaged co-op recovery journal. Both files were kept.");
        var parts = record.Substring(start + 1).Split(new[] { '\n' }, 4);
        if (parts.Length != 4 || parts[1] != Fingerprint(datPath))
            throw new InvalidDataException("Co-op recovery does not match this DAT. Both files were kept.");
        if (parts[0] == "prepared" && parts[1] != "-") {
            // No success callback, and the file-backed DAT is unchanged.
            File.Move(pending, pending + ".unconfirmed." + Guid.NewGuid().ToString("N"));
            return;
        }
        if (parts[0] != "confirmed" || parts[1] == "-")
            throw new InvalidDataException("Cannot verify this co-op recovery against a local DAT.");
        validate(parts[3]);
        Publish(path, parts[2], parts[3]);
    }

    internal static void CheckProfile<T>(int expectedSlot, int slot, System.Collections.Generic.IEnumerable<T> players,
        Func<T, string> identity) where T : class {
        if (slot <= 0 || expectedSlot != slot || players == null)
            throw new InvalidDataException($"Invalid co-op metadata for slot {expectedSlot}. Original file preserved.");
        var ids = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        foreach (var player in players) {
            string id = player == null ? null : identity(player);
            if (string.IsNullOrWhiteSpace(id) || !ids.Add(id))
                throw new InvalidDataException("Missing or duplicate co-op player. Original file preserved.");
        }
    }

    internal static void WriteAtomic(string path, string text, bool createOnly = false) {
        string stage = path + ".tmp." + Guid.NewGuid().ToString("N");
        try {
            using (var file = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                byte[] data = Encoding.UTF8.GetBytes(text);
                file.Write(data, 0, data.Length);
                file.Flush(true);
            }
            if (createOnly || !File.Exists(path)) File.Move(stage, path);
            else File.Replace(stage, path, null);
        } finally {
            if (File.Exists(stage)) File.Delete(stage);
        }
    }
}

// Reject overlapping native operations before either one can overwrite the
// other's files. A duplicate completion cannot release a subsequent operation.
internal sealed class CoopSlotOperation {
    private object _current;
    internal bool Busy => _current != null;

    internal bool TryBegin(out object token) {
        token = null;
        if (Busy) return false;
        _current = token = new object();
        return true;
    }

    internal bool Finish(object token) {
        if (token == null || token != _current) return false;
        _current = null;
        return true;
    }

    internal static bool CanCommit(int slot, int currentSlot, uint epoch, uint currentEpoch,
        object player, object currentPlayer) =>
        slot > 0 && slot == currentSlot && epoch == currentEpoch &&
        player != null && ReferenceEquals(player, currentPlayer);
}
