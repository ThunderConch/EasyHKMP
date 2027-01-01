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

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

    /// <summary>
    /// Atomically replaces mod files in <paramref name="directory"/> using a fresh per-update staging folder
    /// and updates Managed/EasyHKMP-install-manifest.tsv (if present) using strict LF line endings.
    /// If either file replacement or manifest refresh fails, all replaced mod files and the manifest are rolled back
    /// before rethrowing.
    /// </summary>
    public static void ReplaceFiles(Dictionary<string, byte[]> files, string directory) {
        var stageName = StageDirPrefix + Guid.NewGuid().ToString("N");
        var stageDir = Path.Combine(directory, stageName);
        Directory.CreateDirectory(stageDir);

        var tempEntries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var manifestPath = Path.Combine(directory, TempManifestName);
        if (File.Exists(manifestPath)) {
            foreach (var line in File.ReadAllLines(manifestPath)) {
                var trimmed = line?.Trim();
                if (!string.IsNullOrEmpty(trimmed)) tempEntries.Add(trimmed);
            }
        }
        tempEntries.Add(stageName);
        File.WriteAllText(manifestPath, string.Join("\n", tempEntries) + "\n", Utf8NoBom);

        var newHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using (var sha = SHA256.Create()) {
            foreach (var file in files) {
                File.WriteAllBytes(Path.Combine(stageDir, file.Key + NewExtension), file.Value);
                newHashes[file.Key] = BitConverter.ToString(sha.ComputeHash(file.Value)).Replace("-", "").ToLowerInvariant();
            }
        }

        var replaced = new List<(string Name, string TargetPath, string OldPath)>();
        string manifestBackupPath = null;
        string installManifestPath = null;
        var manifestReplaced = false;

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

            UpdateInstallManifest(directory, newHashes, stageDir, out installManifestPath, out manifestBackupPath, out manifestReplaced);
        } catch {
            if (manifestReplaced && installManifestPath != null && manifestBackupPath != null) {
                try {
                    if (File.Exists(installManifestPath)) File.Delete(installManifestPath);
                    if (File.Exists(manifestBackupPath)) File.Move(manifestBackupPath, installManifestPath);
                } catch {
                    // Best-effort restore of manifest
                }
            }

            for (var i = replaced.Count - 1; i >= 0; i--) {
                var item = replaced[i];
                try {
                    if (File.Exists(item.TargetPath)) File.Delete(item.TargetPath);
                    if (File.Exists(item.OldPath)) File.Move(item.OldPath, item.TargetPath);
                } catch {
                    // Best-effort rollback of prior files before rethrowing
                }
            }

            throw;
        }
    }

    private static void UpdateInstallManifest(
        string modDir,
        Dictionary<string, string> updatedHashes,
        string stageDir,
        out string manifestFile,
        out string manifestBackup,
        out bool manifestReplaced
    ) {
        manifestFile = Path.GetFullPath(Path.Combine(modDir, "..", "..", "EasyHKMP-install-manifest.tsv"));
        manifestBackup = Path.Combine(stageDir, "EasyHKMP-install-manifest.tsv.old");
        manifestReplaced = false;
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
                    seen.Add(fileName);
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
        if (Directory.Exists(tmp)) {
            throw new IOException($"Manifest temporary path '{tmp}' is obstructed by a directory.");
        }

        try {
            // Strict LF line endings so Unix uninstallers (including Proton) never encounter trailing CR.
            File.WriteAllText(tmp, string.Join("\n", outLines) + "\n", Utf8NoBom);
            File.Copy(manifestFile, manifestBackup, true);
            File.Delete(manifestFile);
            manifestReplaced = true;
            File.Move(tmp, manifestFile);
        } catch {
            try {
                if (File.Exists(tmp)) File.Delete(tmp);
            } catch {
                // Best-effort cleanup of temp file
            }

            throw;
        }
    }
}
