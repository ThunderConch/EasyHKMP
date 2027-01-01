using EasyHKMP.HybridCoop.TrialOfRivals;

internal static class SessionRegression {
    internal static void Run(Action<bool, string> check) {
        const uint session = 0x80000042;
        foreach (TrialEvent kind in Enum.GetValues<TrialEvent>()) {
            bool entry = kind is TrialEvent.OfferEntry or TrialEvent.AcceptEntry or TrialEvent.DeclineEntry
                or TrialEvent.EntryConfirmed or TrialEvent.PrepArrived or TrialEvent.LeaveTrial;
            using var bytes = new MemoryStream();
            using var writer = new BinaryWriter(bytes);
            using var reader = new BinaryReader(bytes);
            if (!entry && (TrialEnvelope.Write(writer, kind, 0) || bytes.Length != 0))
                throw new Exception("premature write " + kind);
            TrialEnvelope.Write(writer, kind, entry ? 0 : session);
            if (kind is TrialEvent.OfferEntry or TrialEvent.AcceptEntry) writer.Write((byte)3);
            writer.Write(entry ? session : 7u);
            if (kind == TrialEvent.OfferEntry) writer.Write(true);
            var raw = bytes.ToArray();
            bool Accepts(uint active) {
                bytes.Position = 0;
                return TrialEnvelope.TryRead(reader, active, out var received) && received == kind;
            }
            bool correct = Accepts(entry ? 0 : session) && bytes.Position == (entry ? 1 : 5);
            if (!entry) correct &= reader.ReadUInt32() == 7u && !Accepts(0) && !Accepts(session + 1);
            for (int n = 0; n < (entry ? raw.Length : 5); n++) {
                using var truncated = new BinaryReader(new MemoryStream(raw, 0, n, false));
                correct &= !TrialEnvelope.TryRead(truncated, session, out _);
            }
            check(correct, "TE-23: reject truncated or stale envelope and retain body offset for " + kind);
        }

        bool disposed = false, restored = false;
        int failures = TrialCleanupGuard.Run(
            new Action[] { () => throw new InvalidOperationException(), () => disposed = true },
            new Action[] { () => throw new InvalidOperationException(), () => restored = true },
            (_, _) => throw new IOException("no log device"));
        check(disposed && restored && failures == 2, "TE-24: logger failure cannot skip UI disposal or loadout restore");
    }
}
