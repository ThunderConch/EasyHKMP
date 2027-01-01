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
            "B15: delayed viewer waits for its roar and throttles the next readiness");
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
              TrialProjectileSweep.Wave(1.3f, 1.40f, -1.3f, 1.40f, 1f) &&
              !TrialProjectileSweep.Wave(1.3f, 2.3f, -1.3f, 2.3f, 1f) &&
              !TrialProjectileSweep.Wave(2f, 1f, -2f, 1f, 0.2f),
            "B14/R7-14: the floor wave hits a standing knight (1.39 up), clears a jump and respects walls");
        check(TrialBossMotion.LeapSpeed(10f) == 19.8f && TrialBossMotion.LeapSpeed(25f) == 25f,
            "R7-15: a held jump cannot pull the False Knight leap down to normal speed");
        check(TrialBossMotion.KeepsRise(5f, true, false) && TrialBossMotion.KeepsRise(5f, false, true) &&
              !TrialBossMotion.KeepsRise(5f, false, false) && !TrialBossMotion.KeepsRise(-5f, true, true),
            "R7-16: only a boss attack or knockback keeps rising without the jump key");
        foreach (int fps in new[] { 30, 60, 144 }) {
            // 15.5 up at 0.48 s with the hero's gravity reaches its top at about 0.81 s. The action was 0.76 s long.
            float t = 0.48f, vy = 15.5f, end = 0.76f;
            while (t < end && vy > 0.1f) {
                t += 1f / fps;
                vy -= 47.4f / fps;
                end = TrialBossMotion.UppercutEnd(end, t, vy, false);
            }
            check(vy <= 0.1f && t <= end, $"R7-16: the uppercut reaches the point of its flame orbs ({fps}fps)");
        }
        check(TrialBossMotion.UppercutEnd(0.76f, 1.2f, 9f, false) == 0.76f && TrialBossMotion.UppercutEnd(0.76f, 0.9f, 9f, true) == 0.76f,
            "R7-16: an uppercut without an end or after its orbs is not extended");

        owner.Start(0f, 15f, false, waitForViewer: true);
        viewer.Start(0.4f, 15f, false, notifyOwner: true);
        check(viewer.TakeViewerReady(1.11f, false) && !viewer.TakeViewerReady(1.30f, false) &&
              viewer.TakeViewerReady(1.37f, false) && viewer.TakeViewerReady(1.63f, false) &&
              viewer.TakeViewerReady(1.89f, false) && !viewer.TakeViewerReady(2.2f, false),
            "B16: readiness survives three drops without indefinite packet spam");
        owner.ConfirmViewer(1.93f);
        check(!owner.ViewerTimedOut(4f) && !owner.WaitingForViewer && owner.EndsAt == 15f,
            "B16: the first delivered retry releases controls without extending the boss");
        owner.Start(35f, 15f, false, waitForViewer: true);
        owner.ConfirmViewer(38f);
        check(!owner.ViewerTimedOut(37.99f) && owner.ViewerTimedOut(38f) && owner.WaitingForViewer,
            "B16: the timeout wins over a late packet even if Receive precedes Update");
        owner.Stop();
        check(!owner.ViewerTimedOut(39f), "B16: stopping clears an unresolved readiness timeout");

        int masks = 2, calls = 0;
        check(TrialBossTransition.FillMasks(9, () => masks, () => { masks++; calls++; }) &&
              masks == 9 && calls == 7 && TrialBossTransition.FillMasks(9, () => masks, () => calls++) && calls == 7,
            "B17: interrupted refill emits only missing masks");
        check(!TrialBossTransition.FillMasks(14, () => masks, () => calls++) && calls == 8,
            "B17: no-progress blue health callback aborts on the first ignored event");
        bool Accept(bool finish = false, bool countdown = false, bool expired = false, bool validOwner = true,
                bool enabled = true, uint id = 2) =>
            TrialBossTransition.AcceptTransform(true, finish, countdown, 1, id, expired, validOwner, enabled);
        check(Accept() && !Accept(true) && !Accept(countdown: true) && !Accept(expired: true) &&
              !Accept(validOwner: false) && !Accept(enabled: false) && !Accept(id: 1),
            "B17: expire-before-transform, countdown, finish, wrong owner and disabled bosses stay closed");
        var tracker = new TrialActionOrderTracker();
        check(!tracker.TryStart(0) && tracker.TryStart(1) && !tracker.TryStart(1) &&
              tracker.TryConsumeApex(1) && !tracker.TryConsumeApex(1) &&
              tracker.TryConsumeApex(2) && !tracker.TryStart(2),
            "B18: one uppercut and one apex volley even if the apex outruns its action");
        tracker.Reset();
        check(tracker.TryStart(1) && tracker.TryConsumeApex(1) && !tracker.TryConsumeLandImpact(0),
            "B18: the next transformation reuses IDs and never accepts zero-ID landings");

        bool Sweep(float from, float to, float begin, float end, float y = 0f, bool stormHit = false) {
            var sweep = new TrialStrikeSweep();
            sweep.Step(0, from, y, begin, end, 1f, 1f, stormHit);
            return sweep.Step(1, to, y, begin, end, 1f, 1f, stormHit);
        }
        check(Sweep(-4f, 4f, .4f, .6f) && !Sweep(-4f, 4f, .7f, .95f) &&
              !Sweep(-4f, 4f, .1f, .3f) && !Sweep(-4f, 4f, .5f, .5f),
            "B19: moving strike catches a complete between-frame pass only inside the active window");
        check(Sweep(1f, .85f, .25f, .9f, .85f) && !Sweep(1f, .85f, .25f, .9f, .85f, true),
            "B19: circular storm never inherits rectangular corner damage");
        check(Math.Abs(TrialProjectileSweep.StartFraction(0.2f, 0.4f, 0.38f) - 0.90f) < .0001f,
            "B19: first falling rock frame excludes the 90 percent spent telegraphing");

        foreach (int fps in new[] { 12, 30, 60, 120 }) {
            bool hit = false;
            var sweep = new TrialStrikeSweep();
            float height = 0f;
            for (int frame = 0; frame <= fps; frame++) {
                float now = frame / (float)fps;
                hit |= sweep.Step(now, 60f * (now - 0.19f), 0.1f, 0.18f, 0.21f, 0.85f, 4.85f);
                height = TrialProjectileSweep.BallisticHeight(6.8f, 18f, now);
            }
            check(hit && Math.Abs(height + 2.2f) < 0.0001f,
                $"B19: {fps}fps samples agree on narrow pillar crossing and 1s orbital height");
        }
    }
}
