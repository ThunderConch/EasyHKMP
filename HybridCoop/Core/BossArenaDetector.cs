using System;
using System.Collections.Generic;
using Hkmp.Game.Client.Entity;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace EasyHKMP.HybridCoop.Core
{
    /// <summary>Encounter category used to choose revival and reset rules.</summary>
    public enum EncounterType : byte
    {
        /// <summary>Ordinary exploration outside a recognized encounter.</summary>
        Field = 0,
        /// <summary>A regular boss encounter, including a shared summon.</summary>
        NormalBoss = 1,
        /// <summary>A dream rematch or dream finale.</summary>
        DreamBoss = 2,
        /// <summary>A Godhome combat room classified by the arena detector.</summary>
        Pantheon = 3,
        /// <summary>One of the three original Colosseum trials.</summary>
        Colosseum = 4
    }

    /// <summary>Classifies scenes for shared encounters and distinguishes potential arenas from active fights.</summary>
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

        /// <summary>Checks whether the current encounter uses combat revival rules rather than field rules.</summary>
        public static bool IsReviveRuleScene() => DetectCurrentEncounter() != EncounterType.Field;

        /// <summary>Treats Godhome rooms outside the noncombat exclusion list as Pantheon encounters.</summary>
        public static bool IsPantheonScene(string sceneName = null)
        {
            sceneName ??= UnitySceneManager.GetActiveScene().name;
            return sceneName.StartsWith("GG_", StringComparison.OrdinalIgnoreCase) && !NonCombatGodhomeScenes.Contains(sceneName);
        }

        /// <summary>Identifies the Godhome spa used as a rest stop.</summary>
        public static bool IsPantheonSpaScene(string sceneName = null) =>
            string.Equals(sceneName ?? UnitySceneManager.GetActiveScene().name, "GG_Spa", StringComparison.OrdinalIgnoreCase);

        /// <summary>Recognizes the Bronze, Silver and Gold arenas, excluding the lobby.</summary>
        public static bool IsColosseumScene(string sceneName = null)
        {
            sceneName ??= UnitySceneManager.GetActiveScene().name;
            return sceneName is "Room_Colosseum_Bronze" or "Room_Colosseum_Silver" or "Room_Colosseum_Gold";
        }

        private static bool IsDreamBossScene(string sceneName) => sceneName is
            "Dream_01_False_Knight" or "Dream_02_Mage_Lord" or "Dream_03_Infected_Knight" or "Dream_04_White_Defender" or
            "Dream_Mighty_Zote" or "Grimm_Nightmare" or "Dream_Final_Boss";

        /// <summary>Recognizes dream bosses and Godhome combat rooms.</summary>
        public static bool IsDreamEncounter(string sceneName = null)
        {
            sceneName ??= UnitySceneManager.GetActiveScene().name;
            return IsDreamBossScene(sceneName) || IsPantheonScene(sceneName);
        }

        /// <summary>Identifies Radiance fights whose arena rises during combat.</summary>
        public static bool IsAscendingArena(string sceneName = null)
        {
            sceneName ??= UnitySceneManager.GetActiveScene().name;
            return sceneName is "Dream_Final_Boss" or "GG_Radiance";
        }

        /// <summary>Checks a scene name for a known arena or a loaded room with a potential boss.</summary>
        public static bool IsBossCandidateScene(string sceneName) => !string.IsNullOrEmpty(sceneName) &&
            (IsDreamEncounter(sceneName) || IsColosseumScene(sceneName) ||
             IsBossCandidateScene(UnitySceneManager.GetSceneByName(sceneName)));

        /// <summary>Checks a valid scene for a recognized arena or boss, including dormant encounters.</summary>
        public static bool IsBossCandidateScene(Scene scene) => scene.IsValid() &&
            (IsDreamEncounter(scene.name) || IsColosseumScene(scene.name) || HasBossInRoom(scene, false));

        /// <summary>Chooses the active encounter's revival category, falling back to field rules.</summary>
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
