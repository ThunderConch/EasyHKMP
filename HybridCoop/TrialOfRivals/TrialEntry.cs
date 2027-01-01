namespace EasyHKMP.HybridCoop.TrialOfRivals;

// One live offer per partner. Lobby intent is usable only on initial entry, never on a later manual invite.
internal sealed class TrialEntry {
    private const float Timeout = 15f;
    private float _launchUntil;
    private bool _waitForHost;
    private bool _fromLobby;
    private bool _inputArmed;

    internal uint InviteId { get; private set; }
    internal bool Incoming { get; private set; }
    internal bool Outgoing => InviteId != 0 && !Incoming;
    internal float ExpiresAt { get; private set; }

    internal bool Pending(float now) => now < _launchUntil || (InviteId != 0 && now < ExpiresAt);
    internal bool ShouldOffer(float now) => InviteId == 0 && now < _launchUntil && !_waitForHost;
    internal bool ShouldAutoAccept(float now) =>
        Incoming && _fromLobby && _waitForHost && now < _launchUntil && now < ExpiresAt;

    internal void BeginLobbyLaunch(bool host, bool partnerWantsTrial, float now) {
        // If only the guest chose Trial, they ask the ordinary host for consent in game.
        // An early host offer may already be buffered when the reliable Start arrives.
        _waitForHost = !host && partnerWantsTrial;
        _launchUntil = now + Timeout;
    }

    internal bool ExpireLaunch(float now) {
        if (_launchUntil == 0f || now < _launchUntil) return false;
        _launchUntil = 0f;
        _waitForHost = false;
        return InviteId == 0; // A visible invite can still be accepted manually until its own deadline.
    }

    internal void Open(uint id, bool incoming, bool fromLobby, float now) {
        InviteId = id;
        Incoming = incoming;
        ExpiresAt = now + Timeout;
        _inputArmed = false;
        _fromLobby = fromLobby;
        if (!incoming || !fromLobby) _launchUntil = 0f;
    }

    internal bool TakeOutgoing(uint id, float now) {
        if (!Outgoing || id != InviteId || now >= ExpiresAt) return false;
        Clear(); // Consume even if the requester's scene transition subsequently fails.
        return true;
    }

    internal bool CheckInput(bool promptVisible, bool blocked, bool held, bool pressed) {
        if (!Incoming || blocked || !promptVisible) {
            _inputArmed = false;
            return false;
        }
        // A direction held for a summon must first be released after the invite is on screen.
        if (!held && !pressed) _inputArmed = true;
        return _inputArmed && pressed;
    }

    internal void Clear() {
        InviteId = 0;
        Incoming = false;
        _launchUntil = ExpiresAt = 0f;
        _waitForHost = _fromLobby = _inputArmed = false;
    }

    internal static bool MatchesSession(uint inviteId, uint sessionId) =>
        inviteId != 0 && inviteId == sessionId;
}
