using System;

namespace EasyHKMP.HybridCoop.Core;

internal sealed class HybridReadyLobby : IDisposable {
    private const byte Ready = 1;
    private const byte StartGame = 2;
    private const byte ReadyForTrial = 3;
    private const byte StartForTrial = 4;
    private static readonly byte[] ReadyMessage = [Ready];
    private static readonly byte[] StartMessage = [StartGame];
    private static readonly byte[] TrialReadyMessage = [ReadyForTrial];
    private static readonly byte[] TrialStartMessage = [StartForTrial];

    private readonly IHybridTransport _transport;
    private readonly HybridPacketRouter _router;
    private bool _partnerWasPresent;
    private Action _enterGame;
    private bool _hostInGame;
    private float _nextReadySend;

    internal bool IsOpen { get; private set; }
    internal bool IsHosting { get; private set; }
    internal bool AutoStartWhenPartnerReady { get; set; }
    internal bool LocalReady => _enterGame != null;
    internal bool PartnerPresent => _transport.IsConnected;
    internal bool PartnerReady { get; private set; }
    internal bool LocalWantsTrial { get; private set; }
    internal bool PartnerWantsTrial { get; private set; }
    internal bool CanStart => IsOpen && IsHosting && PartnerPresent && LocalReady && PartnerReady;

    internal event Action Changed;

    internal HybridReadyLobby(IHybridTransport transport, HybridPacketRouter router) {
        _transport = transport;
        _router = router;
        router.RegisterHandler(HybridPacketId.Lobby, Receive);
        transport.OnPartnerDisconnected += OnPartnerDisconnected;
    }

    internal void Open(bool hosting, bool wantsTrial = false) {
        Reset();
        IsOpen = true;
        IsHosting = hosting;
        LocalWantsTrial = wantsTrial;
        Changed?.Invoke();
    }

    internal void SetReady(Action enterGame) {
        if (!IsOpen || LocalReady) return;
        _enterGame = enterGame;
        _nextReadySend = 0f;
        Changed?.Invoke();
    }

    internal void TryStartGame() {
        if (!CanStart || !_transport.IsHost) return;
        _router.SendReliable(HybridPacketId.Lobby, LocalWantsTrial ? TrialStartMessage : StartMessage);
        _hostInGame = true;
        EnterGame();
    }

    internal void Reset() {
        IsOpen = false;
        IsHosting = false;
        AutoStartWhenPartnerReady = false;
        PartnerReady = false;
        LocalWantsTrial = false;
        PartnerWantsTrial = false;
        _hostInGame = false;
        _enterGame = null;
        _partnerWasPresent = false;
        Changed?.Invoke();
    }

    internal void Tick(float time) {
        if (!IsOpen) return;
        bool present = PartnerPresent;
        if (present != _partnerWasPresent) {
            _partnerWasPresent = present;
            _nextReadySend = 0f;
            if (!present) PartnerReady = PartnerWantsTrial = false;
            Changed?.Invoke();
        }
        if (!LocalReady || !present || time < _nextReadySend) return;
        _nextReadySend = time + 1f;
        _router.SendReliable(HybridPacketId.Lobby, LocalWantsTrial ? TrialReadyMessage : ReadyMessage);
    }

    private void Receive(ushort sender, byte[] payload) {
        if (payload.Length != 1 || !PartnerPresent || sender != _transport.PartnerPlayerId) return;
        if (payload[0] == Ready || payload[0] == ReadyForTrial) {
            if (_hostInGame && _transport.IsHost) {
                // Repeated Ready before the original Start arrives must carry the same launch choice.
                _router.SendReliable(HybridPacketId.Lobby, LocalWantsTrial ? TrialStartMessage : StartMessage);
            } else if (IsOpen && !PartnerReady) {
                PartnerReady = true;
                PartnerWantsTrial = payload[0] == ReadyForTrial;
                Changed?.Invoke();
                if (AutoStartWhenPartnerReady && CanStart) {
                    TryStartGame();
                }
            }
        } else if ((payload[0] == StartGame || payload[0] == StartForTrial) &&
                   IsOpen && !IsHosting && !_transport.IsHost && LocalReady) {
            // Start can overtake Ready or be the only message sent by a solo signpost host.
            PartnerWantsTrial = payload[0] == StartForTrial;
            EnterGame();
        }
    }

    private void EnterGame() {
        var enter = _enterGame;
        _enterGame = null;
        IsOpen = false;
        Changed?.Invoke();
        enter?.Invoke();
    }

    private void OnPartnerDisconnected(ushort _) {
        PartnerReady = false;
        PartnerWantsTrial = false;
        if (_hostInGame) LocalWantsTrial = false;
        Changed?.Invoke();
    }

    public void Dispose() {
        _transport.OnPartnerDisconnected -= OnPartnerDisconnected;
    }
}
