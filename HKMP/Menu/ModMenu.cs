using CoopText = Hkmp.Ui.CoopText;
// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using Hkmp.Game;
using Hkmp.Game.Client;
using Hkmp.Game.Server;
using Hkmp.Game.Settings;
using Hkmp.Networking.Client;
using Hkmp.Util;
using Modding;
using Modding.Menu;
using Modding.Menu.Components;
using Modding.Menu.Config;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Menu;

/// <summary>
/// Class for building the HKMP mod menu.
/// </summary>
internal class ModMenu {
    /// <summary>
    /// The time in seconds that a modified setting needs to be stopped being modified by the user before being
    /// applied.
    /// </summary>
    private const float SettingApplyDelay = 1.5f;

    /// <summary>
    /// The height of an entry in the rules menu, and in the damage menu, which has longer descriptions.
    /// </summary>
    private const float RuleHeight = 115f;
    private const float DamageHeight = 150f;

    /// <summary>
    /// The text for options that cannot change during a game.
    /// </summary>
    private static string NextHostText => CoopText.Pick("Starts the next time you host.", "다음 방부터 적용됩니다.");

    /// <summary>
    /// The text for rules that the local player may not change.
    /// </summary>
    private static string HostOnlyText => CoopText.Pick("Only the host can change them, or allow you to.", "호스트 또는 권한을 받은 동료만 변경할 수 있습니다.");

    /// <summary>
    /// The color of the values of options that cannot be changed.
    /// </summary>
    private static readonly Color ReadOnlyColor = new(0.6f, 0.6f, 0.6f);

    /// <summary>
    /// The options for saves, enemies and what happens to shared Geo when someone dies.
    /// </summary>
    private static string[] SavesNames => [CoopText.Pick("Host's World", "호스트 세계"), CoopText.Pick("Own Files", "개별 저장")];
    private static string[] EnemiesNames => [CoopText.Pick("Shared", "공유"), CoopText.Pick("Shared, Own Bosses", "보스만 개별"), CoopText.Pick("Own", "개별")];
    private static string[] DeathNames => [CoopText.Pick("Geo in Shade", "그림자에 보관"), CoopText.Pick("No Geo Lost", "지오 유지")];

    /// <summary>
    /// How many kinds of items are shared, for the entry that opens the page of Shared Items.
    /// </summary>
    private static string[] ItemsNames => [CoopText.Pick("Off", "끄기"), CoopText.Pick("Some", "일부"), CoopText.Pick("All", "전체")];

    /// <summary>
    /// The key in <see cref="_ruleOptions"/> of the option that turns every kind of shared item on or off.
    /// </summary>
    private const string AllItemsName = "AllItems";

    /// <summary>
    /// The order of the rules in the menu. Other rules come after these.
    /// </summary>
    private static readonly string[] RuleOrder = [
        nameof(ServerSettings.HasBossHealth),
        nameof(ServerSettings.StartNextToHost),
        nameof(ServerSettings.IsGeoShared),
        nameof(ServerSettings.KeepGeoOnDeath),
        nameof(ServerSettings.AreItemsShared),
        nameof(ServerSettings.IsEssenceShared),
        nameof(ServerSettings.IsPvpEnabled),
        nameof(ServerSettings.IsBodyDamageEnabled),
        nameof(ServerSettings.AllowParries),
        nameof(ServerSettings.AlwaysShowMapIcons),
        nameof(ServerSettings.OnlyBroadcastMapIconWithWaywardCompass),
        nameof(ServerSettings.DisplayNames),
        nameof(ServerSettings.ShowHealth),
        nameof(ServerSettings.AllowEmotes),
        nameof(ServerSettings.TeamsEnabled),
        nameof(ServerSettings.AllowSkins)
    ];

    /// <summary>
    /// The HKMP mod settings instance.
    /// </summary>
    private readonly ModSettings _modSettings;
    
    /// <summary>
    /// The client manager instance.
    /// </summary>
    private readonly ClientManager _clientManager;

    /// <summary>
    /// The server manager instance.
    /// </summary>
    private readonly ServerManager _serverManager;

    /// <summary>
    /// The net client instance.
    /// </summary>
    private readonly NetClient _netClient;

    /// <summary>
    /// List of callbacks that should be fired if the server settings change.
    /// </summary>
    private readonly List<Action<ServerSettings>> _serverSettingsChangedCallbacks;
    
    /// <summary>
    /// The top-level HKMP mod menu.
    /// </summary>
    private MenuScreen _hkmpMenu;
    /// <summary>
    /// The menu containing the client settings. Needs to be a static variable here to allow it to be accessed by
    /// lambdas and modified.
    /// </summary>
    private MenuScreen _clientSettingsMenu;

    /// <summary>
    /// The menu containing the server settings. Needs to be a static variable here to allow it to be accessed by
    /// lambdas and modified.
    /// </summary>
    private MenuScreen _serverSettingsMenu;

    /// <summary>
    /// The menu for the amounts of damage that players deal to each other.
    /// </summary>
    private MenuScreen _damageSettingsMenu;

    /// <summary>
    /// The button that opens the rules menu.
    /// </summary>
    private MenuButton _rulesButton;

    /// <summary>
    /// The option for which save files are used.
    /// </summary>
    private MenuOptionHorizontal _savesOption;

    /// <summary>
    /// The option for whether everyone fights the same enemies.
    /// </summary>
    private MenuOptionHorizontal _enemiesOption;

    /// <summary>
    /// The menu with buttons that change several rules at once.
    /// </summary>
    private MenuScreen _presetsMenu;

    /// <summary>
    /// The menu with the kinds of items that can be shared.
    /// </summary>
    private MenuScreen _itemsMenu;

    /// <summary>
    /// The texts below the buttons in the presets menu, with what they say before the button is pressed.
    /// </summary>
    private readonly Dictionary<Text, string> _presetTexts = new();

    /// <summary>
    /// The options of the rules by the name of the setting.
    /// </summary>
    private readonly Dictionary<string, MenuOptionHorizontal> _ruleOptions = new();

    /// <summary>
    /// The entries of the rules menu from top to bottom, and where the visible ones go.
    /// </summary>
    private readonly List<RectTransform> _ruleEntries = [];
    private readonly List<Vector2> _ruleEntryPositions = [];

    /// <summary>
    /// The part of the rules menu that scrolls, and its height with all entries.
    /// </summary>
    private RectTransform _rulesContent;
    private float _rulesContentHeight;

    /// <summary>
    /// The rules that the server sent last.
    /// </summary>
    private readonly ServerSettings _receivedServerSettings = new();

    /// <summary>
    /// Whether rules were changed in the menu and not sent to the server yet.
    /// </summary>
    private bool _hasUnsentRules;

    /// <summary>
    /// Whether the server that we are connected to uses the world of the host.
    /// </summary>
    private bool _isServerWorldShared;

    /// <summary>
    /// Which enemies the server that we are connected to shares.
    /// </summary>
    private EnemyMode _serverEnemyMode;

    /// <summary>
    /// Whether the server that we are connected to lets us change the rules. Until it says so, we may not.
    /// </summary>
    private bool _isAllowedToChangeRules;

    /// <summary>
    /// Whether the rules in the menu can be changed: those for the next time we host, or those of the server if it allows us.
    /// </summary>
    private bool CanChangeRules => !_netClient.IsConnected || _isAllowedToChangeRules;

    /// <summary>
    /// The page for choosing and adding skins.
    /// </summary>
    private readonly SkinMenu _skinMenu;

    /// <summary>
    /// A local copy of the server settings for modification through the menu that will be used to either network to
    /// the server or modify our own hosted servers.
    /// </summary>
    private ServerSettings _localServerSettings;

    /// <summary>
    /// Coroutine that delays applying new server settings until no more changes are made within a certain time period.
    /// </summary>
    private Coroutine _delayedApplyServerSettingsRoutine;

    /// <summary>
    /// Coroutine that delays applying the team setting until no more changes are made within a certain time period.
    /// </summary>
    private Coroutine _delayedApplyTeamRoutine;

    /// <summary>
    /// The horizontal option for changing teams.
    /// </summary>
    private MenuOptionHorizontal _teamHorizontalOption;
    
    /// <summary>
    /// Whether the horizontal option for changing teams is enabled (as in, whether the user can modify their team).
    /// </summary>
    private bool _teamHorizontalOptionEnabled;
    
    /// <summary>
    /// Constructs the mod menu class for HKMP.
    /// </summary>
    /// <param name="modSettings">The mod settings for HKMP.</param>
    /// <param name="clientManager">The client manager to register a callback for when server settings are updated.
    /// </param>
    /// <param name="serverManager">The server manager to get the initial server settings and update them if we are
    /// not connected to a server.</param>
    /// <param name="netClient">The net client to network changes to the server settings if we are connected to a
    /// server.</param>
    public ModMenu(
        ModSettings modSettings, 
        ClientManager clientManager, 
        ServerManager serverManager, 
        NetClient netClient
    ) {
        _modSettings = modSettings;
        _clientManager = clientManager;
        _serverManager = serverManager;
        _netClient = netClient;
        _skinMenu = new SkinMenu(clientManager.SkinManager, clientManager.SkinClient, clientManager.SkinPicker, modSettings);

        _serverSettingsChangedCallbacks = [];
    }

    /// <summary>
    /// Initialize the mod menu by registering hooks.
    /// </summary>
    public void Initialize() {
        _netClient.ConnectEvent += serverInfo => {
            _isServerWorldShared = serverInfo.ShareSaves;
            _serverEnemyMode = !serverInfo.FullSynchronisation ? EnemyMode.Own :
                serverInfo.OwnBosses ? EnemyMode.SharedOwnBosses : EnemyMode.Shared;
            _isAllowedToChangeRules = false;
            OnClientConnectionChange(true);
            UpdateModeOptions();
        };
        _netClient.DisconnectEvent += () => {
            OnClientConnectionChange(false);
            _hasUnsentRules = false;
            _isAllowedToChangeRules = false;

            // Show our own rules again instead of those of the server
            OnServerSettingsChanged(_serverManager.InternalServerSettings);
            UpdateModeOptions();
        };
        _clientManager.RulePermissionEvent += isAllowed => {
            _isAllowedToChangeRules = isAllowed;
            UpdateModeOptions();
        };
        _clientManager.TeamChangedEvent += team => {
            if (_teamHorizontalOption) {
                _teamHorizontalOption.SetOptionTo((int) team);
            }
        };
        _clientManager.ServerSettingsChangedEvent += newSettings => {
            if (newSettings.TeamsEnabled != _teamHorizontalOptionEnabled) {
                ModifyTeamHorizontalOption(newSettings.TeamsEnabled);
            }

            OnServerSettingsChanged(KeepUnsentRules(newSettings));
        };
    }

    /// <summary>
    /// Keep the rules that were changed in the menu while the server was still handling an earlier change. Otherwise,
    /// the update for the earlier change would undo them.
    /// </summary>
    /// <param name="newSettings">The server settings that the server sent.</param>
    /// <returns>The server settings to show.</returns>
    private ServerSettings KeepUnsentRules(ServerSettings newSettings) {
        var settings = new ServerSettings();
        settings.SetAllProperties(newSettings);

        if (_hasUnsentRules) {
            foreach (var prop in typeof(ServerSettings).GetProperties()) {
                var value = prop.GetValue(_localServerSettings);
                if (!value.Equals(prop.GetValue(_receivedServerSettings))) {
                    prop.SetValue(settings, value);
                }
            }
        }

        _receivedServerSettings.SetAllProperties(newSettings);
        return settings;
    }

    /// <summary>
    /// Show server settings that were not changed with the options in the menu.
    /// </summary>
    private void OnServerSettingsChanged(ServerSettings newSettings) {
        foreach (var action in _serverSettingsChangedCallbacks) {
            action.Invoke(newSettings);
        }

        UpdateGeoOptions();
    }

    /// <summary>
    /// Create the mod menu for HKMP. This consists of client-side settings (such as HUD elements and keybinds) and
    /// server settings.
    /// </summary>
    /// <param name="modListMenu">The MenuScreen for the mod list menu to return to.</param>
    /// <returns>The built HKMP menu screen.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the menu could not be created due to missing
    /// implementation for a type in the server settings.</exception>
    public MenuScreen CreateMenu(MenuScreen modListMenu) {
        var builder = MenuUtils.CreateMenuBuilderWithBackButton("HKMP", modListMenu, out _);

        builder.AddContent(
            RegularGridLayout.CreateVerticalLayout(150f),
            c => {
                c.AddMenuButton("Your Settings", new MenuButtonConfig {
                    Label = CoopText.Pick("Your Settings", "개인 설정"),
                    SubmitAction = _ => UIManager.instance.UIGoToDynamicMenu(_clientSettingsMenu),
                    Proceed = true,
                    CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(modListMenu),
                    Description = new DescriptionInfo {
                        Text = CoopText.Pick("Your skin, team, keys and what is shown on the screen", "스킨, 팀, 키 배치와 화면 표시를 설정합니다")
                    }
                });

                c.AddMenuButton("Game Rules", new MenuButtonConfig {
                    Label = CoopText.Pick("Game Rules", "게임 규칙"),
                    SubmitAction = _ => {
                        // These can also be changed in the multiplayer menu
                        UpdateModeOptions();
                        OpenAtTop(_serverSettingsMenu);
                    },
                    Proceed = true,
                    CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(modListMenu),
                    Description = new DescriptionInfo {
                        Text = CoopText.Pick("Saves, enemies, Geo, PvP and more. The host decides these.", "호스트가 저장 방식, 적, 지오, 대전 규칙을 정합니다")
                    }
                }, out _rulesButton);
            }
        );

        _hkmpMenu = builder.Build();

        _clientSettingsMenu = CreateClientSettingsMenu();
        _skinMenu.Create(_clientSettingsMenu);
        _serverSettingsMenu = CreateServerSettingsMenu();

        return _hkmpMenu;
    }

    /// <summary>
    /// Create the client settings menu.
    /// </summary>
    /// <returns>A <see cref="MenuScreen"/> for the client settings menu.</returns>
    private MenuScreen CreateClientSettingsMenu() {
        var builder = MenuUtils.CreateMenuBuilderWithBackButton(CoopText.Pick("Your Settings", "개인 설정"), _hkmpMenu, out var backButton);

        AddScrollingContent(
            builder, backButton, _hkmpMenu, 11, 112f, c => {
                c.AddHorizontalOption(
                    "TeamOption",
                    new HorizontalOptionConfig {
                        Options = Enum.GetNames(typeof(Team)).Select(CoopText.Rule).ToArray(),
                        Label = CoopText.Pick("Team", "팀"),
                        ApplySetting = (_, _) => { },
                        RefreshSetting = (s, _) => s.optionList.SetOptionTo((int) _clientManager.Team),
                        CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(_hkmpMenu),
                        Description = new DescriptionInfo {
                            Text = ""
                        }
                    },
                    out _teamHorizontalOption
                );
                ModifyTeamHorizontalOption(_teamHorizontalOptionEnabled);

                c.AddMenuButton("Skins", new MenuButtonConfig {
                    Label = CoopText.Pick("Skins", "스킨"),
                    SubmitAction = button => {
                        SetFirstSelected(_clientSettingsMenu, button);
                        _skinMenu.Open();
                    },
                    Proceed = true,
                    CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(_hkmpMenu),
                    Description = new DescriptionInfo {
                        Text = CoopText.Pick("Choose how your knight looks, or add new skins", "기사의 외형을 고르거나 스킨을 추가합니다")
                    }
                });

                MenuUtils.AddModMenuContent(
                    [
                        new IMenuMod.MenuEntry {
                            Name = CoopText.Pick("Ping Display", "지연 시간 표시"),
                            Description = CoopText.Pick("Show your connection delay while playing with others", "플레이 중 네트워크 지연 시간을 표시합니다"),
                            Values = [CoopText.Pick("Off", "끄기"), CoopText.Pick("On", "켜기")],
                            Saver = index => _modSettings.DisplayPing = index == 1,
                            Loader = () => _modSettings.DisplayPing ? 1 : 0
                        },
                        new IMenuMod.MenuEntry {
                            Name = CoopText.Pick("Friends' Health", "동료 체력"),
                            Description = CoopText.Pick("Where to show how many masks the other players have", "동료의 남은 가면을 표시할 위치를 선택합니다"),
                            Values = [CoopText.Pick("Off", "끄기"), CoopText.Pick("Above Heads", "머리 위"), CoopText.Pick("List", "목록"), CoopText.Pick("Both", "둘 다")],
                            Saver = index => _modSettings.HealthDisplay = (HealthDisplay) index,
                            Loader = () => (int) _modSettings.HealthDisplay
                        },
                        new IMenuMod.MenuEntry {
                            Name = CoopText.Pick("Friends' Skins", "동료 스킨"),
                            Description = CoopText.Pick("Built-in hides pictures that players made themselves", "내장만 선택하면 사용자 제작 스킨을 숨깁니다"),
                            Values = [CoopText.Pick("Off", "끄기"), CoopText.Pick("Built-in", "내장만"), CoopText.Pick("All", "전체")],
                            Saver = index => {
                                _modSettings.FriendSkins = (FriendSkins) index;
                                _clientManager.UpdateShownSkins();
                            },
                            Loader = () => (int) _modSettings.FriendSkins
                        },
                        new IMenuMod.MenuEntry {
                            Name = CoopText.Pick("Friends' Emotes", "동료 감정 표현"),
                            Description = CoopText.Pick("Show the emotes of the other players", "동료의 감정 표현을 표시합니다"),
                            Values = [CoopText.Pick("Off", "끄기"), CoopText.Pick("On", "켜기")],
                            Saver = index => _modSettings.ShowEmotes = index == 1,
                            Loader = () => _modSettings.ShowEmotes ? 1 : 0
                        },
                        new IMenuMod.MenuEntry {
                            Name = CoopText.Pick("Check for Updates", "업데이트 확인"),
                            Description = CoopText.Pick("Check GitHub for new EasyHKMP releases on startup", "게임 시작 시 GitHub에서 EasyHKMP 새 버전을 확인합니다"),
                            Values = [CoopText.Pick("Off", "끄기"), CoopText.Pick("On", "켜기")],
                            Saver = index => _modSettings.CheckForUpdates = index == 1,
                            Loader = () => _modSettings.CheckForUpdates ? 1 : 0
                        }
                    ],
                    c,
                    _hkmpMenu
                );

                c.AddKeybind(
                    "OpenChatKeybind",
                    _modSettings.Keybinds.OpenChat,
                    new KeybindConfig {
                        Label = CoopText.Pick("Key to open the chat", "채팅 열기 키"),
                        CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(_hkmpMenu)
                    }
                );

                c.AddButtonBind(
                    "OpenChatButton",
                    _modSettings.Keybinds.OpenChatController,
                    new ButtonBindConfig {
                        Label = CoopText.Pick("Chat on a controller", "채팅 열기 버튼"),
                        CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(_hkmpMenu)
                    },
                    out _
                );

                c.AddKeybind(
                    "OpenEmotesKeybind",
                    _modSettings.Keybinds.OpenEmotes,
                    new KeybindConfig {
                        Label = CoopText.Pick("Hold for emotes", "감정 표현 키 (길게)"),
                        CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(_hkmpMenu)
                    }
                );

                c.AddButtonBind(
                    "OpenEmotesButton",
                    _modSettings.Keybinds.OpenEmotesController,
                    new ButtonBindConfig {
                        Label = CoopText.Pick("Emotes on a controller", "감정 표현 버튼"),
                        CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(_hkmpMenu)
                    },
                    out _
                );
            }
        );

        return builder.Build();
    }

    /// <summary>
    /// Create the server settings menu.
    /// </summary>
    /// <returns>A <see cref="MenuScreen"/> for the server settings menu.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the menu could not be created due to missing
    /// implementation for a type in the server settings.</exception>
    private MenuScreen CreateServerSettingsMenu() {
        _serverSettingsChangedCallbacks.Clear();
        
        // We keep track of an instance of server settings specifically for this mod menu
        // This will initially be a copy of the server manager settings, which come from the mod settings
        _localServerSettings = _serverManager.InternalServerSettings.GetCopy();

        var serverSettingsProps = typeof(ServerSettings).GetProperties();
        var damageProps = serverSettingsProps.Where(IsDamageAmount).ToArray();
        var itemProps = serverSettingsProps.Where(prop => SharedItemTable.Kinds.ContainsKey(prop.Name)).ToArray();
        var ruleProps = serverSettingsProps
            .Where(prop => !IsDamageAmount(prop) && !itemProps.Contains(prop))
            .OrderBy(prop => RuleOrder.Contains(prop.Name) ? Array.IndexOf(RuleOrder, prop.Name) : RuleOrder.Length)
            .ToArray();

        var rulesMenu = CreateRulesMenu(CoopText.Pick("Game Rules", "게임 규칙"), _hkmpMenu, ruleProps, RuleHeight, 2, AddModeOptions, 2, AddSubmenuButtons);
        _damageSettingsMenu = CreateRulesMenu(CoopText.Pick("PvP Damage", "대전 피해량"), rulesMenu, damageProps, DamageHeight);
        _presetsMenu = CreatePresetsMenu(rulesMenu);
        _itemsMenu = CreateRulesMenu(CoopText.Pick("Shared Items", "아이템 공유"), rulesMenu, itemProps, RuleHeight, 1, AddAllItemsOption);

        UpdateModeOptions();

        return rulesMenu;
    }

    /// <summary>
    /// Whether the given property of the server settings is an amount of damage.
    /// </summary>
    private static bool IsDamageAmount(PropertyInfo prop) => prop.PropertyType == typeof(byte);

    /// <summary>
    /// Add the options for which save files are used and which enemies are shared.
    /// </summary>
    /// <param name="c">The content area to add to.</param>
    private void AddModeOptions(ContentArea c) {
        _savesOption = AddModeOption(
            "SavesOption",
            CoopText.Pick("Saves", "저장 방식"),
            SavesNames,
            i => SaveModeExtensions.Create(i == 0, _modSettings.SaveMode.GetEnemyMode())
        );
        _enemiesOption = AddModeOption(
            "EnemiesOption",
            CoopText.Pick("Enemies", "적 공유"),
            EnemiesNames,
            i => SaveModeExtensions.Create(_modSettings.SaveMode.HasSharedWorld(), EnemyMode.Shared - i)
        );

        return;

        MenuOptionHorizontal AddModeOption(string name, string label, string[] options, Func<int, SaveMode> getMode) {
            c.AddHorizontalOption(
                name,
                new HorizontalOptionConfig {
                    Options = options,
                    Label = label,
                    ApplySetting = (_, i) => {
                        // In a game, these show what the host chose for it
                        if (!_netClient.IsConnected) {
                            _modSettings.SaveMode = getMode.Invoke(i);
                        }

                        UpdateModeOptions();
                    },
                    RefreshSetting = (_, _) => { },
                    CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(_hkmpMenu),
                    Description = new DescriptionInfo {
                        Text = ""
                    }
                },
                out var option
            );

            return option;
        }
    }

    /// <summary>
    /// Show the current choices for saves and enemies, and what they mean.
    /// </summary>
    private void UpdateModeOptions() {
        if (!_savesOption || !_enemiesOption) {
            return;
        }

        // In a game, show what the host chose for it
        var isConnected = _netClient.IsConnected;
        var isWorldShared = isConnected ? _isServerWorldShared : _modSettings.SaveMode.HasSharedWorld();
        var enemyMode = isConnected ? _serverEnemyMode : _modSettings.SaveMode.GetEnemyMode();
        var whenText = isConnected ? CoopText.Pick("Chosen when the game was hosted.", "방 생성 시 정한 설정입니다.") : NextHostText;

        _savesOption.SetOptionTo(isWorldShared ? 0 : 1);
        SetDescription(_savesOption, (isWorldShared
            ? isConnected ? CoopText.Pick("Everyone plays in the host's world.", "호스트의 세계에서 플레이합니다.") : CoopText.Pick("Everyone plays in your world.", "내 세계에서 함께 플레이합니다.")
            : CoopText.Pick("Everyone plays on their own file.", "각자 저장 파일로 플레이합니다.")
        ) + " " + whenText);

        _enemiesOption.SetOptionTo(EnemyMode.Shared - enemyMode);
        SetDescription(_enemiesOption, enemyMode switch {
            EnemyMode.Shared => CoopText.Pick("Everyone fights the same enemies.", "모두 같은 적과 싸웁니다."),
            EnemyMode.SharedOwnBosses => CoopText.Pick("Everyone beats bosses themselves.", "보스는 각자 처치합니다."),
            _ => CoopText.Pick("Everyone fights their own enemies.", "각자 적과 싸웁니다.")
        } + " " + whenText);

        SetReadOnly(_savesOption, isConnected);
        SetReadOnly(_enemiesOption, isConnected);
        foreach (var pair in _ruleOptions) {
            SetReadOnly(pair.Value, !CanChangeRules || IsHostOnly(pair.Key));
        }

        // It opens a page instead of changing its value
        if (_ruleOptions.TryGetValue(nameof(ServerSettings.AreItemsShared), out var itemsOption)) {
            SetReadOnly(itemsOption, true);
            itemsOption.optionText.color = CanChangeRules ? Color.white : ReadOnlyColor;
        }

        if (_rulesButton) {
            SetDescription(_rulesButton, CanChangeRules
                ? CoopText.Pick("Saves, enemies, Geo, PvP and more. The host decides these.", "호스트가 저장 방식, 적, 지오, 대전 규칙을 정합니다")
                : CoopText.Pick("The rules of this game. ", "현재 방 규칙입니다. ") + HostOnlyText
            );
        }

        UpdateGeoOptions();
    }

    /// <summary>
    /// The kinds of items that are shared, as shown in the menu.
    /// </summary>
    private HashSet<string> GetSharedKinds() => CanShareGeo ? _localServerSettings.GetSharedItemKinds() : [];

    /// <summary>
    /// Get whether no, some or all kinds of items are shared, as the index in <see cref="ItemsNames"/>.
    /// </summary>
    private int GetItemsIndex() {
        var count = GetSharedKinds().Count;
        return count == 0 ? 0 : count < SharedItemTable.Kinds.Count ? 1 : 2;
    }

    /// <summary>
    /// Share a kind of item or not. Turning one on while nothing is shared shares only that one, and turning off the last
    /// one turns the rule off.
    /// </summary>
    private void SetItemKind(string kind, bool isOn) {
        var settings = _localServerSettings;
        if (isOn && !settings.AreItemsShared) {
            SetAllKinds(false);
            settings.AreItemsShared = true;
        }

        ReflectionHelper.SetProperty(settings, kind, isOn);

        // Off is stored like before there were kinds, so turning the rule on shares everything again
        if (settings.GetSharedItemKinds().Count == 0) {
            settings.AreItemsShared = false;
            SetAllKinds(true);
        }

        HandleUpdateServerSettings();
    }

    private void SetAllKinds(bool isOn) {
        foreach (var kind in SharedItemTable.Kinds.Keys) {
            ReflectionHelper.SetProperty(_localServerSettings, kind, isOn);
        }
    }

    /// <summary>
    /// Add the option at the top of the page of Shared Items that turns every kind on or off.
    /// </summary>
    private void AddAllItemsOption(ContentArea c) {
        c.AddHorizontalOption(
            AllItemsName,
            new HorizontalOptionConfig {
                Options = [CoopText.Pick("Off", "끄기"), CoopText.Pick("On", "켜기")],
                Label = CoopText.Pick("All Items", "모든 아이템"),
                ApplySetting = (_, i) => {
                    if (CanChangeRules && CanShareGeo) {
                        _localServerSettings.AreItemsShared = i == 1;
                        SetAllKinds(true);
                        HandleUpdateServerSettings();
                    }

                    UpdateGeoOptions();
                },
                RefreshSetting = (s, _) => s.optionList.SetOptionTo(GetItemsIndex() == 2 ? 1 : 0),
                CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(_serverSettingsMenu),
                Description = new DescriptionInfo {
                    Text = ""
                }
            },
            out var option
        );
        _ruleOptions[AllItemsName] = option;
    }

    /// <summary>
    /// Whether a rule is only for the host to change, even for players that the host allows to change the others.
    /// </summary>
    private bool IsHostOnly(string name) =>
        name == nameof(ServerSettings.StartNextToHost) && _netClient.IsConnected && !_serverManager.IsRunning;

    /// <summary>
    /// Show whether an option can be changed: without the arrows beside its value if it cannot.
    /// </summary>
    private static void SetReadOnly(MenuOptionHorizontal option, bool isReadOnly) {
        if (!option) {
            return;
        }

        option.optionText.color = isReadOnly ? ReadOnlyColor : Color.white;
        foreach (var name in new[] { "CursorLeft", "CursorRight" }) {
            if (option.transform.Find(name)?.GetComponent<Image>() is { } image) {
                image.enabled = !isReadOnly;
            }
        }
    }

    /// <summary>
    /// Whether Geo, items and Essence can be shared, which needs the world of the host.
    /// </summary>
    private bool CanShareGeo => _netClient.IsConnected ? _isServerWorldShared : _modSettings.SaveMode.HasSharedWorld();

    /// <summary>
    /// Show whether Geo is shared, and only if it is, the option for what happens to it when someone dies.
    /// </summary>
    private void UpdateGeoOptions() {
        if (_ruleOptions.TryGetValue(nameof(ServerSettings.AreItemsShared), out var itemOption) && itemOption) {
            itemOption.SetOptionTo(GetItemsIndex());
            SetDescription(itemOption, CanShareGeo
                ? CoopText.Pick("When one player finds an item, everyone gets it. Choose which kinds.", "한 명이 얻으면 모두 받는 아이템 종류를 선택합니다.")
                : CoopText.Pick("Only works with Saves: Host's World", "호스트 세계에서만 적용됩니다")
            );
        }

        var kinds = GetSharedKinds();
        foreach (var kind in SharedItemTable.Kinds.Keys) {
            if (_ruleOptions.TryGetValue(kind, out var kindOption) && kindOption) {
                kindOption.SetOptionTo(kinds.Contains(kind) ? 1 : 0);
            }
        }

        if (_ruleOptions.TryGetValue(AllItemsName, out var allOption) && allOption) {
            allOption.SetOptionTo(GetItemsIndex() == 2 ? 1 : 0);
            SetDescription(allOption, CanShareGeo
                ? CoopText.Pick("Turn every kind of item below on or off", "아래 모든 아이템의 공유를 켜거나 끕니다")
                : CoopText.Pick("Only works with Saves: Host's World", "호스트 세계에서만 적용됩니다")
            );
        }

        if (_ruleOptions.TryGetValue(nameof(ServerSettings.StartNextToHost), out var startOption) && startOption) {
            SetDescription(startOption, !CanShareGeo
                ? CoopText.Pick("Only works with Saves: Host's World", "호스트 세계에서만 적용됩니다")
                : _localServerSettings.StartNextToHost
                    ? CoopText.Pick("Players who join for the first time start where the host is", "처음 참가하는 동료가 호스트 옆에서 시작합니다")
                    : CoopText.Pick("Players who join for the first time start a new game at King's Pass", "처음 참가하는 동료가 왕의 길에서 시작합니다")
            );
        }

        if (_ruleOptions.TryGetValue(nameof(ServerSettings.HasBossHealth), out var bossOption) && bossOption) {
            var enemyMode = _netClient.IsConnected ? _serverEnemyMode : _modSettings.SaveMode.GetEnemyMode();
            SetDescription(bossOption, enemyMode == EnemyMode.Shared
                ? CoopText.Pick("Bosses get 50% more health for each extra player in the room", "추가 플레이어 한 명당 보스 체력이 50% 증가합니다")
                : CoopText.Pick("Only works with Enemies: Shared", "적 공유를 켜야 적용됩니다")
            );
        }

        if (_ruleOptions.TryGetValue(nameof(ServerSettings.IsEssenceShared), out var essenceOption) && essenceOption) {
            essenceOption.SetOptionTo(CanShareGeo && _localServerSettings.IsEssenceShared ? 1 : 0);
            SetDescription(essenceOption, CanShareGeo
                ? CoopText.Pick("Everyone gets the Essence that one player collects", "한 명이 모은 정수를 모두 받습니다")
                : CoopText.Pick("Only works with Saves: Host's World", "호스트 세계에서만 적용됩니다")
            );
        }

        if (!_ruleOptions.TryGetValue(nameof(ServerSettings.IsGeoShared), out var geoOption) || !geoOption ||
            !_ruleOptions.TryGetValue(nameof(ServerSettings.KeepGeoOnDeath), out var deathOption) || !deathOption) {
            return;
        }

        var isShared = CanShareGeo && _localServerSettings.IsGeoShared;

        geoOption.SetOptionTo(isShared ? 1 : 0);
        SetDescription(geoOption, CanShareGeo
            ? CoopText.Pick("Everyone uses the same Geo. Each piece can be picked up once.", "지오를 공유합니다. 각 지오는 한 번만 획득할 수 있습니다.")
            : CoopText.Pick("Only works with Saves: Host's World", "호스트 세계에서만 적용됩니다")
        );
        SetDescription(deathOption, _localServerSettings.KeepGeoOnDeath
            ? CoopText.Pick("The shared Geo stays when someone dies", "사망해도 공유 지오를 유지합니다")
            : CoopText.Pick("The Geo goes in their shade. Beat it to get it back for everyone.", "그림자를 처치하면 모두의 지오를 되찾습니다.")
        );

        if (!isShared && deathOption.gameObject == EventSystem.current?.currentSelectedGameObject) {
            geoOption.Select();
        }

        deathOption.gameObject.SetActive(isShared);

        // Close the gap that a hidden entry leaves
        var index = 0;
        foreach (var entry in _ruleEntries.Where(entry => entry.gameObject.activeSelf)) {
            entry.anchoredPosition = _ruleEntryPositions[index++];
        }

        _rulesContent.sizeDelta = new Vector2(
            _rulesContent.sizeDelta.x,
            _rulesContentHeight - (_ruleEntries.Count - index) * RuleHeight
        );

        // Skip the hidden entry when moving through the menu
        var selectables = _ruleEntries
            .Where(entry => entry.gameObject.activeSelf)
            .Select(entry => entry.GetComponent<Selectable>())
            .ToList();
        var geoIndex = selectables.IndexOf(geoOption);
        for (var i = geoIndex; i < geoIndex + 2; i++) {
            var upper = selectables[i].navigation;
            upper.selectOnDown = selectables[i + 1];
            selectables[i].navigation = upper;

            var lower = selectables[i + 1].navigation;
            lower.selectOnUp = selectables[i];
            selectables[i + 1].navigation = lower;
        }
    }

    /// <summary>
    /// Change the text that is shown below a menu entry when it is selected.
    /// </summary>
    internal static void SetDescription(MenuSelectable entry, string text) =>
        entry.transform.Find("Description").GetComponent<Text>().text = text;

    /// <summary>
    /// Set the entry that is selected when the given menu opens.
    /// </summary>
    private static void SetFirstSelected(MenuScreen menu, Selectable entry) {
        menu.defaultHighlight = entry;
        menu.GetComponent<AutoSelector>().Start = entry;
    }

    /// <summary>
    /// Go to a menu with its first entry selected.
    /// </summary>
    private static void OpenAtTop(MenuScreen menu) {
        var firstEntry = menu.content.GetComponentsInChildren<MenuSelectable>(true).FirstOrDefault();
        if (firstEntry) {
            SetFirstSelected(menu, firstEntry);
        }

        var scrollRect = menu.GetComponentInChildren<ScrollRect>(true);
        if (scrollRect) {
            // Not with the scrollbar, since that does not work for a menu that was never open
            scrollRect.content.anchoredPosition = new Vector2(scrollRect.content.anchoredPosition.x, 0f);
        }

        UIManager.instance.UIGoToDynamicMenu(menu);
    }

    /// <summary>
    /// Add the buttons that go to the other menus with rules.
    /// </summary>
    /// <param name="c">The content area to add to.</param>
    private void AddSubmenuButtons(ContentArea c) {
        AddButton("DamageMenu", CoopText.Pick("PvP Damage", "대전 피해량"), CoopText.Pick("How much each attack hurts other players", "공격별로 다른 플레이어에게 주는 피해량을 설정합니다"), () => {
            OpenAtTop(_damageSettingsMenu);
        });
        AddButton("PresetsMenu", CoopText.Pick("Presets", "프리셋"), CoopText.Pick("Change several rules at once, or put everything back to normal", "여러 규칙을 한꺼번에 변경하거나 초기화합니다"), () => {
            foreach (var pair in _presetTexts) {
                pair.Key.text = pair.Value;
            }

            OpenAtTop(_presetsMenu);
        });

        return;

        void AddButton(string name, string label, string description, Action onPress) => c.AddMenuButton(
            name,
            new MenuButtonConfig {
                Label = label,
                SubmitAction = button => {
                    // Come back to this button instead of the first entry
                    SetFirstSelected(_serverSettingsMenu, button);
                    onPress.Invoke();
                },
                Proceed = true,
                CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(_hkmpMenu),
                Description = new DescriptionInfo {
                    Text = description
                }
            }
        );
    }

    /// <summary>
    /// Create the menu with the buttons that set several rules at once.
    /// </summary>
    /// <param name="rulesMenu">The menu to go back to.</param>
    private MenuScreen CreatePresetsMenu(MenuScreen rulesMenu) {
        _presetTexts.Clear();

        var builder = MenuUtils.CreateMenuBuilderWithBackButton(CoopText.Pick("Presets", "프리셋"), rulesMenu, out _);
        builder.AddContent(
            RegularGridLayout.CreateVerticalLayout(150f),
            c => {
                AddButton(
                    c,
                    "CoopPreset",
                    CoopText.Pick("Use Co-op Rules", "협동 규칙 적용"),
                    CoopText.Pick("PvP off, everyone on the map, names hidden and partner health allowed. The rest stays.", "대전을 끄고 지도에 모두 표시하며 이름은 숨기고 동료 체력 표시를 허용합니다."),
                    CoopText.Pick("Co-op rules are on", "협동 규칙 적용 완료"),
                    () => ChangeRules(rules => {
                        rules.IsPvpEnabled = false;
                        rules.AlwaysShowMapIcons = true;
                        rules.DisplayNames = false;
                        rules.ShowHealth = true;
                    })
                );
                AddButton(
                    c,
                    "PvpPreset",
                    CoopText.Pick("Use PvP Rules", "대전 규칙 적용"),
                    CoopText.Pick("PvP on, only compass wearers on the map, names shown, health hidden. The rest stays.", "대전을 켜고 나침반 착용자만 지도에 표시합니다. 이름은 보이고 체력은 숨깁니다."),
                    CoopText.Pick("PvP rules are on", "대전 규칙 적용 완료"),
                    () => ChangeRules(rules => {
                        rules.IsPvpEnabled = true;
                        rules.AlwaysShowMapIcons = false;
                        rules.OnlyBroadcastMapIconWithWaywardCompass = true;
                        rules.DisplayNames = true;
                        rules.ShowHealth = false;
                    })
                );
                AddButton(
                    c,
                    "ResetRules",
                    CoopText.Pick("Reset All Rules", "규칙 초기화"),
                    CoopText.Pick("Put every rule back to normal, also Saves, Enemies, Shared Geo, Shared Items and PvP Damage", "저장 방식, 적, 지오, 아이템과 대전 피해량 등 모든 규칙을 초기화합니다"),
                    CoopText.Pick("All rules are back to normal", "모든 규칙 초기화 완료"),
                    () => {
                        if (!CanChangeRules) {
                            return;
                        }

                        _modSettings.SaveMode = SaveMode.SharedWorld;
                        ChangeRules(rules => rules.SetAllProperties(new ServerSettings()));
                        UpdateModeOptions();
                    }
                );
            }
        );

        return builder.Build();

        void AddButton(ContentArea c, string name, string label, string description, string doneText, Action onPress) {
            c.AddMenuButton(
                name,
                new MenuButtonConfig {
                    Label = label,
                    SubmitAction = button => {
                        onPress.Invoke();
                        SetDescription(button, CanChangeRules ? doneText : HostOnlyText);
                    },
                    Proceed = false,
                    CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(rulesMenu),
                    Description = new DescriptionInfo {
                        Text = description
                    }
                },
                out var menuButton
            );
            _presetTexts[menuButton.transform.Find("Description").GetComponent<Text>()] = description;
        }
    }

    /// <summary>
    /// Change several server settings at once and show them in the menu.
    /// </summary>
    /// <param name="change">Action that changes the given settings.</param>
    private void ChangeRules(Action<ServerSettings> change) {
        if (!CanChangeRules) {
            return;
        }

        var newSettings = _localServerSettings.GetCopy();
        change.Invoke(newSettings);

        // These update the menu options and our local settings
        OnServerSettingsChanged(newSettings);

        HandleUpdateServerSettings();
    }

    /// <summary>
    /// Add entries to a menu that scroll if there is no room for all of them.
    /// </summary>
    /// <param name="builder">The builder of the menu.</param>
    /// <param name="backButton">The back button of the menu.</param>
    /// <param name="parentMenu">The menu to go back to.</param>
    /// <param name="count">The number of entries.</param>
    /// <param name="entryHeight">The height of an entry.</param>
    /// <param name="addEntries">Action that adds the entries.</param>
    /// <returns>The object that has the entries.</returns>
    private static GameObject AddScrollingContent(
        MenuBuilder builder,
        MenuButton backButton,
        MenuScreen parentMenu,
        int count,
        float entryHeight,
        Action<ContentArea> addEntries
    ) {
        GameObject content = null;

        builder.AddContent(new NullContentLayout(), nullContentArea => {
            nullContentArea.AddScrollPaneContent(
                new ScrollbarConfig {
                    Navigation = new Navigation {
                        mode = Navigation.Mode.Explicit,
                        selectOnUp = backButton,
                        selectOnDown = backButton
                    },
                    Position = new AnchoredPosition {
                        ChildAnchor = new Vector2(0.0f, 1f),
                        ParentAnchor = new Vector2(1f, 1f),
                        Offset = new Vector2(-310f, 0.0f)
                    },
                    CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(parentMenu)
                },
                new RelLength(count * entryHeight),
                RegularGridLayout.CreateVerticalLayout(entryHeight),
                scrollGridContentArea => {
                    content = scrollGridContentArea.ContentObject;
                    addEntries.Invoke(scrollGridContentArea);
                },
                out _,
                out var scrollbar
            );

            foreach (Transform entry in content!.transform) {
                UnityEngine.Object.DestroyImmediate(entry.GetComponent<ScrollPaneSelector>());

                var scroller = entry.gameObject.AddComponent<ScrollToSelected>();
                scroller.Content = (RectTransform) content.transform;
                scroller.Margin = entryHeight / 2f;
            }

            AddScrollHint(nullContentArea, scrollbar);
        });

        return content;
    }

    /// <summary>
    /// Create a scrolling menu with an option for each of the given server settings.
    /// </summary>
    /// <param name="title">The title of the menu.</param>
    /// <param name="parentMenu">The menu to go back to.</param>
    /// <param name="serverSettingsProps">The properties of the server settings to show.</param>
    /// <param name="entryHeight">The height of an entry.</param>
    /// <param name="countBefore">The number of entries that are added before the settings.</param>
    /// <param name="addBefore">Action that adds these entries, or null.</param>
    /// <param name="countAfter">The number of entries that are added after the settings.</param>
    /// <param name="addAfter">Action that adds these entries, or null.</param>
    /// <returns>The built menu screen.</returns>
    private MenuScreen CreateRulesMenu(
        string title,
        MenuScreen parentMenu,
        PropertyInfo[] serverSettingsProps,
        float entryHeight,
        int countBefore = 0,
        Action<ContentArea> addBefore = null,
        int countAfter = 0,
        Action<ContentArea> addAfter = null
    ) {
        var builder = MenuUtils.CreateMenuBuilderWithBackButton(
            title,
            parentMenu,
            out var serverSettingsBackButton
        );

        var content = AddScrollingContent(
            builder, serverSettingsBackButton, parentMenu,
            serverSettingsProps.Length + countBefore + countAfter, entryHeight, scrollGridContentArea => {
                addBefore?.Invoke(scrollGridContentArea);

                foreach (var propInfo in serverSettingsProps) {
                    var name = propInfo.Name;
                    var type = propInfo.PropertyType;

                    // Define variables for the eventual creation of an individual setting that depend on the
                    // type of the setting (for example, the options will be different for a byte than for a bool)
                    string[] options;
                    Action<int> saver;
                    Func<int> loader;
                    // This action will be invoked whenever the server settings are changed externally, so outside
                    // the mod menu
                    Action<ServerSettings, MenuOptionHorizontal> serverSettingsChangedAction;

                    if (type == typeof(bool) && SharedItemTable.Kinds.ContainsKey(name)) {
                        options = [CoopText.Pick("Off", "끄기"), CoopText.Pick("On", "켜기")];
                        saver = i => {
                            if (CanShareGeo) {
                                SetItemKind(name, i == 1);
                            }

                            UpdateGeoOptions();
                        };
                        loader = () => GetSharedKinds().Contains(name) ? 1 : 0;
                        serverSettingsChangedAction = (newSettings, _) => ReflectionHelper.SetProperty(
                            _localServerSettings, name, ReflectionHelper.GetProperty<ServerSettings, bool>(newSettings, name)
                        );
                    } else if (name == nameof(ServerSettings.AreItemsShared)) {
                        // Opens the page with the kinds of items, also to only look at them
                        options = ItemsNames;
                        saver = _ => {
                            UpdateGeoOptions();
                            SetFirstSelected(_serverSettingsMenu, _ruleOptions[name]);
                            OpenAtTop(_itemsMenu);
                        };
                        loader = () => GetItemsIndex();
                        serverSettingsChangedAction = (newSettings, _) =>
                            _localServerSettings.AreItemsShared = newSettings.AreItemsShared;
                    } else if (type == typeof(bool)) {
                        options = name == nameof(ServerSettings.KeepGeoOnDeath) ? DeathNames : [CoopText.Pick("Off", "끄기"), CoopText.Pick("On", "켜기")];

                        saver = i => {
                            if (name is not (nameof(ServerSettings.IsGeoShared) or nameof(ServerSettings.AreItemsShared) or
                                    nameof(ServerSettings.IsEssenceShared)) ||
                                CanShareGeo) {
                                ReflectionHelper.SetProperty(_localServerSettings, name, i == 1);
                                HandleUpdateServerSettings();
                            }

                            UpdateGeoOptions();
                        };
                        loader = () => ReflectionHelper.GetProperty<ServerSettings, bool>(_localServerSettings, name)
                            ? 1
                            : 0;

                        serverSettingsChangedAction = (newSettings, horizontalOptionToChange) => {
                            // Get the old and new values and check whether there is a change
                            var oldValue = ReflectionHelper.GetProperty<ServerSettings, bool>(_localServerSettings, name);
                            var newValue = ReflectionHelper.GetProperty<ServerSettings, bool>(newSettings, name);

                            if (oldValue != newValue) {
                                // Set the mod menu option and update our local server settings instance
                                horizontalOptionToChange.SetOptionTo(newValue ? 1 : 0);
                                ReflectionHelper.SetProperty(_localServerSettings, name, newValue);
                            }
                        };
                    } else if (type == typeof(byte) && name.EndsWith("Damage")) {
                        // If the field is for the amount of damage for something, we fill the values with 0 through 20
                        options = new string[21];
                        for (var i = 0; i <= 20; i++) {
                            options[i] = i.ToString();
                        }

                        saver = i => {
                            ReflectionHelper.SetProperty(_localServerSettings, name, (byte) i);
                            HandleUpdateServerSettings();
                        };
                        loader = () => ReflectionHelper.GetProperty<ServerSettings, byte>(_localServerSettings, name);

                        serverSettingsChangedAction = (newSettings, horizontalOptionToChange) => {
                            // Get the old and new values and check whether there is a change
                            var oldValue = ReflectionHelper.GetProperty<ServerSettings, byte>(_localServerSettings, name);
                            var newValue = ReflectionHelper.GetProperty<ServerSettings, byte>(newSettings, name);

                            if (oldValue != newValue) {
                                // Set the mod menu option and update our local server settings instance
                                horizontalOptionToChange.SetOptionTo(newValue);
                                ReflectionHelper.SetProperty(_localServerSettings, name, newValue);
                            }
                        };
                    } else {
                        throw new InvalidOperationException(
                            $"Could not make menu entry for unknown field type: {type}, for field: {name}");
                    }

                    // Try to obtain the label and description of the setting using the mod menu attribute
                    var label = name;
                    DescriptionInfo? descriptionInfo = null;
                    var menuSettingAttr = propInfo.GetCustomAttribute<ModMenuSettingAttribute>();
                    if (menuSettingAttr != null) {
                        label = CoopText.Rule(menuSettingAttr.Name);
                        if (menuSettingAttr.Description != null) {
                            descriptionInfo = new DescriptionInfo {
                                Text = CoopText.Rule(menuSettingAttr.Description)
                            };
                        }
                    }

                    scrollGridContentArea.AddHorizontalOption(
                        name,
                        new HorizontalOptionConfig {
                            Options = options,
                            Label = label,
                            ApplySetting = (s, i) => {
                                // The server would not accept it, so keep showing its rules
                                if (CanChangeRules && !IsHostOnly(name) || name == nameof(ServerSettings.AreItemsShared)) {
                                    saver.Invoke(i);
                                } else {
                                    s.optionList.SetOptionTo(loader.Invoke());
                                }
                            },
                            RefreshSetting = (s, _) => s.optionList.SetOptionTo(loader.Invoke()),
                            CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(parentMenu),
                            Description = descriptionInfo
                        },
                        out var horizontalOption
                    );
                    horizontalOption.menuSetting.RefreshValueFromGameSettings();
                    _ruleOptions[name] = horizontalOption;

                    _serverSettingsChangedCallbacks.Add(newSettings => {
                        serverSettingsChangedAction.Invoke(newSettings, horizontalOption);
                    });
                }

                addAfter?.Invoke(scrollGridContentArea);
            }
        );

        var menu = builder.Build();

        if (parentMenu == _hkmpMenu) {
            _rulesContent = content.GetComponent<RectTransform>();
            _rulesContentHeight = _rulesContent.sizeDelta.y;

            _ruleEntries.Clear();
            _ruleEntryPositions.Clear();
            foreach (Transform entry in content.transform) {
                _ruleEntries.Add((RectTransform) entry);
                _ruleEntryPositions.Add(((RectTransform) entry).anchoredPosition);
            }
        }

        return menu;
    }

    /// <summary>
    /// Add a text that is shown as long as there are more entries further down.
    /// </summary>
    private static void AddScrollHint(ContentArea c, Scrollbar scrollbar) {
        c.AddTextPanel(
            "ScrollHint",
            new RelVector2(new Vector2(600f, 50f)),
            new TextPanelConfig {
                Text = CoopText.Pick("More below", "아래에 더 있음"),
                Size = 36,
                Font = TextPanelConfig.TextFont.Perpetua,
                Anchor = TextAnchor.MiddleCenter
            },
            out var hint
        );

        hint.color = new Color(1f, 1f, 1f, 0.9f);

        // Right below the scrollbar
        var bar = scrollbar.GetComponent<RectTransform>();
        var transform = hint.rectTransform;
        transform.anchorMin = transform.anchorMax = new Vector2(1f, 0f);
        transform.pivot = new Vector2(0.5f, 1f);
        transform.anchoredPosition = new Vector2(bar.anchoredPosition.x + bar.rect.width * (0.5f - bar.pivot.x), -5f);

        scrollbar.onValueChanged.AddListener(Update);
        Update(scrollbar.value);
        return;

        // The scrollbar is hidden if everything fits
        void Update(float value) => hint.enabled = scrollbar.gameObject.activeSelf && scrollbar.size < 0.99f && value > 0.02f;
    }

    /// <summary>
    /// Run the given action after a delay (defined in <see cref="SettingApplyDelay"/>) and store the delayed execution coroutine in the referenced
    /// variable. If this method is called again with the same referenced coroutine before the action is executed,
    /// it will be cancelled and a new delayed execution is scheduled.
    /// Can be used to apply the changing of certain settings only if the user stops modifying the setting for a
    /// certain period of time.
    /// </summary>
    /// <param name="action">The action to execute delayed if this method is not called again within a certain period
    /// of time.</param>
    /// <param name="coroutine">The coroutine containing the previous delayed execution of the action. This variable
    /// will be used to store the new coroutine.</param>
    private void RunActionWhenNoChanges(Action action, ref Coroutine coroutine) {
        if (coroutine != null) {
            MonoBehaviourUtil.Instance.StopCoroutine(coroutine);
        }

        coroutine = MonoBehaviourUtil.Instance.StartCoroutine(RunActionWithDelay(action, SettingApplyDelay));
    }

    /// <summary>
    /// Handles updates to the server settings. Checks whether we are connected to a server and only sends updates
    /// if no changes were made to the local server settings in this class for a certain period of time to prevent
    /// sending unnecessary updates.
    /// </summary>
    private void HandleUpdateServerSettings() {
        if (!_netClient.IsConnected) {
            // If the client is not connected to any server, we simply update the server settings of the 
            // server manager so that when we host a server, it will have the same settings as in this menu
            _serverManager.InternalServerSettings.SetAllProperties(_localServerSettings);
            return;
        }
        
        _hasUnsentRules = true;

        RunActionWhenNoChanges(() => {
            if (!_hasUnsentRules) {
                return;
            }

            _hasUnsentRules = false;
            _netClient.UpdateManager.SetServerSettingsUpdate(_localServerSettings);
        }, ref _delayedApplyServerSettingsRoutine);
    }

    /// <summary>
    /// Callback method for the client connection changes, when either connected or disconnected from a server.
    /// This will modify the team selection depending on whether team selection should be allowed or not.
    /// </summary>
    /// <param name="connected"></param>
    private void OnClientConnectionChange(bool connected) {
        if (!connected) {
            ModifyTeamHorizontalOption(false);
            return;
        }

        if (_localServerSettings.TeamsEnabled) {
            ModifyTeamHorizontalOption(true);
        }
    }

    /// <summary>
    /// Modify the horizontal option for teams to either allow or disallow team selection.
    /// </summary>
    /// <param name="allowTeams">Whether to allow the player to select a team.</param>
    private void ModifyTeamHorizontalOption(bool allowTeams) {
        string description;
        MenuSetting.ApplySetting applySetting;

        if (allowTeams) {
            applySetting = (_, i) => {
                if (_netClient.IsConnected) {
                    RunActionWhenNoChanges(() => {
                        _netClient.UpdateManager.AddPlayerSettingUpdate(team: (Team) i);
                    }, ref _delayedApplyTeamRoutine);
                }
            };

            description = CoopText.Pick("Players on the same team cannot hurt each other", "같은 팀끼리는 공격할 수 없습니다");
        } else {
            applySetting = (m, _) => {
                m.optionList.SetOptionTo(0);
            };

            description = CoopText.Pick("You can pick a team once you are in a game with teams on", "팀 기능이 켜진 방에서 팀을 선택할 수 있습니다");
        }
        
        _teamHorizontalOptionEnabled = allowTeams;

        // Returning to the main menu can destroy the menu. It is made again with the stored value
        if (!_teamHorizontalOption) {
            return;
        }

        _teamHorizontalOption.menuSetting.customApplySetting = applySetting;

        _teamHorizontalOption.gameObject.transform.Find("Description").GetComponent<Text>().text = description;
    }
    
    /// <summary>
    /// Run the given action with the given delay.
    /// </summary>
    /// <param name="action">The action to invoke after the delay.</param>
    /// <param name="delay">The delay in seconds.</param>
    /// <returns>The coroutine of the delayed invocation.</returns>
    private static IEnumerator RunActionWithDelay(Action action, float delay) {
        yield return new WaitForSecondsRealtime(delay);
        
        action.Invoke();
    }
}
