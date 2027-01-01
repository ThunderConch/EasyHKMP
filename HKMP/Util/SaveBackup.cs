// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using EasyHKMP.HybridCoop.Core;
using EasyHKMP.HybridCoop.Infra;
using Hkmp.Networking.Steam;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Util;

/// <summary>
/// Keeps copies of a save file from before it was played with this mod, because friends can change a lot in it.
/// </summary>
internal static class SaveBackup {
    /// <summary>
    /// The name of the folder next to the save files.
    /// </summary>
    private const string FolderName = "EasyHKMP Backups";

    /// <summary>
    /// How many copies to keep for each save slot.
    /// </summary>
    private const int MaxCopies = 10;

    /// <summary>
    /// The format of the names of the copies.
    /// </summary>
    private const string NameFormat = "yyyy-MM-dd HH.mm.ss";

    /// <summary>
    /// Copy the files of a save slot, unless the newest copy is the same.
    /// </summary>
    /// <param name="slot">The number of the slot that was just loaded.</param>
    public static void Make(int slot) {
        try {
            // The path can only be asked for on the main thread
            var saves = HybridCoopManager.Instance?.SaveManager?.UsesDedicatedProfiles == true
                ? CoopSaveManager.ProfilesDirectory : Application.persistentDataPath;
            if (SteamP2P.IsMissing) {
                // The game from the Microsoft Store does not keep its saves as files, so it has to read them for us
                Platform.Current.ReadSaveSlot(slot, content => {
                    if (content is { Length: > 0 }) {
                        CopyInBackground(saves, slot, content);
                    }
                });
            } else {
                CopyInBackground(saves, slot, null);
            }
        } catch (Exception e) {
            Logger.Warn($"Could not start a copy of save slot {slot}: {e.Message}");
        }
    }

    private static void CopyInBackground(string saves, int slot, byte[] content) => Task.Run(() => {
        try {
            Copy(saves, slot, content);
        } catch (Exception e) {
            Logger.Warn($"Could not make a copy of save slot {slot}: {e.Message}");
        }
    });

    /// <summary>
    /// Copy the files of a save slot, unless the newest copy is the same.
    /// </summary>
    /// <param name="saves">The folder of the saves.</param>
    /// <param name="slot">The number of the slot.</param>
    /// <param name="content">The save file if the game read it for us, or null to copy it from the folder.</param>
    private static void Copy(string saves, int slot, byte[] content) {
        lock (CopyLock) CopyLocked(saves, slot, content);
    }

    private static readonly object CopyLock = new();
    // Keep older second-resolution folders in the same retention policy.
    private static readonly string[] BackupFormats = { NameFormat, NameFormat + ".fffffff" };

    private static void CopyLocked(string saves, int slot, byte[] content) {
        var main = new FileInfo(Path.Combine(saves, $"user{slot}.dat"));
        if (content == null && !main.Exists) {
            return;
        }

        if ((content == null ? main.Length : content.Length) == 0)
            throw new InvalidDataException("Refusing to rotate backups for an empty DAT.");
        string pending = Path.Combine(saves, $"hybrid_coop_slot{slot}.json.pending");
        if (File.Exists(pending))
            throw new IOException("Co-op profile is being saved or requires recovery.");
        var root = Directory.CreateDirectory(Path.Combine(saves, FolderName, $"Slot {slot}"));

        // The names start with the date, so they are in order
        var copies = root.GetDirectories()
            .Where(copy => DateTime.TryParseExact(
                copy.Name, BackupFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out _
            ))
            .OrderBy(copy => copy.Name, StringComparer.Ordinal)
            .ToList();
        var newestDir = copies.Count == 0 ? null : copies.Last();
        var trackedNames = new[] { main.Name, $"user{slot}.modded.json", $"hybrid_coop_slot{slot}.json" };
        if (newestDir != null && AllSlotFilesMatch(saves, newestDir.FullName, main.Name, content, trackedNames)) {
            return;
        }

        // Incomplete copies are never visible to retention or restore as dated backups.
        var staging = root.CreateSubdirectory(".pending-" + Guid.NewGuid().ToString("N"));
        try {
            foreach (var name in trackedNames) {
                var dest = Path.Combine(staging.FullName, name);
                if (name == main.Name && content != null) {
                    File.WriteAllBytes(dest, content);
                    continue;
                }

                try {
                    File.Copy(Path.Combine(saves, name), dest);
                } catch (FileNotFoundException) when (name != main.Name) {
                    // Auxiliary metadata is optional. A locked file must abort the set.
                }
            }

            if (!AllSlotFilesMatch(saves, staging.FullName, main.Name, content, trackedNames) || File.Exists(pending))
                throw new IOException("Save changed during backup. No generation was published.");

            DateTime stamp = DateTime.Now;
            // Preserve the first generation even when the system clock rolls back.
            if (newestDir != null && DateTime.TryParseExact(newestDir.Name, BackupFormats,
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var last) && stamp <= last)
                stamp = last.AddTicks(1);
            string destination;
            do {
                destination = Path.Combine(root.FullName, stamp.ToString(BackupFormats[1], CultureInfo.InvariantCulture));
                stamp = stamp.AddTicks(1);
            } while (Directory.Exists(destination));
            Directory.Move(staging.FullName, destination);
        } catch {
            if (Directory.Exists(staging.FullName)) Directory.Delete(staging.FullName, true);
            throw;
        }

        // The very first copy always stays
        foreach (var old in copies.Skip(1).Take(copies.Count + 1 - MaxCopies)) {
            if ((old.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            var entries = old.GetFileSystemInfos();
            if (!entries.Any(entry => entry.Name == main.Name) ||
                entries.Any(entry => (entry.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0 ||
                    !trackedNames.Contains(entry.Name))) continue;
            foreach (var entry in entries) entry.Delete();
            old.Delete(false);
        }

        Logger.Info($"Made a copy of save slot {slot}");
    }

    private static bool AllSlotFilesMatch(string saves, string backupDir, string mainName, byte[] mainContent, string[] names) {
        foreach (var name in names) {
            var bak = new FileInfo(Path.Combine(backupDir, name));
            if (mainContent != null && name == mainName) {
                if (!bak.Exists || bak.Length != mainContent.Length || !File.ReadAllBytes(bak.FullName).SequenceEqual(mainContent)) {
                    return false;
                }
                continue;
            }
            var cur = new FileInfo(Path.Combine(saves, name));
            if (cur.Exists != bak.Exists) return false;
            if (!cur.Exists) continue;
            if (cur.Length != bak.Length) return false;
            if ((bak.LastWriteTimeUtc - cur.LastWriteTimeUtc).Duration() >= TimeSpan.FromSeconds(1) ||
                !File.ReadAllBytes(cur.FullName).SequenceEqual(File.ReadAllBytes(bak.FullName))) {
                return false;
            }
        }
        return true;
    }
}
