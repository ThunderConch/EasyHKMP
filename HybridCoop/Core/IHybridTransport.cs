using System;

namespace EasyHKMP.HybridCoop.Core
{
    /// <summary>
    /// EasyHKMP Steam P2P 네트워크 계층과 HybridCoop 모듈을 분리하는 전송 어댑터 인터페이스.
    /// EasyHKMP 포크 시 EasyHKMPTransportAdapter.cs에서 구현하여 HybridCoopManager에 주입합니다.
    /// </summary>
    public interface IHybridTransport
    {
        /// <summary>Whether the co-op session is available for packet delivery.</summary>
        bool IsConnected { get; }
        /// <summary>Whether this peer hosts the current session.</summary>
        bool IsHost { get; }
        /// <summary>Session identifier of this player. Zero can be a valid identifier.</summary>
        ushort LocalPlayerId { get; }
        /// <summary>Session identifier of the partner. Check connection state separately.</summary>
        ushort PartnerPlayerId { get; }
        /// <summary>Local Steam identity used to distinguish profiles across sessions.</summary>
        string LocalSteamId { get; }

        /// <summary>Queues a packet type and its payload for reliable delivery.</summary>
        void SendReliable(byte packetTypeId, byte[] payload);
        /// <summary>Queues a packet type and payload for best-effort delivery.</summary>
        void SendUnreliable(byte packetTypeId, byte[] payload);

        /// <summary>Delivers the raw packet type, sending player ID and payload in that order.</summary>
        event Action<byte, ushort, byte[]> OnPacketReceived;
        /// <summary>Reports the session ID of the departing partner.</summary>
        event Action<ushort> OnPartnerDisconnected;
    }
}
