namespace EasyHKMP.HybridCoop.TrialOfRivals;

// One live offer per partner. Lobby intent is usable only on initial entry, never on a later manual invite.
internal sealed class TrialEntry {
    private const float Timeout = 15f;
    // The lobby starts both games before their saves load, and a new profile plays the whole opening first.
    private const float LoadTimeout = 300f;
    private float _launchUntil;
    private float _hostDueUntil;
    private bool _launchLoading;
    private bool _inviteLoading;
    private bool _waitForHost;
    private bool _fromLobby;
    private bool _inputArmed;
    private bool _seatHintGiven;

    internal uint InviteId { get; private set; }
    internal bool Incoming { get; private set; }
    internal bool AwaitingConfirmation { get; private set; }
    internal bool Outgoing => InviteId != 0 && !Incoming && !AwaitingConfirmation;
    internal float ExpiresAt { get; private set; }

    internal bool Pending(float now) => now < _launchUntil || (InviteId != 0 && now < ExpiresAt);
    internal bool ShouldOffer(float now) => InviteId == 0 && now < _launchUntil && !_waitForHost;
    internal bool ShouldAutoAccept(float now) =>
        Incoming && _fromLobby && _waitForHost && now < _launchUntil && now < ExpiresAt;
    internal bool WaitingForHost => _waitForHost;
    // Nothing else may take hold of this player while a duel that was picked in the lobby can still start.
    internal bool EnteringFromLobby(float now) =>
        now < _launchUntil || now < _hostDueUntil || (InviteId != 0 && _fromLobby && now < ExpiresAt);
    // The sender of a lobby offer cannot know when this player finished loading, so they must be told that it ended.
    internal bool OwesDecline => Incoming && _fromLobby;
    internal bool AnswersInvite(bool fromLobby, float now) => !fromLobby && Incoming && now < ExpiresAt;

    internal void BeginLobbyLaunch(bool host, bool partnerWantsTrial, float now) {
        // If only the guest chose Trial, they ask the ordinary host for consent in game.
        // An early host offer may already be buffered when the reliable Start arrives.
        _waitForHost = !host && partnerWantsTrial;
        _launchUntil = now + LoadTimeout;
        // The host has the same loading limit, so this is also the last moment their offer can still come.
        _hostDueUntil = _waitForHost && InviteId == 0 ? _launchUntil : 0f;
        _launchLoading = true;
        _seatHintGiven = false;
    }

    // Called while the local player can act. The entry time starts the first time this happens, never again.
    internal void Arrive(float now) {
        if (_launchLoading) {
            _launchLoading = false;
            _launchUntil = System.Math.Min(_launchUntil, now + Timeout);
        }
        if (_inviteLoading) {
            _inviteLoading = false;
            ExpiresAt = System.Math.Min(ExpiresAt, now + Timeout);
        }
    }

    // True once per lobby start for a player who is ready except for sitting on a bench.
    internal bool TakeSeatHint(bool seated) {
        if (!seated || _seatHintGiven || !_launchLoading || InviteId != 0) return false;
        return _seatHintGiven = true;
    }

    internal bool ExpireLaunch(float now) {
        if (_launchUntil == 0f || now < _launchUntil) return false;
        _launchUntil = 0f;
        // The host can still be in the opening. Their offer then needs a fresh yes.
        _waitForHost = _launchLoading = false;
        return InviteId == 0; // A visible invite can still be accepted manually until its own deadline.
    }

    internal void Open(uint id, bool incoming, bool fromLobby, float now) {
        InviteId = id;
        Incoming = incoming;
        AwaitingConfirmation = false;
        ExpiresAt = now + (fromLobby ? LoadTimeout : Timeout);
        _inputArmed = false;
        _fromLobby = fromLobby;
        _inviteLoading = incoming && fromLobby;
        _hostDueUntil = 0f;
        if (!incoming || !fromLobby) {
            _launchUntil = 0f;
            _launchLoading = false;
        }
    }

    internal bool TakeOutgoing(uint id, float now) {
        if (!Outgoing || id != InviteId || now >= ExpiresAt) return false;
        Clear(); // Consume even if the requester's scene transition subsequently fails.
        return true;
    }

    // The receiver's 15 seconds start later than the sender's. Acceptance is
    // only a request until the original sender confirms this exact invitation.
    internal bool BeginAcceptance(float now) {
        if (!Incoming || now >= ExpiresAt) return false;
        Incoming = false;
        AwaitingConfirmation = true;
        ExpiresAt = now + Timeout;
        _launchUntil = _hostDueUntil = 0f;
        _launchLoading = _inviteLoading = false;
        return true;
    }

    internal bool TakeConfirmation(uint id, float now) {
        if (!AwaitingConfirmation || !MatchesSession(id, InviteId) || now >= ExpiresAt) return false;
        Clear();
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
        Incoming = AwaitingConfirmation = false;
        _launchUntil = _hostDueUntil = ExpiresAt = 0f;
        _waitForHost = _fromLobby = _inputArmed = _launchLoading = _inviteLoading = _seatHintGiven = false;
    }

    internal static bool MatchesSession(uint inviteId, uint sessionId) =>
        inviteId != 0 && inviteId == sessionId;

    // Only an arrival for our current round of invitations can release the
    // initial arena wait. A truncated message cannot stand in for a partner.
    internal bool CanBufferArrival(uint sessionId, uint activeSessionId, bool entering) =>
        (entering && MatchesSession(sessionId, activeSessionId)) ||
        ((Outgoing || AwaitingConfirmation) && MatchesSession(sessionId, InviteId));

    internal static System.Collections.IEnumerator GuardReturn(
        System.Collections.IEnumerator steps, System.Action release) {
        try {
            while (steps.MoveNext()) yield return steps.Current;
        } finally {
            release();
        }
    }
}

// The slot number can be reused for a different PlayerData after a profile switch.
internal enum TrialRestoreTarget { Wait, Same, Replaced }

internal static class TrialProfileIdentity {
    internal static TrialRestoreTarget Check(object captured, int savedSlot, object current, int currentSlot) {
        if (current == null || currentSlot <= 0) return TrialRestoreTarget.Wait;
        return ReferenceEquals(captured, current) && savedSlot == currentSlot
            ? TrialRestoreTarget.Same : TrialRestoreTarget.Replaced;
    }
}

internal sealed class TrialUnlockState {
    private bool _persisted;
    internal bool Unlocked { get; private set; }

    internal TrialUnlockState(bool persisted) {
        Unlocked = _persisted = persisted;
    }

    internal void Visit(System.Action writeFlag) {
        Unlocked = true;
        if (_persisted) return;
        writeFlag();
        _persisted = true;
    }
}
