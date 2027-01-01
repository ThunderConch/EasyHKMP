using System;
using System.Collections;
using EasyHKMP.HybridCoop.Core;
using Hkmp.Api.Client;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace EasyHKMP.HybridCoop.Revive
{
    /// <summary>Intercepts eligible deaths and coordinates rescue or party defeat with the partner.</summary>
    public class DownedController : MonoBehaviour
    {
        private const int TerrainMask = 1 << 8;
        private const int MaxDownMultiplier = 6;
        private const float DownedSpeed = 0.2f;
        private const float ReviveProtection = 2f;
        private const string AwakeningScene = "Tutorial_01";
        private const float WiggleCooldown = 0.35f;

        // Shade HP scales with the downed player's base mask count and down count:
        // maxHealthBase * min(2 + downCount, 6)  (e.g., 5 masks -> 15/20/25/30 HP).
        internal static int HpForDown(int maxHealthBase, int downCount)
        {
            int masks = Math.Max(1, maxHealthBase);
            int mult = Math.Min(2 + Math.Max(1, downCount), MaxDownMultiplier);
            return Math.Min(masks * mult, ushort.MaxValue);
        }

        /// <summary>Whether the local hero is awaiting rescue or awakening.</summary>
        public bool IsDowned { get; private set; }
        /// <summary>Whether the partner's current episode still requires rescue.</summary>
        public bool IsPartnerDowned { get; private set; }
        internal bool IsAwakening { get; private set; }
        internal bool IsPartnerAwakening => IsPartnerDowned && PartnerDownCount == 0;
        /// <summary>Local down count for the active encounter, with zero reserved for awakening or reset.</summary>
        public int DownCount { get; private set; }
        /// <summary>Rescue damage still needed to revive the local hero.</summary>
        public int RemainingHits { get; private set; }
        /// <summary>Initial rescue damage requirement for the local episode.</summary>
        public int MaxHitsForCurrentDown { get; private set; }
        /// <summary>Partner's reported down count, zero during the first awakening.</summary>
        public int PartnerDownCount { get; private set; }
        /// <summary>Rescue damage still required according to the partner's last progress report.</summary>
        public int PartnerRemainingHits { get; private set; }
        internal uint PartnerDownEpisode { get; private set; }
        internal string PartnerDownScene { get; private set; }
        internal uint LocalDownEpisode => _episode;
        internal bool IsReviveArriving => _reviveArriving;
        internal bool IsRemoteReviveProtected => Time.unscaledTime < _remoteProtectedUntil;

        /// <summary>Reports the partner ID, downed state, down count and remaining rescue damage.</summary>
        public event Action<ushort, bool, int, int> OnPartnerDownStateChanged;
        /// <summary>Signals a party defeat before the return or native death sequence begins.</summary>
        public event Action OnPartyWipeTriggered;

        private IHybridTransport _transport;
        private HybridPacketRouter _router;
        private string _downedScene;
        private uint _episode;
        private uint _completedPartnerEpisode;
        private int _standardDownCount;
        private int _pantheonDownCount;
        private int _fieldDownCount;
        private EncounterType _downedEncounter;
        private int _soulGranted;
        private readonly RescueCredit _rescueCredit = new();
        private float _protectedUntil;
        private float _remoteProtectedUntil;
        private float _nextSafetySample;
        private float _lastRegularBossAlive = float.NegativeInfinity;
        private string _activeRegularBossScene;
        private Vector2? _lastSafePosition;
        private bool _runningHazardRespawn;
        private Coroutine _shellBounce;
        private Coroutine _reviveBlink;
        private Coroutine _reviveArrival;
        private bool _reviveArriving;
        private bool _encounterEnded;
        private bool _allowVanillaDeath;
        private bool _wasAtSpaBench;
        private bool _awakeningDone;
        private Vector2 _awakeningAnchor;
        private float _nextWiggleAt;
        private bool _downedAcked;
        private float _nextDownedResendAt;
        private int _downedResendLeft;
        private int _downedRejectCount;
        private readonly RescueHitTracker _rescueHits = new();
        private uint _lastRescueHit;
        private uint _priorStrikeCutoff;

        internal bool HasRegularBossVictory
        {
            get
            {
                if (_activeRegularBossScene == null || _encounterEnded) return false;
                var scene = UnitySceneManager.GetActiveScene();
                return scene.name == _activeRegularBossScene && BossArenaDetector.HasConfirmedRegularVictory(scene);
            }
        }

        internal bool IsBossReviveContext(Scene scene)
        {
            if (BossArenaDetector.IsReviveRuleScene()) return true;
            return !_encounterEnded && !string.IsNullOrEmpty(_activeRegularBossScene) &&
                string.Equals(_activeRegularBossScene, scene.name, StringComparison.Ordinal) &&
                BossArenaDetector.HasUnbeatenRegularBoss(scene);
        }

        internal uint RecordLocalRescueHit(uint episode, int damage)
        {
            uint seq = _lastRescueHit = _rescueHits.RecordHit(episode, damage, out _);
            if (_rescueHits.ReachesLethal(episode, PartnerRemainingHits))
                _rescueHits.ArmGraceOnce(episode, Time.unscaledTime, 1.5f);
            return seq;
        }

        internal void NotePendingRescueBlow(uint episode) =>
            _rescueHits.ArmGraceOnce(episode, Time.unscaledTime, 1.5f);

        private AudioSource _hitVoice;
        private HitHeadroomState _hitHeadroom;

        private void PlayHeroSound(On.HeroAudioController.orig_PlaySound orig, HeroAudioController controller,
            GlobalEnums.HeroSounds sound, bool vibration)
        {
            if (sound == GlobalEnums.HeroSounds.TAKE_HIT && controller)
            {
                var voice = controller.takeHit;
                if (_transport != null && _transport.IsConnected && voice)
                {
                    if (_hitVoice && voice != _hitVoice) RestoreHitGain();
                    if (_hitHeadroom.TryAttenuate(true, voice == _hitVoice, voice.volume, out float scaled))
                    {
                        _hitVoice = voice;
                        voice.volume = scaled;
                    }
                }
                else if (_transport == null || !_transport.IsConnected) RestoreHitGain();
            }
            orig(controller, sound, vibration);
        }

        private void RestoreHitGain()
        {
            if (_hitVoice)
            {
                if (_hitHeadroom.TryRestore(_hitVoice.volume, out float restored))
                    _hitVoice.volume = restored;
            }
            else
            {
                _hitHeadroom.Reset();
            }
            _hitVoice = null;
        }

        /// <summary>Connects the rescue packet handler and installs the hero death and control hooks.</summary>
        public void Initialize(IHybridTransport transport, HybridPacketRouter router)
        {
            _transport = transport;
            _router = router;
            _router.RegisterHandler(HybridPacketId.ReviveState, Receive);

            On.HeroController.Die += OnHeroDie;
            On.HeroAudioController.PlaySound += PlayHeroSound;
            On.HeroController.TakeDamage += OnHeroTakeDamage;
            On.HeroController.Move += OnMove;
            On.HeroController.CanAttack += CanAttack;
            On.HeroController.CanDash += CanDash;
            On.HeroController.CanBackDash += CanBackDash;
            On.HeroController.CanSuperDash += CanSuperDash;
            On.HeroController.CanJump += CanJump;
            On.HeroController.CanDoubleJump += CanDoubleJump;
            On.HeroController.CanInfiniteAirJump += CanInfiniteAirJump;
            On.HeroController.CanWallJump += CanWallJump;
            On.HeroController.CanNailArt += CanNailArt;
            On.HeroController.CanNailCharge += CanNailCharge;
            On.HeroController.CanDreamNail += CanDreamNail;
            On.HeroController.CanDreamGate += CanDreamGate;
            On.HeroController.CanCast += CanCast;
            On.HeroController.CanFocus += CanFocus;
            On.PlayerData.TakeHealth += OnTakeHealth;
            On.BossSceneController.EndBossScene += OnBossSceneCompleted;
            On.TransitionPoint.OnTriggerEnter2D += OnTransitionTrigger;
            UnitySceneManager.activeSceneChanged += OnSceneChanged;
            _transport.OnPartnerDisconnected += OnPartnerDisconnected;
            if (_transport is EasyHKMPTransportAdapter adapter)
            {
                adapter.ClientManager.PlayerLeaveSceneEvent += OnPartnerLeftScene;
                adapter.ClientManager.PlayerEnterSceneEvent += OnPartnerEnteredScene;
            }
        }

        private bool CanAttack(On.HeroController.orig_CanAttack orig, HeroController self) => !IsDowned && orig(self);
        private bool CanDash(On.HeroController.orig_CanDash orig, HeroController self) => !IsDowned && orig(self);
        private bool CanBackDash(On.HeroController.orig_CanBackDash orig, HeroController self) => !IsDowned && orig(self);
        private bool CanSuperDash(On.HeroController.orig_CanSuperDash orig, HeroController self) => !IsDowned && orig(self);
        private bool CanJump(On.HeroController.orig_CanJump orig, HeroController self) => !IsDowned && orig(self);
        private bool CanDoubleJump(On.HeroController.orig_CanDoubleJump orig, HeroController self) => !IsDowned && orig(self);
        private bool CanInfiniteAirJump(On.HeroController.orig_CanInfiniteAirJump orig, HeroController self) => !IsDowned && orig(self);
        private bool CanWallJump(On.HeroController.orig_CanWallJump orig, HeroController self) => !IsDowned && orig(self);
        private bool CanNailArt(On.HeroController.orig_CanNailArt orig, HeroController self) => !IsDowned && orig(self);
        private bool CanNailCharge(On.HeroController.orig_CanNailCharge orig, HeroController self) => !IsDowned && orig(self);
        private bool CanDreamNail(On.HeroController.orig_CanDreamNail orig, HeroController self) => !IsDowned && orig(self);
        private bool CanDreamGate(On.HeroController.orig_CanDreamGate orig, HeroController self) => !IsDowned && orig(self);
        private bool CanCast(On.HeroController.orig_CanCast orig, HeroController self) => !IsDowned && orig(self);
        private bool CanFocus(On.HeroController.orig_CanFocus orig, HeroController self) => !IsDowned && orig(self);

        private bool IsProtected => IsDowned || Time.unscaledTime < _protectedUntil;
        internal bool IsReviveProtected => !IsDowned && Time.unscaledTime < _protectedUntil;
        private static bool AllowFieldRevive => HybridCoopManager.Instance?.HostConfig?.AllowFieldRevive == true;

        private void OnMove(On.HeroController.orig_Move orig, HeroController self, float direction)
        {
            if (IsAwakening) { orig(self, 0f); return; }
            orig(self, IsDowned ? direction * DownedSpeed : direction);
        }

        private void OnTakeHealth(On.PlayerData.orig_TakeHealth orig, PlayerData self, int amount)
        {
            if (self != PlayerData.instance || !IsProtected) orig(self, amount);
        }

        private void OnTransitionTrigger(On.TransitionPoint.orig_OnTriggerEnter2D orig, TransitionPoint self, Collider2D other)
        {
            // Prevent a downed shell from crawling into a room exit for a free 1-mask self-revive.
            if (IsDowned && !_allowVanillaDeath && other &&
                (other.CompareTag("Player") || other.gameObject == HeroController.SilentInstance?.gameObject))
            {
                return;
            }
            orig(self, other);
        }

        // P2-5: A boss roar takes control away like a cutscene does, but the fight goes on. The roar lock lets go as soon
        // as the hit lands (HERO DAMAGED), which is before Die runs, so the hold must be noted before the hit is processed.
        private bool _hitDuringRoarLock;

        private static bool IsHeldByRoar(HeroController hero)
        {
            if (!hero.controlReqlinquished) return false;
            foreach (var fsm in hero.GetComponents<PlayMakerFSM>())
            {
                if (fsm.FsmName != "Roar Lock") continue;
                return fsm.ActiveStateName is "Lock Start" or "Flip" or "Set Push Direction" or "Check On Ground"
                    or "Lock Grounded" or "Lock Air";
            }
            return false;
        }

        private void OnHeroTakeDamage(On.HeroController.orig_TakeDamage orig, HeroController self,
            GameObject source, GlobalEnums.CollisionSide side, int amount, int hazardType)
        {
            _hitDuringRoarLock = !IsProtected && IsHeldByRoar(self);
            try { ApplyHeroDamage(orig, self, source, side, amount, hazardType); }
            finally { _hitDuringRoarLock = false; }
        }

        private void ApplyHeroDamage(On.HeroController.orig_TakeDamage orig, HeroController self,
            GameObject source, GlobalEnums.CollisionSide side, int amount, int hazardType)
        {
            if (!IsProtected)
            {
                bool isReviveShadeSource = source && (source.GetComponent<ReviveShade>() != null ||
                    source.name.StartsWith("HybridCoop Shade", StringComparison.Ordinal));
                var bsc = isReviveShadeSource ? BossSceneController.Instance : null;
                if (bsc != null && bsc.BossLevel >= 1)
                {
                    // Keep ReviveShade hits at 1 mask even in Ascended/Radiant Godhome rooms.
                    int savedLevel = bsc.BossLevel;
                    bsc.BossLevel = 0;
                    try { orig(self, source, side, 1, hazardType); }
                    finally { bsc.BossLevel = savedLevel; }
                }
                else
                {
                    orig(self, source, side, amount, hazardType);
                }
            }

            // Hazard 1 is normal enemy damage. Hazards 2–5 are spikes, acid, lava and pits.
            if (IsProtected && amount > 0 && hazardType is >= 2 and <= 5)
                RecoverFromHazard(self);
        }

        private IEnumerator OnHeroDie(On.HeroController.orig_Die orig, HeroController self)
        {
            if (_allowVanillaDeath) return orig(self);
            var trial = HybridCoopManager.Instance?.TrialOfRivals;
            if (trial != null && (trial.IsMatchActive || trial.IsPrepPhase)) return orig(self);
            if (IsProtected) return EmptyCoroutine();
            if ((self.controlReqlinquished && !_hitDuringRoarLock) ||
                GameManager.UnsafeInstance?.IsInSceneTransition == true) return orig(self);
            if (_encounterEnded || !HasPartnerInScene()) return orig(self);

            EncounterType encounter = BossArenaDetector.DetectCurrentEncounter();
            if (encounter == EncounterType.Field && IsBossReviveContext(UnitySceneManager.GetActiveScene()))
                encounter = EncounterType.NormalBoss;
            if (encounter == EncounterType.Field && !AllowFieldRevive) return orig(self);

            // S7: If the guest is still asleep in King's Pass awakening while the host takes lethal damage,
            // wake the guest immediately so one live rescuer is always available (no mutual deadlock).
            if (IsPartnerDowned && IsPartnerAwakening && PartnerDownEpisode > 0)
            {
                Send(new ReviveStatePacket
                {
                    TargetPlayerId = _transport.PartnerPlayerId,
                    EventType = ReviveEventType.ReviveHit,
                    RemainingHits = 1,
                    Episode = PartnerDownEpisode,
                    Scene = PartnerDownScene ?? AwakeningScene
                });
                NotePendingRescueBlow(PartnerDownEpisode);
            }

            IsDowned = true;
            _episode++;
            _rescueCredit.Reset();
            _priorStrikeCutoff = 0;
            _downedScene = UnitySceneManager.GetActiveScene().name;
            _downedEncounter = encounter;
            if (encounter == EncounterType.NormalBoss && BossArenaDetector.IsOrdinaryBossScene(_downedScene))
                _activeRegularBossScene = _downedScene;
            if (encounter == EncounterType.Pantheon)
                DownCount = _pantheonDownCount = Math.Min(_pantheonDownCount + 1, byte.MaxValue);
            else if (encounter == EncounterType.Field)
                DownCount = _fieldDownCount = Math.Min(_fieldDownCount + 1, byte.MaxValue);
            else
                DownCount = _standardDownCount = Math.Min(_standardDownCount + 1, byte.MaxValue);

            int masks = PlayerData.instance != null ? PlayerData.instance.maxHealthBase : 5;
            // Field Shade uses fixed baseline HP (no escalation); Boss/Pantheon Shades scale with down count.
            RemainingHits = MaxHitsForCurrentDown = encounter == EncounterType.Field
                ? HpForDown(masks, 1)
                : HpForDown(masks, DownCount);
            if (_hitDuringRoarLock)
            {
                // The interrupted roar lock no longer gives control back by itself.
                self.RegainControl();
                self.StartAnimationControl();
            }
            self.CancelSuperDash();
            if (!self.cState.onGround) RecoverFromHazard(self);
            _downedAcked = false;
            _downedResendLeft = 5;
            _downedRejectCount = 0;
            _nextDownedResendAt = Time.unscaledTime + 1.0f;
            SendLocalState(ReviveEventType.EnteredDowned);
            HybridCoopManager.Instance?.ReviveUI?.Fracture(localHit: true);
            CheckPartyWipe();
            return EmptyCoroutine();
        }

        private static IEnumerator EmptyCoroutine() { yield break; }

        private bool HasPartnerInScene()
        {
            if (!_transport.IsConnected) return false;
            if (_transport is not EasyHKMPTransportAdapter adapter) return true;

            return adapter.ClientManager.GetPlayer(_transport.PartnerPlayerId)?.IsInLocalScene == true ||
                HybridCoopManager.Instance?.BossSummon?.IsPartnerEntryGraceActive == true;
        }

        private void Receive(ushort sender, byte[] payload)
        {
            if (!_transport.IsConnected || sender != _transport.PartnerPlayerId) return;

            var packet = ReviveStatePacket.Deserialize(payload);
            string scene = UnitySceneManager.GetActiveScene().name;
            if (packet.Scene != scene) return;

            switch (packet.EventType)
            {
                case ReviveEventType.EnteredDowned:
                    // Re-ACK if the partner is retrying an already-accepted active episode (lost ACK recovery).
                    if (IsPartnerDowned && packet.TargetPlayerId == sender && packet.Episode == PartnerDownEpisode)
                    {
                        Send(new ReviveStatePacket
                        {
                            TargetPlayerId = sender,
                            EventType = ReviveEventType.DownedAck,
                            Episode = packet.Episode,
                            Scene = packet.Scene
                        });
                        break;
                    }
                    bool awakening = packet.Scene == AwakeningScene && packet.DownCount == 0 && packet.RemainingHits == 1;
                    // Reject any EnteredDowned for an episode whose Revived already arrived (S7 out-of-order safety).
                    if (packet.Episode <= _completedPartnerEpisode) return;
                    bool isResync = !IsPartnerDowned && packet.Episode == PartnerDownEpisode &&
                        packet.Episode > _completedPartnerEpisode;
                    if (packet.TargetPlayerId != sender || (!isResync && packet.Episode <= PartnerDownEpisode)) return;
                    bool bossContext = IsBossReviveContext(UnitySceneManager.GetActiveScene());
                    bool allowedScene = bossContext || AllowFieldRevive;
                    if (!awakening && (!allowedScene || _encounterEnded ||
                        packet.DownCount == 0 || packet.RemainingHits == 0))
                    {
                        // Explicitly reject so the sender does not hang waiting for retries to expire.
                        Send(new ReviveStatePacket
                        {
                            TargetPlayerId = sender,
                            EventType = ReviveEventType.DownedReject,
                            Episode = packet.Episode,
                            Scene = packet.Scene
                        });
                        return;
                    }

                    // S10: If a newer episode arrives while the previous episode's Revived was still in flight,
                    // retire the superseded episode cleanly so ReviveGaugeUI immediately replaces the stale Shade.
                    if (IsPartnerDowned && packet.Episode > PartnerDownEpisode)
                    {
                        _completedPartnerEpisode = Math.Max(_completedPartnerEpisode, PartnerDownEpisode);
                    }

                    // S7: If we are asleep in King's Pass awakening and the host enters a real combat down,
                    // wake immediately so we can rescue the host instead of both getting stuck downed.
                    if (!awakening && IsDowned && IsAwakening && HeroController.SilentInstance)
                    {
                        Revive(HeroController.SilentInstance, sendPacket: true);
                    }

                    if (awakening) NativeFx.PlayChargeCue(NativeFx.TryGetFocusChargeClip(), 0.22f, 1.15f);
                    else HybridCoopManager.Instance?.ReviveUI?.Fracture();
                    PartnerDownEpisode = packet.Episode;
                    PartnerDownScene = packet.Scene;
                    if (bossContext && BossArenaDetector.IsOrdinaryBossScene(packet.Scene))
                        _activeRegularBossScene = packet.Scene;
                    _remoteProtectedUntil = 0f;
                    _rescueHits.Reset();
                    // EnteredDowned can overtake the rescuer's last strikes in either direction.
                    _priorStrikeCutoff = IsDowned && !_reviveArriving && !IsAwakening
                        ? packet.AllowPriorStrikes(_rescueHits, _episode, Time.unscaledTime) : 0;
                    _soulGranted = 0;
                    SetPartnerState(sender, true, packet.DownCount, packet.RemainingHits);
                    // Acknowledge receipt so the downed partner stops retrying EnteredDowned.
                    Send(new ReviveStatePacket
                    {
                        TargetPlayerId = sender,
                        EventType = ReviveEventType.DownedAck,
                        Episode = packet.Episode,
                        Scene = packet.Scene
                    });
                    if (!awakening) CheckPartyWipe();
                    break;

                case ReviveEventType.DownedAck:
                    if (IsDowned && packet.TargetPlayerId == _transport.LocalPlayerId &&
                        packet.Episode == _episode)
                    {
                        _downedAcked = true;
                        _downedResendLeft = 0;
                        _downedRejectCount = 0;
                    }
                    break;

                case ReviveEventType.DownedReject:
                    if (IsDowned && !_downedAcked && !_reviveArriving && !IsAwakening &&
                        packet.TargetPlayerId == _transport.LocalPlayerId &&
                        packet.Episode == _episode)
                    {
                        // Require 2 consecutive rejections so a 1-frame boss-death race does not falsely wipe.
                        _downedRejectCount++;
                        if (_downedRejectCount >= 2)
                        {
                            HandleAbandonedDown();
                        }
                    }
                    break;

                case ReviveEventType.ReviveHit:
                    if (packet.TargetPlayerId != _transport.LocalPlayerId || !IsDowned ||
                        _reviveArriving || packet.Episode != _episode || !HeroController.instance) return;
                    if (!IsAwakening && IsPartnerDowned &&
                        !packet.IsPriorStrike(_priorStrikeCutoff, _rescueHits, PartnerDownEpisode, Time.unscaledTime))
                    {
                        // S2: Explicitly reply DownedProgress with HitSeq when rejecting a late hit after both peers
                        // went downed so the sender immediately clears that unacked hit and converges to wipe.
                        if (RemainingHits > 0) SendLocalState(ReviveEventType.DownedProgress, packet.HitSeq);
                        return;
                    }

                    // A retransmission must still release the sender's pending hit, without double damage.
                    if (!_rescueCredit.Record(packet.HitSeq))
                    {
                        SendLocalState(ReviveEventType.DownedProgress, packet.HitSeq);
                        return;
                    }
                    int damage = IsAwakening ? 1 : Math.Max(1, (int)packet.RemainingHits);
                    int next = Math.Max(0, RemainingHits - damage);
                    HybridCoopManager.Instance?.ReviveUI?.Rattle(false, next == 0);
                    RemainingHits = next;
                    if (RemainingHits == 0)
                    {
                        Vector3? shadeOrigin = packet.HasShadePos
                            ? new Vector3(packet.ShadeX, packet.ShadeY, 0f)
                            : (Vector3?)null;
                        BeginReviveWithSoulReturn(HeroController.instance, shadeOrigin, packet.HitSeq);
                    }
                    else SendLocalState(ReviveEventType.DownedProgress, packet.HitSeq);
                    break;

                case ReviveEventType.DownedProgress:
                case ReviveEventType.Revived:
                    // S7: Record Revived completion even if it arrived before EnteredDowned so a late
                    // out-of-order EnteredDowned for the same episode cannot resurrect a finished awakening.
                    if (packet.CompletesBeforeEntry(sender, IsPartnerDowned, PartnerDownEpisode, _completedPartnerEpisode))
                    {
                        _completedPartnerEpisode = packet.Episode;
                        _rescueHits.Reset();
                        if (IsPartnerDowned) SetPartnerState(sender, false, 0, 0);
                        break;
                    }
                    if (packet.TargetPlayerId != sender || !IsPartnerDowned || packet.Episode != PartnerDownEpisode ||
                        packet.DownCount != PartnerDownCount ||
                        (packet.EventType == ReviveEventType.DownedProgress) != (packet.RemainingHits > 0)) return;

                    // A reordered progress packet can acknowledge an in-flight hit even when its HP is stale.
                    _rescueHits.AcknowledgeHit(packet.Episode, packet.HitSeq);
                    if (packet.RemainingHits > PartnerRemainingHits) return;
                    int damageDealt = PartnerRemainingHits - packet.RemainingHits;
                    if (damageDealt > 0 && !IsDowned && HeroController.instance)
                    {
                        HybridCoopManager.Instance?.ReviveUI?.Rattle(true, packet.EventType == ReviveEventType.Revived);
                        // A newer progress or final reply may overtake earlier rewards.
                        int grant = RescueCredit.UnpaidSoul(packet.AcceptedHits, _soulGranted);
                        if (grant > 0)
                        {
                            _soulGranted += grant;
                            HeroController.instance.AddMPCharge(grant);
                        }
                    }
                    if (packet.EventType == ReviveEventType.Revived || packet.RemainingHits == 0)
                    {
                        _completedPartnerEpisode = Math.Max(_completedPartnerEpisode, PartnerDownEpisode);
                        _rescueHits.Reset();
                        // Align remote protection window with local 0.45s SoulReturn arrival + 2.0s invulnerability.
                        if (packet.DownCount > 0) _remoteProtectedUntil = Time.unscaledTime + SoulReturn.Duration + ReviveProtection;
                    }
                    SetPartnerState(sender, packet.RemainingHits > 0, packet.DownCount, packet.RemainingHits);
                    break;

                case ReviveEventType.PartyWipe:
                    if (!_transport.IsHost && IsDowned && !IsAwakening && !_reviveArriving &&
                        packet.TargetPlayerId == _transport.LocalPlayerId && packet.Episode == _episode)
                        ExecutePartyWipe();
                    break;

                case ReviveEventType.ResetDownCount:
                    if (packet.TargetPlayerId == sender && BossArenaDetector.IsPantheonSpaScene(scene))
                        ResetPantheonCount();
                    break;

                case ReviveEventType.Wiggle:
                    if (packet.TargetPlayerId == sender && IsPartnerDowned && packet.Episode == PartnerDownEpisode)
                        HybridCoopManager.Instance?.ReviveUI?.Rattle(true, false, isStrike: false);
                    break;
            }
        }

        private void SetPartnerState(ushort sender, bool downed, int count, int remaining)
        {
            IsPartnerDowned = downed;
            PartnerDownCount = count;
            PartnerRemainingHits = remaining;
            OnPartnerDownStateChanged?.Invoke(sender, downed, count, remaining);
        }

        private void SendLocalState(ReviveEventType type, uint hitSeq = 0)
        {
            var packet = new ReviveStatePacket
            {
                TargetPlayerId = _transport.LocalPlayerId,
                EventType = type,
                Episode = _episode,
                Scene = _downedScene,
                DownCount = (byte)DownCount,
                RemainingHits = (ushort)Math.Min(Math.Max(0, RemainingHits), ushort.MaxValue),
                HitSeq = hitSeq,
                AcceptedHits = _rescueCredit.AcceptedHits
            };
            if (IsPartnerDowned && !IsPartnerAwakening)
                packet.IncludeRescue(_rescueHits, PartnerDownEpisode, PartnerRemainingHits, _lastRescueHit, Time.unscaledTime);
            Send(packet);
        }

        private void Send(ReviveStatePacket packet) => _router.SendReliable(HybridPacketId.ReviveState, packet.Serialize());

        private void BeginReviveWithSoulReturn(HeroController hero, Vector3? shadeOrigin, uint hitSeq = 0)
        {
            if (IsAwakening)
            {
                Revive(hero, sendPacket: true, hitSeq: hitSeq);
                return;
            }

            // Immediately notify rescuer so their ReviveShade launches SoulReturn, while keeping
            // local control locked for ~0.45s until the SoulReturn ribbon strikes our cracked shell!
            RemainingHits = 0;
            _reviveArriving = true;
            SendLocalState(ReviveEventType.Revived, hitSeq);
            var refBody = hero ? hero.GetComponent<Renderer>() : null;
            if (hero && refBody)
            {
                Vector3 origin = shadeOrigin ?? (hero.transform.position + new Vector3(0.4f, 3.6f, 0f));
                SoulReturn.Launch(origin, hero.transform, refBody);
            }
            if (_reviveArrival != null) StopCoroutine(_reviveArrival);
            _reviveArrival = StartCoroutine(CompleteReviveOnArrivalRoutine(hero));
        }

        private IEnumerator CompleteReviveOnArrivalRoutine(HeroController hero)
        {
            yield return new WaitForSeconds(SoulReturn.Duration);
            _reviveArrival = null;
            _reviveArriving = false;
            if (IsDowned && hero)
            {
                Revive(hero, sendPacket: false);
            }
        }

        private void Revive(HeroController hero, bool sendPacket = true, uint hitSeq = 0)
        {
            StopShellBounce();
            bool awakening = IsAwakening;
            bool fieldRevive = !awakening && _downedEncounter == EncounterType.Field;
            int downCount = DownCount;
            // S7: Always clear RemainingHits to 0 before sending Revived (including self-awakening wake-up).
            RemainingHits = 0;
            IsDowned = false;
            IsAwakening = false;
            _reviveArriving = false;
            _protectedUntil = Time.unscaledTime + ReviveProtection;
            // S8: Synchronize body visibility + Focus burst with the exact frame control unlocks.
            HybridCoopManager.Instance?.ReviveUI?.FinishLocalReveal();

            if (awakening)
            {
                hero.MaxHealth();
            }
            else if (fieldRevive)
            {
                // Field revives restore only 1 mask to prevent platforming full-heal cheese.
                RestoreHealthTo(hero, 1);
            }
            else
            {
                // Boss/Pantheon revive HP tapers with down count:
                // 1st: full, 2nd: half (min 2), 3rd: 2 masks, 4th+: 1 mask.
                var data = PlayerData.instance;
                bool joni = data != null && data.equippedCharm_27;
                int effectiveWhite = data == null ? 5
                    : (BossSequenceController.BoundShell
                        ? Math.Min(Math.Max(1, data.maxHealth), Math.Max(1, BossSequenceController.BoundMaxHealth))
                        : Math.Max(1, data.maxHealth));
                // With Joni's Blessing, Hollow Knight keeps 1 mask in data.health + joniHealthBlue extra blue masks.
                int maxHp = data == null ? 5
                    : joni
                        ? (BossSequenceController.BoundShell
                            ? Math.Max(1, BossSequenceController.BoundMaxHealth)
                            : Math.Max(1, (data.joniHealthBlue > 0 ? data.joniHealthBlue : effectiveWhite) + 1))
                        : effectiveWhite;
                int targetHp = downCount <= 1 ? maxHp
                    : downCount == 2 ? Math.Max(2, maxHp / 2)
                    : downCount == 3 ? 2
                    : 1;
                if (!joni && targetHp >= maxHp && !BossSequenceController.BoundShell) hero.MaxHealth();
                else RestoreHealthTo(hero, Math.Min(targetHp, maxHp));
            }
            if (!awakening) StartReviveBlink(hero);
            if (sendPacket) SendLocalState(ReviveEventType.Revived, hitSeq);
        }

        private void StartReviveBlink(HeroController hero)
        {
            if (_reviveBlink != null) StopCoroutine(_reviveBlink);
            _reviveBlink = StartCoroutine(ReviveInvulnerabilityBlink(hero));
        }

        private IEnumerator ReviveInvulnerabilityBlink(HeroController hero)
        {
            var flash = hero ? hero.GetComponent<SpriteFlash>() : null;
            var blinkColor = new Color(0.92f, 0.97f, 1f, 1f);
            while (hero && !IsDowned && Time.unscaledTime < _protectedUntil)
            {
                if (flash) flash.flash(blinkColor, 0.55f, 0.04f, 0.05f, 0.09f);
                yield return new WaitForSeconds(0.2f);
            }
            _reviveBlink = null;
        }

        private static void RestoreHealthTo(HeroController hero, int targetHp)
        {
            var data = PlayerData.instance;
            if (data != null && data.equippedCharm_27)
            {
                // Joni's Blessing keeps 1 normal mask and stores extra masks in healthBlue.
                if (data.health <= 0) hero.AddHealth(1);
                int desiredBlue = Math.Max(0, targetHp - 1);
                int toAddBlue = desiredBlue - Math.Max(0, data.healthBlue);
                for (int i = 0; i < toAddBlue; i++)
                    EventRegister.SendEvent("ADD BLUE HEALTH");
                return;
            }

            int current = data != null ? Math.Max(0, data.health) : 0;
            int delta = targetHp - current;
            if (delta > 0) hero.AddHealth(delta);
        }

        private void CheckPartyWipe()
        {
            if (!_transport.IsHost || !IsDowned || IsAwakening || _reviveArriving ||
                !IsPartnerDowned || IsPartnerAwakening) return;
            // S2: Finite one-shot wipe grace per episode; once expired, clears unacked hits and never re-arms.
            if (_rescueHits.IsWipeGraceActive(PartnerDownEpisode, PartnerRemainingHits, Time.unscaledTime, 1.5f))
                return;

            Send(new ReviveStatePacket
            {
                TargetPlayerId = _transport.PartnerPlayerId,
                EventType = ReviveEventType.PartyWipe,
                Episode = PartnerDownEpisode,
                Scene = _downedScene
            });
            ExecutePartyWipe();
        }

        private void ExecutePartyWipe()
        {
            IsDowned = false;
            _protectedUntil = 0;
            if (IsPartnerDowned) _completedPartnerEpisode = Math.Max(_completedPartnerEpisode, PartnerDownEpisode);
            SetPartnerState(_transport.PartnerPlayerId, false, 0, 0);
            ResetStandardCount();
            _encounterEnded = true;
            OnPartyWipeTriggered?.Invoke();

            if (HybridCoopManager.Instance?.BossSummon?.PreparePartyWipe() == true || !HeroController.instance) return;

            // The native coroutine is private. Unity resolves its name on the local HeroController.
            _allowVanillaDeath = true;
            try { HeroController.instance.StartCoroutine("Die"); }
            finally { _allowVanillaDeath = false; }
        }

        /// <summary>Stops pending rescue animations and clears transient downed and protection states.</summary>
        public void ForceClearDownedState()
        {
            StopShellBounce();
            if (_reviveArrival != null)
            {
                StopCoroutine(_reviveArrival);
                _reviveArrival = null;
            }
            _reviveArriving = false;
            if (IsDowned && HeroController.instance && PlayerData.instance?.health <= 0)
                HeroController.instance.AddHealth(1);

            IsDowned = false;
            IsAwakening = false;
            _downedAcked = false;
            _downedResendLeft = 0;
            _downedRejectCount = 0;
            _protectedUntil = 0;
            _remoteProtectedUntil = 0;
            RemainingHits = 0;
            MaxHitsForCurrentDown = 0;
            if (IsPartnerDowned)
            {
                _completedPartnerEpisode = Math.Max(_completedPartnerEpisode, PartnerDownEpisode);
                SetPartnerState(_transport.PartnerPlayerId, false, 0, 0);
            }
        }

        private void ResetStandardCount()
        {
            _standardDownCount = 0;
            if (!BossArenaDetector.IsPantheonScene()) DownCount = 0;
        }

        private void ResetPantheonCount()
        {
            _pantheonDownCount = 0;
            DownCount = 0;
        }

        private void CheckSpaBench(Scene scene)
        {
            if (PlayerData.instance?.atBench == true) _fieldDownCount = 0;

            bool seated = BossArenaDetector.IsPantheonSpaScene(scene.name) && PlayerData.instance?.atBench == true;
            if (seated && !_wasAtSpaBench)
            {
                ResetPantheonCount();
                Send(new ReviveStatePacket
                {
                    TargetPlayerId = _transport.LocalPlayerId,
                    EventType = ReviveEventType.ResetDownCount,
                    Scene = scene.name
                });
            }
            _wasAtSpaBench = seated;
        }

        private void OnBossSceneCompleted(On.BossSceneController.orig_EndBossScene orig, BossSceneController self)
        {
            if (_transport.IsConnected) EndEncounter();
            orig(self);
        }

        private void EndEncounter()
        {
            ForceClearDownedState();
            _encounterEnded = true;
            _activeRegularBossScene = null;
            ResetStandardCount();
            var summon = HybridCoopManager.Instance?.BossSummon;
            if (summon?.HasActiveEncounter == true &&
                !BossArenaDetector.HasUnbeatenRegularBoss(UnitySceneManager.GetActiveScene()))
            {
                summon.CancelPendingRequest("Boss encounter ended.");
            }
        }

        private void OnSceneChanged(Scene previous, Scene next)
        {
            ForceClearDownedState();
            ResetStandardCount();
            _encounterEnded = false;
            _activeRegularBossScene = null;
            _rescueHits.Reset();
            _lastSafePosition = null;
            _lastRegularBossAlive = float.NegativeInfinity;
            _nextSafetySample = 0;
            _wasAtSpaBench = false;
            if (next.name == "Menu_Title")
                _awakeningDone = false;
        }

        private void OnPartnerLeftScene(IClientPlayer player)
        {
            if (!_transport.IsConnected || player?.Id != _transport.PartnerPlayerId) return;
            // S3: Always clear stale remote downed state when partner leaves the room (even if local player is alive).
            if (IsPartnerDowned)
            {
                _completedPartnerEpisode = Math.Max(_completedPartnerEpisode, PartnerDownEpisode);
                SetPartnerState(player.Id, false, 0, 0);
                PartnerDownScene = null;
            }
            _rescueHits.Reset();
            HandleAbandonedDown();
        }

        private void OnPartnerEnteredScene(IClientPlayer player)
        {
            if (!_transport.IsConnected || player?.Id != _transport.PartnerPlayerId) return;
            if (IsPartnerDowned && PartnerDownScene != UnitySceneManager.GetActiveScene().name)
            {
                SetPartnerState(player.Id, false, 0, 0);
                PartnerDownScene = null;
            }
            // Re-sync downed state if partner finished transitioning into our scene while we are downed.
            if (IsDowned && _downedScene == UnitySceneManager.GetActiveScene().name)
                SendLocalState(ReviveEventType.EnteredDowned);
        }

        private void OnPartnerDisconnected(ushort partner)
        {
            if (IsPartnerDowned) SetPartnerState(partner, false, 0, 0);
            _rescueHits.Reset();
            HandleAbandonedDown();
            _standardDownCount = _pantheonDownCount = _fieldDownCount = DownCount = 0;
            PartnerDownEpisode = 0;
            _completedPartnerEpisode = 0;
            PartnerDownScene = null;
            _remoteProtectedUntil = 0f;
            if (PlayerData.instance?.visitedDirtmouth != true) _awakeningDone = false;
        }

        // Awakening in Tutorial_01 is non-lethal so leaving wakes cleanly; a real combat down
        // with no partner left in the room ends in normal death instead of a free revive exploit.
        private void HandleAbandonedDown()
        {
            if (!IsDowned || _reviveArriving) return;
            if (IsAwakening) ForceClearDownedState();
            else ExecutePartyWipe();
        }

        private void Update()
        {
            var hero = HeroController.SilentInstance;
            if (_hitVoice && (!_hitVoice.isPlaying || !_transport.IsConnected)) RestoreHitGain();
            if (!_transport.IsConnected || !hero) return;

            // Resolve confirmed victories before wipe/retry processing and outside the slower safety scan.
            if (HasRegularBossVictory)
            {
                EndEncounter();
                return;
            }

            // A late strike may already have consumed the timeout before this frame's Update.
            if (IsDowned && IsPartnerDowned) CheckPartyWipe();

            if (IsDowned && !HasPartnerInScene()) HandleAbandonedDown();

            // Retry EnteredDowned up to 5 times (1s interval) until the partner acknowledges receipt.
            // S5: Awakening also has a bounded retry cap so a guest never remains immobilized forever.
            if (IsDowned && !_downedAcked && !_reviveArriving && Time.unscaledTime >= _nextDownedResendAt)
            {
                if (_downedResendLeft > 0)
                {
                    _downedResendLeft--;
                    _nextDownedResendAt = Time.unscaledTime + 1.0f;
                    SendLocalState(ReviveEventType.EnteredDowned);
                }
                else if (IsAwakening)
                {
                    Revive(hero, sendPacket: true);
                }
                else
                {
                    HandleAbandonedDown();
                }
            }

            // Pressing Jump/Attack while downed or dormant rattles the mask on both clients
            // as a tactile "I'm here!" signal without allowing self-revive.
            if (IsDowned && Time.unscaledTime >= _nextWiggleAt)
            {
                var actions = GameManager.UnsafeInstance?.inputHandler?.inputActions;
                if (actions != null && (actions.jump.WasPressed || actions.attack.WasPressed))
                {
                    _nextWiggleAt = Time.unscaledTime + WiggleCooldown;
                    HybridCoopManager.Instance?.ReviveUI?.Rattle(false, false);
                    SendLocalState(ReviveEventType.Wiggle);
                }
            }
            else if (!_awakeningDone && !_transport.IsHost && !IsDowned && !IsPartnerDowned)
            {
                TryBeginAwakening(hero);
            }

            float now = Time.unscaledTime;
            if (now < _nextSafetySample) return;
            _nextSafetySample = now + 0.2f;

            Scene scene = UnitySceneManager.GetActiveScene();
            CheckSpaBench(scene);
            if (BossArenaDetector.DetectCurrentEncounter() is EncounterType.NormalBoss or EncounterType.DreamBoss)
            {
                if (BossArenaDetector.HasLiveRegularBoss(scene))
                {
                    _lastRegularBossAlive = now;
                    // S6: Remember this room's started regular boss fight across multi-phase transitions (e.g. Mantis Lords).
                    if (BossArenaDetector.IsOrdinaryBossScene(scene.name))
                        _activeRegularBossScene = scene.name;
                    if (_encounterEnded) _encounterEnded = false;
                }
            }

            // Rooms without a victory predicate still need a quiet period between phases.
            if (!_encounterEnded && !float.IsNegativeInfinity(_lastRegularBossAlive) &&
                !BossArenaDetector.IsOrdinaryBossScene(scene.name) &&
                !IsDowned && !IsPartnerDowned && now - _lastRegularBossAlive >= 6.5f)
                EndEncounter();

            if (hero.cState.onGround && !hero.cState.hazardDeath && !hero.cState.transitioning &&
                TryGroundedPosition(hero, hero.transform.position, 1.5f, out Vector2 safe)) _lastSafePosition = safe;
            else if (IsDowned && hero.transform.position.y < -30f) RecoverFromHazard(hero);
        }

        private void LateUpdate()
        {
            if (!IsAwakening || !IsDowned || UnitySceneManager.GetActiveScene().name != AwakeningScene) return;
            var hero = HeroController.SilentInstance;
            if (!hero || hero.cState.transitioning || hero.cState.dead || hero.cState.hazardRespawning) return;
            // Keep the dormant shell on its landing spot even during recoil or cutscene movement.
            if (((Vector2)hero.transform.position - _awakeningAnchor).sqrMagnitude > 0.01f)
                PlaceHero(hero, _awakeningAnchor);
        }

        private void TryBeginAwakening(HeroController hero)
        {
            var game = GameManager.UnsafeInstance;
            var data = PlayerData.instance;
            if (!game || data == null || data.visitedDirtmouth ||
                UnitySceneManager.GetActiveScene().name != AwakeningScene ||
                game.gameState != GlobalEnums.GameState.PLAYING || game.IsInSceneTransition ||
                hero.controlReqlinquished || game.inputHandler?.acceptingInput != true ||
                !hero.cState.onGround || hero.cState.dead || hero.cState.transitioning ||
                !HasPartnerInScene())
                return;
            // A duel picked in the lobby starts first. As a shell, the guest could not accept it.
            if (HybridCoopManager.Instance?.TrialOfRivals?.IsEnteringFromLobby == true) return;

            _awakeningDone = true;
            IsAwakening = true;
            IsDowned = true;
            _episode++;
            _rescueCredit.Reset();
            _priorStrikeCutoff = 0;
            _downedScene = AwakeningScene;
            DownCount = 0;
            RemainingHits = MaxHitsForCurrentDown = 1;
            _downedAcked = false;
            _downedResendLeft = 5;
            _downedRejectCount = 0;
            _nextDownedResendAt = Time.unscaledTime + 1.0f;

            // Place the guest's dormant shell ~12-16 units right of the host (just past King's Pass first jump/attack).
            Vector2 origin = hero.transform.position;
            _awakeningAnchor = origin;
            if (_transport is EasyHKMPTransportAdapter adapter)
            {
                var hostObj = adapter.ClientManager.GetPlayer(_transport.PartnerPlayerId)?.PlayerObject;
                if (hostObj) origin = hostObj.transform.position;
            }
            foreach (float dx in new[] { 14f, 12f, 16f, 10f, 18f })
            {
                if (TryGroundedPosition(hero, origin + new Vector2(dx, 3.5f), 8f, out var safe))
                {
                    _awakeningAnchor = safe;
                    PlaceHero(hero, safe);
                    break;
                }
            }

            SendLocalState(ReviveEventType.EnteredDowned);
        }

        private void RecoverFromHazard(HeroController hero)
        {
            if (_runningHazardRespawn || hero.cState.hazardRespawning || hero.cState.transitioning) return;

            var map = HybridCoopManager.Instance?.MapPins;
            if (BossArenaDetector.IsAscendingArena() && !IsPartnerDowned && map?.PartnerScene == UnitySceneManager.GetActiveScene().name &&
                map.LastKnownPartnerGroundPos is Vector3 partner && TryGroundedPosition(hero, partner, 1.5f, out Vector2 safePartner))
            {
                PlaceHero(hero, safePartner);
                return;
            }

            Vector2 current = hero.transform.position;
            Vector2? closest = _lastSafePosition is Vector2 last && TryGroundedPosition(hero, last, 1.5f, out Vector2 stillSafe)
                ? stillSafe : (Vector2?)null;
            float distance = closest.HasValue ? (closest.Value - current).sqrMagnitude : float.PositiveInfinity;

            // A nearby platform can be safer and closer than the last checkpoint marker.
            for (int offset = -6; offset <= 6; offset++)
            {
                Vector2 probe = current + new Vector2(offset * 0.65f, 2.5f);
                if (TryGroundedPosition(hero, probe, 4f, out Vector2 safe)) Consider(safe);
            }

#if GAME_12620
            var markers = FindObjectsByType<HazardRespawnMarker>(FindObjectsSortMode.None);
#else
            var markers = FindObjectsOfType<HazardRespawnMarker>();
#endif
            foreach (var marker in markers)
            {
                if (TryGroundedPosition(hero, marker.transform.position, 10f, out Vector2 safe)) Consider(safe);
            }

            if (closest.HasValue)
            {
                if (IsDowned) StartShellBounce(hero, closest.Value);
                else PlaceHero(hero, closest.Value);
            }
            else StartCoroutine(RunHazardRespawn(hero));

            void Consider(Vector2 safe)
            {
                float squaredDistance = (safe - current).sqrMagnitude;
                if (squaredDistance >= distance) return;
                distance = squaredDistance;
                closest = safe;
            }
        }

        private void StartShellBounce(HeroController hero, Vector2 destination)
        {
            StopShellBounce();
            if (((Vector2)hero.transform.position - destination).sqrMagnitude < 0.25f)
            {
                PlaceHero(hero, destination);
                return;
            }
            _shellBounce = StartCoroutine(BounceShellArc(hero, destination));
        }

        private void StopShellBounce()
        {
            if (_shellBounce != null)
            {
                StopCoroutine(_shellBounce);
                _shellBounce = null;
            }
        }

        // Bounces the cracked shell in a short 0.35s parabolic arc from a hazard/airborne death spot
        // onto the nearest safe platform, followed by a tiny 0.12s ceramic settle bounce.
        private IEnumerator BounceShellArc(HeroController hero, Vector2 destination)
        {
            const float duration = 0.35f;
            const float settleDuration = 0.12f;
            const float settleHeight = 0.25f;

            Vector2 start = hero.transform.position;
            float apex = Mathf.Clamp(Mathf.Abs(destination.x - start.x) * 0.22f + 1.15f, 1.0f, 2.4f);
            float elapsed = 0f;
            while (elapsed < duration && hero && IsDowned)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                float ease = Mathf.SmoothStep(0f, 1f, t);
                Vector2 pos = Vector2.Lerp(start, destination, ease) + Vector2.up * (Mathf.Sin(Mathf.PI * t) * apex);
                PlaceHero(hero, pos);
                yield return null;
            }
            if (hero && IsDowned)
            {
                PlaceHero(hero, destination);
                NativeFx.PlaySfx(NativeFx.TryGetImpactTapClip(), 0.32f, 1.28f);

                float settleElapsed = 0f;
                while (settleElapsed < settleDuration && hero && IsDowned)
                {
                    settleElapsed += Time.deltaTime;
                    float st = Mathf.Clamp01(settleElapsed / settleDuration);
                    PlaceHero(hero, destination + Vector2.up * (Mathf.Sin(Mathf.PI * st) * settleHeight));
                    yield return null;
                }
                if (hero && IsDowned)
                {
                    PlaceHero(hero, destination);
                    NativeFx.PlaySfx(NativeFx.TryGetImpactTapClip(), 0.18f, 1.46f);
                }
            }
            _shellBounce = null;
        }

        internal static bool TryGroundedPosition(HeroController hero, Vector2 origin, float depth, out Vector2 position)
        {
            position = default;
            var hit = Physics2D.Raycast(origin + Vector2.up * 0.1f, Vector2.down, depth + 0.1f, TerrainMask);
            if (!hit.collider || hit.distance <= 0f || hit.normal.y < 0.45f || !hero.TryGetComponent<Collider2D>(out var body)) return false;

            Bounds bounds = body.bounds;
            float footOffset = hero.transform.position.y - bounds.min.y;
            position = hit.point + Vector2.up * (footOffset + 0.05f);
            Vector2 centerOffset = bounds.center - hero.transform.position;
            foreach (var overlap in Physics2D.OverlapBoxAll(position + centerOffset, (Vector2)bounds.size * 0.95f, 0f))
            {
                var damage = overlap.GetComponentInParent<DamageHero>();
                if (!overlap.isTrigger && overlap.gameObject.layer == 8 && overlap != hit.collider) return false;
                if (damage && damage.isActiveAndEnabled) return false;
            }
            return true;
        }

        internal static void PlaceHero(HeroController hero, Vector2 position)
        {
            if (hero.TryGetComponent<Rigidbody2D>(out var body))
            {
                body.position = position;
#if GAME_12620
                body.linearVelocity = Vector2.zero;
#else
                body.velocity = Vector2.zero;
#endif
            }
            hero.transform.position = new Vector3(position.x, position.y, hero.transform.position.z);
            hero.ResetHardLandingTimer();
        }

        private IEnumerator RunHazardRespawn(HeroController hero)
        {
            _runningHazardRespawn = true;
            try { yield return hero.HazardRespawn(); }
            finally { _runningHazardRespawn = false; }
        }

        private void OnDestroy()
        {
            On.HeroController.Die -= OnHeroDie;
            On.HeroAudioController.PlaySound -= PlayHeroSound;
            RestoreHitGain();
            On.HeroController.TakeDamage -= OnHeroTakeDamage;
            On.HeroController.Move -= OnMove;
            On.HeroController.CanAttack -= CanAttack;
            On.HeroController.CanDash -= CanDash;
            On.HeroController.CanBackDash -= CanBackDash;
            On.HeroController.CanSuperDash -= CanSuperDash;
            On.HeroController.CanJump -= CanJump;
            On.HeroController.CanDoubleJump -= CanDoubleJump;
            On.HeroController.CanInfiniteAirJump -= CanInfiniteAirJump;
            On.HeroController.CanWallJump -= CanWallJump;
            On.HeroController.CanNailArt -= CanNailArt;
            On.HeroController.CanNailCharge -= CanNailCharge;
            On.HeroController.CanDreamNail -= CanDreamNail;
            On.HeroController.CanDreamGate -= CanDreamGate;
            On.HeroController.CanCast -= CanCast;
            On.HeroController.CanFocus -= CanFocus;
            On.PlayerData.TakeHealth -= OnTakeHealth;
            On.BossSceneController.EndBossScene -= OnBossSceneCompleted;
            On.TransitionPoint.OnTriggerEnter2D -= OnTransitionTrigger;
            UnitySceneManager.activeSceneChanged -= OnSceneChanged;
            if (_transport != null) _transport.OnPartnerDisconnected -= OnPartnerDisconnected;
            if (_transport is EasyHKMPTransportAdapter adapter)
            {
                adapter.ClientManager.PlayerLeaveSceneEvent -= OnPartnerLeftScene;
                adapter.ClientManager.PlayerEnterSceneEvent -= OnPartnerEnteredScene;
            }
        }
    }
}
