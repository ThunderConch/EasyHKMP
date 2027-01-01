using System;
using EasyHKMP.HybridCoop.TrialOfRivals;

internal static class BossRegression {
    public static void Run(Action<bool, string> check) {
        var clock = new TrialBossClock();
        clock.Start(0f, 15f, waitingForGuest: true);
        check(clock.ObserveOwner(0.34f, 15f) && clock.ObserveOwner(14.94f, 0.40f) &&
              clock.EndsAt > 15.12f && clock.EndsAt < 15.35f,
            "B09: guest's late valid Storm survives the host's provisional 15s cutoff and its 0.18s windup");
        float corrected = clock.EndsAt;
        check(clock.ObserveOwner(15.04f, 1f) && clock.EndsAt == corrected,
            "B09: a reordered older action cannot extend the owner's deadline");
        clock.Stop();
        check(!clock.ObserveOwner(15.05f, 0.3f),
            "B09: expiration or armor break takes priority over delayed action packets");
        clock.Start(0f, 15f, waitingForGuest: true);
        check(clock.ObserveOwner(14.94f, 0.40f) && clock.ObserveOwner(14.95f, 15f) &&
              clock.EndsAt > 15.12f && clock.EndsAt < 15.35f,
            "B09: a guest move can establish the deadline before the start acknowledgement");
        clock.Start(0f, 15f, waitingForGuest: true);
        check(!clock.ObserveOwner(0.2f, float.NaN) && !clock.ObserveOwner(0.3f, 16f) &&
              clock.ObserveOwner(4f, 15f) && clock.EndsAt == 15f + TrialBossClock.MaxStartSkew &&
              !clock.ObserveOwner(17f, 1f),
            "B09: remote transform extension is bounded and never reopens an expired clock");
        clock.Start(0f, 15f, waitingForGuest: false);
        check(clock.ObserveOwner(14.90f, 0.10f) && clock.EndsAt <= 15f && clock.EndsAt - 14.90f < 0.18f,
            "B09: a host's last 0.10s action cannot clear a 0.18s windup");

        var moves = new TrialActionOrderTracker();
        check(moves.TryStart(1) && moves.TryConsumeLandImpact(1) &&
              !moves.TryStart(1) && !moves.TryConsumeLandImpact(1) && moves.TryStart(2),
            "B12: landing closes that plunge immediately and consumes its shockwave only once");
        moves.MarkEnded(1);
        check(!moves.TryConsumeLandImpact(1) && moves.TryConsumeLandImpact(3) && !moves.TryStart(3),
            "B12: late end cannot repeat impact and landing before start suppresses the plunge");
        moves.MarkEnded(4);
        check(moves.TryConsumeLandImpact(4) && !moves.TryStart(4) && !moves.TryConsumeLandImpact(4),
            "B02/B12: end before touchdown still permits one independent landing shockwave");
        moves.Reset();
        check(moves.TryStart(1) && moves.TryStart(3), "B12: action IDs are reusable after transform reset");

        float first = 1f / 60f, last = 5f / 60f;
        check(TrialNeedlePath.SweptHit(first, last, 2.5f, 0f, 2.5f, 0f, out float hit) &&
              Math.Abs(hit - 2.5f) < 0.001f,
            "B13: a 67ms frame sweeps the outbound needle through a stationary hero");
        check(!TrialNeedlePath.SweptHit(first, last, 2.5f, 1.26f, 2.5f, 1.26f, out _),
            "B13: a parallel pass outside the 1.25 radius misses");
        check(TrialNeedlePath.SweptHit(first, last, 2.5f, -3f, 2.5f, 3f, out _),
            "B13: the hero and the needle can cross between frames");
        check(TrialNeedlePath.SweptHit(0.21f, 0.51f, 11.5f, 0f, 11.5f, 0f, out _),
            "B13: a frame straddling the turnaround reaches the apex even with equal endpoints");
        check(TrialNeedlePath.SweptHit(0.63f, 0.74f, 2.4f, 0f, 2.4f, 0f, out _) &&
              !TrialNeedlePath.SweptHit(0.71f, 0.77f, -3f, 0f, 0f, 0f, out _),
            "B13: the final return segment is swept only up to the needle's lifetime");
    }
}
