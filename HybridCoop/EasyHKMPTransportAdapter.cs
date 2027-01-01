using System;
using System.Globalization;
using System.Linq;
using EasyHKMP.HybridCoop.Core;
using Hkmp.Api.Client;
using Hkmp.Api.Client.Networking;
using Hkmp.Api.Server;
using Hkmp.Api.Server.Networking;
using Hkmp.Game.Server;
using Hkmp.Networking.Packet;
using Hkmp.Networking.Packet.Data;
using Hkmp.Networking.Server;
using Hkmp.Networking.Steam;
using HkmpGameManager = Hkmp.Game.GameManager;

namespace EasyHKMP.HybridCoop;

internal sealed class EasyHKMPTransportAdapter : HybridTransportSender, IHybridTransport {
    private const string AddonName = "HybridCoop";
    private const string ProtocolVersion = "trial-16";

    private readonly HybridClientAddon _addon;
    private readonly ServerManager _localServer;
    internal bool SharesHkmpEnemies { get; private set; }
    internal event Action<ushort> OnPartnerConnected;

    internal void SetLocalServerShareFieldEnemies(bool share, uint sequence = 0) {
        _localServer?.TryApplyHybridShareFieldEnemies(share, sequence);
    }

    internal static bool IsHybridAddon(string name, string version) => name == AddonName && version == ProtocolVersion;

    internal override bool IsServerConnected => _addon.IsConnected;
    internal override IClientAddonNetworkSender<AddonPacketId> PacketSender => _addon.Sender;
    public bool IsHost { get; private set; }
    public ushort LocalPlayerId { get; private set; }
    public ushort PartnerPlayerId => _partnerId.GetValueOrDefault();
    public string LocalSteamId => SteamP2P.LocalSteamId == 0
        ? null
        : SteamP2P.LocalSteamId.ToString(CultureInfo.InvariantCulture);

    public event Action<byte, ushort, byte[]> OnPacketReceived;
    public event Action<ushort> OnPartnerDisconnected;

    private EasyHKMPTransportAdapter(HkmpGameManager gameManager) : base(gameManager.ClientManager) {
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
        EasyHKMPTransportDispatch.DispatchIncoming(IsConnected, _partnerId, data.SenderId, data.Type, data.Payload, OnPacketReceived);
    }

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

    private sealed class HybridClientAddon(EasyHKMPTransportAdapter adapter) : ClientAddon {
        internal IClientAddonNetworkSender<AddonPacketId> Sender { get; private set; }

        protected override string Name => AddonName;
        protected override string Version => ProtocolVersion;
        public override bool NeedsNetwork => true;
        public bool IsConnected => Sender != null && Id.HasValue && ClientApi.NetClient.IsConnected;

        public override void Initialize(IClientApi api) {
            Sender = api.NetClient.GetNetworkSender<AddonPacketId>(this);
            var receiver = api.NetClient.GetNetworkReceiver<AddonPacketId>(this, CreatePacket);
            receiver.RegisterPacketHandler<SessionData>(AddonPacketId.Session, adapter.SetSession);
            // PacketManager unpacks the collection before dispatching individual messages.
            receiver.RegisterPacketHandler<ReliableMessageData>(AddonPacketId.Reliable, adapter.DispatchIncoming);
            receiver.RegisterPacketHandler<MessageData>(AddonPacketId.Unreliable, adapter.DispatchIncoming);
        }

        public void RequestSession() {
            if (adapter.ClientManager.IsHybridRoom && IsConnected && adapter.ClientManager.Players.Count == 1) {
                Sender.SendSingleData(AddonPacketId.RequestSession, new ReliableEmptyData());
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
            bool hasPair = TryGetPair(senderId, out var sender, out var partner);
            EasyHKMPTransportDispatch.RelayPacket(message.Type, hasPair, () => {
                // Keep server-authoritative HybridShareFieldEnemies synced monotonically with Host's BossSettings (N15).
                if (serverManager.IsHostKey(sender.AuthKey) &&
                    EasyHKMPTransportDispatch.TryExtractHostShareFieldEnemies(message.Type, message.Payload, out bool share, out uint seq)) {
                    serverManager.TryApplyHybridShareFieldEnemies(share, seq);
                }

                message.SenderId = senderId;
                _sender.SendCollectionData(AddonPacketId.Reliable, message, partner.Id);
            });
        }

        private void RelayUnreliable(ushort senderId, MessageData message) {
            bool hasPair = TryGetPair(senderId, out _, out var partner);
            EasyHKMPTransportDispatch.RelayPacket(message.Type, hasPair, () => {
                message.SenderId = senderId;
                _sender.SendSingleData(AddonPacketId.Unreliable, message, partner.Id);
            });
        }
    }
}
