using System;
using EasyHKMP.HybridCoop.TrialOfRivals;

internal static class BossTimingRegression {
    public static void Run(Action<bool, string> check) {
        var owner = new TrialBossClock();
        owner.Start(0f, 15f, waitingForGuest: true);
        check(owner.ObserveOwner(0.08f, 15f) && owner.ObserveOwner(14.95f, 0.24f),
            "B09: the slower action keeps the earlier guest clock sample");
        var storm = new TrialStrikeTiming(0.24f, 0.24f - (owner.EndsAt - 14.95f), 0.18f, 0.70f);
        check(storm.CanStart && Math.Abs(storm.Windup - 0.07f) < 0.001f &&
              Math.Abs(storm.Duration - 0.13f) < 0.001f,
            "B09: jitter leaves the last 60ms of Storm active before the fixed deadline");
        check(!new TrialStrikeTiming(0.10f, 0.02f, 0.18f, 0.70f).CanStart &&
              !new TrialStrikeTiming(8f, 0.45f, 0.14f, 0.36f).CanStart,
            "B09: neither a short transformation nor a stale dash produces a hit");

        owner.Start(0f, 15f, false, waitForViewer: true);
        var viewer = new TrialBossClock();
        viewer.Start(0.4f, 15f, false, notifyOwner: true);
        check(owner.WaitingForViewer && !viewer.TakeViewerReady(0.74f, true) &&
              viewer.TakeViewerReady(1.1f, false) && !viewer.TakeViewerReady(1.2f, false),
            "B15: delayed viewer sends exactly one readiness after its roar");
        owner.ConfirmViewer(1.12f);
        check(!owner.WaitingForViewer && owner.EndsAt == 15f,
            "B15: the opening gate does not buy extra transformation time");
        owner.Start(0f, 15f, false, waitForViewer: true);
        owner.ConfirmViewer(15f);
        check(owner.WaitingForViewer && owner.EndsAt == 15f,
            "B15: late or missing readiness never reopens an expired boss");
        owner.Stop();
        viewer.Stop();
        check(!owner.WaitingForViewer && !viewer.TakeViewerReady(2f, false),
            "B15: teardown clears both sides of the opening gate");

        float untilFloor = (2.58f - 0.3f) / (2.58f - 0.16f);
        check(TrialProjectileSweep.Circle(0f, 1.2f - 2.58f, 0f, 1.2f - 0.16f, 1.05f, untilFloor),
            "B14: the falling rock hits before its floor crossing on a 110ms frame");
        check(!TrialProjectileSweep.Circle(1.06f, -2f, 1.06f, 2f, 1.05f, 1f) &&
              !TrialProjectileSweep.Circle(3f, 0f, -1f, 0f, 0.95f, 0.4f),
            "B14: near misses and crossings beyond terrain are excluded");
        check(TrialProjectileSweep.Circle(1.3f, 0f, -1.3f, 0f, 1.05f, 1f) &&
              TrialProjectileSweep.Circle(0.1f, -1.1f, -0.2f, 1.2f, 0.95f, 1f),
            "B14: firebats and apex orbs sweep against a moving hero");
        check(TrialProjectileSweep.Wave(-1.3f, 1.25f, 1.3f, 1.25f, 1f) &&
              !TrialProjectileSweep.Wave(1.3f, 1.36f, -1.3f, 1.36f, 1f) &&
              !TrialProjectileSweep.Wave(2f, 1f, -2f, 1f, 0.2f),
            "B14: the floor wave retains jump clearance and respects wall clipping");
    }
}
