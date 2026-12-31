using CoopText = Hkmp.Ui.CoopText;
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

    private enum State { Idle, Offering, Offered, Accepting, Carrying, Riding }
    private enum Event : byte { Offer, Accept, Mount, Cancel, RequestDrop, Drop, FollowGate, Hazard, Warning, Burst, HopOff }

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
    private bool _warningSent;
    private static bool _learnedCarry, _learnedRelease;
    private float _mountedAt;
    private float _offeredAt;
    private bool _dropRequested;
    private bool _riderDismountNow;
    private bool _recoveringHazard;
    private HeroController _rider;
    private Rigidbody2D _riderBody;
    private bool _riderWasSimulated;
    private bool _lockedControl;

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
        var hero = HeroController.SilentInstance;
        if (!_transport.IsConnected || !game || !hero) {
            ResetCarry();
            return;
        }

        string scene = UnitySceneManager.GetActiveScene().name;
        if (_state != State.Idle && !UpdateConnection(game, hero, scene)) return;
        if (!CanPlay(game, hero)) return;

        if (_state == State.Riding) {
            // G / Up+Map queues a safe dismount on landing; Jump / Dash lets the rider hop off immediately, even mid-air.
            if (CoopInput.CarryPressed()) {
                CoopInput.ConsumeCarry();
                _learnedRelease = true;
                _dropRequested = true;
                Send(Event.RequestDrop);
            } else if (Time.unscaledTime - _mountedAt > 0.2f && CoopInput.RiderHopOffPressed()) {
                _learnedRelease = true;
                _dropRequested = true;
                Send(Event.HopOff);
            }
        } else if (CoopInput.CarryPressed() && game.inputHandler?.acceptingInput == true) {
            switch (_state) {
                case State.Idle when CanMount(hero):
                    CoopInput.ConsumeCarry();
                    _id = ++_nextId;
                    _scene = scene;
                    _state = State.Offering;
                    _deadline = Time.unscaledTime + OfferDuration;
                    Send(Event.Offer);
                    break;
                case State.Offered when CanMount(hero):
                    CoopInput.ConsumeCarry();
                    _learnedCarry = true;
                    _state = State.Accepting;
                    Send(Event.Accept);
                    break;
                case State.Carrying:
                    CoopInput.ConsumeCarry();
                    _learnedRelease = true;
                    _dropRequested = true;
                    break;
            }
        }

        if (_state is State.Offering or State.Offered or State.Accepting)
            _coop.Effects.Invite(hero.gameObject, Partner?.PlayerObject);
        if (_state == State.Carrying) UpdateCarrier(hero);
        else if (_state == State.Riding) _carrySeconds += Time.deltaTime;
        if (_state is State.Carrying or State.Riding)
            _coop.Effects.Pressure(_nextDamage - _carrySeconds, _state == State.Carrying);
    }

    private static bool IsCarryBlockedInCurrentRoom() {
        if (BossArenaDetector.IsReviveRuleScene()) return true;
        var active = UnitySceneManager.GetActiveScene();
        return !string.IsNullOrEmpty(active.name) && BossArenaDetector.IsBossCandidateScene(active) &&
            BossArenaDetector.HasUnbeatenRegularBoss(active);
    }

    private bool UpdateConnection(GameManager game, HeroController hero, string scene) {
        if (_destination != null) {
            if (scene == _destination && CanPlay(game, hero) && Partner?.IsInLocalScene == true) {
                _scene = scene;
                _destination = null;
                if (IsCarryBlockedInCurrentRoom()) {
                    Cancel();
                    return false;
                }
                if (_state == State.Riding && !LockRider(hero)) {
                    Cancel();
                    return false;
                }
                if (_state == State.Riding) _coop.Effects.Carry(Partner.PlayerObject, hero.gameObject, false);
                else _coop.Effects.Carry(hero.gameObject, Partner.PlayerObject, false);
            } else {
                if (Time.unscaledTime > _deadline) Cancel();
                return false;
            }
        }

        if (scene != _scene || hero.cState.dead || _coop.Downed.IsDowned || _coop.Downed.IsPartnerDowned ||
            (_state is State.Carrying or State.Riding && IsCarryBlockedInCurrentRoom()) ||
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
        if (CoopInput.IsExclusivePromptActive) return false;
        var partner = Partner;
        return hero.cState.onGround && !hero.controlReqlinquished && !hero.cState.hazardDeath &&
            !hero.cState.hazardRespawning && PlayerData.instance?.atBench == false &&
            !_coop.Downed.IsPartnerDowned && !IsCarryBlockedInCurrentRoom() &&
            partner?.IsInLocalScene == true && partner.PlayerObject &&
            ((Vector2)(partner.PlayerObject.transform.position - hero.transform.position)).sqrMagnitude <= MountRange * MountRange;
    }

    internal void CancelPendingOfferForExclusivePrompt() {
        if (_state is State.Offering or State.Offered or State.Accepting) {
            Cancel();
        }
    }

    private void UpdateCarrier(HeroController hero) {
        if (hero.cState.hazardDeath || hero.cState.hazardRespawning) {
            _recoveringHazard = true;
            return;
        }

        if (_riderDismountNow && !_recoveringHazard) {
            Vector2 releasePos;
            if (hero.cState.onGround) {
                Vector2 near = BackOf(hero.transform, false);
                if (!DownedController.TryGroundedPosition(hero, near + Vector2.up * 0.4f, 2.1f, out releasePos) &&
                    !DownedController.TryGroundedPosition(hero, hero.transform.position, 1.7f, out releasePos)) {
                    releasePos = hero.transform.position;
                }
            } else {
                // Immediate mid-air hop-off when the rider chooses to dismount in flight.
                releasePos = (Vector2)hero.transform.position + Vector2.up * 0.35f;
            }

            Send(Event.Drop, point: releasePos);
            ResetCarry(true, releasePos);
            return;
        }

        if ((_recoveringHazard || _dropRequested) && hero.cState.onGround) {
            Vector2 near = _recoveringHazard ? hero.transform.position : BackOf(hero.transform, false);
            if (!DownedController.TryGroundedPosition(hero, near + Vector2.up * 0.4f, 2.1f, out var safe) &&
                !DownedController.TryGroundedPosition(hero, hero.transform.position, 1.7f, out safe)) {
                return;
            }

            bool hazard = _recoveringHazard;
            Send(hazard ? Event.Hazard : Event.Drop, point: safe);
            ResetCarry(true, safe);
            return;
        }

        _carrySeconds += Time.deltaTime;
        if (_carrySeconds >= _nextDamage) {
            _nextDamage += DamageInterval;
            _warningSent = false;
            Send(Event.Burst);
            _coop.Effects.Burst();
            hero.TakeDamage(gameObject, CollisionSide.other, 1, 0);
        } else if (!_warningSent && _nextDamage - _carrySeconds <= 3.5f) {
            _warningSent = true;
            Send(Event.Warning);
        }
    }

    private void LateUpdate() {
        if (_destination != null || !CanPlay(GameManager.instance, HeroController.SilentInstance)) return;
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
        var hero = HeroController.SilentInstance;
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
        _coop.Effects.StopSoul();
        _destination = destination;
        _deadline = Time.unscaledTime + TransitionTimeout;
        _partnerMissingSince = -1f;
        UnlockRider();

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
        } else if (kind == Event.Warning) {
            writer.Write(_nextDamage - _carrySeconds);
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
        var hero = HeroController.SilentInstance;
        if (kind == Event.Offer && reader.BaseStream.Position == payload.Length && scene == UnitySceneManager.GetActiveScene().name &&
            (_state == State.Idle || _state == State.Offering && !_transport.IsHost) &&
            CanPlay(game, hero) && CanMount(hero)) {
            _id = id;
            _scene = scene;
            _state = State.Offered;
            _offeredAt = Time.unscaledTime;
            _deadline = Time.unscaledTime + OfferDuration;
            _coop.Effects.InviteChime();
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
                _mountedAt = Time.unscaledTime;
                _warningSent = false;
                _carrySeconds = 0f;
                _nextDamage = DamageDelay;
                Send(Event.Mount);
                _coop.Effects.Carry(hero.gameObject, Partner?.PlayerObject, true);
                break;
            case Event.Mount when _state == State.Accepting && reader.BaseStream.Position == payload.Length:
                if (!CanPlay(game, hero) || !LockRider(hero)) {
                    Cancel();
                    break;
                }
                _state = State.Riding;
                _mountedAt = Time.unscaledTime;
                _carrySeconds = 0f;
                _nextDamage = DamageDelay;
                _coop.Effects.Carry(Partner?.PlayerObject, hero.gameObject, true);
                break;
            // Only the carrier decides damage. These events align the remote animation.
            case Event.Warning when _state == State.Riding && payload.Length - reader.BaseStream.Position == sizeof(float):
                float left = reader.ReadSingle();
                if (left > 0f && left <= 3.5f) _nextDamage = _carrySeconds + left;
                break;
            case Event.Burst when _state == State.Riding && reader.BaseStream.Position == payload.Length:
                _nextDamage = _carrySeconds + DamageInterval;
                _coop.Effects.Burst();
                break;
            case Event.RequestDrop when _state == State.Carrying && reader.BaseStream.Position == payload.Length:
                _dropRequested = true;
                break;
            case Event.HopOff when _state == State.Carrying && reader.BaseStream.Position == payload.Length:
                _dropRequested = true;
                _riderDismountNow = true;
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

        ResetCarry(true, point);
        if (hazard) hero.TakeDamage(gameObject, CollisionSide.other, 1, 0);
        if (!hero.cState.dead) {
            if (DownedController.TryGroundedPosition(hero, point + Vector2.up * 0.3f, 2.1f, out var safe)) {
                DownedController.PlaceHero(hero, safe);
            } else {
                DownedController.PlaceHero(hero, point);
                _coop?.Effects?.HopOffSfx();
                if (hero.TryGetComponent<Rigidbody2D>(out var body)) {
#if GAME_12620
                    body.linearVelocity = new Vector2(body.linearVelocity.x * 0.5f, 7.5f);
#else
                    body.velocity = new Vector2(body.velocity.x * 0.5f, 7.5f);
#endif
                }
            }
        }
    }

    private void Cancel() {
        Send(Event.Cancel);
        ResetCarry();
    }

    private void ResetCarry(bool release = false, Vector2 point = default) {
        if (_state is State.Offering or State.Offered or State.Accepting) _coop?.Effects?.EndInvite();
        if (_state is State.Riding or State.Carrying && _coop != null && _coop.Effects != null) {
            if (release) _coop.Effects.ReleaseSoul(point);
            else _coop.Effects.StopSoul();
        }
        UnlockRider();

        _state = State.Idle;
        _scene = null;
        _destination = null;
        _dropRequested = false;
        _riderDismountNow = false;
        _recoveringHazard = false;
        _partnerMissingSince = -1f;
    }

    private void OnGUI() {
        if (_destination != null || CoopInput.IsExclusivePromptActive || !CanPlay(GameManager.instance, HeroController.SilentInstance)) return;
        if (_state == State.Offered && !_learnedCarry) {
            Hkmp.Ui.CoopHud.DelayedWhisper(
                CoopText.Pick("G / ↑+Map · Join", "G / ↑+지도 · 동행"),
                Time.unscaledTime - _offeredAt, 2.5f);
        } else if (_state is State.Carrying or State.Riding && !_dropRequested && !_learnedRelease) {
            string hint = _state == State.Riding
                ? CoopText.Pick("Jump / G · Dismount", "점프 / G · 내리기")
                : CoopText.Pick("G / ↑+Map · Release", "G / ↑+지도 · 내리기");
            Hkmp.Ui.CoopHud.DelayedWhisper(hint, Time.unscaledTime - _mountedAt, 4.0f);
        }
    }

    private void OnPartnerDisconnected(ushort _) => ResetCarry();

    private void OnDestroy() {
        if (_transport != null) _transport.OnPartnerDisconnected -= OnPartnerDisconnected;
        On.GameManager.BeginSceneTransition -= OnBeginSceneTransition;
        On.HeroController.DieFromHazard -= OnDieFromHazard;
        ResetCarry();
    }
}
