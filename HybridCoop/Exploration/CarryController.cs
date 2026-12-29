using System.Collections;
using System.IO;
using EasyHKMP.HybridCoop.Core;
using EasyHKMP.HybridCoop.Revive;
using GlobalEnums;
using Hkmp.Api.Client;
using UnityEngine;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace EasyHKMP.HybridCoop.Exploration;

internal sealed class CarryController : MonoBehaviour {
    private const float OfferDuration = 8f;
    private const float TransitionTimeout = 18f;
    private const float PartnerArrivalGrace = 3f;
    private const float MountRange = 2.6f;
    private const float DamageDelay = 12f;
    private const float DamageInterval = 5f;
    private const string RidingPose = "Sit Lean";

    private enum State { Idle, Offering, Offered, Accepting, Carrying, Riding }
    private enum Event : byte { Offer, Accept, Mount, Cancel, RequestDrop, Drop, FollowGate, Hazard }

    private HybridCoopManager _coop;
    private EasyHKMPTransportAdapter _transport;
    private State _state;
    private int _nextId;
    private int _id;
    private string _scene;
    private string _destination;
    private float _deadline;
    private float _partnerMissingSince = -1f;
    private float _carrySeconds;
    private float _nextDamage;
    private bool _dropRequested;
    private bool _recoveringHazard;
    private HeroController _rider;
    private Rigidbody2D _riderBody;
    private bool _riderWasSimulated;
    private bool _lockedControl;
    private Transform _remoteRider;
    private Vector3 _remoteRiderPosition;
    private Vector3 _remoteRiderScale;

    private IClientPlayer Partner => _transport.IsConnected
        ? _transport.ClientManager.GetPlayer(_transport.PartnerPlayerId) : null;

    internal void Initialize(HybridCoopManager coop, EasyHKMPTransportAdapter transport) {
        _coop = coop;
        _transport = transport;
        coop.Router.RegisterHandler(HybridPacketId.Carry, Receive);
        transport.OnPartnerDisconnected += OnPartnerDisconnected;
        On.GameManager.BeginSceneTransition += OnBeginSceneTransition;
        On.HeroController.DieFromHazard += OnDieFromHazard;
    }

    private void Update() {
        var game = GameManager.instance;
        var hero = HeroController.instance;
        if (!_transport.IsConnected || !game || !hero) {
            ResetCarry();
            return;
        }

        string scene = UnitySceneManager.GetActiveScene().name;
        if (_state != State.Idle && !UpdateConnection(game, hero, scene)) return;
        if (!CanPlay(game, hero)) return;

        if (Input.GetKeyDown(KeyCode.G) && (_state == State.Riding || game.inputHandler?.acceptingInput == true)) {
            switch (_state) {
                case State.Idle when CanMount(hero):
                    _id = ++_nextId;
                    _scene = scene;
                    _state = State.Offering;
                    _deadline = Time.unscaledTime + OfferDuration;
                    Send(Event.Offer);
                    break;
                case State.Offered when CanMount(hero):
                    _state = State.Accepting;
                    Send(Event.Accept);
                    break;
                case State.Carrying:
                    _dropRequested = true;
                    break;
                case State.Riding:
                    _dropRequested = true;
                    Send(Event.RequestDrop);
                    break;
            }
        }

        if (_state == State.Carrying) UpdateCarrier(hero);
    }

    private bool UpdateConnection(GameManager game, HeroController hero, string scene) {
        if (_destination != null) {
            if (scene == _destination && CanPlay(game, hero) && Partner?.IsInLocalScene == true) {
                _scene = scene;
                _destination = null;
                if (_state == State.Riding && !LockRider(hero)) {
                    Cancel();
                    return false;
                }
            } else {
                if (Time.unscaledTime > _deadline) Cancel();
                return false;
            }
        }

        if (scene != _scene || hero.cState.dead || _coop.Downed.IsDowned || _coop.Downed.IsPartnerDowned ||
            _state is State.Offering or State.Offered or State.Accepting && Time.unscaledTime > _deadline) {
            Cancel();
            return false;
        }

        if (Partner?.IsInLocalScene == true) {
            _partnerMissingSince = -1f;
            return true;
        }

        if (_partnerMissingSince < 0f) _partnerMissingSince = Time.unscaledTime;
        if (Time.unscaledTime - _partnerMissingSince >= PartnerArrivalGrace) Cancel();
        return false;
    }

    private bool CanPlay(GameManager game, HeroController hero) =>
        game && hero && game.gameState == GameState.PLAYING && game.IsGameplayScene() &&
        !game.isPaused && !game.IsInSceneTransition && !hero.cState.transitioning &&
        !hero.cState.dead && !_coop.Downed.IsDowned;

    private bool CanMount(HeroController hero) {
        var partner = Partner;
        return hero.cState.onGround && !hero.controlReqlinquished && !hero.cState.hazardDeath &&
            !hero.cState.hazardRespawning && PlayerData.instance?.atBench == false &&
            !_coop.Downed.IsPartnerDowned && !BossArenaDetector.IsReviveRuleScene() &&
            partner?.IsInLocalScene == true && partner.PlayerObject &&
            ((Vector2)(partner.PlayerObject.transform.position - hero.transform.position)).sqrMagnitude <= MountRange * MountRange;
    }

    private void UpdateCarrier(HeroController hero) {
        if (hero.cState.hazardDeath || hero.cState.hazardRespawning) {
            _recoveringHazard = true;
            return;
        }

        if ((_recoveringHazard || _dropRequested) && hero.cState.onGround) {
            Vector2 near = _recoveringHazard ? hero.transform.position : BackOf(hero.transform, false);
            if (!DownedController.TryGroundedPosition(hero, near + Vector2.up * 0.4f, 1.1f, out var safe) &&
                !DownedController.TryGroundedPosition(hero, hero.transform.position, 0.9f, out safe)) {
                return;
            }

            bool hazard = _recoveringHazard;
            Send(hazard ? Event.Hazard : Event.Drop, point: safe);
            _coop.Effects.Carry(hero.gameObject, false);
            ResetCarry();
            return;
        }

        _carrySeconds += Time.deltaTime;
        if (_carrySeconds >= _nextDamage) {
            _nextDamage += DamageInterval;
            hero.TakeDamage(gameObject, CollisionSide.other, 1, 0);
        }
    }

    private void LateUpdate() {
        if (_destination != null || !CanPlay(GameManager.instance, HeroController.instance)) return;
        var partner = Partner;
        if (partner?.IsInLocalScene != true || !partner.PlayerObject) return;

        if (_state == State.Riding && _rider) {
            var carrier = partner.PlayerObject.transform;
            MoveRider(_rider.transform, carrier);
            bool faceRight = carrier.lossyScale.x < 0f;
            if (_rider.cState.facingRight != faceRight) {
                if (faceRight) _rider.FaceRight();
                else _rider.FaceLeft();
            }
            HoldPose(_rider.gameObject);
        } else if (_state == State.Carrying) {
            if (_remoteRider != partner.PlayerObject.transform) {
                RestoreRemoteRider();
                _remoteRider = partner.PlayerObject.transform;
                _remoteRiderPosition = _remoteRider.localPosition;
                _remoteRiderScale = _remoteRider.localScale;
            }

            var carrier = HeroController.instance.transform;
            MoveRider(_remoteRider, carrier);
            var scale = _remoteRider.localScale;
            scale.x = Mathf.Abs(scale.x) * Mathf.Sign(carrier.lossyScale.x);
            _remoteRider.localScale = scale;
            HoldPose(partner.PlayerObject);
        }
    }

    private static void MoveRider(Transform rider, Transform carrier) {
        Vector2 back = BackOf(carrier, true);
        rider.position = new Vector3(back.x, back.y, rider.position.z);
    }

    private static Vector2 BackOf(Transform carrier, bool onBack) {
        float side = Mathf.Sign(carrier.lossyScale.x);
        return (Vector2)carrier.position + new Vector2(side * (onBack ? 0.48f : 0.83f), onBack ? 0.75f : 0f);
    }

    private static void HoldPose(GameObject rider) {
        if (!rider.TryGetComponent<tk2dSpriteAnimator>(out var animator)) return;
        var clip = animator.GetClipByName(RidingPose);
        if (clip?.frames is not { Length: > 0 } frames) return;
        var frame = frames[frames.Length - 1];
        animator.SetSprite(frame.spriteCollection, frame.spriteId);
    }

    private bool LockRider(HeroController hero) {
        if (!hero || hero.controlReqlinquished || !hero.TryGetComponent(out _riderBody)) return false;
        _rider = hero;
        _riderWasSimulated = _riderBody.simulated;
        hero.RelinquishControl();
        _lockedControl = true;
        _riderBody.simulated = false;
        return true;
    }

    private void UnlockRider() {
        if (_riderBody) _riderBody.simulated = _riderWasSimulated;
        if (_rider && _lockedControl && !_rider.cState.dead && !_rider.cState.transitioning) {
            _rider.RegainControl();
        }
        _rider = null;
        _riderBody = null;
        _lockedControl = false;
    }

    private void RestoreRemoteRider() {
        if (_remoteRider) {
            _remoteRider.localPosition = _remoteRiderPosition;
            _remoteRider.localScale = _remoteRiderScale;
        }
        _remoteRider = null;
    }

    private void OnBeginSceneTransition(On.GameManager.orig_BeginSceneTransition orig, GameManager game,
        GameManager.SceneLoadInfo info) {
        if (_destination == null) {
            if (_state == State.Carrying && !_recoveringHazard && IsGate(info.SceneName, info.EntryGateName)) {
                Send(Event.FollowGate, info.SceneName, info.EntryGateName);
                WaitForDestination(info.SceneName);
            } else if (_state != State.Idle) {
                Cancel();
            }
        }
        orig(game, info);
    }

    private bool IsGate(string destination, string entry) {
        var hero = HeroController.instance;
        if (string.IsNullOrEmpty(destination) || string.IsNullOrEmpty(entry) ||
            destination.Length > 80 || entry.Length > 80 || destination == _scene ||
            !hero || !Application.CanStreamedLevelBeLoaded(destination) || Hkmp.Util.SceneUtil.IsNonGameplayScene(destination))
            return false;

        Vector2 position = hero.transform.position;
        foreach (var gate in TransitionPoint.TransitionPoints) {
            if (gate && gate.isActiveAndEnabled && gate.targetScene == destination && gate.entryPoint == entry &&
                ((Vector2)gate.transform.position - position).sqrMagnitude <= 36f)
                return true;
        }
        return false;
    }

    private void WaitForDestination(string destination) {
        _destination = destination;
        _deadline = Time.unscaledTime + TransitionTimeout;
        _partnerMissingSince = -1f;
        UnlockRider();
        RestoreRemoteRider();
    }

    private IEnumerator OnDieFromHazard(On.HeroController.orig_DieFromHazard orig, HeroController hero,
        HazardType type, float angle) {
        if (_state == State.Carrying && hero == HeroController.instance) _recoveringHazard = true;
        return orig(hero, type, angle);
    }

    private void Send(Event kind, string destination = null, string gate = null, Vector2 point = default) {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        writer.Write((byte)kind);
        writer.Write(_id);
        writer.Write(_scene);
        if (kind == Event.FollowGate) {
            writer.Write(destination);
            writer.Write(gate);
        } else if (kind is Event.Drop or Event.Hazard) {
            writer.Write(point.x);
            writer.Write(point.y);
        }
        _coop.Router.SendReliable(HybridPacketId.Carry, buffer.ToArray());
    }

    private void Receive(ushort player, byte[] payload) {
        if (!_transport.IsConnected || player != _transport.PartnerPlayerId || payload.Length < 7) return;
        using var reader = new BinaryReader(new MemoryStream(payload));
        var kind = (Event)reader.ReadByte();
        int id = reader.ReadInt32();
        string scene = reader.ReadString();
        var game = GameManager.instance;
        var hero = HeroController.instance;
        if (kind == Event.Offer && reader.BaseStream.Position == payload.Length && scene == UnitySceneManager.GetActiveScene().name &&
            (_state == State.Idle || _state == State.Offering && !_transport.IsHost) &&
            CanPlay(game, hero) && CanMount(hero)) {
            _id = id;
            _scene = scene;
            _state = State.Offered;
            _deadline = Time.unscaledTime + OfferDuration;
            return;
        }

        if (_state == State.Idle || id != _id) return;
        if (kind == Event.Cancel && reader.BaseStream.Position == payload.Length) {
            ResetCarry();
            return;
        }
        if (scene != _scene || _destination != null) return;
        switch (kind) {
            case Event.Accept when _state == State.Offering && reader.BaseStream.Position == payload.Length:
                if (!CanPlay(game, hero) || !CanMount(hero)) {
                    Cancel();
                    break;
                }
                _state = State.Carrying;
                _carrySeconds = 0f;
                _nextDamage = DamageDelay;
                Send(Event.Mount);
                _coop.Effects.Carry(hero.gameObject, true);
                break;
            case Event.Mount when _state == State.Accepting && reader.BaseStream.Position == payload.Length:
                if (!CanPlay(game, hero) || !LockRider(hero)) {
                    Cancel();
                    break;
                }
                _state = State.Riding;
                _coop.Effects.Carry(Partner?.PlayerObject, true);
                break;
            case Event.RequestDrop when _state == State.Carrying && reader.BaseStream.Position == payload.Length:
                _dropRequested = true;
                break;
            case Event.Drop or Event.Hazard when _state == State.Riding:
                FinishRiderDrop(reader, hero, kind == Event.Hazard);
                break;
            case Event.FollowGate when _state == State.Riding:
                string destination = reader.ReadString();
                string gate = reader.ReadString();
                if (reader.BaseStream.Position != payload.Length || !CanPlay(game, hero) || !IsGate(destination, gate)) {
                    Cancel();
                    break;
                }
                WaitForDestination(destination);
                game.BeginSceneTransition(new GameManager.SceneLoadInfo {
                    SceneName = destination, EntryGateName = gate, WaitForSceneTransitionCameraFade = true
                });
                break;
        }
    }

    private void FinishRiderDrop(BinaryReader reader, HeroController hero, bool hazard) {
        Vector2 point = new(reader.ReadSingle(), reader.ReadSingle());
        if (reader.BaseStream.Position != reader.BaseStream.Length || !hero ||
            UnitySceneManager.GetActiveScene().name != _scene ||
            !(Mathf.Abs(point.x) < 10000f && Mathf.Abs(point.y) < 10000f) ||
            !hazard && (point - (Vector2)hero.transform.position).sqrMagnitude > 36f) {
            Cancel();
            return;
        }

        var carrier = Partner?.PlayerObject;
        ResetCarry();
        if (hazard) hero.TakeDamage(gameObject, CollisionSide.other, 1, 0);
        if (!hero.cState.dead && DownedController.TryGroundedPosition(hero, point + Vector2.up * 0.3f, 1.2f, out var safe))
            DownedController.PlaceHero(hero, safe);
        _coop.Effects.Carry(carrier, false);
    }

    private void Cancel() {
        Send(Event.Cancel);
        ResetCarry();
    }

    private void ResetCarry() {
        UnlockRider();
        RestoreRemoteRider();
        _state = State.Idle;
        _scene = null;
        _destination = null;
        _dropRequested = false;
        _recoveringHazard = false;
        _partnerMissingSince = -1f;
    }

    private void OnGUI() {
        if (_destination != null || !CanPlay(GameManager.instance, HeroController.instance)) return;
        string message = _state switch {
            State.Offering => "동행 요청을 보냈습니다",
            State.Offered => "동행 요청 · G로 수락",
            State.Carrying or State.Riding => _dropRequested ? "안전한 발판에서 내립니다" : "동행 중 · G로 내리기",
            _ => null
        };
        if (message != null)
            GUI.Box(new Rect((Screen.width - 240f) * 0.5f, Screen.height * 0.82f, 240f, 28f), message);
    }

    private void OnPartnerDisconnected(ushort _) => ResetCarry();

    private void OnDestroy() {
        if (_transport != null) _transport.OnPartnerDisconnected -= OnPartnerDisconnected;
        On.GameManager.BeginSceneTransition -= OnBeginSceneTransition;
        On.HeroController.DieFromHazard -= OnDieFromHazard;
        ResetCarry();
    }
}
