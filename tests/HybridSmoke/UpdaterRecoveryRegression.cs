using System.Security.Cryptography;
using System.Text;
using Hkmp.Util;

internal static class UpdaterRecoveryRegression {
    internal static void Run(Action<bool, string> check) {
        const string mod = "HKMP.dll";
        const string dep = "BouncyCastle.Cryptography.dll";
        static string Digest(string text) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
        var root = Directory.CreateTempSubdirectory("EasyHKMP-I31-");
        try {
            var dir = root.CreateSubdirectory(Path.Combine("Mods", "HKMP")).FullName;
            var manifest = Path.Combine(root.FullName, "EasyHKMP-install-manifest.tsv");
            var main = Path.Combine(dir, mod);
            var dependency = Path.Combine(dir, dep);
            var payload = new Dictionary<string, byte[]> {
                [mod] = Encoding.UTF8.GetBytes("update"),
                [dep] = Encoding.UTF8.GetBytes("new library")
            };
            var legacy = UpdaterFileSwap.StageDirPrefix + Guid.NewGuid().ToString("N");
            var interrupted = Directory.CreateDirectory(Path.Combine(dir, legacy)).FullName;
            var onlyCopy = Path.Combine(interrupted, mod + ".old");
            var loose = Path.Combine(dir, "player.old");
            File.WriteAllText(onlyCopy, "only original");
            File.WriteAllText(loose, "personal file");
            File.WriteAllText(Path.Combine(dir, UpdaterFileSwap.TempManifestName), legacy + "\nplayer.old\n");
            File.WriteAllText(main, "concurrent replacement");
            check(!UpdaterFileSwap.TryRestore(main, onlyCopy, Digest("update")),
                "I-31: rollback refuses to overwrite a concurrent replacement");
            UpdaterFileSwap.RemoveOldFiles(dir);
            check(File.ReadAllText(onlyCopy) == "only original" && File.ReadAllText(loose) == "personal file" &&
                  File.ReadAllText(main) == "concurrent replacement",
                "I-31: cleanup preserves blocked rollback and loose files in a legacy index");

            File.WriteAllText(main, "managed");
            File.WriteAllText(dependency, "custom library");
            File.WriteAllText(manifest, $"MOD_FILE\tMods/HKMP/{mod}\t-\t{Digest("managed")}\t-\n" +
                $"MOD_FILE\tMods/HKMP/{dep}\t-\t{Digest("original library")}\t-\n");
            var recovery = UpdaterFileSwap.ReplaceFiles(payload, dir);
            var external = Path.Combine(recovery, dep + ".old");
            var note = Path.Combine(recovery, "user.txt");
            File.WriteAllText(note, "keep");
            UpdaterFileSwap.RemoveOldFiles(dir);
            UpdaterFileSwap.RemoveOldFiles(dir);
            check(File.ReadAllText(external) == "custom library" && File.ReadAllText(note) == "keep" &&
                  !File.Exists(Path.Combine(recovery, mod + ".old")) && File.ReadAllText(dependency) == "new library",
                "I-31: restart removes only the proven owned old payload, preserving the changed dependency");

            var before = File.ReadAllText(manifest);
            string broken = before + $"MOD_FILE\tMods/HKMP/{mod}\t-\tduplicate\t-\n";
            File.WriteAllText(manifest, broken);
            payload[mod] = Encoding.UTF8.GetBytes("another update");
            bool failed = false;
            try { UpdaterFileSwap.ReplaceFiles(payload, dir); }
            catch (InvalidDataException) { failed = true; }
            check(failed && File.ReadAllText(main) == "update" && File.ReadAllText(manifest) == broken &&
                  File.ReadAllText(external) == "custom library",
                "I-31: a manifest that cannot be updated rolls back both payloads");
            File.WriteAllText(manifest, before);

            // The game was killed while an earlier update wrote its temporary manifest.
            File.WriteAllText(manifest + ".upd.tmp", "pending");
            check(UpdaterFileSwap.ReplaceFiles(payload, dir) == null && File.ReadAllText(main) == "another update" &&
                  File.ReadAllText(manifest + ".upd.tmp") == "pending" &&
                  Directory.GetFiles(Path.GetDirectoryName(manifest), "*.upd.*").Length == 1,
                "R7-03: a temporary manifest from a killed update neither blocks later updates nor gets lost");
            File.Delete(manifest + ".upd.tmp");
            var stage = Path.GetDirectoryName(Directory.GetFiles(dir, "committed.tsv", SearchOption.AllDirectories).Single());
            File.WriteAllText(main, "modified after commit");
            File.WriteAllText(Path.Combine(stage, dep + ".old"), "edited backup");
            UpdaterFileSwap.RemoveOldFiles(dir);
            check(File.ReadAllText(Path.Combine(stage, mod + ".old")) == "update" &&
                  File.ReadAllText(Path.Combine(stage, dep + ".old")) == "edited backup",
                "I-31: replacing either a committed target or its backup invalidates cleanup");

            File.Delete(manifest);
            var manual = UpdaterFileSwap.ReplaceFiles(payload, dir);
            UpdaterFileSwap.RemoveOldFiles(dir);
            check(File.ReadAllText(Path.Combine(manual, mod + ".old")) == "modified after commit" &&
                  File.ReadAllText(onlyCopy) == "only original",
                "I-31: manual installs lack ownership evidence and preserve the originals");
            check(!UpdaterFileSwap.IsPayload("player.dll") && !UpdaterFileSwap.IsPayload("player.txt") &&
                  !UpdaterFileSwap.IsPayload("EasyHKMP-updater-temp.txt") && UpdaterFileSwap.IsPayload(dep),
                "I-31: the updater accepts only named package files");
        } finally {
            root.Delete(true);
        }
    }
}
