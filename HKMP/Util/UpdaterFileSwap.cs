// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Hkmp.Util;

/// <summary>
/// Transactional file swap and install-manifest refresh for in-game updates.
/// Kept free of Unity/Newtonsoft dependencies so HybridSmoke exercises the exact production code.
/// </summary>
internal static class UpdaterFileSwap {
    internal const string OldExtension = ".old";
    internal const string NewExtension = ".new";
    internal const string TempManifestName = "EasyHKMP-updater-temp.txt";
    internal const string StageDirPrefix = ".easyhkmp-upd-";

    private const string ReceiptName = "committed.tsv";
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

    internal static bool IsPayload(string name) => name is "HKMP.dll" or "BouncyCastle.Cryptography.dll"
        or "LICENSE.txt" or "FORK_CHANGES.md" or "BouncyCastle-LICENSE.md";

    private static string Hash(string path) {
        using var sha = SHA256.Create();
        using var input = File.OpenRead(path);
        return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
    }

    /// <summary>
    /// Swaps the payload before committing the install manifest. Returns a recovery directory
    /// when a previous file could not be attributed to the installer.
    /// </summary>
    public static string ReplaceFiles(Dictionary<string, byte[]> files, string directory) {
        foreach (var file in files) {
            if (!IsPayload(file.Key)) throw new InvalidDataException($"Unknown mod file: {file.Key}");
        }
        var stageName = StageDirPrefix + Guid.NewGuid().ToString("N");
        var stageDir = Path.Combine(directory, stageName);
        Directory.CreateDirectory(stageDir);

        var newHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using (var sha = SHA256.Create()) {
            foreach (var file in files) {
                File.WriteAllBytes(Path.Combine(stageDir, file.Key + NewExtension), file.Value);
                newHashes[file.Key] = BitConverter.ToString(sha.ComputeHash(file.Value)).Replace("-", "").ToLowerInvariant();
            }
        }

        var replaced = new List<(string Name, string TargetPath, string OldPath)>();
        var previousHashes = new Dictionary<string, string>(StringComparer.Ordinal);

        try {
            foreach (var file in files) {
                var targetPath = Path.Combine(directory, file.Key);
                var oldPath = Path.Combine(stageDir, file.Key + OldExtension);
                var newPath = Path.Combine(stageDir, file.Key + NewExtension);
                if (File.Exists(targetPath)) {
                    File.Move(targetPath, oldPath);
                }

                replaced.Add((file.Key, targetPath, oldPath));
                File.Move(newPath, targetPath);
            }

            foreach (var item in replaced) {
                if (Hash(item.TargetPath) != newHashes[item.Name])
                    throw new IOException($"File changed during update: {item.Name}");
            }
            UpdateInstallManifest(directory, newHashes, previousHashes);
        } catch (Exception error) {
            bool incomplete = false;
            for (var i = replaced.Count - 1; i >= 0; i--) {
                var item = replaced[i];
                if (!TryRestore(item.TargetPath, item.OldPath, newHashes[item.Name])) incomplete = true;
            }
            if (incomplete)
                throw new IOException($"Rollback incomplete. Keep the original files in {stageDir}", error);
            try {
                foreach (var file in newHashes) {
                    var staged = Path.Combine(stageDir, file.Key + NewExtension);
                    if (File.Exists(staged) && Hash(staged) == file.Value) File.Delete(staged);
                }
                if (Directory.GetFileSystemEntries(stageDir).Length == 0) Directory.Delete(stageDir);
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
                // Preserve the original update error if cleanup itself is obstructed.
            }
            throw;
        }

        // Only a successful commit may authorize deferred cleanup of loaded DLLs.
        // An interrupted update or failed rollback never acquires a receipt.
        var receipt = new List<string>();
        bool retained = false;
        try {
            foreach (var item in replaced) {
                if (!File.Exists(item.OldPath)) continue;
                var oldHash = Hash(item.OldPath);
                if (previousHashes.TryGetValue(item.Name, out var installed) &&
                    string.Equals(installed, oldHash, StringComparison.OrdinalIgnoreCase)) {
                    receipt.Add($"{item.Name}\t{oldHash}\t{newHashes[item.Name]}");
                } else {
                    retained = true;
                }
            }
            if (receipt.Count > 0) {
                File.WriteAllLines(Path.Combine(stageDir, ReceiptName), receipt, Utf8NoBom);
            } else if (!retained) {
                Directory.Delete(stageDir);
            }
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            // The payload and install manifest have committed. Keep the backup on any doubt.
            retained = true;
        }
        return retained ? stageDir : null;
    }

    // Move only the payload we just installed out of the way. A concurrent writer
    // or a sharing violation must leave the previous file available for recovery.
    internal static bool TryRestore(string target, string old, string replacementHash) {
        try {
            var staged = Path.ChangeExtension(old, NewExtension);
            if (File.Exists(target)) {
                if (File.Exists(staged) || Hash(target) != replacementHash) return false;
                File.Move(target, staged);
            }
            if (File.Exists(old)) File.Move(old, target);
            return true;
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            return false;
        }
    }

    // Legacy indexes were written before the first move. They may refer to a failed
    // rollback, so never infer ownership or permission to delete from those lists.
    internal static void RemoveOldFiles(string directory) {
        foreach (var stage in Directory.GetDirectories(directory, StageDirPrefix + "*")) {
            if (!Guid.TryParseExact(Path.GetFileName(stage).Substring(StageDirPrefix.Length), "N", out _) ||
                (File.GetAttributes(stage) & FileAttributes.ReparsePoint) != 0) continue;
            var receipt = Path.Combine(stage, ReceiptName);
            if (!File.Exists(receipt)) continue;
            foreach (var line in File.ReadAllLines(receipt)) {
                var parts = line.Split('\t');
                if (parts.Length != 3 || !IsPayload(parts[0])) continue;
                var old = Path.Combine(stage, parts[0] + OldExtension);
                var current = Path.Combine(directory, parts[0]);
                if (File.Exists(old) && File.Exists(current) &&
                    Hash(old) == parts[1] && Hash(current) == parts[2]) File.Delete(old);
            }
            File.Delete(receipt);
            if (Directory.GetFileSystemEntries(stage).Length == 0) Directory.Delete(stage);
        }
    }

    private static void UpdateInstallManifest(
        string modDir,
        Dictionary<string, string> updatedHashes,
        Dictionary<string, string> previousHashes
    ) {
        var manifestFile = Path.GetFullPath(Path.Combine(modDir, "..", "..", "EasyHKMP-install-manifest.tsv"));
        if (Directory.Exists(manifestFile)) throw new IOException("Install manifest is a directory.");
        if (!File.Exists(manifestFile)) return;

        var rawLines = File.ReadAllLines(manifestFile);
        var outLines = new List<string>(rawLines.Length + updatedHashes.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in rawLines) {
            var line = raw.TrimEnd('\r');
            if (string.IsNullOrEmpty(line) || line.StartsWith("#", StringComparison.Ordinal)) {
                outLines.Add(line);
                continue;
            }

            var parts = line.Split('\t');
            if (parts.Length >= 4 && parts[0] == "MOD_FILE" &&
                parts[1].StartsWith("Mods/HKMP/", StringComparison.OrdinalIgnoreCase)) {
                var fileName = parts[1].Substring("Mods/HKMP/".Length);
                if (updatedHashes.TryGetValue(fileName, out var newSha)) {
                    if (!seen.Add(fileName)) throw new InvalidDataException("Duplicate mod file in install manifest.");
                    previousHashes.Add(fileName, parts[3]);
                    parts[3] = newSha;
                    outLines.Add(string.Join("\t", parts));
                    continue;
                }
            }

            outLines.Add(line);
        }

        foreach (var kv in updatedHashes) {
            if (seen.Contains(kv.Key)) continue;
            outLines.Add($"MOD_FILE\tMods/HKMP/{kv.Key}\t-\t{kv.Value}\t-");
        }

        var tmp = manifestFile + ".upd.tmp";
        if (Directory.Exists(tmp) || File.Exists(tmp)) {
            throw new IOException($"Manifest temporary path '{tmp}' is occupied.");
        }

        bool created = false;
        try {
            // Strict LF line endings so Unix uninstallers (including Proton) never encounter trailing CR.
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                created = true;
                using var writer = new StreamWriter(stream, Utf8NoBom);
                writer.Write(string.Join("\n", outLines) + "\n");
            }
            File.Replace(tmp, manifestFile, null);
        } catch {
            try {
                if (created && File.Exists(tmp)) File.Delete(tmp);
            } catch {
                // Best-effort cleanup of temp file
            }

            throw;
        }
    }
}
