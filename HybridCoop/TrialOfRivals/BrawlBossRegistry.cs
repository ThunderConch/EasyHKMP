using System;
using System.Collections.Generic;

namespace EasyHKMP.HybridCoop.TrialOfRivals;

internal sealed class BrawlBossEntry {
    internal BrawlBossKind Kind { get; }
    internal string PreloadScene { get; }
    internal string PreloadPath { get; }
    internal Func<IBrawlBoss> Factory { get; }

    internal BrawlBossEntry(BrawlBossKind kind, string preloadScene, string preloadPath, Func<IBrawlBoss> factory) {
        Kind = kind;
        PreloadScene = preloadScene;
        PreloadPath = preloadPath;
        Factory = factory;
    }
}

// Data-driven registry of playable Trial of Rivals bosses.
// Adding Phase 2+ bosses (False Knight, Grimm, etc.) here automatically populates the
// Hall-of-Gods-style stone tablets and enables the 6-slot rotating stone dial when > 6 bosses exist.
internal static class BrawlBossRegistry {
    internal static readonly IReadOnlyList<BrawlBossEntry> All = new[] {
        new BrawlBossEntry(
            BrawlBossKind.Hornet,
            "GG_Hornet_1",
            "Boss Holder/Hornet Boss 1",
            () => new HornetBrawlBoss())
    };

    internal static ulong RegisteredMask {
        get {
            ulong mask = 0UL;
            for (int i = 0; i < All.Count; i++) {
                mask |= TrialMatchConfig.BitFor(All[i].Kind);
            }
            return mask;
        }
    }

    internal static IBrawlBoss Create(BrawlBossKind kind) {
        for (int i = 0; i < All.Count; i++) {
            if (All[i].Kind == kind) return All[i].Factory();
        }
        return new HornetBrawlBoss();
    }
}
