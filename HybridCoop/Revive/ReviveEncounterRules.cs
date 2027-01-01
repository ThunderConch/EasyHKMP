using System;
using System.Collections.Generic;

namespace EasyHKMP.HybridCoop.Core
{
    /// <summary>Determines which rescue rules and down counter apply in the current room.</summary>
    public enum EncounterType : byte
    {
        /// <summary>An ordinary room where rescues require the host's field-revive option.</summary>
        Field = 0,
        /// <summary>An overworld boss encounter with its own down count.</summary>
        NormalBoss = 1,
        /// <summary>A dream encounter or a standalone Hall of Gods fight.</summary>
        DreamBoss = 2,
        /// <summary>A Godhome sequence that carries the down count between arenas.</summary>
        Pantheon = 3,
        /// <summary>A combat trial with successive waves in one arena.</summary>
        Colosseum = 4
    }

    // The downed player counts accepted hits. Replies expose the running total so the
    // rescuer can credit multiple hits even if the final reply is the first to arrive.
    internal sealed class RescueCredit
    {
        private readonly HashSet<uint> _accepted = new();
        internal byte AcceptedHits => (byte)Math.Min(_accepted.Count, byte.MaxValue);
        internal void Reset() => _accepted.Clear();
        internal bool Record(uint sequence) => _accepted.Add(sequence);

        internal static int UnpaidSoul(byte acceptedHits, int granted) =>
            Math.Max(0, Math.Min(20, 4 * acceptedHits) - granted);
    }

    // A slot number can be reused. Bind the published pin to that exact loaded profile.
    internal sealed class ShadeProfile
    {
        private int _slot;
        private object _player;

        internal bool Matches(int slot, object player) =>
            player != null && _slot == slot && ReferenceEquals(_player, player);

        internal void Bind(int slot, object player)
        {
            _slot = slot;
            _player = player;
        }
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

        internal static bool MatchesProxy(string scene, uint episode, string activeScene, uint activeEpisode) =>
            episode != 0 && episode == activeEpisode && !string.IsNullOrEmpty(scene) && scene == activeScene;

        internal static bool CanProxyAttack(bool active, int hp, string scene, uint episode,
            string activeScene, uint activeEpisode) =>
            active && hp > 0 && MatchesProxy(scene, episode, activeScene, activeEpisode);

        internal static bool TryReserveHit(int damage, float now, float cooldown, ref float nextHit)
        {
            if (damage <= 0 || now < nextHit) return false;
            nextHit = now + cooldown;
            return true;
        }

        internal static bool CanHitShell(bool shellActive, bool hasPartnerShade, bool partnerDowned, bool localDowned) =>
            shellActive && !hasPartnerShade && partnerDowned && !localDowned;

        internal static bool CanAttack(uint shadeEpisode, uint partnerEpisode, bool partnerDowned,
            bool localDowned, bool bossDefeated) =>
            shadeEpisode == partnerEpisode && partnerDowned && !localDowned && !bossDefeated;
    }
}
