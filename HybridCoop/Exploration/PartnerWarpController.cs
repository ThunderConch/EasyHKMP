using UnityCompat = Hkmp.Util.UnityCompat;
using CoopText = Hkmp.Ui.CoopText;
using System;
using System.IO;
using EasyHKMP.HybridCoop.Core;
using EasyHKMP.HybridCoop.Infra;
using GlobalEnums;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace EasyHKMP.HybridCoop.Exploration
{
    /// <summary>Wire tags for the two bench checks, partner tracking and Shade recovery.</summary>
    public enum WarpPacketType : byte
    {
        /// <summary>Asks whether the destination player is still seated before channeling starts.</summary>
        SafetyQuery,
        /// <summary>Returns the initial bench check for the matching warp request.</summary>
        SafetyResponse,
        /// <summary>Rechecks the same bench session after channeling completes.</summary>
        ConfirmQuery,
        /// <summary>Reports whether the destination is still valid for the final warp.</summary>
        ConfirmResponse,
        /// <summary>Publishes the hero position, ground state and current bench session.</summary>
        PartnerPosition,
        /// <summary>Publishes the current Shade location or indicates that no Shade remains.</summary>
        PartnerShade,
        /// <summary>Notifies the owner that their partner defeated the proxy Shade.</summary>
        PartnerShadeCleared
    }

    /// <summary>Coordinates bench warps, partner position reports and remote Shade recovery.</summary>
    public class PartnerWarpController : MonoBehaviour
    {
        private const float ChannelDuration = 1.2f;
        private const float ReplyTimeout = 3f;
        private const float LoadTimeout = 15f;
        private const float PositionInterval = 0.2f;
        private const int WarpSoulCost = 33;
        private const string WarpEntry = "dreamGate";

        private IHybridTransport _transport;
        private HybridPacketRouter _router;
        private HostConfigSettings _config;
        private WarpPhase _phase;
        private uint _requestId;
        private int _originScene;
        private static bool _learnedWarp;
        private float _echoStartedAt = -1f;
        private float _deadline;
        private float _toastDeadline;
        private string _statusToast;
        private float _nextPosition;
        private string _lastShadeScene;
        private Vector2 _lastShadePosition;
        private uint _lastPublishedShadeId;
        private uint _localShadeSeq;
        private readonly ShadeEpisodeTracker _shadeTracker = new();
        private GameManager _destGame;
        private string _destScene;
        private Vector2 _destPosition;
        private ProxyShade _proxyShade;
        private string _pendingShadeClear;
        private uint _pendingShadeClearId;
        private readonly ShadeProfile _publishedProfile = new();

        internal bool IsChanneling => _phase is WarpPhase.AwaitingStart or WarpPhase.Channeling or WarpPhase.AwaitingConfirm;

        /// <summary>Binds the warp channel, hero interruption hooks and scene entry handling to this session.</summary>
        public void Initialize(IHybridTransport transport, HybridPacketRouter router, HostConfigSettings config)
        {
            _transport = transport;
            _router = router;
            _config = config;
            _router.RegisterHandler(HybridPacketId.PartnerWarp, HandleWarpPacket);
            On.HeroController.TakeDamage += OnHeroTakeDamage;
            On.HeroController.Die += OnHeroDie;
            On.GameManager.FindEntryPoint += OnFindEntryPoint;
            _transport.OnPartnerDisconnected += OnPartnerDisconnect;
        }

        private System.Collections.IEnumerator OnHeroDie(On.HeroController.orig_Die orig, HeroController self)
        {
            var routine = orig(self);
            if (HybridCoopManager.Instance?.Downed?.IsDowned != true &&
                HybridCoopManager.Instance?.TrialOfRivals?.IsMatchActive != true)
            {
                _shadeTracker.NotifyLocalDeath();
            }
            return routine;
        }

        private void Update()
        {
            if (_transport == null)
                return;

            ObserveBench();
            if (_phase == WarpPhase.Loading)
            {
                // Never drop target warp coordinates while Unity is still actively loading the destination scene.
                var loadingGame = GameManager.UnsafeInstance;
                if (loadingGame && loadingGame.IsInSceneTransition)
                {
                    _deadline = Mathf.Max(_deadline, Time.unscaledTime + 5f);
                }
                else if (Time.unscaledTime >= _deadline)
                {
                    Cancel(CoopText.Pick("Warp failed.", "워프가 완료되지 않았습니다."));
                }
            }
            else if (_transport.IsConnected && HeroController.SilentInstance)
            {
                UpdateChannel();
            }

            if (_transport.IsConnected && Time.unscaledTime >= _nextPosition)
            {
                _nextPosition = Time.unscaledTime + PositionInterval;
                PublishPosition();
            }

            if (!string.IsNullOrEmpty(_pendingShadeClear))
            {
                var game = GameManager.UnsafeInstance;
                if (game && !game.IsInSceneTransition && game.gameState == GameState.PLAYING && HeroController.SilentInstance)
                {
                    string pending = _pendingShadeClear;
                    uint pendingId = _pendingShadeClearId;
                    _pendingShadeClear = null;
                    _pendingShadeClearId = 0;
                    if (_transport.IsConnected)
                        RecoverLocalShade(pending, pendingId);
                }
            }

            SyncPartnerProxyShade();
        }

        private void SyncPartnerProxyShade()
        {
            var game = GameManager.UnsafeInstance;
            var hero = HeroController.SilentInstance;
            var map = HybridCoopManager.Instance?.MapPins;
            string currentScene = UnitySceneManager.GetActiveScene().name;
            string targetScene = map?.PartnerShadeScene;

            bool shouldExist = _transport.IsConnected && game && hero && !game.IsInSceneTransition &&
                game.IsGameplayScene() && !string.IsNullOrEmpty(targetScene) && targetScene != "None" &&
                targetScene == currentScene;

            if (!shouldExist)
            {
                if (_proxyShade)
                {
                    _proxyShade.Retire();
                    _proxyShade = null;
                }
                return;
            }

            if (_proxyShade && (_proxyShade.ShadeScene != currentScene || _proxyShade.ShadeId != map.PartnerShadeId))
            {
                _proxyShade.Retire();
                _proxyShade = null;
            }

            if (!_proxyShade && hero.TryGetComponent<Renderer>(out var body))
            {
                _proxyShade = ProxyShade.Spawn(currentScene, map.PartnerShadeId, map.PartnerShadePosition, body, OnPartnerShadeDefeated);
            }
        }

        private void OnPartnerShadeDefeated(string scene, uint shadeId)
        {
            // A replacement can already be on the map before this frame's proxy sync.
            var map = HybridCoopManager.Instance?.MapPins;
            if (map == null || !ReviveEncounterRules.MatchesProxy(scene, shadeId,
                map.PartnerShadeScene, map.PartnerShadeId)) return;
            _proxyShade = null;
            map.ClearPartnerShade();
            if (_transport.IsConnected && !string.IsNullOrEmpty(scene))
            {
                Send(WarpPacketType.PartnerShadeCleared, writer =>
                {
                    writer.Write(scene);
                    writer.Write(shadeId);
                });
            }
        }

        private void RecoverLocalShade(string clearedScene, uint clearedShadeId)
        {
            // Validate the last published episode BEFORE writing the deferred slot.
            // A delayed clear must never evict a newer one during a scene transition.
            if (!ReviveEncounterRules.MatchesProxy(clearedScene, clearedShadeId,
                _shadeTracker.ActiveScene, _shadeTracker.CurrentShadeId)) return;
            var game = GameManager.UnsafeInstance;
            var data = PlayerData.instance;
            var hero = HeroController.SilentInstance;
            if (!game || game.IsInSceneTransition || game.gameState != GameState.PLAYING || !hero)
            {
                _pendingShadeClear = clearedScene;
                _pendingShadeClearId = clearedShadeId;
                return;
            }
            if (!_publishedProfile.Matches(game.profileID, data) ||
                string.IsNullOrEmpty(data.shadeScene) || data.shadeScene == "None" ||
                data.shadeScene != clearedScene)
                return;
            _shadeTracker.Observe(data.shadeScene, data.shadePositionX, data.shadePositionY);
            if (!_shadeTracker.MatchesActiveShade(clearedScene, clearedShadeId))
                return;

            if (data.geoPool > 0)
            {
                hero.AddGeo(data.geoPool);
                data.geoPool = 0;
            }

            data.EndSoulLimiter();
            data.soulLimited = false;
            data.shadeScene = "None";
            data.shadePositionX = 0f;
            data.shadePositionY = 0f;
            data.shadeMapZone = "";
            _lastShadeScene = "";
            _shadeTracker.Clear();

            PlayMakerFSM.BroadcastEvent("SOUL LIMITER DOWN");
            GameCameras.instance?.soulOrbFSM?.SendEvent("MP GAIN");

            var liveShade = GameObject.Find("Hollow Shade(Clone)");
            if (liveShade) Destroy(liveShade);

            // Pure diegetic cross-scene Soul recovery (zero text banner).
            if (hero.TryGetComponent<Renderer>(out var body))
                SoulReturn.Launch(hero.transform.position + new Vector3(0.8f, 4.2f, 0f), hero.transform, body);
            NativeFx.PlaySfx(NativeFx.TryGetFocusHealClip(), 0.88f, 1.0f);
            NativeFx.PlaySfx(NativeFx.TryGetNailArtChimeClip(), 0.26f, 1.08f);
        }

        private void UpdateChannel()
        {
            var game = GameManager.UnsafeInstance;
            bool canWarp = CanWarp(game, HeroController.SilentInstance, false);
            bool held = CoopInput.WarpHeld(_config.WarpKey, out bool viaGamepad);
            if (_phase != WarpPhase.Idle)
            {
                if (string.IsNullOrEmpty(_lockedKey) || !TryGetDestination(out var curKey, out _, out _) ||
                    curKey != _lockedKey || _remoteGeneration != _lockedGeneration)
                {
                    Cancel(null);
                    return;
                }
                if (!held || !canWarp || UnitySceneManager.GetActiveScene().handle != _originScene
                    || HasCancelInput(game.inputHandler?.inputActions, viaGamepad))
                {
                    Cancel(null);
                    return;
                }

                if (Time.unscaledTime < _deadline)
                    return;

                if (_phase == WarpPhase.Channeling)
                {
                    _phase = WarpPhase.AwaitingConfirm;
                    _deadline = Time.unscaledTime + ReplyTimeout;
                    SendQuery(WarpPacketType.ConfirmQuery);
                }
                else
                {
                    Cancel(null);
                }
                return;
            }

            if (!CoopInput.WarpPressed(_config.WarpKey) || !canWarp ||
                !TryGetDestination(out var destKey, out var destScene, out var destPos))
                return;
            if (PlayerData.instance == null || PlayerData.instance.MPCharge < WarpSoulCost)
            {
                Notify(CoopText.Pick("Not enough SOUL (33).", "영혼 부족 (33 필요)."));
                return;
            }

            _learnedWarp = true;
            _lockedKey = destKey;
            _lockedScene = destScene;
            _lockedPosition = destPos;
            _lockedGeneration = _remoteGeneration;
            unchecked { _requestId++; }
            _originScene = UnitySceneManager.GetActiveScene().handle;
            _phase = WarpPhase.AwaitingStart;
            _deadline = Time.unscaledTime + ReplyTimeout;
            SendQuery(WarpPacketType.SafetyQuery);
        }

        private static bool HasCancelInput(HeroActions actions, bool viaGamepad)
        {
            if (actions == null) return false;
            var mv = actions.moveVector.Value;
            bool moved = viaGamepad ? (Mathf.Abs(mv.x) > 0.25f || mv.y > 0.25f) : mv.sqrMagnitude > 0.04f;
            return moved || actions.attack.WasPressed
                || actions.jump.WasPressed || actions.dash.WasPressed || actions.superDash.WasPressed
                || actions.dreamNail.WasPressed || actions.cast.WasPressed || actions.quickCast.WasPressed
                || actions.focus.WasPressed;
        }

        private void OnHeroTakeDamage(On.HeroController.orig_TakeDamage orig, HeroController self,
            GameObject source, CollisionSide side, int damage, int hazard)
        {
            if (_phase is WarpPhase.AwaitingStart or WarpPhase.Channeling or WarpPhase.AwaitingConfirm
                && (damage > 0 || hazard > (int)HazardType.NON_HAZARD))
                Cancel(CoopText.Pick("Damage interrupted the warp.", "피격으로 인해 워프가 취소되었습니다."));
            orig(self, source, side, damage, hazard);
        }

        private static bool CanWarp(GameManager game, HeroController hero, bool requireGrounded)
        {
            if (!game || !hero || game.gameState != GameState.PLAYING || game.IsInSceneTransition
                || game.isPaused || hero.controlReqlinquished || !game.IsGameplayScene()
                || BossArenaDetector.IsReviveRuleScene() || HybridCoopManager.Instance?.Downed?.IsDowned == true)
                return false;

            var state = hero.cState;
            return !state.dead && !state.transitioning && !state.inAcid && !state.swimming
                && !state.hazardDeath && !state.hazardRespawning
                && (!requireGrounded || state.onGround);
        }

        private readonly BenchSession _seat = new();
        private PlayMakerFSM _bench;
        private int _awakeScene = -1;
        private string _remoteKey, _remoteScene;
        private Vector2 _remotePosition;
        private uint _remoteGeneration, _lockedGeneration;
        private float _seenAt;
        private string _lockedKey, _lockedScene;
        private Vector2 _lockedPosition;
        private float _nextSearch;

        private bool TryGetDestination(out string key, out string scene, out Vector2 position)
        {
            key = null;
            scene = null;
            position = default;
            var saves = HybridCoopManager.Instance?.SaveManager;
            if (saves == null || !saves.HasLoadedSlot || string.IsNullOrEmpty(_remoteKey)
                || Time.unscaledTime - _seenAt > 1.5f) return false;
            if (saves.Benches.TryGetValue(_remoteKey, out var visit))
            {
                key = visit.Key;
                scene = visit.Scene;
                position = new Vector2(visit.X, visit.Y + 0.95f);
                return true;
            }
            if (HybridCoopManager.Instance?.HostConfig?.AllowUnvisitedBenchWarp == true &&
                !string.IsNullOrEmpty(_remoteScene) && ValidWorldPoint(_remotePosition))
            {
                key = _remoteKey;
                scene = _remoteScene;
                position = new Vector2(_remotePosition.x, _remotePosition.y + 0.95f);
                return true;
            }
            return false;
        }

        internal bool EchoVisible => TryGetDestination(out _, out _, out _);

        private void ObserveBench()
        {
            var game = GameManager.UnsafeInstance;
            var hero = HeroController.SilentInstance;
            var saves = HybridCoopManager.Instance?.SaveManager;
            var data = PlayerData.instance;
            var scene = UnitySceneManager.GetActiveScene();
            if (!hero || !game || game.IsInSceneTransition || data == null || saves?.HasLoadedSlot != true
                || hero.cState.dead || hero.cState.hazardDeath || hero.cState.hazardRespawning)
            {
                _awakeScene = -1;
                ClearSeat();
                return;
            }
            if (!data.atBench)
            {
                if (game.gameState == GameState.PLAYING && !hero.controlReqlinquished) _awakeScene = scene.handle;
                ClearSeat();
                return;
            }
            if (data.respawnScene != scene.name || string.IsNullOrEmpty(data.respawnMarkerName)
                || BossArenaDetector.IsReviveRuleScene())
            {
                ClearSeat();
                return;
            }
            bool Matches(PlayMakerFSM f) => f && f.isActiveAndEnabled && f.gameObject.scene.handle == scene.handle
                && f.FsmName == "Bench Control" && f.name == data.respawnMarkerName
                && ((Vector2)(f.transform.position - hero.transform.position)).sqrMagnitude < 4f;
            if (!Matches(_bench))
            {
                _seat.Observe(null);
                _bench = null;
                if (Time.unscaledTime < _nextSearch) return;
                _nextSearch = Time.unscaledTime + 0.25f;
                foreach (var candidate in UnityCompat.FindAll<PlayMakerFSM>())
                    if (Matches(candidate)) { _bench = candidate; break; }
            }
            if (!_bench || _bench.ActiveStateName is "Get Off" or "Get Up" or "Get Right" or "Get Left" or "Regain Control")
            {
                _seat.Observe(null);
                return;
            }
            if (_seat.Key != null) return;
            var point = _bench.transform.position;
            var visit = new BenchVisit { Scene = scene.name, Marker = _bench.name, X = point.x, Y = point.y };
            if (!visit.Valid) return;
            string key = visit.Key;
            _seat.Observe(key);
            // Loading into a seated pose must not unlock a previously unknown bench.
            if (_awakeScene == scene.handle) saves.RecordBench(visit);
        }

        private void ClearSeat()
        {
            _bench = null;
            _seat.Observe(null);
        }

        private void SendQuery(WarpPacketType type) => Send(type, writer =>
        {
            writer.Write(_requestId);
            writer.Write(_lockedKey);
            writer.Write(_lockedGeneration);
        });

        private void SendSafetyResponse(WarpPacketType type, uint request, string key, uint generation)
        {
            ObserveBench();
            bool safe = _seat.Matches(key, generation) && !GameManager.UnsafeInstance.isPaused;
            Send(type, writer =>
            {
                writer.Write(request);
                writer.Write(safe);
                writer.Write(generation);
            });
        }

        private void PublishPosition()
        {
            var hero = HeroController.SilentInstance;
            var game = GameManager.UnsafeInstance;
            if (!hero || !game || game.IsInSceneTransition || !game.IsGameplayScene())
                return;
            if (_transport is EasyHKMPTransportAdapter && HybridCoopManager.Instance?.SaveManager?.HasLoadedSlot != true)
                return;

            bool grounded = hero.cState.onGround && !hero.cState.inAcid && !hero.cState.hazardDeath && !hero.cState.hazardRespawning;
            var map = HybridCoopManager.Instance?.MapPins;
            string scene = UnitySceneManager.GetActiveScene().name;
            Vector2 position = hero.transform.position;
            Vector2? mapPosition = map?.GetLocalMapPosition(game, scene, position);
            Send(WarpPacketType.PartnerPosition, writer =>
            {
                writer.Write(scene);
                WritePosition(writer, position);
                writer.Write(grounded);
                writer.Write(mapPosition.HasValue);
                if (mapPosition.HasValue)
                    WritePosition(writer, mapPosition.Value);
                writer.Write(_seat.Key ?? "");
                writer.Write(_seat.Generation);
            }, false);

            var data = PlayerData.instance;
            if (data == null)
                return;
            if (!_publishedProfile.Matches(game.profileID, data))
            {
                _publishedProfile.Bind(game.profileID, data);
                _shadeTracker.Clear();
                _lastShadeScene = null;
                _pendingShadeClear = null;
                _pendingShadeClearId = 0;
            }
            string shadeScene = string.IsNullOrEmpty(data.shadeScene) || data.shadeScene == "None" ? "" : data.shadeScene;
            var shade = shadeScene.Length > 0 ? new Vector2(data.shadePositionX, data.shadePositionY) : Vector2.zero;
            uint shadeId = _shadeTracker.Observe(shadeScene, shade.x, shade.y);
            if (_lastShadeScene == shadeScene &&
                (shadeScene.Length == 0 || (_lastShadePosition == shade && _lastPublishedShadeId == shadeId)))
                return;
            _lastShadeScene = shadeScene;
            _lastShadePosition = shade;
            _lastPublishedShadeId = shadeId;
            Vector2? projectedShade = null;
            if (shadeScene.Length > 0)
            {
                var shadeMap = (Vector2)data.shadeMapPos;
                projectedShade = ValidMapPoint(shadeMap) ? shadeMap : map?.GetLocalMapPosition(game, shadeScene, shade);
            }
            unchecked { _localShadeSeq++; }
            if (_localShadeSeq == 0) _localShadeSeq = 1;
            uint seq = _localShadeSeq;
            Send(WarpPacketType.PartnerShade, writer =>
            {
                writer.Write(shadeScene);
                WritePosition(writer, shade);
                writer.Write(projectedShade.HasValue);
                if (projectedShade.HasValue)
                    WritePosition(writer, projectedShade.Value);
                writer.Write(shadeId);
                writer.Write(seq);
            });
        }

        private void HandleWarpPacket(ushort sender, byte[] payload)
        {
            if (!_transport.IsConnected || sender != _transport.PartnerPlayerId || payload.Length < 1)
                return;

            using var buffer = new MemoryStream(payload);
            using var reader = new BinaryReader(buffer);
            var type = (WarpPacketType)reader.ReadByte();
            if (type is WarpPacketType.PartnerPosition or WarpPacketType.PartnerShade)
            {
                HandleLocation(type, reader);
                return;
            }

            if (type == WarpPacketType.PartnerShadeCleared)
            {
                string clearedScene = reader.ReadString();
                uint clearedShadeId = buffer.Position + 4 <= buffer.Length ? reader.ReadUInt32() : 0u;
                if (buffer.Position == buffer.Length && clearedScene.Length is > 0 and <= 80)
                    RecoverLocalShade(clearedScene, clearedShadeId);
                return;
            }

            uint request = reader.ReadUInt32();
            if (type is WarpPacketType.SafetyQuery or WarpPacketType.ConfirmQuery)
            {
                if (buffer.Position == buffer.Length) return;
                string key = reader.ReadString();
                uint generation = reader.ReadUInt32();
                if (buffer.Position == buffer.Length && key.Length <= 256)
                    SendSafetyResponse(type == WarpPacketType.SafetyQuery ? WarpPacketType.SafetyResponse
                        : WarpPacketType.ConfirmResponse, request, key, generation);
                return;
            }

            bool start = type == WarpPacketType.SafetyResponse && _phase == WarpPhase.AwaitingStart;
            bool finish = type == WarpPacketType.ConfirmResponse && _phase == WarpPhase.AwaitingConfirm;
            if (request != _requestId || (!start && !finish))
                return;
            if (!reader.ReadBoolean() || reader.ReadUInt32() != _lockedGeneration ||
                string.IsNullOrEmpty(_lockedKey) || !TryGetDestination(out var curKey, out _, out _) ||
                curKey != _lockedKey || _remoteGeneration != _lockedGeneration)
            {
                Cancel(null);
                return;
            }

            string scene = _lockedScene;
            var position = _lockedPosition;
            var game = GameManager.UnsafeInstance;
            if (buffer.Position != buffer.Length || scene.Length is 0 or > 80 || !ValidWorldPoint(position)
                || !Application.CanStreamedLevelBeLoaded(scene) || Hkmp.Util.SceneUtil.IsNonGameplayScene(scene)
                || !CoopInput.WarpHeld(_config.WarpKey, out bool viaGamepad) || !CanWarp(game, HeroController.SilentInstance, false)
                || UnitySceneManager.GetActiveScene().handle != _originScene
                || HasCancelInput(game.inputHandler?.inputActions, viaGamepad) || Time.unscaledTime >= _deadline)
            {
                Cancel(null);
                return;
            }

            if (start)
            {
                _phase = WarpPhase.Channeling;
                _deadline = Time.unscaledTime + ChannelDuration;
                NativeFx.StartChannelSfx(NativeFx.TryGetFocusChargeClip(), 0.42f, 0.98f);
            }
            else
            {
                ExecuteWarp(game, scene, position);
            }
        }

        private void HandleLocation(WarpPacketType type, BinaryReader reader)
        {
            string scene = reader.ReadString();
            Vector2 position = ReadPosition(reader);
            bool grounded = type == WarpPacketType.PartnerPosition && reader.ReadBoolean();
            Vector2? projected = reader.ReadBoolean() ? ReadPosition(reader) : (Vector2?)null;
            string bench = null;
            uint generation = 0;
            uint shadeId = 0;
            uint shadeSeq = 0;
            if (type == WarpPacketType.PartnerPosition && reader.BaseStream.Position < reader.BaseStream.Length)
            {
                bench = reader.ReadString();
                generation = reader.ReadUInt32();
                if (bench.Length > 256) return;
            }
            else if (type == WarpPacketType.PartnerShade && reader.BaseStream.Position + 4 <= reader.BaseStream.Length)
            {
                shadeId = reader.ReadUInt32();
                if (reader.BaseStream.Position + 4 <= reader.BaseStream.Length)
                    shadeSeq = reader.ReadUInt32();
            }
            if (reader.BaseStream.Position != reader.BaseStream.Length ||
                (type == WarpPacketType.PartnerPosition && scene.Length is 0 or > 80) ||
                (type == WarpPacketType.PartnerShade && scene.Length > 80) ||
                !ValidWorldPoint(position) || (projected.HasValue && !ValidMapPoint(projected.Value)))
                return;

            var map = HybridCoopManager.Instance?.MapPins;
            if (type == WarpPacketType.PartnerPosition)
            {
                _remoteKey = bench;
                _remoteScene = scene;
                _remotePosition = position;
                _remoteGeneration = generation;
                _seenAt = Time.unscaledTime;
                map?.UpdatePartnerTransform(scene, position, grounded, projected);
            }
            else
                map?.UpdatePartnerShade(scene, position, projected, shadeId, shadeSeq);
        }

        private void ExecuteWarp(GameManager game, string scene, Vector2 position)
        {
            var hero = HeroController.SilentInstance;
            if (!hero || PlayerData.instance == null || PlayerData.instance.MPCharge < WarpSoulCost)
            {
                Cancel(CoopText.Pick("Not enough SOUL (33 required).", "영혼이 부족합니다 (필요: 33)."));
                return;
            }

            if (UnitySceneManager.GetActiveScene().name == scene)
            {
                PlaceHero(hero, position);
                hero.TakeMP(WarpSoulCost);
                NativeFx.PlaySfx(NativeFx.TryGetFocusHealClip(), 0.65f, 1.08f);
                NativeFx.PlaySfx(NativeFx.TryGetShadowDashClip(), 0.28f, 1.24f);
                Cancel(null);
                return;
            }

            _destGame = game;
            _destScene = scene;
            _destPosition = position;
            _phase = WarpPhase.Loading;
            _deadline = Time.unscaledTime + LoadTimeout;
            game.OnFinishedEnteringScene += OnFinishedEntering;
            try
            {
                game.BeginSceneTransition(new GameManager.SceneLoadInfo
                {
                    SceneName = scene,
                    EntryGateName = WarpEntry,
                    WaitForSceneTransitionCameraFade = true
                });
            }
            catch (Exception e)
            {
                Modding.Logger.LogWarn("[HybridCoop] Partner warp transition failed: " + e.Message);
                Cancel(CoopText.Pick("Warp failed.", "워프가 완료되지 않았습니다."));
            }
        }

        private Vector2? OnFindEntryPoint(On.GameManager.orig_FindEntryPoint orig, GameManager self, string name, Scene scene)
        {
            if (_phase == WarpPhase.Loading && self == _destGame && name == WarpEntry
                && (scene.IsValid() ? scene.name == _destScene
                    : UnitySceneManager.GetActiveScene().name == _destScene || self.nextSceneName == _destScene))
                return _destPosition;

            return orig(self, name, scene);
        }

        private void OnFinishedEntering()
        {
            if (_phase != WarpPhase.Loading || UnitySceneManager.GetActiveScene().name != _destScene)
                return;

            var hero = HeroController.SilentInstance;
            if (hero && PlayerData.instance?.MPCharge >= WarpSoulCost)
            {
                PlaceHero(hero, _destPosition);
                hero.TakeMP(WarpSoulCost);
                NativeFx.PlaySfx(NativeFx.TryGetFocusHealClip(), 0.65f, 1.08f);
                NativeFx.PlaySfx(NativeFx.TryGetShadowDashClip(), 0.28f, 1.24f);
            }
            Cancel(null);
        }

        private static void PlaceHero(HeroController hero, Vector2 position)
        {
            // Stay on the same platform. Keep the bench center if neither side is clear.
            foreach (int side in new[] { 1, -1 })
            {
                Vector2 nearby = position + Vector2.right * (side * 1.85f);
                if (Physics2D.Linecast(position, nearby, 1 << 8).collider ||
                    !Revive.DownedController.TryGroundedPosition(hero, nearby, 1.65f, out var safe) ||
                    Mathf.Abs(safe.y - position.y) > 0.5f ||
                    Physics2D.OverlapBox(safe, new Vector2(0.8f, 1.6f), 0f, 1 << 8)) continue;
                position = safe;
                break;
            }
            hero.transform.position = new Vector3(position.x, position.y, hero.transform.position.z);
            if (hero.TryGetComponent<Rigidbody2D>(out var body))
            {
                body.position = position;
#if GAME_12620
                body.linearVelocity = Vector2.zero;
#else
                body.velocity = Vector2.zero;
#endif
            }
        }

        private void Send(WarpPacketType type, Action<BinaryWriter> write, bool reliable = true)
        {
            using var buffer = new MemoryStream();
            using var writer = new BinaryWriter(buffer);
            writer.Write((byte)type);
            write(writer);
            if (reliable) _router.SendReliable(HybridPacketId.PartnerWarp, buffer.ToArray());
            else _router.SendUnreliable(HybridPacketId.PartnerWarp, buffer.ToArray());
        }

        private static void WritePosition(BinaryWriter writer, Vector2 position)
        {
            writer.Write(position.x);
            writer.Write(position.y);
        }

        private static Vector2 ReadPosition(BinaryReader reader) => new(reader.ReadSingle(), reader.ReadSingle());

        private static bool ValidWorldPoint(Vector2 point) => Mathf.Abs(point.x) < 10000f && Mathf.Abs(point.y) < 10000f;
        private static bool ValidMapPoint(Vector2 point) => Mathf.Abs(point.x) < 200f && Mathf.Abs(point.y) < 200f;

        private void OnPartnerDisconnect(ushort _)
        {
            if (_phase != WarpPhase.Loading)
                Cancel(null);
            if (_proxyShade)
            {
                _proxyShade.Retire();
                _proxyShade = null;
            }
            _pendingShadeClear = null;
            _pendingShadeClearId = 0;
            _publishedProfile.Bind(0, null);
            _shadeTracker.Clear();
            _remoteKey = null;
            _lastShadeScene = null;
            _nextPosition = 0f;
        }

        private void Cancel(string reason)
        {
            NativeFx.StopChannelSfx();
            if (_destGame)
                _destGame.OnFinishedEnteringScene -= OnFinishedEntering;
            _lockedKey = null;
            _lockedScene = null;
            _destGame = null;
            _destScene = null;
            _phase = WarpPhase.Idle;
            if (!string.IsNullOrEmpty(reason))
                Notify(reason);
        }

        private void Notify(string reason)
        {
            _statusToast = reason;
            _toastDeadline = Time.unscaledTime + 2.5f;
        }

        private void OnGUI()
        {
            if (_phase is WarpPhase.Channeling or WarpPhase.AwaitingConfirm)
            {
                // D17: Cap visual fill at 95% during AwaitingConfirm so players hold until teleport begins.
                float progress = _phase == WarpPhase.Channeling
                    ? Mathf.Clamp(1f - (_deadline - Time.unscaledTime) / ChannelDuration, 0f, 0.95f)
                    : 0.95f;
                Hkmp.Ui.CoopHud.SoulBar(progress);
                return;
            }

            if (Time.unscaledTime < _toastDeadline)
            {
                float age = 2.5f - (_toastDeadline - Time.unscaledTime);
                Hkmp.Ui.CoopHud.Whisper(_statusToast, age * 0.8f);
                return;
            }

            if (_phase == WarpPhase.Idle && EchoVisible && CanWarp(GameManager.UnsafeInstance, HeroController.SilentInstance, false))
            {
                if (_echoStartedAt < 0f) _echoStartedAt = Time.unscaledTime;
                float elapsed = Time.unscaledTime - _echoStartedAt;
                float s = Hkmp.Ui.CoopHud.Scale;
                Hkmp.Ui.CoopHud.Beacon(new Vector2(32f * s, Screen.height - 32f * s), elapsed);
                if (!_learnedWarp)
                {
                    Hkmp.Ui.CoopHud.DelayedWhisper(
                        CoopText.Pick($"Hold [{_config.WarpKey} / ↓+Map] · Join at bench",
                            $"[{_config.WarpKey} / ↓+지도] 홀드 · 벤치 합류"),
                        elapsed, 4.5f);
                }
            }
            else
            {
                _echoStartedAt = -1f;
            }
        }

        private void OnDestroy()
        {
            On.HeroController.TakeDamage -= OnHeroTakeDamage;
            On.HeroController.Die -= OnHeroDie;
            On.GameManager.FindEntryPoint -= OnFindEntryPoint;
            if (_transport != null)
                _transport.OnPartnerDisconnected -= OnPartnerDisconnect;
            Cancel(null);
        }

        private enum WarpPhase : byte { Idle, AwaitingStart, Channeling, AwaitingConfirm, Loading }
    }
}
