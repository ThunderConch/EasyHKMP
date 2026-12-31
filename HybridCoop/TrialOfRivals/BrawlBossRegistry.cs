using System;
using System.Collections.Generic;

namespace EasyHKMP.HybridCoop.TrialOfRivals;

internal sealed class BrawlBossEntry {
    internal BrawlBossKind Kind { get; }
    internal string PreloadScene { get; }
    internal string PreloadPath { get; }
    internal float JarScale { get; }
    internal float StatueScale { get; }
    internal Func<IBrawlBoss> Factory { get; }

    internal BrawlBossEntry(BrawlBossKind kind, string preloadScene, string preloadPath,
        float jarScale, float statueScale, Func<IBrawlBoss> factory) {
        Kind = kind;
        PreloadScene = preloadScene;
        PreloadPath = preloadPath;
        JarScale = jarScale;
        StatueScale = statueScale;
        Factory = factory;
    }
}

// Data-driven registry of playable Trial of Rivals bosses (Phase 1: Hornet; Phase 2: False Knight & Grimm).
// Adding Phase 3+ bosses here automatically populates the Hall-of-Gods stone tablets and enables
// the 6-slot rotating stone dial when > 6 bosses exist.
internal static class BrawlBossRegistry {
    internal static readonly IReadOnlyList<BrawlBossEntry> All = new[] {
        new BrawlBossEntry(
            BrawlBossKind.Hornet,
            "GG_Hornet_1",
            "Boss Holder/Hornet Boss 1",
            jarScale: 0.32f,
            statueScale: 0.46f,
            () => new HornetBrawlBoss()),
        new BrawlBossEntry(
            BrawlBossKind.FalseKnight,
            FalseKnightBrawlBoss.PreloadScene,
            FalseKnightBrawlBoss.PreloadPath,
            jarScale: 0.17f,
            statueScale: 0.24f,
            () => new FalseKnightBrawlBoss()),
        new BrawlBossEntry(
            BrawlBossKind.Grimm,
            GrimmBrawlBoss.PreloadScene,
            GrimmBrawlBoss.PreloadPath,
            jarScale: 0.26f,
            statueScale: 0.38f,
            () => new GrimmBrawlBoss())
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

    internal static BrawlBossEntry Get(BrawlBossKind kind) {
        for (int i = 0; i < All.Count; i++) {
            if (All[i].Kind == kind) return All[i];
        }
        return All[0];
    }

    internal static IBrawlBoss Create(BrawlBossKind kind) => Get(kind).Factory();
}
