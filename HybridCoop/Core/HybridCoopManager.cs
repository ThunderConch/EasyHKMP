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
        public static HybridCoopManager Instance { get; private set; }

        public IHybridTransport Transport { get; private set; }
        public HybridPacketRouter Router { get; private set; }
        public HostConfigSettings Config { get; private set; }
        internal HostConfigMenu HostConfig { get; private set; }
        internal CoopEffects Effects { get; private set; }
        internal HybridReadyLobby Lobby { get; private set; }

        // Part 1
        public DownedController Downed { get; private set; }
        public ReviveGaugeUI ReviveUI { get; private set; }

        // Part 2
        public ItemFlagSyncManager ItemSync { get; private set; }
        public ShopSyncHooks ShopSync { get; private set; }
        public PartnerWarpController PartnerWarp { get; private set; }
        public MapPinTracker MapPins { get; private set; }
        internal CarryController Carry { get; private set; }

        // Part 3
        public BossSummonManager BossSummon { get; private set; }
        public BossSummonUI BossSummonUI { get; private set; }
        private HybridCoopGameBridge _bridge;

        // Part 4
        public CoopSaveManager SaveManager { get; private set; }
        public NpcVoteManager NpcVote { get; private set; }
        public NpcVoteToastUI NpcVoteUI { get; private set; }

        // Part 5: Trial of Rivals (PvP Boss Brawl)
        public TrialOfRivalsManager TrialOfRivals { get; private set; }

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
