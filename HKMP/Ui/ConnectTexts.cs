// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using Hkmp.Networking.Client;

namespace Hkmp.Ui;

/// <summary>
/// The ways to join a game.
/// </summary>
internal enum JoinKind {
    /// <summary>
    /// Our own game, that we are hosting.
    /// </summary>
    OwnGame,
    /// <summary>
    /// Over Steam: through the friend list, an invite or a code.
    /// </summary>
    Steam,
    /// <summary>
    /// Without Steam, with a code that has the IP address of the host in it.
    /// </summary>
    Code,
    /// <summary>
    /// With an IP address that the player entered.
    /// </summary>
    Address
}

/// <summary>
/// The messages about joining games.
/// </summary>
internal static class ConnectTexts {
    public static string SteamUnavailable =>
        CoopText.Pick("Steam is not available.\nStart the game through Steam, or use an IP address.",
            "Steam을 사용할 수 없습니다.\nSteam에서 게임을 시작하거나 IP 주소로 연결하세요.");

    public static string SteamOffline =>
        CoopText.Pick("Steam is offline on this PC.\nGo online in Steam, then try again.",
            "Steam이 오프라인입니다.\n온라인으로 전환한 다음 다시 시도하세요.");

    /// <summary>
    /// Only for when Steam itself says so, also for the host.
    /// </summary>
    public static string SteamRefused =>
        CoopText.Pick("Steam refused: this account has no licence for the game.\nIf you own it, restart Steam and start the game there.",
            "Steam에서 게임 소유권을 확인할 수 없습니다.\nSteam을 재시작하고 라이브러리에서 게임을 실행하세요.");

    /// <summary>
    /// For the host if nobody can join, because the join code needs Steam too. Going online may restart Steam, and the game may
    /// not notice that.
    /// </summary>
    public static string HostSteamOffline =>
        CoopText.Pick("Steam is offline on this PC, so friends can't join.\nGo online in Steam. If they still can't join, restart the game.",
            "Steam이 오프라인이라 친구가 참가할 수 없습니다.\n온라인으로 전환한 후 다시 시도하세요.");

    /// <summary>
    /// For the host if friends can't find the game through Steam, but the join code works.
    /// </summary>
    public static string InvitesFailed =>
        CoopText.Pick("Steam invites and the friend list don't work right now.\nFriends can still join: pause the game and copy your code.",
            "Steam 초대와 친구 목록을 사용할 수 없습니다.\n참가 코드를 복사해 친구에게 전달하세요.");

    public static string NoFriends =>
        CoopText.Pick("No open game of a friend found. This list updates by itself.\nFriend not here? Ask for an invite or the join code.",
            "친구가 연 방이 없습니다. 목록은 자동으로 갱신됩니다.\n친구에게 초대나 참가 코드를 요청하세요.");

    public static string LeaveFirst =>
        CoopText.Pick("Leave this game first, then accept the invite again.",
            "현재 방을 나간 뒤 다시 초대를 수락하세요.");

    public static string FindingGame =>
        CoopText.Pick("Finding your friend's game...",
            "친구의 방을 찾는 중…");

    /// <summary>
    /// The response of Steam for a lobby that does not exist (anymore).
    /// </summary>
    private const uint LobbyDoesNotExist = 2;

    /// <summary>
    /// Get the text while we are connecting.
    /// </summary>
    /// <param name="kind">How the player joins.</param>
    /// <param name="seconds">For how many seconds we have been connecting.</param>
    public static string GetConnecting(JoinKind kind, int seconds) {
        if (CoopText.Korean) {
            string elapsed = seconds > 0 ? $"연결 중… {seconds}초" : "연결 중…";
            return kind == JoinKind.Steam ? elapsed + "\n최대 1분 정도 걸릴 수 있습니다." : elapsed;
        }
        var text = seconds switch {
            <= 0 => "Connecting...",
            1 => "Connecting... 1 second.",
            _ => $"Connecting... {seconds} seconds."
        };

        // The others are much faster
        return kind == JoinKind.Steam ? $"{text}\nThis can take up to a minute." : text;
    }

    /// <summary>
    /// Get the text for when connecting failed.
    /// </summary>
    /// <param name="reason">Why it failed.</param>
    /// <param name="kind">How the player tried to join.</param>
    /// <param name="isSteamOnline">Whether Steam has a connection to its servers.</param>
    /// <param name="hostMessage">The message of the host, if there is one.</param>
    public static string GetFailed(
        ConnectionFailedReason reason,
        JoinKind kind,
        bool isSteamOnline,
        string hostMessage
    ) => reason switch {
        ConnectionFailedReason.InvalidAddons =>
            CoopText.Pick("You and the host have different HKMP add-ons.\nInstall the same ones. The chat lists what differs.", "호스트와 HKMP 추가 모드가 다릅니다.\n채팅에서 차이를 확인하고 같은 모드를 설치하세요."),
        ConnectionFailedReason.Other when !string.IsNullOrEmpty(hostMessage) => hostMessage,
        ConnectionFailedReason.SteamRefused => SteamRefused,
        ConnectionFailedReason.SteamUnreachable when !isSteamOnline => SteamOffline,
        ConnectionFailedReason.SteamUnreachable =>
            CoopText.Pick("Steam could not reach your friend. Are they still hosting?\nIf so, they pick \"People without Steam too\" and send a code.", "Steam에서 친구에게 연결하지 못했습니다.\n친구에게 방을 다시 열고 코드를 보내 달라고 요청하세요."),
        ConnectionFailedReason.HostSilent =>
            CoopText.Pick("Your friend's PC was reached, but no game answered there.\nAsk them to host again. Do you both have the newest version?", "친구의 PC에 연결됐지만 게임이 응답하지 않습니다.\n두 사람 모두 같은 버전인지 확인하세요."),
        ConnectionFailedReason.TimedOut when kind == JoinKind.Code =>
            CoopText.Pick("No answer from the host. Check that they are still hosting,\nand that they allowed the game in the Windows firewall.", "호스트가 응답하지 않습니다. 방이 열려 있는지, 방화벽이 게임을 허용하는지 확인하세요."),
        ConnectionFailedReason.TimedOut when kind == JoinKind.Address =>
            CoopText.Pick("No answer from that address.\nCheck the IP and port, and that the host's router allows it.", "응답이 없습니다. IP 주소와 포트, 공유기 설정을 확인하세요."),
        _ when kind == JoinKind.OwnGame => CoopText.Pick("Could not start hosting. Restart the game and try again.", "방을 만들 수 없습니다. 게임을 재시작하세요."),
        _ when kind == JoinKind.Address => CoopText.Pick("Could not connect. Check your internet connection and the address.", "인터넷 연결과 주소를 확인하세요."),
        _ => CoopText.Pick("Could not connect.\nCheck your internet connection and try again.", "인터넷 연결을 확인한 후 다시 시도하세요.")
    };

    /// <summary>
    /// Get the text for when Steam could not open the game of a friend.
    /// </summary>
    /// <param name="response">The response of Steam, or null if there was none.</param>
    /// <param name="isSteamOnline">Whether Steam has a connection to its servers.</param>
    public static string GetLobbyFailed(uint? response, bool isSteamOnline) => response switch {
        LobbyDoesNotExist => CoopText.Pick("That game is no longer open. Ask your friend to host again.", "방이 닫혔습니다. 친구에게 다시 열어 달라고 요청하세요."),
        _ when !isSteamOnline => SteamOffline,
        null => CoopText.Pick("Steam did not answer. Try again, or ask for the join code.", "Steam이 응답하지 않습니다. 다시 시도하거나 참가 코드를 요청하세요."),
        _ => CoopText.Pick($"Steam could not open that game ({response}).\nAsk your friend for the join code.", $"Steam에서 방을 열 수 없습니다 ({response}). 참가 코드를 요청하세요.")
    };

    /// <summary>
    /// Get the text for the host for when friends can't find the game through Steam.
    /// </summary>
    /// <param name="isRefused">Whether Steam refused our account.</param>
    /// <param name="isSteamOnline">Whether Steam is running and has a connection to its servers.</param>
    /// <param name="codeNeedsSteam">Whether the join code only works over Steam.</param>
    public static string GetHostFailed(bool isRefused, bool isSteamOnline, bool codeNeedsSteam) =>
        isRefused ? SteamRefused :
        codeNeedsSteam && !isSteamOnline ? HostSteamOffline :
        InvitesFailed;
}
