// Modified 2026-12 in Easy HKMP (menu for joining and hosting over Steam). See FORK_CHANGES.md.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Hkmp.Game.Server;
using Hkmp.Game.Settings;
using Hkmp.Networking;
using Hkmp.Networking.Client;
using Hkmp.Networking.Steam;
using Hkmp.Ui.Component;
using Hkmp.Ui.Resources;
using Hkmp.Util;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Ui;

/// <summary>
/// The multiplayer menu: a home page with the player's name, and pages for hosting a game, joining a Steam friend,
/// joining with a code and connecting directly with an IP address.
/// </summary>
internal class ConnectInterface {
    private const float Width = 600f;
    private const float InnerWidth = Width - PanelStyle.Padding * 2f;
    private const float Spacing = PanelStyle.Spacing;
    private const float CenterX = 1920f / 2f;
    private const float Left = CenterX - InnerWidth / 2f;
    private const float Right = CenterX + InnerWidth / 2f;

    /// <summary>
    /// The top of the panel, below the title of the menu.
    /// </summary>
    private const float TopY = 1080f - 275f;

    /// <summary>
    /// The vertical position of the line below the heading of a page.
    /// </summary>
    private const float HeaderBottomY = TopY - PanelStyle.HeaderHeight;

    /// <summary>
    /// The space above and below lines.
    /// </summary>
    private const float LineSpacing = 16f;

    /// <summary>
    /// The height of a line of small text.
    /// </summary>
    private const float TextHeight = 26f;

    /// <summary>
    /// The height of the buttons that start or join a game.
    /// </summary>
    private const float StartButtonHeight = 50f;

    /// <summary>
    /// The width of the fields on the right of a name or setting.
    /// </summary>
    private const float FieldWidth = 340f;

    /// <summary>
    /// The maximum number of hosting friends to show.
    /// </summary>
    private const int MaxFriends = 5;

    /// <summary>
    /// The time in seconds between refreshes of the friend list.
    /// </summary>
    private const float FriendRefreshTime = 2f;

    /// <summary>
    /// The time in seconds before joining is possible after a failed attempt. The server ignores players for a moment
    /// after rejecting them, so trying again sooner would only time out.
    /// </summary>
    private const float RetryTime = 3f;

    /// <summary>
    /// The time in seconds it takes for the feedback text to disappear.
    /// </summary>
    private const float FeedbackTextHideTime = 15f;

    /// <summary>
    /// The colour of error messages. Pure red is hard to read on the dark menu.
    /// </summary>
    private static readonly Color ErrorColor = PanelStyle.NegativeColor;

    private static readonly Color StartFrameColor = new(1f, 1f, 1f, 0.45f);

    /// <summary>
    /// The time in seconds between looking whether the router answered.
    /// </summary>
    private const float RouterCheckTime = 0.1f;

    /// <summary>
    /// The port passed along for Steam connections, which do not use ports.
    /// </summary>
    private const int UnusedPort = 1;

    private readonly ModSettings _modSettings;

    /// <summary>
    /// Whether this copy of the game can use Steam, unlike for example the one from the Microsoft Store.
    /// </summary>
    private readonly bool _hasSteam;

    /// <summary>
    /// The dark area behind the pages.
    /// </summary>
    private readonly ImageComponent _background;

    /// <summary>
    /// The vertical position of the bottom of each page.
    /// </summary>
    private readonly Dictionary<ComponentGroup, float> _pageBottoms = new();

    /// <summary>
    /// The page that is shown.
    /// </summary>
    private ComponentGroup _currentPage;

    private readonly ComponentGroup _homePage;
    private readonly ComponentGroup _hostPage;
    private readonly ComponentGroup _trialPage;
    private readonly ComponentGroup _lobbyPage;
    private readonly ComponentGroup _friendsPage;
    private readonly ComponentGroup _codePage;
    private readonly ComponentGroup _directPage;
    private bool _inTrialMenuFlow;

    private IInputComponent _usernameInput;
    private IInputComponent _codeInput;
    private IInputComponent _addressInput;
    private IInputComponent _portInput;

    private ComponentGroup _updateGroup;
    private ButtonComponent _updateButton;
    private ComponentGroup _trialGroup;
    private bool _trialShown;

    private ButtonComponent _savesButton;
    private ButtonComponent _enemiesButton;
    private ITextComponent _saveModeText;
    private ITextComponent _lobbyStatus;
    private ButtonComponent _lobbyInvite;
    private ButtonComponent _lobbyCopy;
    private ButtonComponent _lobbyProfile;
    private ButtonComponent _lobbyStart;
    private string _lobbyCode;

    internal event Action LobbyProfilePressed;
    internal event Action LobbyStartPressed;

    private ITextComponent _friendsText;
    private readonly ButtonComponent[] _friendButtons = new ButtonComponent[MaxFriends];

    private readonly ComponentGroup _feedbackGroup;
    private readonly ImageComponent _feedbackLine;
    private readonly TextComponent _feedbackText;

    private Coroutine _feedbackHideCoroutine;

    /// <summary>
    /// Whether the feedback text is about joining a game, which stays until the player does something else.
    /// </summary>
    private bool _isJoinText;

    /// <summary>
    /// What to choose first on each page when the player uses a controller or the keyboard.
    /// </summary>
    private readonly Dictionary<ComponentGroup, IFocusable> _firstItems = new();

    /// <summary>
    /// The buttons on the first page that open the others.
    /// </summary>
    private readonly Dictionary<ComponentGroup, IFocusable> _pageButtons = new();

    /// <summary>
    /// Whether we wait for the router or an update, in which case joining and hosting is not possible.
    /// </summary>
    private bool _busy;

    /// <summary>
    /// The game that we are joining, or null. It is another object each time.
    /// </summary>
    private object _currentJoin;

    /// <summary>
    /// How the player joins that game.
    /// </summary>
    private JoinKind _joinKind;

    /// <summary>
    /// The time from which joining and hosting is possible again after a failed attempt.
    /// </summary>
    private float _retryTime;

    /// <summary>
    /// The request to the router that we wait for, or null. It is another object each time.
    /// </summary>
    private object _routerRequest;

    /// <summary>
    /// Event that is executed when the player joins a game, with the address, port and username.
    /// </summary>
    public event Action<string, int, string> ConnectButtonPressed;

    /// <summary>
    /// Event that is executed when the player stops joining a game before it worked or failed.
    /// </summary>
    public event Action JoinCancelled;

    /// <summary>
    /// Whether nothing prevents the player from joining a game right now.
    /// </summary>
    public bool CanJoin => !IsWaitingForRetry && (!_busy || _routerRequest != null);

    /// <summary>
    /// Whether we are connecting, or looking for the game of a friend for that.
    /// </summary>
    private bool IsJoining => _currentJoin != null || SteamLobby.IsJoining;

    /// <summary>
    /// Whether we are connecting to a game.
    /// </summary>
    public bool IsConnecting => _currentJoin != null;

    private bool IsWaitingForRetry => Time.realtimeSinceStartup < _retryTime;

    /// <summary>
    /// Event that is executed when the player starts hosting a game, before asking the router or choosing a save.
    /// </summary>
    public event Action HostRequested;

    /// <summary>
    /// Event that is executed when the player hosts a game, with the username, port, host mode and the port that the router
    /// passes on to us, or null.
    /// </summary>
    public event Action<string, int, HostMode, RouterPort> StartHostButtonPressed;

    /// <summary>
    /// Starts the hidden copy of the game for local co-op, and returns why that is not possible or null.
    /// </summary>
    public Func<string> StartLocalCoop { get; set; }

    /// <summary>
    /// Event that is executed when a page opens, with the component to choose first.
    /// </summary>
    public event Action<IFocusable> PageOpened;

    public ConnectInterface(ModSettings modSettings, ComponentGroup connectGroup) {
        _modSettings = modSettings;

        SteamP2P.TryInitialize(out _);
        _hasSteam = !SteamP2P.IsMissing;

        // This goes first, so it is behind everything else
        _background = new ImageComponent(
            connectGroup, new Vector2(CenterX, TopY), new Vector2(Width, 0f), PanelStyle.BackgroundColor
        );

        _homePage = new ComponentGroup(true, connectGroup);
        _hostPage = new ComponentGroup(false, connectGroup);
        _trialPage = new ComponentGroup(false, connectGroup);
        _lobbyPage = new ComponentGroup(false, connectGroup);
        _friendsPage = new ComponentGroup(false, connectGroup);
        _codePage = new ComponentGroup(false, connectGroup);
        _directPage = new ComponentGroup(false, connectGroup);

        CreateHomePage();
        CreateHostPage();
        CreateTrialPage();
        CreateLobbyPage();
        CreateFriendsPage();
        CreateCodePage();
        CreateDirectPage();

        _feedbackGroup = new ComponentGroup(false, connectGroup);
        _feedbackLine = PanelStyle.CreateLine(_feedbackGroup, new Vector2(CenterX, 0f), InnerWidth);
        _feedbackText = CreateText(_feedbackGroup, 0f, "");

        ShowPage(_homePage);

        MonoBehaviourUtil.Instance.StartCoroutine(RefreshFriendsRoutine());

        if (_modSettings.CheckForUpdates) {
            try {
                MonoBehaviourUtil.Instance.StartCoroutine(Updater.Check(() => ShowUpdateButton(Updater.AvailableVersion)));
            } catch (Exception e) {
                Logger.Warn($"Could not start checking for updates: {e.Message}");
            }
        }
    }

    /// <summary>
    /// Show that there is an update.
    /// </summary>
    /// <param name="version">The version of the update.</param>
    private void ShowUpdateButton(string version) {
        _updateButton.SetText(CoopText.Pick($"Update to {version}", $"{version} 버전으로 업데이트"));
        _updateGroup.SetActive(true);
        RepositionHomeFooter();
        UpdateLayout();
    }

    #region Connection callbacks

    /// <summary>
    /// Callback method for when the client disconnects.
    /// </summary>
    public void OnClientDisconnect() {
        _busy = false;
    }

    /// <summary>
    /// Callback method for when the client successfully connects.
    /// </summary>
    public void OnSuccessfulConnect() {
        _busy = false;
        _currentJoin = null;
        SetFeedbackText(PanelStyle.PositiveColor, CoopText.Pick("Connected!", "연결됨"));
        UserCount.CountDay();
    }

    /// <summary>
    /// Callback method for when the client fails to connect.
    /// </summary>
    /// <param name="result">The result of the failed connection.</param>
    public void OnFailedConnect(ConnectionFailedResult result) {
        if (result.Reason == ConnectionFailedReason.Cancelled) {
            return;
        }

        var kind = _currentJoin == null ? JoinKind.OwnGame : _joinKind;
        _currentJoin = null;
        _retryTime = Time.realtimeSinceStartup + RetryTime;

        // This stays until the player does something else, because joining can take a while and they may look away
        SetJoinText(ErrorColor, ConnectTexts.GetFailed(
            result.Reason, kind, SteamP2P.IsOnline(), (result as ConnectionFailedMessageResult)?.Message
        ));
    }

    /// <summary>
    /// Show a message about joining a friend.
    /// </summary>
    public void ShowError(string message) {
        CancelRouterRequest();
        SetJoinText(ErrorColor, message);
    }

    /// <summary>
    /// Stop joining a game, because the player leaves the menu.
    /// </summary>
    public void CancelJoin() {
        SteamLobby.CancelJoin();

        if (_currentJoin != null) {
            _currentJoin = null;
            JoinCancelled?.Invoke();
        }

        HideOldJoinText();
    }

    #endregion

    #region Pages

    /// <summary>
    /// Go back to the first page, for when the menu opens.
    /// </summary>
    public void ShowHomePage() {
        _inTrialMenuFlow = false;
        if (!EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession) {
            EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.PendingMenuLaunch = false;
        }
        HideOldJoinText();
        ShowPage(_homePage);
    }

    internal void ShowHybridLobby(string code) {
        _lobbyCode = code;
        _lobbyCopy.SetText(CoopText.Pick("Copy join code", "참가 코드 복사"));
        _lobbyInvite.SetText(CoopText.Pick("Invite Steam friends", "Steam 친구 초대"));
        HideOldJoinText();
        ShowPage(_lobbyPage);
    }

    internal void SetHybridLobbyState(bool hosting, bool partnerPresent, bool localReady, bool partnerReady,
        bool canStart, bool partnerWantsTrial) {
        _lobbyInvite.SetInteractable(hosting);
        _lobbyCopy.SetInteractable(hosting && _lobbyCode != null);
        _lobbyProfile.SetInteractable(!localReady);
        _lobbyProfile.SetText(localReady ? CoopText.Pick("Profile ready", "내 프로필 준비 완료") : CoopText.Pick("Choose co-op profile", "코옵 프로필 선택"));
        _lobbyStart.SetInteractable(canStart);
        _lobbyStart.SetText(hosting ? CoopText.Pick("Start co-op", "코옵 시작") : CoopText.Pick("Waiting for the host to start", "호스트의 시작을 기다리는 중"));
        _lobbyStatus.SetText(!partnerPresent ? CoopText.Pick("Waiting for a partner", "동료가 참가하기를 기다리는 중")
            : !partnerReady ? CoopText.Pick("Partner is choosing a profile", "동료가 코옵 프로필을 선택하는 중")
            : partnerWantsTrial ? CoopText.Pick("Partner ready for Trial of Rivals", "동료가 결투의 시련을 요청했습니다")
            : CoopText.Pick("Partner ready", "동료 준비 완료"));
    }

    /// <summary>
    /// Go back to the first page, for the back button of the menu below the panel.
    /// </summary>
    /// <returns>Whether another page was open, otherwise the menu should close.</returns>
    public bool GoBack() {
        if (_currentPage == _homePage) {
            return false;
        }

        if (_inTrialMenuFlow && _currentPage != _trialPage) {
            OpenPage(_trialPage);
            return true;
        }

        _inTrialMenuFlow = false;
        if (!EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession) {
            EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.PendingMenuLaunch = false;
        }
        OpenPage(_homePage);
        return true;
    }

    /// <summary>
    /// Switch to a page when the player presses a button, which also hides messages about the previous page.
    /// </summary>
    private void OpenPage(ComponentGroup page) {
        // Joining continues, so its message stays
        if (!IsJoining) {
            _feedbackGroup.SetActive(false);
        }

        ShowPage(page);
    }

    private void ShowPage(ComponentGroup page) {
        CancelRouterRequest();

        var previousPage = _currentPage;

        foreach (var otherPage in new[] { _homePage, _hostPage, _trialPage, _lobbyPage, _friendsPage, _codePage, _directPage }) {
            if (otherPage != page) {
                otherPage.SetActive(false);
            }
        }

        page.SetActive(true);
        _currentPage = page;

        if (page == _homePage) {
            RefreshTrialUnlockButton();
        }

        if (page == _hostPage) {
            UpdateSaveMode();
        }

        if (page == _friendsPage) {
            RefreshFriends();
        }

        UpdateLayout();

        // Back on the first page, the button of the page that was open
        if (page != _homePage || previousPage == null || !_pageButtons.TryGetValue(previousPage, out var item)) {
            item = _firstItems[page];
        }

        PageOpened?.Invoke(item);
    }

    /// <summary>
    /// Make the dark area as high as the current page, with the feedback text below it.
    /// </summary>
    private void UpdateLayout() {
        var y = _pageBottoms[_currentPage];

        if (_feedbackGroup.IsActive()) {
            _feedbackLine.SetPosition(new Vector2(CenterX, y - LineSpacing));
            y -= LineSpacing * 2f;

            _feedbackText.SetPosition(new Vector2(CenterX, y));
            y -= _feedbackText.GetPreferredHeight();
        }

        PanelStyle.SetBackground(_background, new Vector2(CenterX, TopY), Width, TopY - y + PanelStyle.Padding);
    }

    private void CreateHomePage() {
        var y = CreateHeader(_homePage, CoopText.Pick("Multiplayer", "멀티플레이"));

        var username = _modSettings.Username;
        if (string.IsNullOrEmpty(username)) {
            username = GetDefaultUsername();
        }

        CreateLabel(_homePage, y, CoopText.Pick("Your name", "플레이어 이름"));
        _usernameInput = CreateInput(
            _homePage, GetFieldPosition(y), FieldWidth, username, CoopText.Pick("Name", "이름"), ServerManager.UsernameMaxLength,
            addedChar => char.IsLetterOrDigit(addedChar) ? addedChar : '\0'
        );
        y = CreateLine(_homePage, y - InputComponent.DefaultHeight);

        y = CreatePageButton(y, CoopText.Pick("Host a game", "방 만들기"), _hostPage);
        if (_hasSteam) {
            y = CreatePageButton(y, CoopText.Pick("Join a Steam friend", "Steam 친구에게 합류"), _friendsPage);
        }

        y = CreatePageButton(y, CoopText.Pick("Join with a code", "참가 코드로 합류"), _codePage);

#if GAME_12620
        // Not tried with the older version of the game yet
        CreateButtonComponent(_homePage, y, InnerWidth, CoopText.Pick("Local co-op (two controllers, one screen)", "로컬 협동 (컨트롤러 2개, 화면 1개)"), HostLocalCoop);
        y -= ButtonComponent.DefaultHeight + Spacing;
#endif

        y = CreatePageButton(y, CoopText.Pick("Use an IP address (advanced)", "IP 주소로 연결 (고급)"), _directPage);
        _firstItems[_homePage] = _pageButtons[_hostPage];
        y += Spacing;

        _homeBaseBottom = y;
        _pageBottoms[_homePage] = y;

        // Dynamically shown as soon as Room_Colosseum_01 has been reached (no game restart needed).
        _trialGroup = new ComponentGroup(false, _homePage);
        float trialY = y - Spacing;
        var trialBtn = CreateButtonComponent(_trialGroup, trialY, InnerWidth,
            CoopText.Pick("Trial of Rivals", "결투의 시련"),
            OnTrialOfRivalsPressed);
        trialBtn.SetTextColor(PanelStyle.PositiveColor);
        _pageButtons[_trialPage] = trialBtn;

        _updateGroup = new ComponentGroup(false, _homePage);
        _updateLine = PanelStyle.CreateLine(_updateGroup, new Vector2(CenterX, y - LineSpacing), InnerWidth);
        _updateButton = CreateButtonComponent(_updateGroup, y - LineSpacing * 2f, InnerWidth, "", OnUpdatePressed);
        _updateButton.SetTextColor(PanelStyle.PositiveColor);

        RefreshTrialUnlockButton();
        RepositionHomeFooter();
    }

    private float _homeBaseBottom;
    private ImageComponent _updateLine;

    private void RepositionHomeFooter() {
        float y = _homeBaseBottom;
        if (_trialShown) {
            y -= ButtonComponent.DefaultHeight + Spacing;
        }
        if (_updateGroup != null && _updateGroup.IsActive()) {
            _updateLine?.SetPosition(new Vector2(CenterX, y - LineSpacing));
            float btnTop = y - LineSpacing * 2f;
            _updateButton?.SetPosition(new Vector2(CenterX, btnTop - ButtonComponent.DefaultHeight * 0.5f));
            y = btnTop - ButtonComponent.DefaultHeight;
        }
        _pageBottoms[_homePage] = y;
    }

    private void RefreshTrialUnlockButton() {
        if (_trialShown || _trialGroup == null || !EasyHKMP.HybridCoop.TrialOfRivals.TrialUnlockStore.IsUnlocked) {
            return;
        }
        _trialShown = true;
        _trialGroup.SetActive(true);
        RepositionHomeFooter();
    }

    private void CreateTrialPage() {
        var y = CreateHeader(_trialPage, CoopText.Pick("Trial of Rivals", "결투의 시련"));

        CreateText(_trialPage, y,
            CoopText.Pick("Host or join a friend to begin Trial of Rivals.", "방을 만들거나 친구에게 합류하면 결투의 시련이 시작됩니다."))
            .SetColor(PanelStyle.ExplanationColor);
        y -= TextHeight * 2f + Spacing;

        var hostBtn = CreateButtonComponent(_trialPage, y, InnerWidth,
            CoopText.Pick("Host a game", "방 만들기"), () => OpenPage(_hostPage));
        _firstItems[_trialPage] = hostBtn;
        y -= ButtonComponent.DefaultHeight + Spacing;

        if (_hasSteam) {
            CreateButtonComponent(_trialPage, y, InnerWidth,
                CoopText.Pick("Join a Steam friend", "Steam 친구에게 합류"), () => OpenPage(_friendsPage));
            y -= ButtonComponent.DefaultHeight + Spacing;
        }

        CreateButtonComponent(_trialPage, y, InnerWidth,
            CoopText.Pick("Join with a code", "참가 코드로 합류"), () => OpenPage(_codePage));
        y -= ButtonComponent.DefaultHeight + Spacing;

        EndPage(_trialPage, y);
    }

    private void OnTrialOfRivalsPressed() {
        var mgr = EasyHKMP.HybridCoop.Core.HybridCoopManager.Instance?.TrialOfRivals;
        if (mgr != null && EasyHKMP.HybridCoop.Core.HybridCoopManager.Instance.Transport?.IsConnected == true) {
            mgr.RequestEntry();
            SetFeedbackText(PanelStyle.PositiveColor,
                CoopText.Pick("Entering Trial of Rivals...", "결투의 시련으로 입장합니다..."), false);
        } else {
            EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.PendingMenuLaunch = true;
            _inTrialMenuFlow = true;
            OpenPage(_trialPage);
        }
    }

    /// <summary>
    /// Install the newest version of the mod.
    /// </summary>
    private void OnUpdatePressed() {
        if (_busy || _currentJoin != null) {
            return;
        }

        _busy = true;
        SetFeedbackText(Color.white, CoopText.Pick("Downloading the update...", "업데이트 다운로드 중…"), false);

        MonoBehaviourUtil.Instance.StartCoroutine(Updater.Install(installed => {
            _busy = false;

            if (installed) {
                SetFeedbackText(PanelStyle.PositiveColor, CoopText.Pick("Updated! Close the game and start it again to use the new version.", "업데이트 완료. 게임을 다시 시작하세요."), false);
                _updateButton.SetText(CoopText.Pick("Close the game", "게임 종료"));
                _updateButton.SetOnPress(Application.Quit);
            } else {
                SetFeedbackText(ErrorColor, CoopText.Pick("The update did not work. You can download it yourself instead.", "업데이트 실패. 다운로드 페이지에서 직접 받으세요."), false);
                _updateButton.SetText(CoopText.Pick("Open the download page", "다운로드 페이지 열기"));
                _updateButton.SetOnPress(() => Application.OpenURL(Updater.DownloadPage));
            }
        }));
    }

    private void CreateHostPage() {
        var y = CreateHeader(_hostPage, CoopText.Pick("Host a game", "방 만들기"));

        CreateLabel(_hostPage, y, CoopText.Pick("Saves", "저장 방식"));
        _savesButton = CreateChoice(_hostPage, y, () => {
            var mode = _modSettings.SaveMode;
            _modSettings.SaveMode = SaveModeExtensions.Create(!mode.HasSharedWorld(), mode.GetEnemyMode());
            UpdateSaveMode();
        });
        y -= ButtonComponent.DefaultHeight + Spacing;

        CreateLabel(_hostPage, y, CoopText.Pick("Enemies", "적 공유"));
        _enemiesButton = CreateChoice(_hostPage, y, () => {
            var mode = _modSettings.SaveMode;
            _modSettings.SaveMode = SaveModeExtensions.Create(mode.HasSharedWorld(), mode.GetEnemyMode() switch {
                EnemyMode.Shared => EnemyMode.SharedOwnBosses,
                EnemyMode.SharedOwnBosses => EnemyMode.Own,
                _ => EnemyMode.Shared
            });
            UpdateSaveMode();
        });
        y -= ButtonComponent.DefaultHeight + Spacing;

        _saveModeText = CreateText(_hostPage, y, "");
        _saveModeText.SetColor(PanelStyle.ExplanationColor);
        y = CreateLine(_hostPage, y - TextHeight * 2f);

        CreateText(_hostPage, y, CoopText.Pick("Who can join your game?", "참가 방식을 선택하세요"));
        y -= TextHeight + Spacing;

        if (_hasSteam) {
            y = CreateStartButton(_hostPage, y, CoopText.Pick("HybridCoop with Steam friends", "HybridCoop · Steam 친구 공개"), () => HostOverSteam(HostMode.SteamFriends), out var button);
            _firstItems[_hostPage] = button;
            y = CreateStartButton(_hostPage, y, CoopText.Pick("HybridCoop by invite", "HybridCoop · 초대 전용"), () => HostOverSteam(HostMode.CodeOnly), out _);
            y = CreateStartButton(_hostPage, y, CoopText.Pick("People without Steam too", "Steam 없이도 참가 가능"), HostOverInternet, out _);
        } else {
            y = CreateStartButton(_hostPage, y, CoopText.Pick("Anyone with my code", "참가 코드가 있는 누구나"), HostOverInternet, out var button);
            _firstItems[_hostPage] = button;
        }

        EndPage(_hostPage, y);
    }

    private void CreateLobbyPage() {
        var y = CreateHeader(_lobbyPage, CoopText.Pick("HybridCoop lobby", "HybridCoop 대기실"));
        _lobbyStatus = CreateText(_lobbyPage, y, "");
        y -= TextHeight + Spacing;
        y = CreateStartButton(_lobbyPage, y, CoopText.Pick("Invite Steam friends", "Steam 친구 초대"), () => {
            if (!SteamLobby.OpenInviteDialog()) {
                SteamLobby.RetryHostLobby();
                _lobbyInvite.SetText(CoopText.Pick("Preparing Steam lobby · Retry", "Steam 방 준비 중 · 다시 시도"));
            } else if (!SteamP2P.IsOverlayEnabled()) {
                _lobbyInvite.SetText(CoopText.Pick("Enable Steam overlay or use a code", "Steam 오버레이를 켜거나 참가 코드 사용"));
            }
        }, out _lobbyInvite);
        y = CreateStartButton(_lobbyPage, y, CoopText.Pick("Copy join code", "참가 코드 복사"), () => {
            GUIUtility.systemCopyBuffer = _lobbyCode;
            _lobbyCopy.SetText(GUIUtility.systemCopyBuffer == _lobbyCode ? CoopText.Pick("Join code copied", "참가 코드 복사됨") : CoopText.Pick("Unable to copy code", "코드를 복사할 수 없음"));
        }, out _lobbyCopy);
        y = CreateStartButton(_lobbyPage, y, CoopText.Pick("Choose co-op profile", "코옵 프로필 선택"), () => LobbyProfilePressed?.Invoke(), out _lobbyProfile);
        y = CreateStartButton(_lobbyPage, y, CoopText.Pick("Start co-op", "코옵 시작"), () => LobbyStartPressed?.Invoke(), out _lobbyStart);
        _firstItems[_lobbyPage] = _lobbyProfile;
        EndPage(_lobbyPage, y);
    }

    /// <summary>
    /// Show what is shared and saved when hosting.
    /// </summary>
    private void UpdateSaveMode() {
        var mode = _modSettings.SaveMode;

        _savesButton.SetText(mode.HasSharedWorld() ? CoopText.Pick("Host's world", "호스트 세계") : CoopText.Pick("Own files", "개별 저장"));
        _enemiesButton.SetText(mode.GetEnemyMode() switch {
            EnemyMode.Shared => CoopText.Pick("Shared", "공유"),
            EnemyMode.SharedOwnBosses => CoopText.Pick("Shared, own bosses", "보스만 개별"),
            _ => CoopText.Pick("Own", "개별")
        });

        var description = mode switch {
            SaveMode.OwnFiles =>
                CoopText.Pick("Everyone plays on their own save file.\nProgress and enemies are not shared.", "각자 저장 파일로 플레이합니다.\n진행도와 적은 공유하지 않습니다."),
            SaveMode.OwnFilesSharedEnemies =>
                CoopText.Pick("Everyone keeps their own save and progress,\nbut you fight the same enemies and bosses.", "진행도는 각자 저장합니다.\n적과 보스는 함께 상대합니다."),
            SaveMode.OwnFilesOwnBosses =>
                CoopText.Pick("Everyone keeps their own save and progress. You fight the\nsame enemies, but everyone beats bosses themselves.", "진행도는 각자 저장합니다.\n적은 함께 상대하고 보스는 따로 처치합니다."),
            SaveMode.SharedWorldOwnBosses =>
                CoopText.Pick("Everyone plays in your world and fights the same enemies,\nbut beats bosses and arenas themselves.", "호스트 세계에서 적을 함께 상대합니다.\n보스와 투기장은 각자 진행합니다."),
            SaveMode.SharedWorldOwnEnemies =>
                CoopText.Pick("Everyone plays in your world and shares its progress,\nbut beats the enemies and bosses themselves.", "호스트 세계의 진행도를 공유합니다.\n적과 보스는 각자 상대합니다."),
            _ =>
                CoopText.Pick("Everyone plays in your world. Your file stores each friend's\ncharacter and position. Their own files are never touched.", "호스트 세계에 동료의 캐릭터와 위치를 저장합니다.\n동료의 기존 저장 파일은 유지됩니다.")
        };

        _saveModeText.SetText(description);
    }

    private void CreateFriendsPage() {
        var y = CreateHeader(_friendsPage, CoopText.Pick("Join a Steam friend", "Steam 친구에게 합류"));

        _friendsText = CreateText(_friendsPage, y, "");
        _friendsText.SetColor(PanelStyle.ExplanationColor);
        y -= TextHeight + Spacing;

        for (var i = 0; i < MaxFriends; i++) {
            _friendButtons[i] = CreateButtonComponent(_friendsPage, y, InnerWidth, "", null);
            _friendButtons[i].SetActive(false);
            y -= ButtonComponent.DefaultHeight + Spacing;
        }

        _firstItems[_friendsPage] = _friendButtons[0];

        EndPage(_friendsPage, y);
    }

    private void CreateCodePage() {
        var y = CreateHeader(_codePage, CoopText.Pick("Join with a code", "참가 코드로 합류"));

        CreateText(_codePage, y, CoopText.Pick("Enter the code from the host", "호스트에게 받은 참가 코드를 입력하세요")).SetColor(PanelStyle.ExplanationColor);
        y -= TextHeight + Spacing;

        var codeInput = CreateInput(
            _codePage, new Vector2(CenterX, y - InputComponent.DefaultHeight / 2f), InnerWidth, "",
            _hasSteam ? "XXXX-XXXX-XXXX" : "XXXX-XXXX-XXXX-XXXX", 20,
            addedChar => char.IsLetterOrDigit(addedChar) || addedChar == '-' ? char.ToUpperInvariant(addedChar) : '\0'
        );
        _codeInput = codeInput;
        _firstItems[_codePage] = codeInput;
        y -= InputComponent.DefaultHeight + Spacing * 2f;

        y = CreateStartButton(_codePage, y, CoopText.Pick("Join", "참가"), OnJoinCodePressed, out _);
        EndPage(_codePage, y);
    }

    private void CreateDirectPage() {
        const float portWidth = InnerWidth - FieldWidth - Spacing;

        var y = CreateHeader(_directPage, CoopText.Pick("Use an IP address", "IP 주소로 연결"));

        CreateText(_directPage, y, CoopText.Pick("IP address and port", "IP 주소와 포트")).SetColor(PanelStyle.ExplanationColor);
        y -= TextHeight + Spacing;

        var inputY = y - InputComponent.DefaultHeight / 2f;
        var addressInput = new IpInputComponent(
            _directPage,
            new Vector2(Left + FieldWidth / 2f, inputY),
            _modSettings.ConnectAddress ?? "",
            CoopText.Pick("IP address", "IP 주소"),
            FieldWidth
        );

        var port = _modSettings.ConnectPort > 0 ? _modSettings.ConnectPort : _modSettings.HostPort;
        _portInput = new PortInputComponent(
            _directPage,
            new Vector2(Right - portWidth / 2f, inputY),
            port.ToString(),
            CoopText.Pick("Port", "포트"),
            portWidth
        );
        y -= InputComponent.DefaultHeight + Spacing * 2f;

        _addressInput = addressInput;
        _firstItems[_directPage] = addressInput;

        y = CreateStartButton(_directPage, y, CoopText.Pick("Join this address", "이 주소로 참가"), OnJoinAddressPressed, out _);
        y = CreateStartButton(_directPage, y, CoopText.Pick("Host on this port", "이 포트로 방 만들기"), OnHostPortPressed, out _);
        EndPage(_directPage, y);
    }

    /// <summary>
    /// Create the heading of a page and return the vertical position for the component below it, like the methods below.
    /// </summary>
    private static float CreateHeader(ComponentGroup group, string text) {
        PanelStyle.CreateHeader(group, new Vector2(CenterX, TopY), InnerWidth, text);

        return HeaderBottomY - LineSpacing;
    }

    private static float CreateLine(ComponentGroup group, float y) {
        PanelStyle.CreateLine(group, new Vector2(CenterX, y - LineSpacing), InnerWidth);

        return y - LineSpacing * 2f;
    }

    private static TextComponent CreateText(ComponentGroup group, float y, string text) => new(
        group,
        new Vector2(CenterX, y),
        new Vector2(InnerWidth, TextHeight),
        new Vector2(0.5f, 1f),
        text,
        UiManager.SubTextFontSize,
        alignment: TextAnchor.UpperCenter
    );

    /// <summary>
    /// Create the name of the field that is on the right of it.
    /// </summary>
    private static void CreateLabel(ComponentGroup group, float y, string text) {
        const float labelWidth = InnerWidth - FieldWidth - Spacing;

        new TextComponent(
            group,
            new Vector2(Left + labelWidth / 2f, y - ButtonComponent.DefaultHeight / 2f),
            new Vector2(labelWidth, TextHeight),
            text,
            UiManager.NormalFontSize,
            alignment: TextAnchor.MiddleLeft
        );
    }

    private static Vector2 GetFieldPosition(float y) => new(
        Right - FieldWidth / 2f,
        y - ButtonComponent.DefaultHeight / 2f
    );

    private static InputComponent CreateInput(
        ComponentGroup group,
        Vector2 position,
        float width,
        string value,
        string placeholder,
        int characterLimit,
        Func<char, char> validate
    ) => new(
        group,
        position,
        new Vector2(width, InputComponent.DefaultHeight),
        value,
        placeholder,
        TextureManager.InputFieldBg,
        UiFonts.UIFontRegular,
        UiManager.NormalFontSize,
        characterLimit,
        onValidateInput: (_, _, addedChar) => validate(addedChar)
    );

    /// <summary>
    /// Create a button that goes to the next option of a setting.
    /// </summary>
    private static ButtonComponent CreateChoice(ComponentGroup group, float y, Action onPress) {
        var button = new ButtonComponent(
            group,
            GetFieldPosition(y),
            new Vector2(FieldWidth, ButtonComponent.DefaultHeight),
            "",
            TextureManager.ButtonBg,
            UiFonts.UIFontRegular,
            UiManager.NormalFontSize
        );
        button.SetOnPress(onPress);

        return button;
    }

    /// <summary>
    /// Create a button on the first page that opens another one.
    /// </summary>
    private float CreatePageButton(float y, string text, ComponentGroup page) {
        _pageButtons[page] = CreateButtonComponent(_homePage, y, InnerWidth, text, () => OpenPage(page));

        return y - ButtonComponent.DefaultHeight - Spacing;
    }

    /// <summary>
    /// Create a button that starts or joins a game, which stands out from the other buttons.
    /// </summary>
    private static float CreateStartButton(
        ComponentGroup group,
        float y,
        string text,
        Action onPress,
        out ButtonComponent button
    ) {
        var position = new Vector2(CenterX, y - StartButtonHeight / 2f);

        new ImageComponent(group, position, new Vector2(InnerWidth, StartButtonHeight), StartFrameColor);

        button = new ButtonComponent(
            group,
            position,
            new Vector2(InnerWidth - 4f, StartButtonHeight - 4f),
            text,
            TextureManager.ButtonBg,
            UiFonts.MenuFont,
            UiManager.NormalFontSize
        );
        button.SetOnPress(onPress);

        return y - StartButtonHeight - Spacing;
    }

    /// <summary>
    /// Store where a page ends. The back button of the menu below the panel goes back to the first page.
    /// </summary>
    /// <param name="page">The page.</param>
    /// <param name="y">The vertical position below the last component, like the methods above return.</param>
    private void EndPage(ComponentGroup page, float y) => _pageBottoms[page] = y + Spacing;

    private static ButtonComponent CreateButtonComponent(
        ComponentGroup group,
        float y,
        float width,
        string text,
        Action onPress
    ) {
        var button = new ButtonComponent(
            group,
            new Vector2(CenterX, y - ButtonComponent.DefaultHeight / 2f),
            new Vector2(width, ButtonComponent.DefaultHeight),
            text,
            TextureManager.ButtonBg,
            UiFonts.UIFontRegular,
            UiManager.NormalFontSize
        );
        button.SetOnPress(onPress);

        return button;
    }

    #endregion

    #region Hosting

    /// <summary>
    /// Play with two people on this computer.
    /// </summary>
    private void HostLocalCoop() {
        CancelRouterRequest();

        if (!CanStart(out var username)) {
            return;
        }

        SteamLobby.CancelJoin();
        HostRequested?.Invoke();

        if (!TryGetFreePort(IPAddress.Loopback, 0, out var port)) {
            SetFeedbackText(ErrorColor, CoopText.Pick("Could not start local co-op. Restart the game and try again.", "로컬 협동을 시작할 수 없습니다. 게임을 재시작하세요."));
            return;
        }

        var error = StartLocalCoop?.Invoke();
        if (error != null) {
            SetFeedbackText(ErrorColor, error);
            return;
        }

        StartHostButtonPressed?.Invoke(username, port, HostMode.LocalCoop, null);
    }

    private void HostOverSteam(HostMode hostMode) {
        CancelRouterRequest();

        if (!CanStart(out var username)) {
            return;
        }

        SteamLobby.CancelJoin();
        HostRequested?.Invoke();

        if (!SteamP2P.TryInitialize(out var error)) {
            Logger.Warn($"Cannot host over Steam: {error}");
            SetFeedbackText(ErrorColor, ConnectTexts.SteamUnavailable);
            return;
        }

        // Only our own client uses this port, so any free one will do
        if (!TryGetFreePort(IPAddress.Loopback, 0, out var port)) {
            SetFeedbackText(ErrorColor, CoopText.Pick("Could not start hosting. Restart the game and try again.", "방을 만들 수 없습니다. 게임을 재시작하세요."));
            return;
        }

        StartHostButtonPressed?.Invoke(username, port, hostMode, null);
    }

    /// <summary>
    /// Host a game that people can join without Steam, by asking the router to pass on a port to us.
    /// </summary>
    private void HostOverInternet() {
        // TE-06: Reject non-Hybrid Internet hosting BEFORE router port-forwarding when launching Trial of Rivals.
        if (_inTrialMenuFlow || EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.PendingMenuLaunch) {
            SetFeedbackText(ErrorColor, CoopText.Pick(
                "Trial of Rivals requires HybridCoop hosting (Steam friends or invite).",
                "결투의 시련은 HybridCoop(Steam 친구 또는 초대 전용) 방에서만 시작할 수 있습니다."));
            return;
        }
        if (!CanStart(out var username)) {
            return;
        }

        // The player may have chosen a friend before, whose game would be joined while we wait for the router
        SteamLobby.CancelJoin();
        HostRequested?.Invoke();

        if (!TryGetFreePort(IPAddress.Any, _modSettings.HostPort, out var port) &&
            !TryGetFreePort(IPAddress.Any, 0, out port)) {
            SetFeedbackText(ErrorColor, CoopText.Pick("Could not start hosting. Restart the game and try again.", "방을 만들 수 없습니다. 게임을 재시작하세요."));
            return;
        }

        _busy = true;
        _routerRequest = new object();
        SetFeedbackText(Color.white, CoopText.Pick("Asking your router to let your friends in...", "공유기에 연결을 요청하는 중…"), false);
        MonoBehaviourUtil.Instance.StartCoroutine(OpenRouterPortRoutine(username, port, _routerRequest));
    }

    /// <summary>
    /// Stop waiting for the router, because the player does something else now.
    /// </summary>
    private void CancelRouterRequest() {
        if (_routerRequest == null) {
            return;
        }

        _routerRequest = null;
        _busy = false;
        _feedbackGroup.SetActive(false);
        UpdateLayout();
    }

    private IEnumerator OpenRouterPortRoutine(string username, int port, object request) {
        var task = Task.Run(() => RouterPort.Open(port));
        while (!task.IsCompleted) {
            yield return new WaitForSecondsRealtime(RouterCheckTime);
        }

        if (task.Exception != null) {
            Logger.Error($"Could not ask the router to open a port:\n{task.Exception}");
        }

        // The player may have done something else in the meantime, or closed the menu
        var isCancelled = _routerRequest != request;
        if (!isCancelled) {
            _routerRequest = null;
            _busy = false;
        }

        if (isCancelled || !_hostPage.IsActive()) {
            if (task.Exception == null) {
                task.Result.Port?.Close();
            }

            yield break;
        }

        var (routerPort, error) = task.Exception != null
            ? (null, CoopText.Pick("Could not start hosting. Restart the game and try again.", "방을 만들 수 없습니다. 게임을 재시작하세요."))
            : task.Result;
        if (error != null) {
            SetFeedbackText(ErrorColor, error);
            yield break;
        }

        _feedbackGroup.SetActive(false);
        UpdateLayout();
        StartHostButtonPressed?.Invoke(username, port, HostMode.Internet, routerPort);
    }

    private void OnHostPortPressed() {
        if (_inTrialMenuFlow || EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.PendingMenuLaunch) {
            SetFeedbackText(ErrorColor, CoopText.Pick(
                "Trial of Rivals requires HybridCoop hosting (Steam friends or invite).",
                "결투의 시련은 HybridCoop(Steam 친구 또는 초대 전용) 방에서만 시작할 수 있습니다."));
            return;
        }
        if (!TryGetPortInput(out var port) || !CanStart(out var username)) {
            return;
        }

        SteamLobby.CancelJoin();
        HostRequested?.Invoke();

        if (!TryGetFreePort(IPAddress.Any, port, out _)) {
            SetFeedbackText(ErrorColor, CoopText.Pick($"Port {port} is already in use by another program. Choose another one.", $"포트 {port}을 사용 중입니다. 다른 포트를 선택하세요."));
            return;
        }

        _modSettings.HostPort = port;
        StartHostButtonPressed?.Invoke(username, port, HostMode.Direct, null);
    }

    private static bool TryGetFreePort(IPAddress address, int requestedPort, out int port) {
        port = 0;

        try {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Bind(new IPEndPoint(address, requestedPort));
            port = ((IPEndPoint) socket.LocalEndPoint).Port;
            return true;
        } catch (SocketException e) {
            Logger.Warn($"Cannot use port {requestedPort}: {e.SocketErrorCode}");
            return false;
        }
    }

    #endregion

    #region Joining

    private void OnJoinCodePressed() {
        var code = _codeInput.GetInput();
        if (JoinCode.TryDecode(code, out var address, out var port, out var directPin)) {
            Join(PeerId.CreateDirectAddress(address, directPin), port, JoinKind.Code);
            return;
        }

        if (!JoinCode.TryDecode(code, out var steamId, out var pin)) {
            SetFeedbackText(ErrorColor, CoopText.Pick("That code is not right. Check for typos, or copy and paste it.", "참가 코드가 올바르지 않습니다. 코드를 확인하세요."));
            return;
        }

        if (!_hasSteam) {
            SetFeedbackText(
                ErrorColor, CoopText.Pick("That code only works with the Steam version of the game.\nThe host has to choose \"People without Steam too\".", "Steam 전용 코드입니다. 호스트가 Steam 없이 참가할 수 있게 설정해야 합니다.")
            );
            return;
        }

        JoinSteamHost(steamId, pin);
    }

    /// <summary>
    /// Join the given host over Steam.
    /// </summary>
    /// <param name="steamId">The SteamID64 of the host.</param>
    /// <param name="pin">The PIN of the session, or 0 if not known.</param>
    public void JoinSteamHost(ulong steamId, uint pin) {
        CancelRouterRequest();

        if (!SteamP2P.TryInitialize(out var error)) {
            Logger.Warn($"Cannot join over Steam: {error}");
            SetFeedbackText(ErrorColor, ConnectTexts.SteamUnavailable);
            return;
        }

        if (steamId == SteamP2P.LocalSteamId) {
            SetFeedbackText(ErrorColor, CoopText.Pick("That is your own code. Send it to a friend so they can join you.", "내 참가 코드입니다. 친구에게 전달하세요."));
            return;
        }

        Join(PeerId.CreateSteamAddress(steamId, pin), UnusedPort, JoinKind.Steam);
    }

    private void OnJoinAddressPressed() {
        if (_inTrialMenuFlow || EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.PendingMenuLaunch) {
            SetFeedbackText(ErrorColor, CoopText.Pick(
                "Trial of Rivals requires joining a HybridCoop room via Steam or join code.",
                "결투의 시련은 Steam 친구 또는 참가 코드로 HybridCoop 방에 합류해야 합니다."));
            return;
        }
        var address = _addressInput.GetInput()?.Trim();
        if (string.IsNullOrEmpty(address)) {
            SetFeedbackText(ErrorColor, CoopText.Pick("Enter the IP address of the host.", "호스트의 IP 주소를 입력하세요."));
            return;
        }

        if (!TryGetPortInput(out var port)) {
            return;
        }

        _modSettings.ConnectAddress = address;
        _modSettings.ConnectPort = port;

        Join(address, port, JoinKind.Address);
    }

    private void Join(string address, int port, JoinKind kind) {
        if (!CanStart(out var username)) {
            return;
        }

        // The player may have chosen a friend before, whose game would be joined after this one
        SteamLobby.CancelJoin();

        _currentJoin = new object();
        _joinKind = kind;
        MonoBehaviourUtil.Instance.StartCoroutine(ShowConnectingRoutine(_currentJoin, kind));

        ConnectButtonPressed?.Invoke(address, port, username);
    }

    /// <summary>
    /// Show for how long we have been connecting, until that worked, failed or was cancelled.
    /// </summary>
    private IEnumerator ShowConnectingRoutine(object join, JoinKind kind) {
        var startTime = Time.realtimeSinceStartup;

        while (_currentJoin == join) {
            var time = Time.realtimeSinceStartup - startTime;
            var seconds = (int) time;
            SetJoinText(Color.white, ConnectTexts.GetConnecting(kind, seconds));

            yield return new WaitForSecondsRealtime(seconds + 1 - time);
        }
    }

    private IEnumerator RefreshFriendsRoutine() {
        while (true) {
            yield return new WaitForSecondsRealtime(FriendRefreshTime);

            if (_friendsPage.IsActive()) {
                RefreshFriends();
            }
        }
        // ReSharper disable once IteratorNeverReturns
    }

    private void RefreshFriends() => ShowFriends(SteamP2P.GetJoinableFriends());

    /// <summary>
    /// Show a button for each friend that we can join.
    /// </summary>
    private void ShowFriends(List<(ulong LobbyId, string Name)> friends) {
        _friendsText.SetText(
            friends.Count > 0 ? CoopText.Pick("Choose a friend to join", "합류할 친구를 선택하세요") :
            !SteamP2P.TryInitialize(out _) ? ConnectTexts.SteamUnavailable :
            !SteamP2P.IsOnline() ? ConnectTexts.SteamOffline :
            ConnectTexts.NoFriends
        );

        for (var i = 0; i < MaxFriends; i++) {
            var button = _friendButtons[i];
            if (i >= friends.Count) {
                button.SetActive(false);
                continue;
            }

            var (lobbyId, name) = friends[i];
            button.SetText(name.Length > 28 ? name.Substring(0, 28) : name);
            button.SetOnPress(() => {
                if (!CanStart(out _)) {
                    return;
                }

                SetJoinText(Color.white, ConnectTexts.FindingGame);
                SteamLobby.JoinLobby(lobbyId);
            });
            button.SetActive(true);
        }

        // The page ends right below the last friend, or below the second line of the text if there are none
        var y = _friendButtons[0].GetPosition().y + ButtonComponent.DefaultHeight / 2f -
                System.Math.Min(friends.Count, MaxFriends) * (ButtonComponent.DefaultHeight + Spacing);
        if (friends.Count == 0) {
            y -= TextHeight;
        }

        EndPage(_friendsPage, y);

        UpdateLayout();
    }

    #endregion

    #region Input and feedback

    /// <summary>
    /// Check whether the player can join or host right now, and save their name.
    /// </summary>
    private bool CanStart(out string username) {
        username = _usernameInput.GetInput()?.Trim() ?? "";

        if (_feedbackGroup.IsActive() && (_currentJoin != null || IsWaitingForRetry)) {
            // The text shows that we are connecting or why that failed, which is more useful
            Logger.Info($"Ignoring a button, {(_currentJoin != null ? "we are connecting" : "connecting just failed")}");
            return false;
        }

        if (_busy || _currentJoin != null || IsWaitingForRetry) {
            SetFeedbackText(Color.white, CoopText.Pick("One moment, then try again.", "잠시 후 다시 시도하세요."));
            return false;
        }

        if (username.Length == 0) {
            SetFeedbackText(ErrorColor, CoopText.Pick("Go back and enter your name first.", "뒤로 가서 이름을 먼저 입력하세요."));
            return false;
        }

        _modSettings.Username = username;
        return true;
    }

    private bool TryGetPortInput(out int port) {
        if (int.TryParse(_portInput.GetInput(), out port) && port is > 0 and <= 65535) {
            return true;
        }

        SetFeedbackText(ErrorColor, CoopText.Pick("Enter a port between 1 and 65535.", "1~65535 사이의 포트를 입력하세요."));
        return false;
    }

    /// <summary>
    /// Get a username from the Steam name of the player, without the characters that are not allowed.
    /// </summary>
    private static string GetDefaultUsername() {
        var name = new string((SteamP2P.GetLocalName() ?? "").Where(char.IsLetterOrDigit).ToArray());
        if (name.Length == 0) {
            // With a number, because two players cannot have the same name
            return "Knight" + UnityEngine.Random.Range(100, 1000);
        }

        return name.Length > ServerManager.UsernameMaxLength
            ? name.Substring(0, ServerManager.UsernameMaxLength)
            : name;
    }

    private void SetFeedbackText(Color color, string text, bool hide = true) {
        _feedbackText.SetColor(color);
        _feedbackText.SetText(text);
        _feedbackGroup.SetActive(true);
        UpdateLayout();
        _isJoinText = false;

        if (_feedbackHideCoroutine != null) {
            MonoBehaviourUtil.Instance.StopCoroutine(_feedbackHideCoroutine);
            _feedbackHideCoroutine = null;
        }

        if (hide) {
            _feedbackHideCoroutine = MonoBehaviourUtil.Instance.StartCoroutine(WaitHideFeedbackText());
        }
    }

    private IEnumerator WaitHideFeedbackText() {
        yield return new WaitForSecondsRealtime(FeedbackTextHideTime);

        _feedbackGroup.SetActive(false);
        UpdateLayout();
    }

    /// <summary>
    /// Show a text about joining a game.
    /// </summary>
    private void SetJoinText(Color color, string text) {
        SetFeedbackText(color, text, false);
        _isJoinText = true;
    }

    /// <summary>
    /// Hide the text about joining a game if we are not joining one anymore.
    /// </summary>
    private void HideOldJoinText() {
        if (_isJoinText && !IsJoining) {
            _feedbackGroup.SetActive(false);
            UpdateLayout();
        }
    }

    #endregion
}
