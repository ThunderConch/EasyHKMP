using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using EasyHKMP.HybridCoop.Revive;
using EasyHKMP.HybridCoop.Exploration;
using EasyHKMP.HybridCoop.BossInstance;
using EasyHKMP.HybridCoop.Infra;
using EasyHKMP.HybridCoop.TrialOfRivals;

namespace EasyHKMP.HybridCoop.Core
{
    /// <summary>
    /// HybridCoop 4개 파트 모듈의 수명 주기와 이벤트를 총괄하는 루트 매니저.
    /// EasyHKMP 초기화 시 HybridCoopManager.Bootstrap(transportAdapter) 한 줄로 구동됩니다.
    /// </summary>
    public class HybridCoopManager : MonoBehaviour
    {
        /// <summary>Persistent root shared across scenes after bootstrap.</summary>
        public static HybridCoopManager Instance { get; private set; }

        /// <summary>Session adapter providing player identities and packet delivery.</summary>
        public IHybridTransport Transport { get; private set; }
        /// <summary>Dispatches incoming co-op packets to the registered module for each type.</summary>
        public HybridPacketRouter Router { get; private set; }
        /// <summary>Session rules used by the co-op modules.</summary>
        public HostConfigSettings Config { get; private set; }
        internal HostConfigMenu HostConfig { get; private set; }
        internal CoopEffects Effects { get; private set; }
        internal HybridReadyLobby Lobby { get; private set; }

        // Part 1
        /// <summary>Coordinates incapacitation, rescue progress and party wipes.</summary>
        public DownedController Downed { get; private set; }
        /// <summary>Displays progress toward reviving a downed player.</summary>
        public ReviveGaugeUI ReviveUI { get; private set; }

        // Part 2
        /// <summary>Synchronizes shared pickups and progression flags.</summary>
        public ItemFlagSyncManager ItemSync { get; private set; }
        /// <summary>Coordinates checkout decisions for shared shop stock.</summary>
        public ShopSyncHooks ShopSync { get; private set; }
        /// <summary>Handles partner travel and remote Shade recovery.</summary>
        public PartnerWarpController PartnerWarp { get; private set; }
        /// <summary>Tracks map markers used for co-op exploration.</summary>
        public MapPinTracker MapPins { get; private set; }
        internal CarryController Carry { get; private set; }

        // Part 3
        /// <summary>Coordinates offers and readiness before a shared boss fight.</summary>
        public BossSummonManager BossSummon { get; private set; }
        /// <summary>Presents a timed invitation to join a boss encounter.</summary>
        public BossSummonUI BossSummonUI { get; private set; }
        private HybridCoopGameBridge _bridge;

        // Part 4
        /// <summary>Routes co-op profile data and maintains shared progress.</summary>
        public CoopSaveManager SaveManager { get; private set; }
        /// <summary>Coordinates decisions that affect both players' NPC progression.</summary>
        public NpcVoteManager NpcVote { get; private set; }
        /// <summary>Presents the pending NPC choice and collects a local response.</summary>
        public NpcVoteToastUI NpcVoteUI { get; private set; }

        // Part 5: Trial of Rivals (PvP Boss Brawl)
        /// <summary>Controls entry, preparation and rounds in the competitive trial.</summary>
        public TrialOfRivalsManager TrialOfRivals { get; private set; }

        /// <summary>Returns the existing root or creates a persistent one using the supplied transport and optional rules.</summary>
        public static HybridCoopManager Bootstrap(IHybridTransport transport, HostConfigSettings config = null)
        {
            if (Instance != null) return Instance;

            var go = new GameObject("EasyHKMP_HybridCoopRoot");
            DontDestroyOnLoad(go);
            var mgr = go.AddComponent<HybridCoopManager>();
            mgr.Initialize(transport, config ?? new HostConfigSettings());
            return mgr;
        }

        private void Initialize(IHybridTransport transport, HostConfigSettings config)
        {
            Instance = this;
            Transport = transport;
            Config = config;
            CoopInput.UseTapReleaseForCarryKey = true;
            CoopInput.TextInputActiveProvider = IsUiTextInputOrPaused;
            CoopInput.SummonPromptActiveProvider = () =>
                BossSummonUI?.IsVisible == true || BossSummon?.HasOutgoingOffer == true;
            CoopInput.ExclusivePromptActiveProvider = () =>
                NpcVoteUI?.IsVisible == true || NpcVote?.HasActiveVote == true || TrialOfRivals?.HasPendingEntry == true;
            On.HeroController.CanQuickMap += OnCanQuickMap;
            Router = new HybridPacketRouter(transport);
            Effects = gameObject.AddComponent<CoopEffects>();

            // Part 1: Revive
            Downed = gameObject.AddComponent<DownedController>();
            Downed.Initialize(Transport, Router);
            ReviveUI = gameObject.AddComponent<ReviveGaugeUI>();

            // Part 2: Exploration
            ItemSync = new ItemFlagSyncManager(Transport, Router);
            ShopSync = new ShopSyncHooks(Transport, Router, ItemSync);
            PartnerWarp = gameObject.AddComponent<PartnerWarpController>();
            PartnerWarp.Initialize(Transport, Router, Config);
            MapPins = gameObject.AddComponent<MapPinTracker>();
            MapPins.Initialize(Transport);

            // Part 3: BossInstance
            BossSummonUI = gameObject.AddComponent<BossSummonUI>();
            BossSummon = gameObject.AddComponent<BossSummonManager>();
            BossSummon.Initialize(Transport, Router, BossSummonUI, Downed);
            HostConfig = gameObject.AddComponent<HostConfigMenu>();
            HostConfig.Initialize(Transport, Router, Config);

            // Part 4: Infra
            SaveManager = new CoopSaveManager(Transport, ItemSync);
            SaveManager.RegisterHooks();
            NpcVoteUI = gameObject.AddComponent<NpcVoteToastUI>();
            NpcVote = gameObject.AddComponent<NpcVoteManager>();
            NpcVote.Initialize(Transport, Router, NpcVoteUI, Config);
            TrialOfRivals = gameObject.AddComponent<TrialOfRivalsManager>();
            TrialOfRivals.Initialize(Transport, Router);
#if DEBUG
            gameObject.AddComponent<Testing.VisualShowcase>();
#endif

            if (transport is EasyHKMPTransportAdapter adapter)
            {
                Lobby = new HybridReadyLobby(adapter, Router);
                adapter.ClientManager.DisconnectEvent += Lobby.Reset;
                Carry = gameObject.AddComponent<CarryController>();
                Carry.Initialize(this, adapter);
                _bridge = gameObject.AddComponent<HybridCoopGameBridge>();
                _bridge.Initialize(this, adapter);
            }

            Transport.OnPartnerDisconnected += OnPartnerDisconnected;

            Modding.Logger.Log("[HybridCoop] All 4 modules initialized successfully.");
        }

        private static bool IsUiTextInputOrPaused()
        {
            if (Hkmp.Ui.UiManager.InternalChatBox?.IsOpen == true) return true;
            if (GameManager.UnsafeInstance?.isPaused == true) return true;
            if (GUIUtility.keyboardControl != 0) return true;
            var selected = EventSystem.current?.currentSelectedGameObject;
            if (selected && selected.TryGetComponent<InputField>(out var input) && input.isFocused) return true;
            return false;
        }

        private bool OnCanQuickMap(On.HeroController.orig_CanQuickMap orig, HeroController self)
        {
            // Prevent gamepad Down/Up + QuickMap (LB/L1) co-op combos from opening Quick Map and cancelling bench warp.
            if (Transport != null && Transport.IsConnected &&
                (CoopInput.IsQuickMapComboActive() || PartnerWarp?.IsChanneling == true))
            {
                return false;
            }
            return orig(self);
        }

        private void OnPartnerDisconnected(ushort partnerId)
        {
            BossSummon?.CancelPendingRequest("파트너 연결이 끊어졌습니다.");
            NpcVote?.CancelPendingVote("파트너 연결이 끊어졌습니다.");
        }

        private void Update() => Lobby?.Tick(Time.unscaledTime);

        private void OnDestroy()
        {
            On.HeroController.CanQuickMap -= OnCanQuickMap;
            CoopInput.TextInputActiveProvider = null;
            CoopInput.ExclusivePromptActiveProvider = null;
            CoopInput.SummonPromptActiveProvider = null;
            if (Transport != null)
                Transport.OnPartnerDisconnected -= OnPartnerDisconnected;

            _bridge?.Dispose();
            if (Transport is EasyHKMPTransportAdapter adapter && Lobby != null)
                adapter.ClientManager.DisconnectEvent -= Lobby.Reset;
            Lobby?.Dispose();
            ItemSync?.Dispose();
            ShopSync?.Dispose();
            SaveManager?.Dispose();
            Router?.Dispose();

            if (Instance == this) Instance = null;
        }
    }
}
