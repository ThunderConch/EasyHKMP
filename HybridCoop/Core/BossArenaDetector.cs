using System;
using System.Collections.Generic;
using Hkmp.Game.Client.Entity;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace EasyHKMP.HybridCoop.Core
{
    public enum EncounterType : byte
    {
        Field = 0,
        NormalBoss = 1,
        DreamBoss = 2,
        Pantheon = 3,
        Colosseum = 4
    }

    public static class BossArenaDetector
    {
        private static readonly HashSet<string> NonCombatGodhomeScenes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "GG_Atrium", "GG_Atrium_Roof", "GG_Workshop", "GG_Spa", "GG_Pipeway", "GG_Shortcut", "GG_Waterways",
            "GG_Unlock", "GG_Unlock_Wastes", "GG_Boss_Door_Entrance", "GG_Land_of_Storms", "GG_Blue_Room",
            "GG_End_Sequence", "GG_Entrance_Cutscene", "GG_Engine", "GG_Engine_Prime", "GG_Engine_Root",
            "GG_Wyrm", "GG_Unn", "GG_Door_5_Finale"
        };

        private static int _cachedSceneHandle;
        private static float _nextScan;
        private static bool _liveRegularBoss;

        public static bool IsReviveRuleScene() => DetectCurrentEncounter() != EncounterType.Field;

        public static bool IsPantheonScene(string sceneName = null)
        {
            sceneName ??= UnitySceneManager.GetActiveScene().name;
            return sceneName.StartsWith("GG_", StringComparison.OrdinalIgnoreCase) && !NonCombatGodhomeScenes.Contains(sceneName);
        }

        public static bool IsPantheonSpaScene(string sceneName = null) =>
            string.Equals(sceneName ?? UnitySceneManager.GetActiveScene().name, "GG_Spa", StringComparison.OrdinalIgnoreCase);

        public static bool IsColosseumScene(string sceneName = null)
        {
            sceneName ??= UnitySceneManager.GetActiveScene().name;
            return sceneName is "Room_Colosseum_Bronze" or "Room_Colosseum_Silver" or "Room_Colosseum_Gold";
        }

        private static bool IsDreamBossScene(string sceneName) => sceneName is
            "Dream_01_False_Knight" or "Dream_02_Mage_Lord" or "Dream_03_Infected_Knight" or "Dream_04_White_Defender" or
            "Dream_Mighty_Zote" or "Grimm_Nightmare" or "Dream_Final_Boss";

        public static bool IsDreamEncounter(string sceneName = null)
        {
            sceneName ??= UnitySceneManager.GetActiveScene().name;
            return IsDreamBossScene(sceneName) || IsPantheonScene(sceneName);
        }

        public static bool IsAscendingArena(string sceneName = null)
        {
            sceneName ??= UnitySceneManager.GetActiveScene().name;
            return sceneName is "Dream_Final_Boss" or "GG_Radiance";
        }

        public static bool IsBossCandidateScene(string sceneName) => !string.IsNullOrEmpty(sceneName) &&
            (IsDreamEncounter(sceneName) || IsColosseumScene(sceneName) ||
             IsBossCandidateScene(UnitySceneManager.GetSceneByName(sceneName)));

        public static bool IsBossCandidateScene(Scene scene) => scene.IsValid() &&
            (IsDreamEncounter(scene.name) || IsColosseumScene(scene.name) || HasBossInRoom(scene, false));

        public static EncounterType DetectCurrentEncounter()
        {
            Scene scene = UnitySceneManager.GetActiveScene();
            if (IsPantheonScene(scene.name)) return EncounterType.Pantheon;
            if (IsColosseumScene(scene.name)) return EncounterType.Colosseum;
            if (IsDreamBossScene(scene.name)) return EncounterType.DreamBoss;
            return HybridCoopManager.Instance?.BossSummon?.HasActiveEncounter == true || HasLiveRegularBoss(scene)
                ? EncounterType.NormalBoss : EncounterType.Field;
        }

        internal static bool HasLiveRegularBoss(Scene scene)
        {
            float now = Time.unscaledTime;
            if (scene.handle != _cachedSceneHandle || now >= _nextScan)
            {
                _cachedSceneHandle = scene.handle;
                _nextScan = now + 0.35f;
                _liveRegularBoss = HasBossInRoom(scene, true);
            }
            return _liveRegularBoss;
        }

        // Detects both active and dormant/waiting regular bosses (e.g. Mantis Lords seated on thrones,
        // Watcher Knights before waking, Collector before dropping) without lighting up defeated rooms
        // or Grimm's tent before the ritual battle is actually available.
        internal static bool HasUnbeatenRegularBoss(Scene scene)
        {
            if (HasLiveRegularBoss(scene)) return true;
            if (!scene.IsValid() || string.IsNullOrEmpty(scene.name)) return false;
            return IsRegularBossSceneUnbeaten(scene.name);
        }

        internal static bool IsRegularBossSceneUnbeaten(string sceneName)
        {
            if (string.IsNullOrEmpty(sceneName)) return false;
            if (!DormantBossDefeatedFlag.TryGetValue(sceneName, out string defeatedBool)) return true;
            var data = PlayerData.instance;
            if (data == null) return true;
            if (data.GetBoolInternal(defeatedBool)) return false;
            // Grimm Troupe tent only has Troupe Master Grimm ready once the troupe is in town and flames are collected.
            if (sceneName == "Grimm_Main_Tent" && (!data.troupeInTown || data.grimmChildLevel < 2))
                return false;
            return true;
        }

        private static readonly Dictionary<string, string> DormantBossDefeatedFlag = new(StringComparer.Ordinal)
        {
            ["Crossroads_10"] = nameof(PlayerData.killedFalseKnight),
            ["Fungus1_04"] = nameof(PlayerData.hornet1Defeated),
            ["Fungus2_15"] = nameof(PlayerData.defeatedMantisLords),
            ["Ruins1_24"] = nameof(PlayerData.mageLordDefeated),
            ["Ruins2_03"] = nameof(PlayerData.killedBlackKnight),
            ["Ruins2_11"] = nameof(PlayerData.collectorDefeated),
            ["Waterways_05"] = nameof(PlayerData.defeatedDungDefender),
            ["Deepnest_East_Hornet"] = nameof(PlayerData.hornetOutskirtsDefeated),
            ["Mines_18"] = nameof(PlayerData.defeatedMegaBeamMiner),
            ["Mines_32"] = nameof(PlayerData.defeatedMegaBeamMiner2),
            ["Hive_05"] = nameof(PlayerData.killedHiveKnight),
            ["Abyss_19"] = nameof(PlayerData.killedInfectedKnight),
            ["Fungus3_23"] = nameof(PlayerData.killedTraitorLord),
            ["Fungus3_archive_02"] = nameof(PlayerData.killedMegaJellyfish),
            ["Grimm_Main_Tent"] = nameof(PlayerData.killedGrimm),
            ["Room_Final_Boss_Core"] = nameof(PlayerData.killedHollowKnight)
        };

        private static bool HasBossInRoom(Scene room, bool liveOnly)
        {
            if (!room.IsValid() || string.IsNullOrEmpty(room.name)) return false;
            for (int i = 0; i < UnitySceneManager.sceneCount; i++)
            {
                Scene scene = UnitySceneManager.GetSceneAt(i);
                if (!scene.isLoaded || (scene != room && !scene.name.StartsWith(room.name + "_", StringComparison.Ordinal)))
                    continue;

                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    foreach (HealthManager health in root.GetComponentsInChildren<HealthManager>(!liveOnly))
                    {
                        if ((!liveOnly || (health.gameObject.activeInHierarchy && health.hp > 0 && !health.GetIsDead())) &&
                            BossHealth.IsBossObject(health.gameObject)) return true;
                    }
                }
            }
            return false;
        }
    }
}
