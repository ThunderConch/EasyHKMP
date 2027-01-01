using System;
using System.Collections.Generic;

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

    internal static class ReviveEncounterRules
    {
        private static readonly HashSet<string> NonCombatGodhomeScenes = new(StringComparer.OrdinalIgnoreCase)
        {
            "GG_Atrium", "GG_Atrium_Roof", "GG_Workshop", "GG_Spa", "GG_Pipeway", "GG_Shortcut", "GG_Waterways",
            "GG_Unlock", "GG_Unlock_Wastes", "GG_Boss_Door_Entrance", "GG_Land_of_Storms", "GG_Blue_Room",
            "GG_End_Sequence", "GG_Entrance_Cutscene", "GG_Engine", "GG_Engine_Prime", "GG_Engine_Root",
            "GG_Wyrm", "GG_Unn", "GG_Door_5_Finale"
        };

        internal static bool IsGodhomeBossRoom(string sceneName) =>
            sceneName?.StartsWith("GG_", StringComparison.OrdinalIgnoreCase) == true &&
            !NonCombatGodhomeScenes.Contains(sceneName);

        // The Hall of Gods and Pantheons load the same arenas. Only a running sequence shares down counts.
        internal static EncounterType? GodhomeEncounter(string sceneName, bool inSequence) =>
            IsGodhomeBossRoom(sceneName) ? (inSequence ? EncounterType.Pantheon : EncounterType.DreamBoss) : null;

        internal static bool CanHitShell(bool shellActive, bool hasPartnerShade, bool partnerDowned, bool localDowned) =>
            shellActive && !hasPartnerShade && partnerDowned && !localDowned;

        internal static bool CanAttack(uint shadeEpisode, uint partnerEpisode, bool partnerDowned,
            bool localDowned, bool bossDefeated) =>
            shadeEpisode == partnerEpisode && partnerDowned && !localDowned && !bossDefeated;
    }
}
