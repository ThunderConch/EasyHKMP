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

        internal static bool IsOrdinaryBossScene(string sceneName) =>
            !string.IsNullOrEmpty(sceneName) && RegularBossUnbeatenPredicates.ContainsKey(sceneName);

        // Detects both active and dormant/waiting regular bosses (e.g. Mantis Lords seated on thrones,
        // Watcher Knights before waking, Collector before dropping) without lighting up defeated rooms,
        // Dream Warriors before acquiring Dream Nail, or Grimm's tent before the ritual battle is ready.
        internal static bool HasUnbeatenRegularBoss(Scene scene)
        {
            if (HasLiveRegularBoss(scene)) return true;
            if (!scene.IsValid() || string.IsNullOrEmpty(scene.name)) return false;
            return IsRegularBossSceneUnbeaten(scene.name);
        }

        internal static bool IsRegularBossSceneUnbeaten(string sceneName)
        {
            if (string.IsNullOrEmpty(sceneName)) return false;
            // Single authoritative boss table: unknown/unregistered destinations withhold summon signs (M2-04).
            if (!RegularBossUnbeatenPredicates.TryGetValue(sceneName, out var isUnbeaten)) return false;
            var data = PlayerData.instance;
            return data != null && isUnbeaten(data);
        }

        private static readonly Dictionary<string, Func<PlayerData, bool>> RegularBossUnbeatenPredicates =
            new(StringComparer.Ordinal)
        {
            ["Crossroads_04"] = d => !d.giantFlyDefeated && !d.killedBigFly,
            ["Crossroads_09"] = d => !d.mawlekDefeated && !d.killedMawlek,
            ["Crossroads_10"] = d => !d.falseKnightDefeated && !d.killedFalseKnight,
            ["Fungus1_04"] = d => !d.hornet1Defeated,
            ["Fungus1_20_v02"] = d => !d.giantBuzzerDefeated,
            ["Fungus1_29"] = d => !d.megaMossChargerDefeated,
            ["Fungus1_35"] = d => d.hasDreamNail && d.noEyesDefeated < 2 && !d.killedGhostNoEyes,
            ["Fungus2_15"] = d => !d.defeatedMantisLords,
            ["Fungus2_32"] = d => d.hasDreamNail && d.elderHuDefeated < 2 && !d.killedGhostHu,
            ["Fungus3_23"] = d => !d.killedTraitorLord,
            ["Fungus3_40"] = d => d.hasDreamNail && !d.killedGhostMarmu,
            ["Fungus3_archive_02"] = d => !d.defeatedMegaJelly && !d.killedMegaJellyfish,
            ["Ruins1_23"] = d => !d.killedMageKnight,
            ["Ruins1_24"] = d => !d.mageLordDefeated,
            ["Ruins1_31b"] = d => d.fireballLevel < 2,
            ["Ruins2_03"] = d => !d.killedBlackKnight,
            ["Ruins2_11"] = d => !d.collectorDefeated,
            ["Waterways_05"] = d => !d.defeatedDungDefender,
            ["Waterways_12"] = d => !d.flukeMotherDefeated && !d.killedFlukeMother,
            ["Deepnest_32"] = d => !d.killedMimicSpider,
            ["Deepnest_40"] = d => d.hasDreamNail && d.galienDefeated < 2 && !d.killedGhostGalien,
            ["Deepnest_East_10"] = d => d.hasDreamNail && d.markothDefeated < 2 && !d.killedGhostMarkoth,
            ["Deepnest_East_Hornet"] = d => !d.hornetOutskirtsDefeated,
            ["Mines_18"] = d => !d.defeatedMegaBeamMiner,
            ["Mines_32"] = d => !d.defeatedMegaBeamMiner2,
            ["Hive_05"] = d => !d.killedHiveKnight,
            ["Abyss_19"] = d => !d.killedInfectedKnight,
            ["Cliffs_02"] = d => d.hasDreamNail && d.aladarSlugDefeated < 2 && !d.killedGhostAladar,
            ["RestingGrounds_02"] = d => d.hasDreamNail && d.xeroDefeated < 2 && !d.killedGhostXero,
            ["Grimm_Main_Tent"] = d => d.troupeInTown && d.grimmChildLevel >= 2 && !d.killedGrimm,
            ["Room_Final_Boss_Core"] = d => !d.killedHollowKnight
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
