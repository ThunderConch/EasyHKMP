// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections;
using System.Collections.Generic;
using EasyHKMP.HybridCoop.Core;
using EasyHKMP.HybridCoop.Infra;
using GlobalEnums;
using Hkmp.Api.Client;
using Hkmp.Game.Server;
using Hkmp.Game.LocalCoop;
using Hkmp.Game.Settings;
using Hkmp.Networking;
using Hkmp.Networking.Client;
using Hkmp.Networking.Steam;
using Hkmp.Ui.Chat;
using Hkmp.Util;
using Modding;
using Modding.Menu;
using Modding.Menu.Config;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if GAME_12620
using GameLanguage = TeamCherry.Localization.Language;
using ProfileTitleText = TMProOld.TMP_Text;
#else
using GameLanguage = Language.Language;
using ProfileTitleText = TMPro.TMP_Text;
#endif
using Logger = Hkmp.Logging.Logger;
using Object = UnityEngine.Object;

namespace Hkmp.Ui;

/// <inheritdoc />
internal class UiManager : IUiManager {
    #region Internal UI manager variables and properties

    /// <summary>
    /// The font size of header text.
    /// </summary>
    public const int HeaderFontSize = 34;

    /// <summary>
    /// The font size of normal text.
    /// </summary>
    public const int NormalFontSize = 24;

    /// <summary>
    /// The font size of the chat text.
    /// </summary>
    public const int ChatFontSize = 22;

    /// <summary>
    /// The font size of sub text.
    /// </summary>
    public const int SubTextFontSize = 22;
    
    /// <summary>
    /// The address to connect to the local device.
    /// </summary>
    private const string LocalhostAddress = "127.0.0.1";

    /// <summary>
    /// Starts the hidden copy of the game for local co-op, and returns why that is not possible or null.
    /// </summary>
    public Func<string> StartLocalCoop { get; set; }

    /// <summary>
    /// The name of the scene of the main menu.
    /// </summary>
    private const string MainMenuScene = "Menu_Title";

    /// <summary>
    /// Expression for the GameManager instance.
    /// </summary>
    // ReSharper disable once InconsistentNaming
    private static GameManager GM => GameManager.instance;
    
    /// <summary>
    /// Expression for the UIManager instance.
    /// </summary>
    // ReSharper disable once InconsistentNaming
    private static UIManager UM => UIManager.instance;
    
    /// <summary>
    /// Expression for the InputHandler instance.
    /// </summary>
    // ReSharper disable once InconsistentNaming
    private static InputHandler IH => InputHandler.Instance;

    /// <summary>
    /// The global GameObject in which all UI is created.
    /// </summary>
    internal static GameObject UiGameObject;

    /// <summary>
    /// Shows what the local player got from others.
    /// </summary>
    internal static ItemPopups ItemPopups;

    /// <summary>
    /// The list with the health of the other players.
    /// </summary>
    internal static HealthList HealthList;

    /// <summary>
    /// The wheel to choose an emote.
    /// </summary>
    internal static EmoteWheel EmoteWheel;

    /// <summary>
    /// The group of everything that is shown during the game.
    /// </summary>
    internal static ComponentGroup InGameGroup;

    /// <summary>
    /// The chat box instance.
    /// </summary>
    internal static ChatBox InternalChatBox;
    
    /// <summary>
    /// Event that is fired when a server is requested to be hosted from the UI.
    /// </summary>
    public event Action<int, HostMode, RouterPort> RequestServerStartHostEvent;

    /// <summary>
    /// Event that is fired when the host wants to remove the player with the given ID.
    /// </summary>
    public event Action<ushort> RequestKickEvent;

    /// <summary>
    /// Event that is fired when the host allows or disallows the player with the given ID to change rules.
    /// </summary>
    public event Action<ushort, bool> RequestPermissionEvent;

    /// <summary>
    /// Function to get the ID, name and permission of the connected players, except the host.
    /// </summary>
    public Func<List<(ushort Id, string Name, bool IsAllowed)>> GetOtherPlayers {
        set => _hostInterface.GetOtherPlayers = value;
    }

    /// <summary>
    /// Event that is fired when a server is requested to be stopped.
    /// </summary>
    public event Action RequestServerStopHostEvent;

    /// <summary>
    /// Event that is fired when a connection is requested with the given username, IP, port and whether it was a
    /// connection from hosting.
    /// </summary>
    public event Action<string, int, string, bool> RequestClientConnectEvent;

    /// <summary>
    /// Event that is fired when a disconnect is requested.
    /// </summary>
    public event Action RequestClientDisconnectEvent;

    /// <summary>
    /// Event that is fired when the player stops connecting before that worked or failed.
    /// </summary>
    public event Action RequestClientCancelConnectEvent;

    /// <summary>
    /// The mod settings for HKMP.
    /// </summary>
    private readonly ModSettings _modSettings;

    /// <summary>
    /// The net client to check if we are connected to a server or not.
    /// </summary>
    private readonly NetClient _netClient;

    /// <summary>
    /// The connect interface.
    /// </summary>
    private ConnectInterface _connectInterface;

    /// <summary>
    /// The panel in the pause menu for the host.
    /// </summary>
    private HostInterface _hostInterface;

    /// <summary>
    /// The host that the player asked to join through Steam while we were not in the main menu yet, or null.
    /// </summary>
    private (ulong SteamId, uint Pin)? _pendingSteamHost;

    /// <summary>
    /// Why the player can't join the friend that they chose through Steam, if that is not shown yet, or null.
    /// </summary>
    private string _pendingSteamError;

    /// <summary>
    /// A text for the chat that the player could not see yet, or null.
    /// </summary>
    private string _waitingChatText;

    /// <summary>
    /// Whether <see cref="WaitForMenuRoutine"/> is running.
    /// </summary>
    private bool _isWaitingForMenu;

    /// <summary>
    /// Whether the multiplayer menu is about to be shown.
    /// </summary>
    private bool _isOpeningMultiplayerMenu;

    /// <summary>
    /// Whether the save slot menu is about to be shown.
    /// </summary>
    private bool _isOpeningSaveMenu;

    /// <summary>
    /// The time in seconds that the main menu has to be shown before we open the multiplayer menu by ourselves. While the game
    /// switches between menus, it looks for a moment as if the previous one is still open.
    /// </summary>
    private const float MenuReadyTime = 0.25f;

    /// <summary>
    /// The menu screen for the connection UI.
    /// </summary>
    private MenuScreen _connectMenu;

    /// <summary>
    /// The button for going back in that menu, which also goes back in the panel above it.
    /// </summary>
    private MenuButton _connectBackButton;

    /// <summary>
    /// Makes the panel above that menu usable with a controller.
    /// </summary>
    private PanelFocus _connectFocus;
    
    /// <summary>
    /// The ping interface.
    /// </summary>
    private PingInterface _pingInterface;
    
    /// <summary>
    /// The group that controls the connection UI.
    /// </summary>
    private ComponentGroup _connectGroup;

    /// <summary>
    /// List of event trigger entries for the original back triggers for the save selection screen. These triggers are
    /// stored when they are override to get back to our connection menu.
    /// </summary>
    private List<EventTrigger.Entry> _originalBackTriggers;

    /// <summary>
    /// The event trigger of that button while a save slot is selected for hosting, or null.
    /// </summary>
    private EventTrigger _saveBackTrigger;

    /// <summary>
    /// Callback action to execute when save slot selection is finished. The boolean parameter indicates whether a
    /// save slot was selected (true) or the menu was exited through the back button (false). 
    /// </summary>
    private Action<bool> _saveSlotSelectedAction;
    private CoopSaveManager _dedicatedProfileSelection;
    private HybridReadyLobby _hybridLobby;
    private string _hybridLobbyCode;
    internal bool IsInHybridLobby => _hybridLobby?.IsOpen == true;
    private Action _restoreProfileTitle;

    /// <summary>
    /// Whether the player is choosing a save slot for hosting or joining.
    /// </summary>
    public bool IsSelectingSaveSlot => _saveSlotSelectedAction != null;

    #endregion

    #region IUiManager properties

    /// <inheritdoc />
    public IChatBox ChatBox => InternalChatBox;

    #endregion

    internal static UiManager Instance { get; private set; }
    private bool _soloConnectOverlayOpen;
    private bool _resumeSoloInput;
    private int _lastBackFrame = -1;
    private bool _cursorGuiHookRegistered;

    private static bool NeedsUnlockedCursor =>
        (Instance != null && Instance._soloConnectOverlayOpen) ||
        SkinPicker.AnyOpen ||
        HybridCoopManager.Instance?.HostConfig?.IsVisible == true;

    private void EnsureCursorGuiHook() {
        if (_cursorGuiHookRegistered) return;
        _cursorGuiHookRegistered = true;
        On.InputHandler.OnGUI += OnInputHandlerGui;
    }

    private static void OnInputHandlerGui(On.InputHandler.orig_OnGUI orig, InputHandler self) {
        orig(self);
        if (NeedsUnlockedCursor) {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }

    public UiManager(ModSettings modSettings, NetClient netClient) {
        Instance = this;
        _modSettings = modSettings;
        _netClient = netClient;
        EnsureCursorGuiHook();
    }

    internal void OpenSoloConnectOverlay() {
        if (_soloConnectOverlayOpen || _netClient.IsConnected || _connectGroup == null || _connectInterface == null) return;
        _resumeSoloInput = IH != null && IH.acceptingInput;
        EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.PendingMenuLaunch = true;
        EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession = true;
        _soloConnectOverlayOpen = true;
        HeroController.SilentInstance?.RelinquishControl();
        if (InternalChatBox != null) InternalChatBox.IsBlocked = true;
        if (IH != null) {
            IH.PreventPause();
            IH.StartUIInput();
        }
        Hkmp.Ui.Chat.ChatBox.SetEnabledHeroActions(false);
        Modding.ModHooks.CursorHook -= ShowSoloCursor;
        Modding.ModHooks.CursorHook += ShowSoloCursor;
        if (MonoBehaviourUtil.Instance) {
            MonoBehaviourUtil.Instance.OnUpdateEvent -= OnSoloOverlayUpdate;
            MonoBehaviourUtil.Instance.OnUpdateEvent += OnSoloOverlayUpdate;
        }
        ShowSoloCursor();
        _connectInterface.ShowHomePage();
        _connectGroup.SetActive(true);
    }

    private void CloseSoloConnectOverlay() {
        if (!_soloConnectOverlayOpen) return;
        _soloConnectOverlayOpen = false;
        Modding.ModHooks.CursorHook -= ShowSoloCursor;
        if (MonoBehaviourUtil.Instance) {
            MonoBehaviourUtil.Instance.OnUpdateEvent -= OnSoloOverlayUpdate;
        }
        _connectGroup?.SetActive(false);
        if (InternalChatBox != null) InternalChatBox.IsBlocked = false;
        Hkmp.Ui.Chat.ChatBox.SetEnabledHeroActions(true);
        if (IH != null) {
            IH.inputActions?.pause?.ClearInputState();
            IH.AllowPause();
            IH.StopUIInput();
            // StopUIInput also clears acceptingInput. Cancelling the overlay has
            // no subsequent scene transition to restart gameplay input.
            if (_resumeSoloInput) IH.StartAcceptingInput();
        }
        HeroController.SilentInstance?.RegainControl();
    }

    private static void ShowSoloCursor() {
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private void OnSoloOverlayUpdate() {
        if (!_soloConnectOverlayOpen) return;
        if (IH != null && IH.pauseAllowed) IH.PreventPause();
        // Skip Escape while typing inside an InputField (e.g. join code) so Escape only cancels typing.
        var selected = EventSystem.current?.currentSelectedGameObject;
        if (selected && selected.TryGetComponent<UnityEngine.UI.InputField>(out var inputField) && inputField.isFocused) {
            return;
        }
        if (Input.GetKeyDown(KeyCode.Escape)) {
            GoBackInMultiplayerMenu();
        }
    }

    private static void EndTrialOnlySessionFlag() {
        if (EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession) {
            HybridCoopManager.Instance?.SaveManager?.ClearTrialOnlySaveProtection();
            EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession = false;
        }
        EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.PendingMenuLaunch = false;
    }
    
    /// <summary>
    /// Initialize the UI manager by creating UI and register various hooks.
    /// </summary>
    public void Initialize() {
        // First we create a gameObject that will hold all other objects of the UI
        UiGameObject = new GameObject();

        // Create event system object
        var eventSystemObj = new GameObject("EventSystem");

        var eventSystem = eventSystemObj.AddComponent<EventSystem>();
        eventSystem.sendNavigationEvents = true;
        eventSystem.pixelDragThreshold = 10;

        eventSystemObj.AddComponent<StandaloneInputModule>();

        Object.DontDestroyOnLoad(eventSystemObj);

        // Make sure that our UI is an overlay on the screen
        UiGameObject.AddComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;

        // Also scale the UI with the screen size
        var canvasScaler = UiGameObject.AddComponent<CanvasScaler>();
        canvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        canvasScaler.referenceResolution = new Vector2(1920f, 1080f);
        canvasScaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

        UiGameObject.AddComponent<GraphicRaycaster>();

        Object.DontDestroyOnLoad(UiGameObject);

        var uiGroup = new ComponentGroup();

        _connectGroup = new ComponentGroup(false);

        _connectInterface = new ConnectInterface(
            _modSettings,
            _connectGroup
        );

        _connectFocus = new PanelFocus(_connectGroup, true, () => _connectBackButton, GoBackInMultiplayerMenu);
        _connectInterface.PageOpened += item => _connectFocus.FocusNext(item);

        _hostInterface = new HostInterface();
        _hostInterface.KickEvent += id => RequestKickEvent?.Invoke(id);
        _hostInterface.PermissionEvent += (id, isAllowed) => RequestPermissionEvent?.Invoke(id, isAllowed);

        var inGameGroup = new ComponentGroup(parent: uiGroup);

        InGameGroup = inGameGroup;

        var infoBoxGroup = new ComponentGroup(parent: inGameGroup);

        InternalChatBox = new ChatBox(infoBoxGroup, _modSettings);
        ItemPopups = new ItemPopups(infoBoxGroup);
        HealthList = new HealthList(infoBoxGroup);
        EmoteWheel = new EmoteWheel(infoBoxGroup);

        var pingGroup = new ComponentGroup(parent: inGameGroup);

        _pingInterface = new PingInterface(
            pingGroup,
            _modSettings,
            _netClient
        );

        // Register callbacks to make sure the UI is hidden and shown at correct times
        On.UIManager.SetState += (orig, self, state) => {
            orig(self, state);

            _hostInterface.SetPaused(state == UIState.PAUSED);

            if (state == UIState.PAUSED) {
                inGameGroup.SetActive(false);
            } else {
                // Only show chat box UI in gameplay scenes
                if (!SceneUtil.IsNonGameplayScene(SceneUtil.GetCurrentSceneName())) {
                    inGameGroup.SetActive(true);
                }
            }
        };
        UnityEngine.SceneManagement.SceneManager.activeSceneChanged += (_, newScene) => {
            var isNonGamePlayScene = SceneUtil.IsNonGameplayScene(newScene.name);
            
            eventSystem.enabled = !isNonGamePlayScene;
            inGameGroup.SetActive(!isNonGamePlayScene);

            if (newScene.name == MainMenuScene) {
                // It was about the game that ended
                _waitingChatText = null;
            }
        };

        ModHooks.LanguageGetHook += (key, sheet, orig) => {
            if (key == "StartMultiplayerBtn" && sheet == "MainMenu") {
                return CoopText.Pick("Multiplayer", "멀티플레이");
            }
            
            if (key == "MODAL_PROGRESS" && sheet == "MainMenu" && _netClient.IsConnected) {
                return CoopText.Pick("You will be disconnected", "연결이 종료됩니다");
            }

            return orig;
        };
        
        On.UIManager.UIGoToMainMenu += (orig, self) => {
            // The button for going back leads here from the save slots. Without this, the next game without multiplayer
            // would be hosted
            if (IsInHybridLobby) LeaveHybridLobby();
            else EndSaveSlotSelection(false);

            orig(self);

            TryAddMultiplayerScreen();
        };

        SteamLobby.JoinHostRequested += (steamId, pin) => {
            _pendingSteamHost = (steamId, pin);
            _pendingSteamError = null;
            HandlePendingSteamJoin();
        };
        SteamLobby.JoinFailed += message => {
            _pendingSteamHost = null;
            _pendingSteamError = message;
            HandlePendingSteamJoin();
        };
        SteamLobby.Initialize();
        MonoBehaviourUtil.Instance.OnUpdateEvent += ShowWaitingChatTexts;
        
        TryAddMultiplayerScreen();

        _connectInterface.HostRequested += () => {
            _pendingSteamHost = null;
            _pendingSteamError = null;
        };

        _connectInterface.StartHostButtonPressed += (username, port, hostMode, routerPort) => {
            if (ModServerManager.IsHybridHostMode(hostMode)) {
                try {
                    RequestServerStartHostEvent?.Invoke(port, hostMode, routerPort);
                    OpenHybridLobby(true);
                    RequestClientConnectEvent?.Invoke(LocalhostAddress, port, username, true);
                } catch (Exception e) {
                    Logger.Error($"Could not open HybridCoop lobby:\n{e}");
                    LeaveHybridLobby();
                    RequestServerStopHostEvent?.Invoke();
                    _connectInterface.ShowError(CoopText.Pick("Unable to host a co-op game.", "코옵 방을 만들 수 없습니다."));
                }
                return;
            }

            if (_soloConnectOverlayOpen || EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession) {
                // Solo-signpost in-game overlay only supports HybridCoop rooms; never open Main Menu's
                // save slot selector mid-gameplay (which would hide the overlay and softlock controls).
                routerPort?.Close();
                _connectInterface.ShowError(CoopText.Pick(
                    "Trial of Rivals requires hosting via Steam Friends (HybridCoop).",
                    "결투의 시련은 Steam 친구(HybridCoop) 방 만들기로만 열 수 있습니다."));
                return;
            }

            OpenSaveSlotSelection(saveSelected => {
                if (!saveSelected) {
                    routerPort?.Close();
                    CoopHost.Current?.Stop();
                    return;
                }

                try {
                    RequestServerStartHostEvent?.Invoke(port, hostMode, routerPort);
                } catch (Exception e) {
                    // The game loads the save already, so without this the player would think that friends can join
                    Logger.Error($"Could not start hosting:\n{e}");
                    InternalChatBox.AddMessage(CoopText.Pick("Could not start hosting, so nobody can join. Quit to the menu and host again.", "방을 만들 수 없습니다. 메인 메뉴에서 다시 시도하세요."));
                    CoopHost.Current?.Stop();
                    return;
                }

                RequestClientConnectEvent?.Invoke(LocalhostAddress, port, username, true);
                CoopHost.Current?.OnHosting(port);
            });
        };
        _connectInterface.LobbyProfilePressed += () => {
            if (IsInHybridLobby && !_hybridLobby.LocalReady && !IsSelectingSaveSlot)
                OpenSaveSlotSelection(dedicatedProfile: true);
        };
        _connectInterface.LobbyStartPressed += () => _hybridLobby?.TryStartGame();

        _connectInterface.StartLocalCoop = () => {
            if (_soloConnectOverlayOpen || EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession) {
                return CoopText.Pick(
                    "Local co-op is only available from the main menu.",
                    "로컬 협동은 메인 메뉴에서만 시작할 수 있습니다.");
            }
            return StartLocalCoop?.Invoke();
        };
        _connectInterface.ConnectButtonPressed += (address, port, username) => {
            RequestClientConnectEvent?.Invoke(address, port, username, false);
        };
        _connectInterface.JoinCancelled += () => RequestClientCancelConnectEvent?.Invoke();

        On.UIManager.ReturnToMainMenu += (orig, self) => {
            RequestClientDisconnectEvent?.Invoke();
            RequestServerStopHostEvent?.Invoke();
            
            return orig(self);
        };

        // Hook to make sure that after game completion cutscenes we do not head to the main menu, but stay hosting/
        // connected to the server. Otherwise, if the host would go to the main menu, every other player would be
        // disconnected
        On.CutsceneHelper.DoSceneLoad += (orig, self) => {
            if (!_netClient.IsConnected) {
                orig(self);
                return;
            }

            var sceneName = self.gameObject.scene.name;
            
            Logger.Debug($"DoSceneLoad of CutsceneHelper for next scene type: {self.nextSceneType}, scene name: {sceneName}");

            var toMainMenu = self.nextSceneType.Equals(CutsceneHelper.NextScene.MainMenu) 
                             || self.nextSceneType.Equals(CutsceneHelper.NextScene.MainMenuNoSave);
            if (self.nextSceneType.Equals(CutsceneHelper.NextScene.PermaDeathUnlock)) {
                toMainMenu |= GM.GetStatusRecordInt("RecPermadeathMode") != 0;
            }

            if (toMainMenu) {
                if (PlayerData.instance.GetInt("permadeathMode") != 0) {
                    // We are running Steel Soul mode, so we disconnect and go to main menu instead of reloading to
                    // the last save point
                    Logger.Debug("  NextSceneType is main menu, disconnecting because of Steel Soul");
                    
                    RequestClientDisconnectEvent?.Invoke();
                    RequestServerStopHostEvent?.Invoke();
                    
                    orig(self);
                    return;
                }
                
                Logger.Debug("  NextSceneType is main menu, transitioning to last save point instead");
                
                GameManager.instance.ContinueGame();
                return;
            }

            orig(self);
        };
    }
    
    /// <summary>
    /// Join the game that this computer hosts for local co-op.
    /// </summary>
    /// <param name="port">The port of the server.</param>
    /// <param name="username">The name of the player.</param>
    public void JoinLocalGame(int port, string username) =>
        RequestClientConnectEvent?.Invoke(LocalhostAddress, port, username, false);

    /// <summary>
    /// Enter the game with the current PlayerData from the multiplayer menu. This assumes that the PlayerData
    /// instance is populated with values already.
    /// </summary>
    public void EnterGameFromMultiplayerMenu(bool newGame) {
        IH.StopUIInput();

        _connectGroup.SetActive(false);

        UM.uiAudioPlayer.PlayStartGame();
        if (MenuStyles.Instance) {
            MenuStyles.Instance.StopAudio();
        }

        if (newGame) {
            Logger.Debug("Entering game from MP menu for new game");
            GM.StartCoroutine(GM.RunStartNewGame());
        } else {
            Logger.Debug("Entering game from MP menu for a continued game");

            // Until the opening credits were shown, the game takes away control in the first room and only gives it back to
            // players who fall into it. Whether they were shown is not stored in the host's world, so players who left in
            // that room could not move after joining again
            PlayerData.instance.SetBool("openingCreditsPlayed", true);

            GM.ContinueGame();
        }
    }
    
    /// <summary>
    /// Return to the main menu from in-game. Used whenever the player disconnects from the current server.
    /// When <paramref name="saveProgress"/> is true, persists the player's progress since the last bench
    /// after disconnecting and restoring any temporary Trial loadout.
    /// </summary>
    public void ReturnToMainMenuFromGame(bool saveProgress = false) {
        IH.StopUIInput();

        var saveMode = saveProgress
            ? GameManager.ReturnToMainMenuSaveModes.SaveAndContinueOnFail
            : GameManager.ReturnToMainMenuSaveModes.DontSave;
        UM.StartCoroutine(GM.ReturnToMainMenu(
            saveMode,
            _ => {
                IH.StartUIInput();
                UM.returnMainMenuPrompt.HighlightDefault();
            }
        ));
    }

    /// <summary>
    /// Leave save slot selection, go back to the multiplayer menu and show why the connection ended.
    /// </summary>
    /// <param name="message">The reason to show in the multiplayer menu.</param>
    public void ReturnToMultiplayerMenuFromSaveSelection(string message) {
        EndSaveSlotSelection(false);
        UM.StartCoroutine(ReturnToMultiplayerMenuRoutine(message));
    }

    private IEnumerator ReturnToMultiplayerMenuRoutine(string message) {
        while (_isOpeningSaveMenu || _isOpeningMultiplayerMenu) {
            yield return null;
        }

        if (SceneUtil.GetCurrentSceneName() != MainMenuScene) {
            yield break;
        }

        if (!IsMultiplayerMenuOpen()) {
            yield return UM.StartCoroutine(GoToMultiplayerMenu());
        }

        _connectInterface.ShowError(message);
    }

    /// <summary>
    /// Open the save slot selection screen (from the multiplayer connect menu) and execute the given callback when
    /// a save is selected.
    /// </summary>
    /// <param name="callback">The action to execute when save slot selection is finished. The boolean parameter
    /// indicates whether a save slot is selected (true) or the back button was pressed (false). Can be null, in which
    /// case no callback is executed.</param>
    /// <param name="dedicatedProfile">Whether to show the HybridCoop profile store.</param>
    public void OpenSaveSlotSelection(Action<bool> callback = null, bool dedicatedProfile = false) {
        EndSaveSlotSelection(false);

        if (dedicatedProfile) {
            _dedicatedProfileSelection = HybridCoopManager.Instance?.SaveManager
                ?? throw new InvalidOperationException("HybridCoop profile storage is unavailable.");
            _dedicatedProfileSelection.BeginProfileSelection();
            ClearProfileSlotCache();
        }

        _saveSlotSelectedAction = callback ?? (_ => { });

        On.GameManager.StartNewGame += OnStartNewGame;
        On.GameManager.ContinueGame += OnContinueGame;

        UM.StartCoroutine(GoToSaveMenu());
    }

    /// <summary>
    /// Finish the selection and restore the profile screen before starting or cancelling multiplayer.
    /// </summary>
    /// <param name="saveSelected">Whether a save slot was selected.</param>
    private void EndSaveSlotSelection(bool saveSelected) {
        if (_saveSlotSelectedAction == null) {
            return;
        }

        var action = _saveSlotSelectedAction;
        _saveSlotSelectedAction = null;
        _restoreProfileTitle?.Invoke();
        _restoreProfileTitle = null;
        if (_dedicatedProfileSelection != null) {
            _dedicatedProfileSelection.FinishProfileSelection(saveSelected);
            ClearProfileSlotCache();
        }
        _dedicatedProfileSelection = null;

        On.GameManager.StartNewGame -= OnStartNewGame;
        On.GameManager.ContinueGame -= OnContinueGame;

        if (_saveBackTrigger) {
            _saveBackTrigger.triggers = _originalBackTriggers;
        }

        _saveBackTrigger = null;

        action.Invoke(saveSelected);
    }
    
    /// <summary>
    /// Callback method for when a new game is started. This is used to check when to start a hosted server from
    /// the save menu.
    /// </summary>
    private void OnStartNewGame(On.GameManager.orig_StartNewGame orig, GameManager self, bool permaDeathMode, bool bossRushMode) {
        if (_dedicatedProfileSelection != null && !_dedicatedProfileSelection.TryPrepareNewProfile(self.profileID)) {
            ReturnToMultiplayerMenuFromSaveSelection(CoopText.Pick(
                "Could not reset this co-op profile. Check save folder access and choose the profile again.",
                "코옵 프로필을 초기화할 수 없습니다. 저장 폴더의 접근 권한을 확인하고 다시 선택하세요."));
            return;
        }
        if (DeferHybridLobbyGame(() => self.StartNewGame(permaDeathMode, bossRushMode))) return;
        orig(self, permaDeathMode, bossRushMode);
        EndSaveSlotSelection(true);
    }

    /// <summary>
    /// Callback method for when a save file is continued. This is used to check when to start a hosted server from
    /// the save menu.
    /// </summary>
    private void OnContinueGame(On.GameManager.orig_ContinueGame orig, GameManager self) {
        if (_dedicatedProfileSelection?.MetadataLoadFailed == true) {
            ReturnToMultiplayerMenuFromSaveSelection(CoopText.Pick(
                "Could not read this co-op profile. Check save folder access and choose the profile again.",
                "코옵 프로필을 읽을 수 없습니다. 저장 폴더의 접근 권한을 확인하고 다시 선택하세요."));
            return;
        }
        if (DeferHybridLobbyGame(self.ContinueGame)) return;
        orig(self);
        EndSaveSlotSelection(true);
    }

    internal void OpenHybridLobby(bool hosting) {
        if (_hybridLobby == null) {
            _hybridLobby = HybridCoopManager.Instance.Lobby;
            _hybridLobby.Changed += RefreshHybridLobby;
        }
        _hybridLobby.Open(hosting, EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.PendingMenuLaunch);
        if (_soloConnectOverlayOpen || EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession) {
            // Player is already in-game via the Colosseum solo signpost (Trial-Only session):
            // skip co-op profile selection regardless of ConnectEvent callback order, keep the invite/waiting
            // HUD visible, and auto-launch straight into the Trial Prep Room once the partner is ready.
            _connectGroup?.SetActive(true);
            _hybridLobby.AutoStartWhenPartnerReady = hosting;
            _hybridLobby.SetReady(() => {
                BeginLobbyEntry();
                CloseSoloConnectOverlay();
            });
        }
        ShowHybridLobbyPage();
    }

    private void ShowHybridLobbyPage() {
        _connectInterface.ShowHybridLobby(_hybridLobby.IsHosting ? _hybridLobbyCode : null);
        RefreshHybridLobby();
    }

    private void RefreshHybridLobby() {
        if (IsInHybridLobby) {
            _connectInterface.SetHybridLobbyState(_hybridLobby.IsHosting, _hybridLobby.PartnerPresent,
                _hybridLobby.LocalReady, _hybridLobby.PartnerReady, _hybridLobby.CanStart, _hybridLobby.PartnerWantsTrial);
        }
    }

    private void BeginLobbyEntry() {
        EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.PendingMenuLaunch = false;
        if (_hybridLobby.LocalWantsTrial) {
            HybridCoopManager.Instance?.TrialOfRivals?.BeginLobbyLaunch(_hybridLobby.PartnerWantsTrial);
        }
    }

    private bool DeferHybridLobbyGame(Action enterGame) {
        if (!IsInHybridLobby || _dedicatedProfileSelection == null) return false;
        EndSaveSlotSelection(true);
        UM.StartCoroutine(ReadyHybridLobby(enterGame));
        return true;
    }

    private IEnumerator ReadyHybridLobby(Action enterGame) {
        yield return GoToMultiplayerMenu();
        if (!IsInHybridLobby) yield break;
        _hybridLobby.SetReady(() => {
            BeginLobbyEntry();
            IH.StopUIInput();
            _connectGroup.SetActive(false);
            UM.uiAudioPlayer.PlayStartGame();
            if (MenuStyles.Instance) MenuStyles.Instance.StopAudio();
            enterGame();
        });
    }

    private void LeaveHybridLobby() {
        if (!IsInHybridLobby) return;
        bool hosting = _hybridLobby.IsHosting;
        ClearHybridLobby();
        RequestClientDisconnectEvent?.Invoke();
        if (hosting) RequestServerStopHostEvent?.Invoke();
        _connectInterface.ShowHomePage();
    }

    private void ClearHybridLobby() {
        if (!IsInHybridLobby) return;
        _hybridLobby.Reset();
        EndSaveSlotSelection(false);
        HybridCoopManager.Instance?.SaveManager.ClearPendingProfile();
        ClearProfileSlotCache();
    }

    /// <summary>
    /// Try to add the "Start Multiplayer" button and multiplayer menu screen to the main menu. Will not add the button
    /// or screen if they already exist.
    /// </summary>
    private void TryAddMultiplayerScreen() {
        if (!UM || !UM.mainMenuButtons || !UM.mainMenuButtons.startButton) {
            return;
        }

        var btnParent = UM.mainMenuButtons.gameObject;
        if (!btnParent) {
            return;
        }

        var startMultiBtn = btnParent.FindGameObjectInChildren("StartMultiplayerButton");
        if (startMultiBtn) {
            FixMultiplayerButtonNavigation(startMultiBtn);
            
            return;
        }

        var startGameBtn = UM.mainMenuButtons.startButton.gameObject;
        if (!startGameBtn) {
            return;
        }

        startMultiBtn = Object.Instantiate(startGameBtn, btnParent.transform);
        if (!startMultiBtn) {
            return;
        }

        startMultiBtn.name = "StartMultiplayerButton";
        startMultiBtn.transform.SetSiblingIndex(1);

        var autoLocalize = startMultiBtn.GetComponent<AutoLocalizeTextUI>();
        if (autoLocalize) {
            autoLocalize.textKey = "StartMultiplayerBtn";
            autoLocalize.RefreshTextFromLocalization();
        }

        var eventTrigger = startMultiBtn.GetComponent<EventTrigger>();
        if (!eventTrigger) {
            eventTrigger = startMultiBtn.AddComponent<EventTrigger>();
        }
        eventTrigger.triggers.Clear();
        
        ChangeBtnTriggers(eventTrigger, () => UM.StartCoroutine(GoToMultiplayerMenu()));
        
        // Fix navigation now and when the IH can accept input again
        FixMultiplayerButtonNavigation(startMultiBtn);
        
        UM.StartCoroutine(WaitForInput());
        IEnumerator WaitForInput() {
            yield return new WaitUntil(() => IH.acceptingInput);
            
            FixMultiplayerButtonNavigation(startMultiBtn);   
        }
        
        _connectMenu = MenuUtils.CreateMenuBuilder("HKMP").AddControls(
            new SingleContentLayout(
                new AnchoredPosition(
                    new Vector2(0.5f, 0.5f), 
                    new Vector2(0.5f, 0.5f), 
                    new Vector2(0.0f, -64f)
                )
            ),
            c => {
                Action<MenuSelectable> returnAction = _ => GoBackInMultiplayerMenu();
                c.AddMenuButton("BackButton", new MenuButtonConfig {
                    Label = GameLanguage.Get("NAV_BACK", "MainMenu"),
                    CancelAction = returnAction,
                    SubmitAction = returnAction,
                    Proceed = true
                }, out _connectBackButton);
            }
        ).Build();
    }

    /// <summary>
    /// Go back to the first page of the multiplayer menu, or to the main menu if that is open already.
    /// </summary>
    private void GoBackInMultiplayerMenu() {
        // Prevent same-frame double invocation when both PanelFocus (Cancel) and OnSoloOverlayUpdate (Escape) fire.
        if (_lastBackFrame == Time.frameCount) return;
        _lastBackFrame = Time.frameCount;

        if (IsInHybridLobby) {
            LeaveHybridLobby();
            return;
        }

        // There is only one back button, also for the other pages of the panel
        if (_connectInterface.GoBack()) {
            return;
        }

        // Otherwise the game would suddenly start while the player does something else
        _connectInterface.CancelJoin();
        _pendingSteamHost = null;
        _pendingSteamError = null;
        EndTrialOnlySessionFlag();

        if (_soloConnectOverlayOpen) {
            CloseSoloConnectOverlay();
            return;
        }

        UM.StartCoroutine(UM.HideCurrentMenu());
        UM.UIGoToMainMenu();

        _connectGroup.SetActive(false);
    }
    
    /// <summary>
    /// Fix the navigation for the multiplayer button that is added to the main menu.
    /// </summary>
    /// <param name="multiBtnObject">The game object for the multiplayer button.</param>
    private void FixMultiplayerButtonNavigation(GameObject multiBtnObject) {
        // Fix navigation for buttons
        var startMultiBtnMenuBtn = multiBtnObject.GetComponent<MenuButton>();
        if (startMultiBtnMenuBtn) {
            var nav = UM.mainMenuButtons.startButton.navigation;
            nav.selectOnDown = startMultiBtnMenuBtn;
            UM.mainMenuButtons.startButton.navigation = nav;

            nav = UM.mainMenuButtons.optionsButton.navigation;
            nav.selectOnUp = startMultiBtnMenuBtn;
            UM.mainMenuButtons.optionsButton.navigation = nav;

            nav = startMultiBtnMenuBtn.navigation;
            nav.selectOnUp = UM.mainMenuButtons.startButton;
            startMultiBtnMenuBtn.navigation = nav;
        }
    }

    /// <summary>
    /// Coroutine to go to the multiplayer menu of the main menu. 
    /// </summary>
    private IEnumerator GoToMultiplayerMenu() {
        _isOpeningMultiplayerMenu = true;
        IH.StopUIInput();

        if (UM.menuState == MainMenuState.MAIN_MENU) {
            UM.StartCoroutine(ReflectionHelper.CallMethod<UIManager, IEnumerator>(UM, "FadeOutSprite", UM.gameTitle));
            UM.subtitleFSM.SendEvent("FADE OUT");
            yield return UM.StartCoroutine(UM.FadeOutCanvasGroup(UM.mainMenuScreen));
        } else if (UM.menuState == MainMenuState.SAVE_PROFILES) {
            yield return UM.StartCoroutine(UM.HideSaveProfileMenu());
        } else if (UM.menuState != MainMenuState.DYNAMIC_MENU || UM.currentDynamicMenu != _connectMenu) {
            yield return UM.StartCoroutine(UM.HideCurrentMenu());
        }
        
        IH.StartUIInput();

        yield return UM.StartCoroutine(UM.ShowMenu(_connectMenu));

        UM.currentDynamicMenu = _connectMenu;
        UM.menuState = MainMenuState.DYNAMIC_MENU;

        if (IsInHybridLobby) ShowHybridLobbyPage();
        else _connectInterface.ShowHomePage();
        _connectGroup.SetActive(true);
        _isOpeningMultiplayerMenu = false;
    }

    /// <summary>
    /// Join the host that the player chose through Steam, or show why that is not possible. In a game, this uses the chat.
    /// Otherwise, it happens in the multiplayer menu as soon as that can be opened.
    /// </summary>
    private void HandlePendingSteamJoin() {
        if (_netClient.IsConnected) {
            _waitingChatText = _pendingSteamError ?? ConnectTexts.LeaveFirst;
            _pendingSteamHost = null;
            _pendingSteamError = null;
            return;
        }

        if (UM && !SceneUtil.IsNonGameplayScene(SceneUtil.GetCurrentSceneName())) {
            if (_pendingSteamError != null) {
                _waitingChatText = _pendingSteamError;
                _pendingSteamError = null;
                return;
            }

            _waitingChatText = CoopText.Pick("Quit to the main menu to join your friend.", "친구와 합류하려면 메인 메뉴로 돌아가세요.");
        }

        if (!_isWaitingForMenu) {
            _isWaitingForMenu = true;
            MonoBehaviourUtil.Instance.StartCoroutine(WaitForMenuRoutine());
        }
    }

    /// <summary>
    /// Wait until the multiplayer menu is open or can be opened, for what the player chose through Steam.
    /// </summary>
    private IEnumerator WaitForMenuRoutine() {
        var readyTime = 0f;

        while (_pendingSteamHost != null || _pendingSteamError != null) {
            if (_netClient.IsConnected) {
                // The player joined or hosted another game in the meantime
                HandlePendingSteamJoin();
                break;
            }

            var isOpen = IsMultiplayerMenuOpen();
            readyTime = CanOpenMultiplayerMenu() ? readyTime + Time.unscaledDeltaTime : 0f;

            // Only another game replaces the one that we are connecting to, a message about a failed one waits
            var canTake = _connectInterface.CanJoin && (_pendingSteamHost != null || !_connectInterface.IsConnecting);
            if (canTake && (isOpen || readyTime >= MenuReadyTime)) {
                var host = _pendingSteamHost;
                var error = _pendingSteamError;
                _pendingSteamHost = null;
                _pendingSteamError = null;
                readyTime = 0f;

                // Replace a join that is already running
                _connectInterface.CancelJoin();

                if (!isOpen) {
                    // The player may have been choosing a save slot for hosting
                    EndSaveSlotSelection(false);

                    yield return GoToMultiplayerMenu();
                }

                if (host != null) {
                    _connectInterface.JoinSteamHost(host.Value.SteamId, host.Value.Pin);
                } else {
                    _connectInterface.ShowError(error);
                }
            }

            yield return null;
        }

        _isWaitingForMenu = false;
    }

    /// <summary>
    /// Whether the multiplayer menu is completely shown.
    /// </summary>
    private bool IsMultiplayerMenuOpen() =>
        UM && _connectMenu && !_isOpeningMultiplayerMenu && _connectGroup.IsActive() &&
        UM.menuState == MainMenuState.DYNAMIC_MENU && UM.currentDynamicMenu == _connectMenu;

    /// <summary>
    /// Whether the main menu or the save slots are shown, from where the multiplayer menu can be opened.
    /// </summary>
    private bool CanOpenMultiplayerMenu() =>
        UM && _connectMenu && !_isOpeningMultiplayerMenu && IH && IH.acceptingInput &&
        SceneUtil.GetCurrentSceneName() == MainMenuScene &&
        UM.uiState is not (UIState.LOADING or UIState.CUTSCENE or UIState.PLAYING or UIState.PAUSED) &&
        UM.menuState is MainMenuState.MAIN_MENU or MainMenuState.SAVE_PROFILES;

    /// <summary>
    /// Show the texts that the player should not miss, as soon as the chat can be seen. A message disappears after some seconds,
    /// also while the game loads, in the pause menu, and while the player is in another window to invite somebody.
    /// </summary>
    private void ShowWaitingChatTexts() {
        if (!InGameGroup.IsActive() || !Application.isFocused) {
            return;
        }

        var hostMessage = SteamLobby.TakeHostMessage();
        if (hostMessage != null) {
            AddChatLines(hostMessage);
        }

        if (_waitingChatText != null) {
            var waitingText = _waitingChatText;
            _waitingChatText = null;
            AddChatLines(waitingText);
        }
    }

    /// <summary>
    /// Show a text in the chat, which has one message for each line.
    /// </summary>
    private static void AddChatLines(string text) {
        foreach (var line in text.Split('\n')) {
            InternalChatBox.AddMessage(line);
        }
    }

    /// <summary>
    /// Coroutine to go to the saves menu from the multiplayer menu. Used whenever the user selects to host a server.
    /// </summary>
    private IEnumerator GoToSaveMenu() {
        _isOpeningSaveMenu = true;
        try {
            _connectGroup.SetActive(false);

            yield return UM.HideCurrentMenu();

            // The game does not know our menu, so it would hide it again, and take input before the save slots are completely shown.
            // Choosing an empty slot in that time showed the modes of a new game on top of the save slots
            UM.menuState = MainMenuState.SAVE_PROFILES;
            yield return UM.GoToProfileMenu();
        } finally {
            _isOpeningSaveMenu = false;
        }

        if (_saveSlotSelectedAction == null) {
            // The player went back already
            yield break;
        }

        if (_dedicatedProfileSelection != null) SetCoopProfileTitle();

        var saveProfilesBackBtn = UM.saveProfileControls.gameObject.FindGameObjectInChildren("BackButton");
        if (!saveProfilesBackBtn) {
            Logger.Info("saveProfilesBackBtn is null");
            yield break;
        }

        _saveBackTrigger = saveProfilesBackBtn.GetComponent<EventTrigger>();
        _originalBackTriggers = _saveBackTrigger.triggers;

        _saveBackTrigger.triggers = [];
        ChangeBtnTriggers(_saveBackTrigger, () => {
            EndSaveSlotSelection(false);

            UM.StartCoroutine(GoToMultiplayerMenu());
        });
    }

    private void SetCoopProfileTitle() {
        string title = CoopText.Pick("HybridCoop profiles", "HybridCoop 프로필 선택");
        var group = UM.saveProfileTitle;
        if (!group) return;

        var tmp = group.GetComponentInChildren<ProfileTitleText>(true);
        if (tmp) {
            string original = tmp.text;
            _restoreProfileTitle = () => { if (tmp) tmp.text = original; };
            tmp.text = title;
            return;
        }

        var text = group.GetComponentInChildren<Text>(true);
        if (!text) return;
        string originalText = text.text;
        _restoreProfileTitle = () => { if (text) text.text = originalText; };
        text.text = title;
    }

    private static void ClearProfileSlotCache() {
        if (!UM) return;
        foreach (var slot in new[] { UM.slotOne, UM.slotTwo, UM.slotThree, UM.slotFour }) {
            if (slot) slot.ClearCache();
        }
    }

    /// <summary>
    /// Change the triggers on a button with the given event trigger.
    /// </summary>
    /// <param name="eventTrigger">The event trigger of the button to change.</param>
    /// <param name="action">The action that should be executed whenever the button is triggered.</param>
    private void ChangeBtnTriggers(EventTrigger eventTrigger, Action action) {
        var entry = new EventTrigger.Entry {
            eventID = EventTriggerType.Submit
        };
        entry.callback.AddListener(_ => action.Invoke());
        eventTrigger.triggers.Add(entry);
        
        var entry2 = new EventTrigger.Entry {
            eventID = EventTriggerType.PointerClick
        };
        entry2.callback.AddListener(_ => action.Invoke());
        eventTrigger.triggers.Add(entry2);
    }
    
    #region Internal UI manager methods

    /// <summary>
    /// Callback method for when we start hosting.
    /// </summary>
    /// <param name="joinCode">The code for joining, or null if players connect with the IP address and port.</param>
    /// <param name="hasSteam">Whether friends can be invited through Steam.</param>
    /// <param name="isInternet">Whether the code has the IP address of the host in it.</param>
    /// <param name="hybridRoom">Whether this room uses the two-player co-op lobby.</param>
    public void OnHostingStarted(string joinCode, bool hasSteam, bool isInternet, bool hybridRoom) {
        if (CoopHost.Current != null) {
            // There is nobody to invite, allow or kick with local co-op
            return;
        }

        _hostInterface.OnHostingStarted(joinCode, hasSteam);
        if (hybridRoom) {
            _hybridLobbyCode = joinCode;
            return;
        }

        if (isInternet) {
            InternalChatBox.AddMessage(CoopText.Pick("You are hosting! Pause the game to copy your join code. Your IP address is in it,", "방을 만들었습니다. 일시 정지 메뉴에서 복사한 참가 코드에 IP 주소가 포함되므로"));
            InternalChatBox.AddMessage(CoopText.Pick("so only give it to friends. If Windows asks about the firewall, press Allow.", "친구에게만 공유하세요."));
        } else if (joinCode != null) {
            InternalChatBox.AddMessage(CoopText.Pick("You are hosting! Pause the game to invite friends or copy your join code.", "방을 만들었습니다. 일시 정지 메뉴에서 친구를 초대하거나 참가 코드를 복사하세요."));
        }
    }

    /// <summary>
    /// Callback method for when we stop hosting.
    /// </summary>
    public void OnHostingStopped() {
        _hostInterface.OnHostingStopped();
        _hybridLobbyCode = null;
        if (IsInHybridLobby && _hybridLobby.IsHosting) {
            ClearHybridLobby();
            if (IsMultiplayerMenuOpen()) _connectInterface.ShowHomePage();
        }
        if (EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession) {
            EndTrialOnlySessionFlag();
            CloseSoloConnectOverlay();
        }
    }

    /// <summary>
    /// Callback method for when the client successfully connects.
    /// </summary>
    public void OnSuccessfulConnect() {
        // Keep the solo signpost overlay open for HybridCoop / Trial-Only sessions even if ConnectEvent
        // invokes OnSuccessfulConnect() before ClientManager.OnClientConnect() opens the Hybrid lobby!
        if (!IsInHybridLobby && !EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession) {
            CloseSoloConnectOverlay();
        }
        _connectInterface.OnSuccessfulConnect();
        _pingInterface.SetEnabled(true);
    }

    /// <summary>
    /// Callback method for when the client fails to connect.
    /// </summary>
    /// <param name="result">The result of the failed connection.</param>
    public void OnFailedConnect(ConnectionFailedResult result) {
        if (IsInHybridLobby && _hybridLobby.IsHosting) LeaveHybridLobby();
        _connectInterface.OnFailedConnect(result);
    }

    /// <summary>
    /// Callback method for when the client disconnects.
    /// </summary>
    public void OnClientDisconnect() {
        bool stopHosting = IsInHybridLobby && _hybridLobby.IsHosting;
        ClearHybridLobby();
        EndTrialOnlySessionFlag();
        if (_soloConnectOverlayOpen) {
            CloseSoloConnectOverlay();
        }
        if (stopHosting) RequestServerStopHostEvent?.Invoke();
        _connectInterface.OnClientDisconnect();
        _pingInterface.SetEnabled(false);
    }

    #endregion

    #region IUiManager methods

    /// <inheritdoc />
    public void DisableTeamSelection() {
    }

    /// <inheritdoc />
    public void EnableTeamSelection() {
    }

    /// <inheritdoc />
    public void DisableSkinSelection() {
        // SettingsInterface.OnAddonSetSkinSelection(false);
    }

    /// <inheritdoc />
    public void EnableSkinSelection() {
        // SettingsInterface.OnAddonSetSkinSelection(true);
    }

    #endregion
}
