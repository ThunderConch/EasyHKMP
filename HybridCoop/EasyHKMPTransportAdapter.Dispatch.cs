using System;
using EasyHKMP.HybridCoop.Core;

namespace EasyHKMP.HybridCoop;

// Compiled into BOTH HKMP.dll and tests/HybridSmoke so any regression or inversion of the
// transport adapter's incoming/outgoing/relay packet gating (R8, M14, M15/D20, N15) immediately fails HybridSmoke.
internal static class EasyHKMPTransportDispatch {
    internal static bool ShouldDispatchIncoming(bool isConnected, ushort? partnerId, ushort senderId, byte type) =>
        isConnected && partnerId.HasValue && senderId == partnerId.Value &&
        HybridTransportRelay.ShouldAcceptPacketType(type);

    internal static bool ShouldSendOutgoing(bool isConnected, byte type) =>
        isConnected && HybridTransportRelay.ShouldAcceptPacketType(type);

    internal static bool ShouldRelayPacket(byte type) =>
        HybridTransportRelay.ShouldAcceptPacketType(type);

    internal static bool SendOutgoing(
        bool isConnected,
        byte type,
        byte[] payload,
        int maxPayloadLength,
        bool reliable,
        Action<byte, byte[]> sendReliable,
        Action<byte, byte[]> sendUnreliable
    ) {
        if (!ShouldSendOutgoing(isConnected, type)) return false;
        if (payload == null) throw new ArgumentNullException(nameof(payload));
        if (payload.Length > maxPayloadLength) throw new ArgumentOutOfRangeException(nameof(payload));

        if (reliable) {
            sendReliable?.Invoke(type, payload);
        } else {
            sendUnreliable?.Invoke(type, payload);
        }
        return true;
    }

    internal static bool RelayPacket(byte type, bool hasValidPair, Action relay) {
        if (!hasValidPair || !ShouldRelayPacket(type)) return false;
        relay?.Invoke();
        return true;
    }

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

    // Extracts Host BossSettings ShareFieldEnemies flag + monotonic settingsSeq (N15) while ignoring
    // [0xFF, 0xFE] room-latch notice payloads.
    internal static bool TryExtractHostShareFieldEnemies(
        byte type,
        byte[] payload,
        out bool shareFieldEnemies,
        out uint settingsSeq
    ) {
        shareFieldEnemies = true;
        settingsSeq = 0;
        if (type != (byte)HybridPacketId.BossSettings || payload == null || payload.Length < 11) {
            return false;
        }
        if (payload[0] == 0xFF && payload[1] == 0xFE) {
            return false;
        }
        shareFieldEnemies = payload[10] != 0;
        if (payload.Length >= 15) {
            settingsSeq = BitConverter.ToUInt32(payload, 11);
        }
        return true;
    }
}
