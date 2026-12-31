using System;
using System.Globalization;
using System.IO;
using System.Linq;
using EasyHKMP.HybridCoop.Core;
using Hkmp.Api.Client;
using Hkmp.Api.Client.Networking;
using Hkmp.Api.Server;
using Hkmp.Api.Server.Networking;
using Hkmp.Game.Client;
using Hkmp.Game.Server;
using Hkmp.Networking.Packet;
using Hkmp.Networking.Packet.Data;
using Hkmp.Networking.Server;
using Hkmp.Networking.Steam;
using HkmpGameManager = Hkmp.Game.GameManager;

namespace EasyHKMP.HybridCoop;

internal sealed class EasyHKMPTransportAdapter : IHybridTransport {
    private const string AddonName = "HybridCoop";
    private const string ProtocolVersion = "trial-11";
    private const int MaxPayloadLength = 2048;

    private readonly HybridClientAddon _addon;
    private readonly ServerManager _localServer;
    private ushort? _partnerId;
    internal ClientManager ClientManager { get; }
    internal bool SharesHkmpEnemies { get; private set; }
    internal event Action<ushort> OnPartnerConnected;

    internal void SetLocalServerShareFieldEnemies(bool share) {
        if (_localServer != null) _localServer.HybridShareFieldEnemies = share;
    }

    internal static bool IsHybridAddon(string name, string version) => name == AddonName && version == ProtocolVersion;

    public bool IsConnected => ClientManager.IsHybridRoom && _addon.IsConnected && _partnerId.HasValue &&
        ClientManager.Players.Count == 1 && ClientManager.GetPlayer(_partnerId.Value) != null;
    internal bool IsServerConnected => _addon.IsConnected;
    public bool IsHost { get; private set; }
    public ushort LocalPlayerId { get; private set; }
    public ushort PartnerPlayerId => _partnerId.GetValueOrDefault();
    public string LocalSteamId => SteamP2P.LocalSteamId == 0
        ? null
        : SteamP2P.LocalSteamId.ToString(CultureInfo.InvariantCulture);

    public event Action<byte, ushort, byte[]> OnPacketReceived;
    public event Action<ushort> OnPartnerDisconnected;

    private EasyHKMPTransportAdapter(HkmpGameManager gameManager) {
        ClientManager = gameManager.ClientManager;
        _localServer = gameManager.ServerManager;
        _addon = new HybridClientAddon(this);
        gameManager.NetClient.ConnectEvent += info => {
            LocalPlayerId = info.PlayerId;
            SharesHkmpEnemies = info.FullSynchronisation;
            _addon.RequestSession();
        };
        ClientManager.PlayerConnectEvent += _ => RefreshSession();
        ClientManager.PlayerDisconnectEvent += _ => RefreshSession();
        ClientManager.DisconnectEvent += () => {
            ClearSession();
            LocalPlayerId = 0;
            SharesHkmpEnemies = false;
        };
    }

    internal static void Install(HkmpGameManager gameManager) {
        var adapter = new EasyHKMPTransportAdapter(gameManager);
        ClientAddon.RegisterAddon(adapter._addon);
        ServerAddon.RegisterAddon(new HybridServerAddon(gameManager.ServerManager));
        HybridCoopManager.Bootstrap(adapter);
    }

    public void SendReliable(byte packetTypeId, byte[] payload) => _addon.Send(packetTypeId, payload, true);
    public void SendUnreliable(byte packetTypeId, byte[] payload) => _addon.Send(packetTypeId, payload, false);

    private void RefreshSession() {
        if (!IsConnected) ClearSession();
        _addon.RequestSession();
    }

    private void SetSession(SessionData session) {
        if (!ClientManager.IsHybridRoom || !_addon.IsConnected || session.PartnerId == LocalPlayerId || ClientManager.Players.Count != 1 ||
            ClientManager.GetPlayer(session.PartnerId) == null) {
            return;
        }

        if (_partnerId == session.PartnerId) return;

        ClearSession();
        _partnerId = session.PartnerId;
        IsHost = session.IsHost;
        OnPartnerConnected?.Invoke(session.PartnerId);
    }

    private void ClearSession() {
        var previousPartner = _partnerId;
        _partnerId = null;
        if (previousPartner.HasValue) OnPartnerDisconnected?.Invoke(previousPartner.Value);
        IsHost = false;
    }

    private void DispatchIncoming(MessageData data) {
        if (IsConnected && data.SenderId == _partnerId && HybridTransportRelay.ShouldAcceptPacketType(data.Type)) {
            OnPacketReceived?.Invoke(data.Type, data.SenderId, data.Payload);
        }
    }

    private enum AddonPacketId : byte { RequestSession, Session, Reliable, Unreliable }

    private static IPacketData CreatePacket(AddonPacketId id) => id switch {
        AddonPacketId.RequestSession => new ReliableEmptyData(),
        AddonPacketId.Session => new SessionData(),
        AddonPacketId.Reliable => new PacketDataCollection<ReliableMessageData>(),
        AddonPacketId.Unreliable => new MessageData(),
        _ => throw new ArgumentOutOfRangeException(nameof(id))
    };

    private sealed class SessionData : IPacketData {
        public ushort PartnerId { get; set; }
        public bool IsHost { get; set; }
        public bool IsReliable => true;
        public bool DropReliableDataIfNewerExists => true;

        public void WriteData(IPacket packet) {
            packet.Write(PartnerId);
            packet.Write(IsHost);
        }

        public void ReadData(IPacket packet) {
            PartnerId = packet.ReadUShort();
            IsHost = packet.ReadBool();
        }
    }

    private class MessageData : IPacketData {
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

    private sealed class ReliableMessageData : MessageData {
        public override bool IsReliable => true;
    }

    private sealed class HybridClientAddon(EasyHKMPTransportAdapter adapter) : ClientAddon {
        private IClientAddonNetworkSender<AddonPacketId> _sender;

        protected override string Name => AddonName;
        protected override string Version => ProtocolVersion;
        public override bool NeedsNetwork => true;
        public bool IsConnected => _sender != null && Id.HasValue && ClientApi.NetClient.IsConnected;

        public override void Initialize(IClientApi api) {
            _sender = api.NetClient.GetNetworkSender<AddonPacketId>(this);
            var receiver = api.NetClient.GetNetworkReceiver<AddonPacketId>(this, CreatePacket);
            receiver.RegisterPacketHandler<SessionData>(AddonPacketId.Session, adapter.SetSession);
            // PacketManager unpacks the collection before dispatching individual messages.
            receiver.RegisterPacketHandler<ReliableMessageData>(AddonPacketId.Reliable, adapter.DispatchIncoming);
            receiver.RegisterPacketHandler<MessageData>(AddonPacketId.Unreliable, adapter.DispatchIncoming);
        }

        public void RequestSession() {
            if (adapter.ClientManager.IsHybridRoom && IsConnected && adapter.ClientManager.Players.Count == 1) {
                _sender.SendSingleData(AddonPacketId.RequestSession, new ReliableEmptyData());
            }
        }

        public void Send(byte type, byte[] payload, bool reliable) {
            if (!adapter.IsConnected || !HybridTransportRelay.ShouldAcceptPacketType(type)) return;
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            if (payload.Length > MaxPayloadLength) throw new ArgumentOutOfRangeException(nameof(payload));

            if (reliable) {
                _sender.SendCollectionData(AddonPacketId.Reliable, new ReliableMessageData { Type = type, Payload = payload });
            } else {
                _sender.SendSingleData(AddonPacketId.Unreliable, new MessageData { Type = type, Payload = payload });
            }
        }
    }

    private sealed class HybridServerAddon(ServerManager serverManager) : ServerAddon {
        private NetServer _netServer;
        private IServerAddonNetworkSender<AddonPacketId> _sender;

        protected override string Name => AddonName;
        protected override string Version => ProtocolVersion;
        public override bool NeedsNetwork => true;

        public override void Initialize(IServerApi api) {
            _netServer = (NetServer)api.NetServer;
            _sender = _netServer.GetNetworkSender<AddonPacketId>(this);
            var receiver = _netServer.GetNetworkReceiver<AddonPacketId>(this, CreatePacket);
            receiver.RegisterPacketHandler(AddonPacketId.RequestSession, ReplyToSessionRequest);
            receiver.RegisterPacketHandler<ReliableMessageData>(AddonPacketId.Reliable, RelayReliable);
            receiver.RegisterPacketHandler<MessageData>(AddonPacketId.Unreliable, RelayUnreliable);
        }

        private bool TryGetPair(ushort senderId, out IServerPlayer sender, out IServerPlayer partner) {
            sender = null;
            partner = null;
            if (!serverManager.IsHybridRoom || !_netServer.IsStarted || serverManager.Players.Count != 2 ||
                !serverManager.TryGetPlayer(senderId, out sender)) return false;

            partner = serverManager.Players.FirstOrDefault(player => player.Id != senderId);
            return partner != null && (serverManager.IsHostKey(sender.AuthKey) || serverManager.IsHostKey(partner.AuthKey)) &&
                SupportsAddon(senderId) && SupportsAddon(partner.Id);
        }

        private bool SupportsAddon(ushort playerId) => Id.HasValue &&
            _netServer.GetUpdateManagerForClient(playerId)?.AddonIds?.Contains(Id.Value) == true;

        private void ReplyToSessionRequest(ushort senderId) {
            if (!TryGetPair(senderId, out var sender, out var partner)) return;

            _sender.SendSingleData(AddonPacketId.Session,
                new SessionData { PartnerId = partner.Id, IsHost = serverManager.IsHostKey(sender.AuthKey) }, sender.Id);
            _sender.SendSingleData(AddonPacketId.Session,
                new SessionData { PartnerId = sender.Id, IsHost = serverManager.IsHostKey(partner.AuthKey) }, partner.Id);
        }

        private void RelayReliable(ushort senderId, ReliableMessageData message) {
            if (!HybridTransportRelay.ShouldAcceptPacketType(message.Type) || !TryGetPair(senderId, out var sender, out var partner)) return;

            // Keep server-authoritative HybridShareFieldEnemies synced with Host's BossSettings broadcasts
            // (also works when hosting via standalone HKMPServer).
            if (message.Type == (byte)HybridPacketId.BossSettings &&
                serverManager.IsHostKey(sender.AuthKey) &&
                message.Payload != null && message.Payload.Length >= 11 &&
                !(message.Payload[0] == 0xFF && message.Payload[1] == 0xFE)) {
                serverManager.HybridShareFieldEnemies = message.Payload[10] != 0;
            }

            message.SenderId = senderId;
            _sender.SendCollectionData(AddonPacketId.Reliable, message, partner.Id);
        }

        private void RelayUnreliable(ushort senderId, MessageData message) {
            if (!HybridTransportRelay.ShouldAcceptPacketType(message.Type) || !TryGetPair(senderId, out _, out var partner)) return;

            message.SenderId = senderId;
            _sender.SendSingleData(AddonPacketId.Unreliable, message, partner.Id);
        }
    }
}
