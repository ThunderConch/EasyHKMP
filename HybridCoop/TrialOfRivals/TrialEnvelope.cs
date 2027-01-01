using System.IO;

namespace EasyHKMP.HybridCoop.TrialOfRivals;

// Entry and leave are addressed to an invitation, including before the arena loads.
// Every other event needs the active session as well as its match/transform counters.
internal static class TrialEnvelope {
    private static bool UsesInvite(TrialEvent kind) =>
        kind is TrialEvent.OfferEntry or TrialEvent.AcceptEntry or TrialEvent.DeclineEntry
            or TrialEvent.EntryConfirmed or TrialEvent.PrepArrived or TrialEvent.LeaveTrial;

    internal static bool Write(BinaryWriter writer, TrialEvent kind, uint active) {
        bool invite = UsesInvite(kind);
        if (!invite && active == 0) return false;
        writer.Write((byte)kind);
        if (!invite) writer.Write(active);
        return true;
    }

    internal static bool TryRead(BinaryReader reader, uint active, out TrialEvent kind) {
        var stream = reader.BaseStream;
        kind = default;
        if (stream.Position >= stream.Length) return false;
        kind = (TrialEvent)reader.ReadByte();
        if (UsesInvite(kind)) {
            int required = kind == TrialEvent.OfferEntry ? 6 : kind == TrialEvent.AcceptEntry ? 5 : 4;
            return stream.Length - stream.Position == required;
        }
        return active != 0 && stream.Length - stream.Position >= sizeof(uint)
            && reader.ReadUInt32() == active;
    }
}
