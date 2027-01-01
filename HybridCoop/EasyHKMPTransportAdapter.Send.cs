using System.IO;
using Hkmp.Api.Client.Networking;
using Hkmp.Game.Client;
using Hkmp.Networking.Packet;

namespace EasyHKMP.HybridCoop;

// Keep the room guard, public send methods and concrete HKMP queue calls together.
// HybridSmoke supplies a client roster and a recording IClientAddonNetworkSender.
internal abstract class HybridTransportSender(ClientManager clientManager) {
    private const int MaxPayloadLength = 2048;
    protected ushort? _partnerId;
    internal ClientManager ClientManager { get; } = clientManager;
    internal abstract bool IsServerConnected { get; }
    internal abstract IClientAddonNetworkSender<AddonPacketId> PacketSender { get; }

    public bool IsConnected => ClientManager.IsHybridRoom && IsServerConnected && _partnerId.HasValue &&
        ClientManager.Players.Count == 1 && ClientManager.GetPlayer(_partnerId.Value) != null;

    public void SendReliable(byte packetTypeId, byte[] payload) => Send(packetTypeId, payload, true);
    public void SendUnreliable(byte packetTypeId, byte[] payload) => Send(packetTypeId, payload, false);

    private void Send(byte type, byte[] payload, bool reliable) =>
        EasyHKMPTransportDispatch.SendOutgoing(
            IsConnected,
            type,
            payload,
            MaxPayloadLength,
            reliable,
            (t, p) => PacketSender.SendCollectionData(AddonPacketId.Reliable, new ReliableMessageData { Type = t, Payload = p }),
            (t, p) => PacketSender.SendSingleData(AddonPacketId.Unreliable, new MessageData { Type = t, Payload = p })
        );

    internal enum AddonPacketId : byte { RequestSession, Session, Reliable, Unreliable }

    internal class MessageData : IPacketData {
        public ushort SenderId { get; set; }
        public byte Type { get; set; }
        public byte[] Payload { get; set; }
        public virtual bool IsReliable => false;
        public bool DropReliableDataIfNewerExists => false;

        public void WriteData(IPacket packet) {
            packet.Write(SenderId);
            packet.Write(Type);
            packet.Write((ushort)Payload.Length);
            foreach (byte value in Payload) packet.Write(value);
        }

        public void ReadData(IPacket packet) {
            SenderId = packet.ReadUShort();
            Type = packet.ReadByte();
            ushort length = packet.ReadUShort();
            if (length > MaxPayloadLength) throw new InvalidDataException("HybridCoop packet payload is too large.");

            Payload = new byte[length];
            for (var i = 0; i < length; i++) Payload[i] = packet.ReadByte();
        }
    }

    internal sealed class ReliableMessageData : MessageData {
        public override bool IsReliable => true;
    }
}
