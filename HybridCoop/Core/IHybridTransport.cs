using System;

namespace EasyHKMP.HybridCoop.Core
{
    /// <summary>
    /// EasyHKMP Steam P2P 네트워크 계층과 HybridCoop 모듈을 분리하는 전송 어댑터 인터페이스.
    /// EasyHKMP 포크 시 EasyHKMPTransportAdapter.cs에서 구현하여 HybridCoopManager에 주입합니다.
    /// </summary>
    public interface IHybridTransport
    {
        bool IsConnected { get; }
        bool IsHost { get; }
        ushort LocalPlayerId { get; }
        ushort PartnerPlayerId { get; }
        string LocalSteamId { get; }

        void SendReliable(byte packetTypeId, byte[] payload);
        void SendUnreliable(byte packetTypeId, byte[] payload);

        event Action<byte, ushort, byte[]> OnPacketReceived;
        event Action<ushort> OnPartnerDisconnected;
    }
}
