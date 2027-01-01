using EasyHKMP.HybridCoop;
using EasyHKMP.HybridCoop.Core;
using Hkmp.Api.Client.Networking;
using Hkmp.Game.Client;
using Hkmp.Networking.Packet;

// IPacket mentions the game vectors. Sending to a recording queue never serializes them.
namespace Hkmp.Math {
    public sealed class Vector2 { }
    public sealed class Vector3 { }
}

namespace Hkmp.Game.Client {
    internal sealed class ClientManager {
        public bool IsHybridRoom = true;
        public Dictionary<ushort, object> Players { get; } = new();
        public object GetPlayer(ushort id) => Players.GetValueOrDefault(id);
    }
}

internal sealed class TransportHarness : HybridTransportSender, IClientAddonNetworkSender<HybridTransportSender.AddonPacketId> {
    private readonly List<(bool Collection, AddonPacketId Id, IPacketData Data)> _sent = new();
    private bool _connected = true;
    internal override bool IsServerConnected => _connected;
    internal override IClientAddonNetworkSender<AddonPacketId> PacketSender => this;

    private TransportHarness() : base(new ClientManager()) {
        _partnerId = 0;
        ClientManager.Players.Add(0, new object());
    }

    public void SendSingleData(AddonPacketId id, IPacketData data) => _sent.Add((false, id, data));
    public void SendCollectionData<T>(AddonPacketId id, T data) where T : IPacketData, new() =>
        _sent.Add((true, id, data));

    public static void Verify(Action<bool, string> check) {
        var adapter = new TransportHarness();
        var sent = adapter._sent;
        foreach (HybridPacketId pid in Enum.GetValues<HybridPacketId>()) {
            byte raw = (byte)pid;
            sent.Clear();
            adapter.SendReliable(raw, new byte[] { 1, raw, 0 });
            check(sent.Count == 1 && sent[0].Collection && sent[0].Id == AddonPacketId.Reliable &&
                  sent[0].Data is ReliableMessageData r && r.IsReliable && r.Type == raw &&
                  r.Payload.SequenceEqual(new byte[] { 1, raw, 0 }),
                $"D20: SendReliable({pid}) puts the exact type and payload only in the reliable collection");

            sent.Clear();
            adapter.SendUnreliable(raw, new byte[] { raw, 2 });
            check(sent.Count == 1 && !sent[0].Collection && sent[0].Id == AddonPacketId.Unreliable &&
                  sent[0].Data is MessageData u && !u.IsReliable && u.Type == raw &&
                  u.Payload.SequenceEqual(new byte[] { raw, 2 }),
                $"D20: SendUnreliable({pid}) puts the exact type and payload only in the unreliable slot");
        }

        const byte valid = (byte)HybridPacketId.ReviveState;
        void Reject(string reason, byte type = valid) {
            sent.Clear();
            adapter.SendReliable(type, Array.Empty<byte>());
            adapter.SendUnreliable(type, Array.Empty<byte>());
            check(sent.Count == 0, $"D20: neither queue receives data for {reason}");
        }
        foreach (byte id in new byte[] { 199, 208, 209 }) {
            if (!Enum.IsDefined((HybridPacketId)id)) Reject($"unallocated ID {id}", id);
        }
        adapter._connected = false;
        Reject("a disconnected client");
        adapter._connected = true;
        adapter.ClientManager.IsHybridRoom = false;
        Reject("a non-hybrid room");
        adapter.ClientManager.IsHybridRoom = true;
        adapter._partnerId = null;
        Reject("an unset partner even with player zero present");
        adapter._partnerId = 1;
        Reject("an unknown partner");
        adapter._partnerId = 0;
        adapter.ClientManager.Players.Add(1, new object());
        Reject("more than one other player");
        adapter.ClientManager.Players.Remove(1);

        adapter.SendReliable(valid, new byte[2048]);
        check(sent.Count == 1 && sent[0].Data is MessageData data && data.Payload.Length == 2048,
            "D20: a reconnected partner with ID zero accepts exactly 2048 bytes");
        sent.Clear();
        bool oversized = false, missing = false;
        try { adapter.SendReliable(valid, new byte[2049]); }
        catch (ArgumentOutOfRangeException) { oversized = true; }
        try { adapter.SendUnreliable(valid, null); }
        catch (ArgumentNullException) { missing = true; }
        check(oversized && missing && sent.Count == 0, "D20: invalid payloads fail before either queue is touched");
    }
}
