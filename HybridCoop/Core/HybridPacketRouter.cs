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
        /// <summary>Exchanges downed state, rescue progress and revive outcomes.</summary>
        ReviveState = 200,
        /// <summary>Carries shared inventory, world progression and shop updates.</summary>
        ItemFlagSync = 201,
        /// <summary>Coordinates partner travel and remote Shade recovery.</summary>
        PartnerWarp = 202,
        /// <summary>Carries boss invitations and scene readiness messages.</summary>
        BossInstance = 203,
        /// <summary>Synchronizes host rules for co-op play.</summary>
        BossSettings = 204,
        /// <summary>Exchanges proposals and decisions for shared NPC choices.</summary>
        NpcVote = 205,
        /// <summary>Coordinates offers to travel together and dismounts.</summary>
        Carry = 206,
        /// <summary>Exchanges lobby state before the session starts.</summary>
        Lobby = 207,
        /// <summary>Carries competitive trial entry, rules and combat events.</summary>
        TrialOfRivals = 208
    }

    /// <summary>Routes recognized co-op messages to one handler per packet type.</summary>
    public class HybridPacketRouter
    {
        // Single source of truth for allowed HybridCoop packet IDs (used by both transport adapter and smoke tests).
        /// <summary>Checks the raw byte against this build's co-op packet identifiers.</summary>
        public static bool IsAllowedPacketType(byte rawId) =>
            Enum.IsDefined(typeof(HybridPacketId), rawId);

        private readonly IHybridTransport _transport;
        private readonly Dictionary<HybridPacketId, Action<ushort, byte[]>> _handlers =
            new Dictionary<HybridPacketId, Action<ushort, byte[]>>();

        /// <summary>Subscribes to incoming packets on the supplied session transport.</summary>
        public HybridPacketRouter(IHybridTransport transport)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _transport.OnPacketReceived += HandleRawPacket;
        }

        /// <summary>Installs or replaces the handler receiving a sender ID and payload for this type.</summary>
        public void RegisterHandler(HybridPacketId id, Action<ushort, byte[]> handler)
        {
            _handlers[id] = handler;
        }

        /// <summary>Sends through the reliable channel only while the session is connected.</summary>
        public void SendReliable(HybridPacketId id, byte[] payload)
        {
            if (!_transport.IsConnected) return;
            _transport.SendReliable((byte)id, payload);
        }

        /// <summary>Sends through the unreliable channel only while the session is connected.</summary>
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

        /// <summary>Unsubscribes from incoming packets and drops registered handlers.</summary>
        public void Dispose()
        {
            _transport.OnPacketReceived -= HandleRawPacket;
            _handlers.Clear();
        }
    }
}
