using CoopText = Hkmp.Ui.CoopText;
using System;
using System.IO;
using EasyHKMP.HybridCoop.Core;
using Modding;
using UnityEngine;

namespace EasyHKMP.HybridCoop.Infra
{
    /// <summary>Stores shared encounter rules alongside this player's personal key bindings.</summary>
    [Serializable]
    public class HostConfigSettings
    {
        /// <summary>Scales co-op boss health from 1 to 3 times the base value.</summary>
        public float BossHpMultiplier = 1.5f;        // 1.0x ~ 3.0x
        /// <summary>Scales Soul earned during boss fights from 0.5 to 1.5 times normal.</summary>
        public float BossSoulGainMultiplier = 1.0f;  // 0.5x ~ 1.5x
        /// <summary>Permits travel to benches the travelling player has yet to visit.</summary>
        public bool AllowUnvisitedBenchWarp = false; // 미방문 벤치 워프 허용 (기본 꺼짐: 시퀀스 브레이크 방지)
        /// <summary>Allows a partner in the same ordinary room to rescue a fallen player.</summary>
        public bool AllowFieldRevive = false;        // 일반 필드 빈사 구출 허용 (기본 꺼짐: 켜면 같은 방 1칸 부활)
        /// <summary>Selects whether both players share ordinary enemies on entering a room.</summary>
        public bool ShareFieldEnemies = true;        // 일반 필드 잡몹 공유 (기본 켜짐: 다음 방 진입부터 적용)
        /// <summary>Key to hold when requesting a warp to the partner.</summary>
        public KeyCode WarpKey = KeyCode.V;          // 1.2초 홀드 파트너 워프
        /// <summary>Keyboard binding for accepting an invitation or approving an NPC choice.</summary>
        public KeyCode AcceptKey = KeyCode.Y;        // 합류 / NPC 투표 수락
        /// <summary>Keyboard binding for declining an invitation or rejecting an NPC choice.</summary>
        public KeyCode DeclineKey = KeyCode.N;       // 합류 / NPC 투표 거절

        /// <summary>Replaces invalid NaN multipliers with defaults and bounds both multipliers.</summary>
        public void Clamp()
        {
            if (float.IsNaN(BossHpMultiplier)) BossHpMultiplier = 1.5f;
            if (float.IsNaN(BossSoulGainMultiplier)) BossSoulGainMultiplier = 1f;
            BossHpMultiplier = Mathf.Clamp(BossHpMultiplier, 1.0f, 3.0f);
            BossSoulGainMultiplier = Mathf.Clamp(BossSoulGainMultiplier, 0.5f, 1.5f);
        }

        /// <summary>Restores the default room rules while retaining personal key bindings.</summary>
        public void ResetRulesToDefaults()
        {
            BossHpMultiplier = 1.5f;
            BossSoulGainMultiplier = 1.0f;
            AllowUnvisitedBenchWarp = false;
            AllowFieldRevive = false;
            ShareFieldEnemies = true;
            // Personal key bindings (WarpKey, AcceptKey, DeclineKey) are intentionally preserved across save slots.
        }

        internal void CopyFrom(HostConfigSettings saved)
        {
            BossHpMultiplier = saved.BossHpMultiplier;
            BossSoulGainMultiplier = saved.BossSoulGainMultiplier;
            AllowUnvisitedBenchWarp = saved.AllowUnvisitedBenchWarp;
            AllowFieldRevive = saved.AllowFieldRevive;
            ShareFieldEnemies = saved.ShareFieldEnemies;
            WarpKey = saved.WarpKey;
            AcceptKey = saved.AcceptKey;
            DeclineKey = saved.DeclineKey;
            Clamp();
        }
    }

    internal sealed class HostConfigMenu : MonoBehaviour
    {
        private IHybridTransport _transport;
        private HybridPacketRouter _router;
        private HostConfigSettings _config;
        private float _sentHp;
        private float _sentSoul;
        private bool _sentUnvisitedWarp;
        private bool _sentFieldRevive;
        private bool _sentShareFieldEnemies = true;
        private float _remoteHp = 1.5f;
        private float _remoteSoul = 1f;
        private bool _remoteUnvisitedWarp;
        private bool _remoteFieldRevive;
        private bool _remoteShareFieldEnemies = true;
        private string _partnerLatchedScene;
        private bool _partnerLatchedShare = true;
        private string _localLatchedScene;
        private bool _localLatchedShare = true;
        private uint _settingsSeq;
        private uint _roomNoticeSeq;
        private MonotonicSequenceGate _remoteSettingsGate;
        private MonotonicSequenceGate _remoteRoomNoticeGate;
        private bool _visible;
        internal bool IsVisible => _visible || ForceShowcaseVisible;
        internal bool ForceShowcaseVisible { get; set; }
        internal bool SuppressMenu { get; set; }

        internal float BossHpMultiplier => _transport.IsHost ? _config.BossHpMultiplier : _remoteHp;
        internal bool AllowUnvisitedBenchWarp => _transport.IsHost ? _config.AllowUnvisitedBenchWarp : _remoteUnvisitedWarp;
        internal bool AllowFieldRevive => _transport.IsHost ? _config.AllowFieldRevive : _remoteFieldRevive;
        internal bool ShareFieldEnemies => _transport.IsHost ? _config.ShareFieldEnemies : _remoteShareFieldEnemies;

        /// <summary>
        /// Resolves the room-level ShareFieldEnemies policy when entering <paramref name="sceneName"/>.
        /// If the partner is already inside this scene, adopts their latched setting so both peers
        /// in the same room always register identical entity sets even after a mid-room F10 toggle.
        /// </summary>
        internal bool ResolveRoomShareFieldEnemies(string sceneName)
        {
            bool resolved = !string.IsNullOrEmpty(sceneName) &&
                string.Equals(_partnerLatchedScene, sceneName, StringComparison.Ordinal)
                ? _partnerLatchedShare
                : ShareFieldEnemies;

            if (!string.IsNullOrEmpty(sceneName))
            {
                _localLatchedScene = sceneName;
                _localLatchedShare = resolved;
                SendRoomShareNotice(sceneName, resolved);
            }
            return resolved;
        }

        private void SendRoomShareNotice(string sceneName, bool share)
        {
            if (_transport == null || !_transport.IsConnected || string.IsNullOrEmpty(sceneName)) return;
            unchecked { _roomNoticeSeq++; }
            if (_roomNoticeSeq == 0) _roomNoticeSeq = 1;
            using var buffer = new MemoryStream();
            using var writer = new BinaryWriter(buffer);
            writer.Write((byte)0xFF);
            writer.Write((byte)0xFE);
            writer.Write(sceneName);
            writer.Write(share);
            writer.Write(_roomNoticeSeq);
            _router.SendReliable(HybridPacketId.BossSettings, buffer.ToArray());
        }

        internal void Initialize(IHybridTransport transport, HybridPacketRouter router, HostConfigSettings config)
        {
            _transport = transport;
            _router = router;
            _config = config;
            _router.RegisterHandler(HybridPacketId.BossSettings, OnSettings);
            _transport.OnPartnerDisconnected += OnPartnerDisconnected;
            if (_transport is EasyHKMPTransportAdapter adapter)
                adapter.OnPartnerConnected += OnPartnerConnected;
            ModHooks.SoulGainHook += ScaleNailSoul;
        }

        private void Update()
        {
            if (SuppressMenu || !_transport.IsConnected || !_transport.IsHost || !GameManager.UnsafeInstance ||
                !GameManager.UnsafeInstance.IsGameplayScene())
            {
                _visible = false;
                return;
            }

            if (!CoopInput.IsTextInputActive && Input.GetKeyDown(KeyCode.F10)) _visible = !_visible;
            if (_sentHp != _config.BossHpMultiplier || _sentSoul != _config.BossSoulGainMultiplier ||
                _sentUnvisitedWarp != _config.AllowUnvisitedBenchWarp || _sentFieldRevive != _config.AllowFieldRevive ||
                _sentShareFieldEnemies != _config.ShareFieldEnemies)
                PublishSettings();
        }

        private void OnGUI()
        {
            if (!_visible && !ForceShowcaseVisible) return;

            var scale = Hkmp.Ui.CoopHud.Scale;
            float w = 330f * scale;
            float h = 278f * scale;
            var rect = new Rect(20f * scale, Mathf.Max(20f * scale, Screen.height - 20f * scale - h), w, h);
            Hkmp.Ui.CoopHud.DrawPanel(rect);

            float pad = 14f * scale;
            GUILayout.BeginArea(new Rect(rect.x + pad, rect.y + pad, rect.width - pad * 2f, rect.height - pad * 2f));
            Hkmp.Ui.CoopHud.Header(CoopText.Pick("Host settings (F10)", "호스트 설정 (F10)"));
            Hkmp.Ui.CoopHud.Label(CoopText.Pick($"Boss health ×{_config.BossHpMultiplier:F1}", $"보스 체력 {_config.BossHpMultiplier:F1}배"));
            _config.BossHpMultiplier = Hkmp.Ui.CoopHud.Slider(_config.BossHpMultiplier, 1f, 3f, 0.1f);
            GUILayout.Space(4f * scale);
            Hkmp.Ui.CoopHud.Label(CoopText.Pick($"SOUL per boss hit ×{_config.BossSoulGainMultiplier:F1}", $"보스전 영혼 획득량 {_config.BossSoulGainMultiplier:F1}배"));
            _config.BossSoulGainMultiplier = Hkmp.Ui.CoopHud.Slider(_config.BossSoulGainMultiplier, 0.5f, 1.5f, 0.1f);
            GUILayout.Space(6f * scale);
            _config.ShareFieldEnemies = Hkmp.Ui.CoopHud.Toggle(_config.ShareFieldEnemies,
                CoopText.Pick("Share field enemies (next room)", "필드 잡몹 공유 (다음 방부터)"));
            GUILayout.Space(2f * scale);
            _config.AllowUnvisitedBenchWarp = Hkmp.Ui.CoopHud.Toggle(_config.AllowUnvisitedBenchWarp,
                CoopText.Pick("Allow unvisited bench warp", "미방문 벤치 워프 허용"));
            GUILayout.Space(2f * scale);
            _config.AllowFieldRevive = Hkmp.Ui.CoopHud.Toggle(_config.AllowFieldRevive,
                CoopText.Pick("Allow field revive (same room)", "필드 빈사 구출 허용 (같은 방)"));
            GUILayout.EndArea();
        }

        private void OnPartnerConnected(ushort id)
        {
            if (_transport.IsHost) PublishSettings();
            else _router.SendReliable(HybridPacketId.BossSettings, Array.Empty<byte>());
            // Re-announce our current room's latched field-enemy sharing policy so a joining/reconnecting partner adopts it.
            if (!string.IsNullOrEmpty(_localLatchedScene))
                SendRoomShareNotice(_localLatchedScene, _localLatchedShare);
        }

        private void PublishSettings()
        {
            _config.Clamp();
            _sentHp = _config.BossHpMultiplier;
            _sentSoul = _config.BossSoulGainMultiplier;
            _sentUnvisitedWarp = _config.AllowUnvisitedBenchWarp;
            _sentFieldRevive = _config.AllowFieldRevive;
            _sentShareFieldEnemies = _config.ShareFieldEnemies;
            unchecked { _settingsSeq++; }
            if (_settingsSeq == 0) _settingsSeq = 1;
            if (_transport is EasyHKMPTransportAdapter adapter && _transport.IsHost)
                adapter.SetLocalServerShareFieldEnemies(_sentShareFieldEnemies, _settingsSeq);
            using var buffer = new MemoryStream();
            using var writer = new BinaryWriter(buffer);
            writer.Write(_sentHp);
            writer.Write(_sentSoul);
            writer.Write(_sentUnvisitedWarp);
            writer.Write(_sentFieldRevive);
            writer.Write(_sentShareFieldEnemies);
            writer.Write(_settingsSeq);
            _router.SendReliable(HybridPacketId.BossSettings, buffer.ToArray());
        }

        private void OnSettings(ushort sender, byte[] payload)
        {
            if (sender != _transport.PartnerPlayerId || !_transport.IsConnected) return;

            // Room-latch handshake ([0xFF, 0xFE, sceneName, bool share, uint seq]): accepted by both Host and Guest.
            if (payload.Length >= 4 && payload[0] == 0xFF && payload[1] == 0xFE)
            {
                try
                {
                    using var ms = new MemoryStream(payload, 2, payload.Length - 2);
                    using var br = new BinaryReader(ms);
                    string scene = br.ReadString();
                    bool share = br.ReadBoolean();
                    uint seq = ms.Position + 4 <= ms.Length ? br.ReadUInt32() : 0u;
                    if (!_remoteRoomNoticeGate.TryAccept(seq)) return;
                    _partnerLatchedScene = scene;
                    _partnerLatchedShare = share;
                    // Simultaneous-entry tie-breaker: if both peers latched the same scene concurrently with
                    // different values, Guest yields to Host's room latch.
                    if (!_transport.IsHost && !string.IsNullOrEmpty(scene) &&
                        string.Equals(_localLatchedScene, scene, StringComparison.Ordinal))
                    {
                        _localLatchedShare = share;
                    }
                }
                catch { }
                return;
            }

            if (_transport.IsHost)
            {
                if (payload.Length == 0) PublishSettings();
                return;
            }

            if (payload.Length < 2 * sizeof(float) || payload.Length > 2 * sizeof(float) + 3 + sizeof(uint)) return;
            using var buffer = new MemoryStream(payload);
            using var reader = new BinaryReader(buffer);
            float hp = reader.ReadSingle();
            float soul = reader.ReadSingle();
            bool unvisitedWarp = payload.Length > 2 * sizeof(float) && reader.ReadBoolean();
            bool fieldRevive = payload.Length > 2 * sizeof(float) + 1 && reader.ReadBoolean();
            bool shareFieldEnemies = payload.Length <= 2 * sizeof(float) + 2 || reader.ReadBoolean();
            uint settingsSeq = buffer.Position + 4 <= buffer.Length ? reader.ReadUInt32() : 0u;
            if (!(hp >= 1f && hp <= 3f && soul >= 0.5f && soul <= 1.5f)) return;
            if (!_remoteSettingsGate.TryAccept(settingsSeq)) return;
            _remoteHp = hp;
            _remoteSoul = soul;
            _remoteUnvisitedWarp = unvisitedWarp;
            _remoteFieldRevive = fieldRevive;
            _remoteShareFieldEnemies = shareFieldEnemies;
        }

        private int ScaleNailSoul(int amount)
        {
            var trial = HybridCoopManager.Instance?.TrialOfRivals;
            if (trial != null && (trial.IsMatchActive || trial.IsPrepPhase)) return amount;
            if (!_transport.IsConnected || !BossArenaDetector.IsReviveRuleScene()) return amount;
            if (_transport is EasyHKMPTransportAdapter adapter &&
                adapter.ClientManager.GetPlayer(_transport.PartnerPlayerId)?.IsInLocalScene != true) return amount;

            float multiplier = _transport.IsHost ? _config.BossSoulGainMultiplier : _remoteSoul;
            return Mathf.RoundToInt(amount * multiplier);
        }

        private void OnPartnerDisconnected(ushort id)
        {
            _visible = false;
            _remoteHp = 1.5f;
            _remoteSoul = 1f;
            _remoteUnvisitedWarp = false;
            _remoteFieldRevive = false;
            _remoteShareFieldEnemies = true;
            _partnerLatchedScene = null;
            _partnerLatchedShare = true;
            _remoteSettingsGate.Reset();
            _remoteRoomNoticeGate.Reset();
        }

        private void OnDestroy()
        {
            _transport.OnPartnerDisconnected -= OnPartnerDisconnected;
            if (_transport is EasyHKMPTransportAdapter adapter)
                adapter.OnPartnerConnected -= OnPartnerConnected;
            ModHooks.SoulGainHook -= ScaleNailSoul;
        }
    }
}
