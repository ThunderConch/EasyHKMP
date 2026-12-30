using System;
using System.Collections.Generic;
using Modding;

namespace EasyHKMP.HybridCoop.Core
{
    /// <summary>
    /// EasyHKMP 업스트림 패킷과 충돌하지 않도록 예약된 HybridCoop 전용 패킷 ID 대역.
    /// </summary>
    public enum HybridPacketId : byte
    {
        ReviveState = 200,
        ItemFlagSync = 201,
        PartnerWarp = 202,
        BossInstance = 203,
        BossSettings = 204,
        NpcVote = 205,
        Carry = 206,
        Lobby = 207,
        TrialOfRivals = 208
    }

    public class HybridPacketRouter
    {
        // Single source of truth for allowed HybridCoop packet IDs (used by both transport adapter and smoke tests).
        public static bool IsAllowedPacketType(byte rawId) =>
            Enum.IsDefined(typeof(HybridPacketId), rawId);

        private readonly IHybridTransport _transport;
        private readonly Dictionary<HybridPacketId, Action<ushort, byte[]>> _handlers =
            new Dictionary<HybridPacketId, Action<ushort, byte[]>>();

        public HybridPacketRouter(IHybridTransport transport)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _transport.OnPacketReceived += HandleRawPacket;
        }

        public void RegisterHandler(HybridPacketId id, Action<ushort, byte[]> handler)
        {
            _handlers[id] = handler;
        }

        public void SendReliable(HybridPacketId id, byte[] payload)
        {
            if (!_transport.IsConnected) return;
            _transport.SendReliable((byte)id, payload);
        }

        public void SendUnreliable(HybridPacketId id, byte[] payload)
        {
            if (!_transport.IsConnected) return;
            _transport.SendUnreliable((byte)id, payload);
        }

        private void HandleRawPacket(byte rawId, ushort senderId, byte[] payload)
        {
            if (!IsAllowedPacketType(rawId))
                return;

            var packetId = (HybridPacketId)rawId;
            if (_handlers.TryGetValue(packetId, out var handler))
            {
                try
                {
                    handler.Invoke(senderId, payload);
                }
                catch (Exception ex)
                {
                    Modding.Logger.LogError($"[HybridCoop] Packet handler error ({packetId}): {ex}");
                }
            }
        }

        public void Dispose()
        {
            _transport.OnPacketReceived -= HandleRawPacket;
            _handlers.Clear();
        }
    }
}
