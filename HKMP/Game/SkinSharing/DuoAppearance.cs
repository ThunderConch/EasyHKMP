namespace Hkmp.Game.SkinSharing;

internal static class DuoAppearance {
    // File IDs are assigned locally. The same package can have different IDs on two PCs.
    internal static bool Matches(byte id, string hash, byte peerId, string peerHash) {
        if (id == 0 || peerId == 0) return id == peerId;
        if (hash == null || peerHash == null) return id == peerId;
        return hash == peerHash;
    }
}
