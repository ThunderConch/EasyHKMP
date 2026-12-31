using System;
using EasyHKMP.HybridCoop.Core;

namespace EasyHKMP.HybridCoop;

// Compiled into BOTH HKMP.dll and tests/HybridSmoke so any regression or inversion of the
// transport adapter's incoming/outgoing/relay packet filter (R8) immediately fails HybridSmoke.
internal static class EasyHKMPTransportDispatch {
    internal static bool ShouldDispatchIncoming(bool isConnected, ushort? partnerId, ushort senderId, byte type) =>
        isConnected && partnerId.HasValue && senderId == partnerId.Value &&
        HybridTransportRelay.ShouldAcceptPacketType(type);

    internal static bool ShouldSendOutgoing(bool isConnected, byte type) =>
        isConnected && HybridTransportRelay.ShouldAcceptPacketType(type);

    internal static bool ShouldRelayPacket(byte type) =>
        HybridTransportRelay.ShouldAcceptPacketType(type);

    internal static bool DispatchIncoming(
        bool isConnected,
        ushort? partnerId,
        ushort senderId,
        byte type,
        byte[] payload,
        Action<byte, ushort, byte[]> onPacketReceived
    ) {
        if (!ShouldDispatchIncoming(isConnected, partnerId, senderId, type)) {
            return false;
        }
        onPacketReceived?.Invoke(type, senderId, payload);
        return true;
    }
}
