using System;
using System.IO;
using UnityEngine;

namespace EasyHKMP.HybridCoop.TrialOfRivals;

// Persists the Godseeker-style global 1-time unlock for "Trial of Rivals" (unlocked upon
// visiting Room_Colosseum_01 once in any save so new players are never spoiled early).
internal static class TrialUnlockStore {
    private static bool _loaded;
    private static bool _unlocked;

    private static string FlagPath =>
        Path.Combine(Application.persistentDataPath, "EasyHKMP.TrialOfRivals.unlocked");

    internal static bool IsUnlocked {
        get {
            EnsureLoaded();
            return _unlocked;
        }
    }

    internal static void MarkUnlocked() {
        EnsureLoaded();
        if (_unlocked) return;
        _unlocked = true;
        try {
            File.WriteAllText(FlagPath, "1");
        } catch (Exception e) {
            Modding.Logger.LogWarn("[TrialOfRivals] Could not persist unlock flag: " + e.Message);
        }
    }

    private static void EnsureLoaded() {
        if (_loaded) return;
        _loaded = true;
        try {
            _unlocked = File.Exists(FlagPath);
        } catch {
            _unlocked = false;
        }
    }
}
