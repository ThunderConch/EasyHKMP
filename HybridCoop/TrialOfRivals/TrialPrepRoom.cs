using System;
using System.Collections;
using System.Collections.Generic;
using EasyHKMP.HybridCoop.Core;
using Hkmp;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EasyHKMP.HybridCoop.TrialOfRivals;

// Hall-of-Gods / Colosseum diegetic prep room (zero text UI):
//  [Host Pillar]  [Mirror] [Bench]  [◆◆◆] [🏺🏺] [○○○]   ◀ [Hornet][FalseKnight][Grimm] ▶   [Ready] [Exit]  [Guest Pillar]
// Every tablet/statue lever responds to Nail attacks ONLY (AttackTypes.Nail / NailBeam)
// so area-of-effect spells never accidentally flip adjacent levers.
internal sealed class TrialPrepRoom : MonoBehaviour {
    private const int EnemiesLayer = 11;
    private const int SlotsPerPage = TrialPrepLayout.SlotsPerPage;
    private const float RiseDuration = 0.45f;
    private const float SinkDuration = 0.45f;
    private const float SinkDepth = 2.6f;
    private const float BenchInteractRadius = 1.05f;
    private const float MirrorInteractRadius = 1.05f;

    private Renderer _refBody;
    private Vector3 _baseCenter;
    private bool _localIsHost;
    private Action<TrialConfigTarget, byte> _onToggleRequest;
    private Action _onReadyToggle;
    private Action _onExitStrike;
    private Action _onPrepInterrupted;
    private Func<bool> _inputLocked;
    private Action _onCharmsChanged;
    private Func<bool> _onOpenSkinPicker;
    private Func<bool> _isSkinPickerOpen;
    private Func<bool, Transform> _resolvePlayerTransform;
    private Action _onChampionCheer;

    private TrialMatchConfig _config;
    private TrialSeriesState _series;
    private byte _lastSyncedStocks;
    private byte _lastSyncedJarTier;
    private byte _lastSyncedWinsTarget;
    private ulong _lastSyncedBossMask;
    private bool _hasSyncedConfigSnapshot;
    private TrialPrepLayout _layout;
    private bool _localReady;
    private bool _remoteReady;
    private int _currentPage;
    private int _pageCount = 1;
    private bool _flipping;
    private bool _sinking;
    private float _riseElapsed;

    // Temporary prep bench & skin mirror state
    private GameObject _benchGo;
    private SoulFlare _benchFlare;
    private GameObject _mirrorGo;
    private SoulFlare _mirrorFlare;
    private bool _seatedOnBench;
    private List<int> _benchCharms;
    private bool _benchOvercharmed;
    private float _nextStationInteractAt;

    // Series Victory Pillars + Award Ribbon + Champion Crown Halo
    private GameObject _hostPillarGo;
    private SoulFlare _hostPillarFlare;
    private GameObject _guestPillarGo;
    private SoulFlare _guestPillarFlare;
    private GameObject _awardRibbonGo;
    private SoulFlare _awardRibbonFlare;
    private Coroutine _awardCoroutine;
    private bool _awardAnimating;
    private bool _awardWinnerIsHost;
    private GameObject _championHaloGo;
    private SoulFlare _championHaloFlare;
    private Transform _championTarget;

    private TabletNode _exitTablet;
    private TabletNode _stocksTablet;
    private TabletNode _jarTablet;
    private TabletNode _seriesTablet;
    private TabletNode _readyStatue;
    private TabletNode _prevPageLever;
    private TabletNode _nextPageLever;
    private GameObject _dotsGo;
    private SoulFlare _dotsFlare;
    private readonly List<BossSlotNode> _bossSlots = new();

    internal bool IsSeatedOnBench => _seatedOnBench;

    internal static TrialPrepRoom Spawn(
        Vector3 arenaCenterFloor,
        Renderer refBody,
        bool localIsHost,
        TrialMatchConfig initialConfig,
        TrialSeriesState seriesState,
        Action<TrialConfigTarget, byte> onToggleRequest,
        Action onReadyToggle,
        Action onExitStrike,
        Action onPrepInterrupted,
        Func<bool> inputLocked,
        Action onCharmsChanged,
        Func<bool> onOpenSkinPicker,
        Func<bool> isSkinPickerOpen,
        Func<bool, Transform> resolvePlayerTransform,
        Action onChampionCheer) {
        if (!refBody) return null;
        var go = new GameObject("TrialOfRivals PrepRoom");
        go.transform.position = arenaCenterFloor - Vector3.up * SinkDepth;

        var room = go.AddComponent<TrialPrepRoom>();
        room._baseCenter = arenaCenterFloor;
        room._refBody = refBody;
        room._localIsHost = localIsHost;
        room._config = initialConfig;
        room._series = seriesState;
        room._onToggleRequest = onToggleRequest;
        room._onReadyToggle = onReadyToggle;
        room._onExitStrike = onExitStrike;
        room._onPrepInterrupted = onPrepInterrupted;
        room._inputLocked = inputLocked;
        room._onCharmsChanged = onCharmsChanged;
        room._onOpenSkinPicker = onOpenSkinPicker;
        room._isSkinPickerOpen = isSkinPickerOpen;
        room._resolvePlayerTransform = resolvePlayerTransform;
        room._onChampionCheer = onChampionCheer;
        if (initialConfig != null) {
            room._lastSyncedStocks = initialConfig.MaxStocks;
            room._lastSyncedJarTier = initialConfig.JarFrequencyTier;
            room._lastSyncedWinsTarget = initialConfig.WinsTarget;
            room._lastSyncedBossMask = initialConfig.EnabledBossMask;
            room._hasSyncedConfigSnapshot = true;
        }
        room.BuildNodes();
        NativeFx.SpawnVoidBurst(arenaCenterFloor, 1.15f, 0.8f);
        NativeFx.PlaySfx(NativeFx.TryGetImpactTapClip(), 0.42f, 0.82f);

        if (seriesState != null && seriesState.PendingAwardAnimation && seriesState.WinsTarget > 0) {
            room.StartSeriesAwardAnimation();
        }
        return room;
    }

    // Minimal fallback Exit Tablet spawned beside the player if a return warp fails or times out,
    // guaranteeing the player can never be stranded inside the Colosseum arena.
    internal static TrialPrepRoom SpawnEmergencyExit(Vector3 floorPos, Renderer refBody, Action onExitStrike) {
        if (!refBody) return null;
        var go = new GameObject("TrialOfRivals EmergencyExit");
        go.transform.position = floorPos;
        var room = go.AddComponent<TrialPrepRoom>();
        room._baseCenter = floorPos;
        room._refBody = refBody;
        room._riseElapsed = RiseDuration;
        room._onExitStrike = onExitStrike;
        room._exitTablet = room.CreateTabletNode("Prep_Exit_Emergency", Vector3.zero, () => {
            room._exitTablet.HitFlash = 1f;
            room._onExitStrike?.Invoke();
        });
        return room;
    }

    internal void SyncConfig(TrialMatchConfig config, TrialSeriesState series, bool playClack) {
        // PR-05: Flash the exact tablet(s) whose state changed so remote toggles visibly illuminate on both screens.
        if (_hasSyncedConfigSnapshot && config != null) {
            if (config.MaxStocks != _lastSyncedStocks && _stocksTablet != null) _stocksTablet.HitFlash = 1f;
            if (config.JarFrequencyTier != _lastSyncedJarTier && _jarTablet != null) _jarTablet.HitFlash = 1f;
            if (config.WinsTarget != _lastSyncedWinsTarget && _seriesTablet != null) _seriesTablet.HitFlash = 1f;
            ulong diffMask = config.EnabledBossMask ^ _lastSyncedBossMask;
            if (diffMask != 0UL) {
                for (int i = 0; i < _bossSlots.Count; i++) {
                    var entry = _bossSlots[i].Entry;
                    if (entry != null && (diffMask & TrialMatchConfig.BitFor(entry.Kind)) != 0UL) {
                        _bossSlots[i].Tablet.HitFlash = 1f;
                    }
                }
            }
        }
        if (config != null) {
            _lastSyncedStocks = config.MaxStocks;
            _lastSyncedJarTier = config.JarFrequencyTier;
            _lastSyncedWinsTarget = config.WinsTarget;
            _lastSyncedBossMask = config.EnabledBossMask;
            _hasSyncedConfigSnapshot = true;
        }
        _config = config;
        _series = series;
        if (playClack) {
            NativeFx.PlaySfx(NativeFx.TryGetImpactTapClip(), 0.48f, 1.72f);
            NativeFx.PlayBeaconChime(false);
        }
        if (_series == null || !_series.IsSeriesComplete) {
            ClearChampionHalo();
        }
        if (_awardAnimating && (_series == null || _series.WinsTarget == 0 || !_series.PendingAwardAnimation)) {
            StopAwardAnimation();
        }
        if (_series != null && _series.PendingAwardAnimation && _series.WinsTarget > 0 && !_awardAnimating) {
            StartSeriesAwardAnimation();
        }
        RefreshAllTargets();
    }

    internal void SyncReady(bool localReady, bool remoteReady) {
        bool changed = localReady != _localReady || remoteReady != _remoteReady;
        _localReady = localReady;
        _remoteReady = remoteReady;
        if (changed && _readyStatue != null) {
            _readyStatue.HitFlash = 1f;
            _readyStatue.TargetLeverAngle = localReady ? 30f : -30f;
            NativeFx.PlaySfx(NativeFx.TryGetImpactTapClip(), 0.46f, 1.65f);
            NativeFx.PlayBeaconChime(localReady && remoteReady);
        }
    }

    internal void StandUpFromBench() {
        if (!_seatedOnBench) return;
        _seatedOnBench = false;
        if (PlayerData.instance != null) {
            PlayerData.instance.atBench = false;
        }
        var hero = HeroController.SilentInstance;
        if (hero) {
            hero.CharmUpdate();
            PlayMakerFSM.BroadcastEvent("CHARM EQUIP CHECK");
            EventRegister.SendEvent("UPDATE BLUE HEALTH");
            var data = PlayerData.instance;
            var afterCharms = TrialCharmSnapshot.Capture(data?.equippedCharms);
            bool afterOver = data != null && data.overcharmed;
            if (!TrialCharmSnapshot.Equals(_benchCharms, _benchOvercharmed, afterCharms, afterOver)) {
                // PR-02: Exact charm list & overcharm diff notifies both sides with zero hash collisions.
                _onCharmsChanged?.Invoke();
            }
        }
    }

    internal void SinkAndDestroy() {
        StandUpFromBench();
        StopAwardAnimation();
        ClearChampionHalo();
        if (_sinking) return;
        _sinking = true;
        NativeFx.SpawnFocusBurst(_baseCenter + Vector3.up * 1.2f, 1.45f, 1.0f);
        NativeFx.SpawnVoidBurst(_baseCenter + Vector3.up * 0.4f, 1.25f, 0.9f);
        NativeFx.PlaySfx(NativeFx.TryGetShadowDashClip(), 0.45f, 0.88f);
        StartCoroutine(SinkRoutine());
    }

    private IEnumerator SinkRoutine() {
        Vector3 start = transform.position;
        Vector3 end = _baseCenter - Vector3.up * SinkDepth;
        float t = 0f;
        while (t < SinkDuration) {
            t += Time.deltaTime;
            float u = SmoothStep(0f, 1f, Clamp01(t / SinkDuration));
            transform.position = Vector3.Lerp(start, end, u);
            yield return null;
        }
        Destroy(gameObject);
    }

    private void BuildNodes() {
        var entries = BrawlBossRegistry.All;
        _layout = TrialPrepLayout.Compute(entries.Count);
        _pageCount = Max(1, (entries.Count + SlotsPerPage - 1) / SlotsPerPage);

        // Left & Right Series Victory Pillars (Pantheon-style Filling Soul Vessels).
        _hostPillarGo = new GameObject("Pillar_Host");
        _hostPillarGo.transform.SetParent(transform, false);
        _hostPillarGo.transform.localPosition = new Vector3(_layout.HostPillarX, 0f, 0.08f);
        _hostPillarFlare = new SoulFlare(_hostPillarGo, _refBody);

        _guestPillarGo = new GameObject("Pillar_Guest");
        _guestPillarGo.transform.SetParent(transform, false);
        _guestPillarGo.transform.localPosition = new Vector3(_layout.GuestPillarX, 0f, 0.08f);
        _guestPillarFlare = new SoulFlare(_guestPillarGo, _refBody);

        // Skin Mirror Statue + Prep Bench (non-hittable Up-interact stations).
        _mirrorGo = new GameObject("Prep_SkinMirror");
        _mirrorGo.transform.SetParent(transform, false);
        _mirrorGo.transform.localPosition = new Vector3(_layout.MirrorX, 0f, 0f);
        _mirrorFlare = new SoulFlare(_mirrorGo, _refBody);

        _benchGo = new GameObject("Prep_Bench");
        _benchGo.transform.SetParent(transform, false);
        _benchGo.transform.localPosition = new Vector3(_layout.BenchX, 0f, 0f);
        _benchFlare = new SoulFlare(_benchGo, _refBody);

        // Rule Tablets: Stocks (3/5), Jar Frequency (1/2/3), Series WinsTarget (∞ / 2 / 3).
        _stocksTablet = CreateTabletNode("Rule_Stocks", new Vector3(_layout.StocksX, 0f, 0f), () => {
            _stocksTablet.HitFlash = 1f;
            _onToggleRequest?.Invoke(TrialConfigTarget.Stocks, 0);
        });
        _jarTablet = CreateTabletNode("Rule_JarFreq", new Vector3(_layout.JarX, 0f, 0f), () => {
            _jarTablet.HitFlash = 1f;
            _onToggleRequest?.Invoke(TrialConfigTarget.JarFrequency, 0);
        });
        _seriesTablet = CreateTabletNode("Rule_Series", new Vector3(_layout.SeriesX, 0f, 0f), () => {
            _seriesTablet.HitFlash = 1f;
            _onToggleRequest?.Invoke(TrialConfigTarget.WinsTarget, 0);
        });

        // Boss Pool Slots (data-driven, auto-scales to 6-slot rotating stone dial when > 6)
        for (int i = 0; i < _layout.BossSlotXs.Length; i++) {
            int slotIndex = i;
            var slotPos = new Vector3(_layout.BossSlotXs[i], 0f, 0f);
            var slot = CreateBossSlotNode(slotIndex, slotPos);
            _bossSlots.Add(slot);
        }

        if (_layout.UseDial) {
            _prevPageLever = CreateTabletNode("Dial_Prev", new Vector3(_layout.PrevLeverX, 0f, 0f), () => {
                _prevPageLever.HitFlash = 1f;
                StartDialFlip(-1);
            });
            _nextPageLever = CreateTabletNode("Dial_Next", new Vector3(_layout.NextLeverX, 0f, 0f), () => {
                _nextPageLever.HitFlash = 1f;
                StartDialFlip(1);
            });

            _dotsGo = new GameObject("Dial_Dots");
            _dotsGo.transform.SetParent(transform, false);
            _dotsGo.transform.localPosition = new Vector3(_layout.DotsCenterX, -0.25f, 0f);
            _dotsFlare = new SoulFlare(_dotsGo, _refBody);
        }

        // Far-Right: Ready Statue + safe inner-right Exit Tablet
        _readyStatue = CreateTabletNode("Ready_Statue", new Vector3(_layout.ReadyX, 0f, 0f), () => {
            _readyStatue.HitFlash = 1f;
            _onReadyToggle?.Invoke();
        });
        _exitTablet = CreateTabletNode("Prep_Exit", new Vector3(_layout.ExitX, 0f, 0f), () => {
            _exitTablet.HitFlash = 1f;
            _onExitStrike?.Invoke();
        });

        BindSlotsForPage(0);
        RefreshAllTargets();
    }

    private TabletNode CreateTabletNode(string name, Vector3 localPos, Action onStrike) {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.localPosition = localPos;
        go.layer = EnemiesLayer;

        var col = go.AddComponent<BoxCollider2D>();
        col.isTrigger = true;
        col.size = new Vector2(TrialPrepLayout.TabletColliderWidth, 2.20f);
        col.offset = new Vector2(0f, 1.1f);

        var resp = go.AddComponent<LeverHitResponder>();
        resp.OnStrike = () => {
            if (_sinking) return;
            NativeFx.PlaySfx(NativeFx.TryGetImpactTapClip(), 0.52f, 1.76f);
            onStrike?.Invoke();
        };

        var flareGo = new GameObject(name + "_Flare");
        flareGo.transform.SetParent(go.transform, false);
        flareGo.transform.localPosition = Vector3.zero;

        return new TabletNode {
            Root = go,
            Flare = new SoulFlare(flareGo, _refBody),
            LeverAngle = -30f,
            TargetLeverAngle = -30f
        };
    }

    private BossSlotNode CreateBossSlotNode(int slotIndex, Vector3 localPos) {
        var slot = new BossSlotNode();
        slot.Tablet = CreateTabletNode($"BossSlot_{slotIndex}", localPos, () => {
            if (slot.Entry == null || _flipping) return;
            slot.Tablet.HitFlash = 1f;
            _onToggleRequest?.Invoke(TrialConfigTarget.BossBit, (byte)slot.Entry.Kind);
        });

        slot.StatueGo = new GameObject($"BossSlot_{slotIndex}_Statue");
        slot.StatueGo.transform.SetParent(slot.Tablet.Root.transform, false);
        slot.StatueGo.transform.localPosition = new Vector3(0f, 1.55f, -0.05f);
        return slot;
    }

    private void BindSlotsForPage(int page) {
        _currentPage = ((page % _pageCount) + _pageCount) % _pageCount;
        var entries = BrawlBossRegistry.All;
        int baseIdx = _currentPage * SlotsPerPage;

        for (int i = 0; i < _bossSlots.Count; i++) {
            int entryIdx = baseIdx + i;
            var entry = entryIdx < entries.Count ? entries[entryIdx] : null;
            AssignEntryToSlot(_bossSlots[i], entry);
        }
    }

    private void AssignEntryToSlot(BossSlotNode slot, BrawlBossEntry entry) {
        slot.Entry = entry;
        slot.Tablet.Root.SetActive(entry != null);
        if (slot.Sprite != null) {
            Destroy(slot.Sprite);
            slot.Sprite = null;
        }
        if (entry == null) return;

        GameObject prefab = null;
        if (HkmpMod.PreloadedObjects != null &&
            HkmpMod.PreloadedObjects.TryGetValue(entry.PreloadScene, out var sceneDict)) {
            sceneDict?.TryGetValue(entry.PreloadPath, out prefab);
        }
        if (prefab) {
            var srcSprite = prefab.GetComponent<tk2dSprite>() ?? prefab.GetComponentInChildren<tk2dSprite>(true);
            if (srcSprite && srcSprite.Collection) {
                slot.Sprite = tk2dSprite.AddComponent(slot.StatueGo, srcSprite.Collection, srcSprite.spriteId);
                NativeFx.DisableSpriteColliders(slot.Sprite);
                if (slot.Sprite.TryGetComponent<Renderer>(out var rend) && _refBody) {
                    rend.sortingLayerID = _refBody.sortingLayerID;
                    rend.sortingOrder = _refBody.sortingOrder + 5;
                }
                float s = entry.StatueScale;
                slot.StatueGo.transform.localScale = new Vector3(s, s, 1f);
            }
        }
    }

    private void StartSeriesAwardAnimation() {
        StopAwardAnimation();
        if (_series == null || _series.WinsTarget == 0 || !_series.HasLastWinner) return;
        _awardAnimating = true;
        _awardWinnerIsHost = _series.LastWinnerIsHost;
        _awardCoroutine = StartCoroutine(PlaySeriesAwardRoutine(_awardWinnerIsHost));
    }

    private void StopAwardAnimation() {
        if (_awardCoroutine != null) {
            StopCoroutine(_awardCoroutine);
            _awardCoroutine = null;
        }
        _awardAnimating = false;
        _awardRibbonFlare?.Dispose();
        _awardRibbonFlare = null;
        if (_awardRibbonGo) {
            Destroy(_awardRibbonGo);
            _awardRibbonGo = null;
        }
    }

    private IEnumerator PlaySeriesAwardRoutine(bool hostWon) {
        // Wait for prep room to finish rising into view so the pillar sockets are at final height.
        while (!_sinking && _riseElapsed < RiseDuration) {
            if (_series == null || _series.WinsTarget == 0 || !_series.PendingAwardAnimation) {
                StopAwardAnimation();
                yield break;
            }
            yield return null;
        }
        if (_sinking || _series == null || _series.WinsTarget == 0 || !_series.PendingAwardAnimation) {
            StopAwardAnimation();
            yield break;
        }

        var pillarGo = hostWon ? _hostPillarGo : _guestPillarGo;
        int targetIndex = Max(0, (hostWon ? _series.HostWins : _series.GuestWins) - 1);
        Vector3 socketWorld = pillarGo
            ? pillarGo.transform.position + Vector3.up * (1.20f + targetIndex * 1.05f)
            : _baseCenter + Vector3.up * 2.0f;

        Transform winnerTr = _resolvePlayerTransform?.Invoke(hostWon);
        Vector3 startWorld = winnerTr
            ? winnerTr.position + Vector3.up * 0.6f
            : _baseCenter + new Vector3(hostWon ? -5.5f : 5.5f, 1.4f, 0f);

        _awardRibbonGo = new GameObject("TrialOfRivals SeriesAwardRibbon");
        _awardRibbonGo.transform.position = Vector3.zero;
        _awardRibbonFlare = new SoulFlare(_awardRibbonGo, _refBody);
        NativeFx.PlaySfx(NativeFx.TryGetShadowDashClip(), 0.34f, 1.32f);

        const float flightDuration = 0.56f;
        float t = 0f;
        while (t < flightDuration) {
            if (_sinking || _series == null || _series.WinsTarget == 0 || !_series.PendingAwardAnimation) {
                StopAwardAnimation();
                yield break;
            }
            t += Time.deltaTime;
            if (winnerTr) startWorld = winnerTr.position + Vector3.up * 0.6f;
            if (pillarGo) socketWorld = pillarGo.transform.position + Vector3.up * (1.20f + targetIndex * 1.05f);
            _awardRibbonFlare?.DrawSeriesAwardRibbon(startWorld, socketWorld, Clamp01(t / flightDuration), Time.time);
            yield return null;
        }

        // Orb ignition ("Pat—!"): focus burst + bright chime!
        _awardAnimating = false;
        _series.ConsumeAwardAnimation();
        _awardRibbonFlare?.Dispose();
        _awardRibbonFlare = null;
        if (_awardRibbonGo) {
            Destroy(_awardRibbonGo);
            _awardRibbonGo = null;
        }
        _awardCoroutine = null;

        NativeFx.SpawnFocusBurst(socketWorld, 1.35f, 1.2f);
        NativeFx.PlaySfx(NativeFx.TryGetFocusHealClip(), 0.70f, 1.15f);
        NativeFx.PlaySfx(NativeFx.TryGetNailArtChimeClip(), 0.34f, 1.22f);

        if (_series.IsSeriesComplete) {
            // Set Champion celebration: Soul pillar eruption + Colosseum crowd cheer + Champion Crown Halo!
            NativeFx.SpawnFocusBurst(socketWorld + Vector3.up * 1.1f, 2.0f, 1.5f);
            _onChampionCheer?.Invoke();
            BrawlBossCommon.ShakeCamera("AverageShake");
        }
    }

    private void UpdateChampionHalo(float now) {
        if (_series == null || !_series.IsSeriesComplete || _awardAnimating || _sinking) {
            ClearChampionHalo();
            return;
        }
        Transform target = _resolvePlayerTransform?.Invoke(_series.IsHostChampion);
        if (!target) {
            ClearChampionHalo();
            return;
        }
        if (!_championHaloGo || _championTarget != target) {
            ClearChampionHalo();
            _championTarget = target;
            _championHaloGo = new GameObject("TrialOfRivals ChampionHalo");
            _championHaloGo.transform.SetParent(target, false);
            _championHaloGo.transform.localPosition = Vector3.zero;
            _championHaloFlare = new SoulFlare(_championHaloGo, _refBody);
        }
        _championHaloFlare?.DrawChampionHalo(Vector3.zero, now);
    }

    private void ClearChampionHalo() {
        _championTarget = null;
        _championHaloFlare?.Dispose();
        _championHaloFlare = null;
        if (_championHaloGo) {
            Destroy(_championHaloGo);
            _championHaloGo = null;
        }
    }

    private void StartDialFlip(int deltaPage) {
        if (_flipping || _pageCount <= 1) return;
        StartCoroutine(DominoFlipRoutine(deltaPage));
    }

    private IEnumerator DominoFlipRoutine(int deltaPage) {
        _flipping = true;
        int nextPage = ((_currentPage + deltaPage) % _pageCount + _pageCount) % _pageCount;
        var entries = BrawlBossRegistry.All;
        int baseIdx = nextPage * SlotsPerPage;

        BrawlBossCommon.ShakeCamera("SmallShake");

        for (int i = 0; i < _bossSlots.Count; i++) {
            var slot = _bossSlots[i];
            var nextEntry = (baseIdx + i) < entries.Count ? entries[baseIdx + i] : null;
            StartCoroutine(FlipSingleSlotRoutine(slot, nextEntry));
            yield return new WaitForSeconds(0.035f);
        }

        yield return new WaitForSeconds(0.24f);
        _currentPage = nextPage;
        RefreshAllTargets();
        _flipping = false;
    }

    private IEnumerator FlipSingleSlotRoutine(BossSlotNode slot, BrawlBossEntry nextEntry) {
        var tr = slot.Tablet.Root.transform;
        NativeFx.PlaySfx(NativeFx.TryGetImpactTapClip(), 0.28f, 1.32f);

        float t = 0f;
        while (t < 0.08f) {
            t += Time.deltaTime;
            tr.localScale = new Vector3(1f, Lerp(1f, 0.02f, Clamp01(t / 0.08f)), 1f);
            yield return null;
        }

        AssignEntryToSlot(slot, nextEntry);
        NativeFx.SpawnVoidBurst(tr.position + Vector3.up * 0.4f, 0.48f, 0.5f);

        t = 0f;
        while (t < 0.09f) {
            t += Time.deltaTime;
            tr.localScale = new Vector3(1f, Lerp(0.02f, 1.06f, Clamp01(t / 0.09f)), 1f);
            yield return null;
        }

        t = 0f;
        while (t < 0.06f) {
            t += Time.deltaTime;
            tr.localScale = new Vector3(1f, Lerp(1.06f, 1f, Clamp01(t / 0.06f)), 1f);
            yield return null;
        }
        tr.localScale = Vector3.one;
        NativeFx.PlaySfx(NativeFx.TryGetImpactTapClip(), 0.22f, 0.92f);
    }

    private void RefreshAllTargets() {
        if (_config == null) return;
        if (_stocksTablet != null) _stocksTablet.TargetLeverAngle = _config.MaxStocks >= 5 ? 30f : -30f;
        if (_jarTablet != null) {
            _jarTablet.TargetLeverAngle = _config.JarFrequencyTier switch {
                0 => -30f,
                2 => 30f,
                _ => 0f
            };
        }
        if (_seriesTablet != null) {
            _seriesTablet.TargetLeverAngle = _config.WinsTarget switch {
                2 => 0f,
                3 => 30f,
                _ => -30f
            };
        }
        for (int i = 0; i < _bossSlots.Count; i++) {
            var slot = _bossSlots[i];
            bool on = slot.Entry != null && _config.IsBossEnabled(slot.Entry.Kind);
            slot.Tablet.TargetLeverAngle = on ? 30f : -30f;
        }
    }

    private void UpdatePrepStations(float now) {
        if (_sinking) return;
        var hero = HeroController.SilentInstance;
        if (!hero) return;

        bool pickerOpen = _isSkinPickerOpen != null && _isSkinPickerOpen();
        float benchDist = _benchGo ? Vector2.Distance(hero.transform.position, _benchGo.transform.position) : float.MaxValue;
        float mirrorDist = _mirrorGo ? Vector2.Distance(hero.transform.position, _mirrorGo.transform.position) : float.MaxValue;
        bool nearBench = benchDist <= BenchInteractRadius;
        bool nearMirror = mirrorDist <= MirrorInteractRadius;

        _benchFlare?.DrawPrepBench(Vector3.zero, now, _seatedOnBench, nearBench && !pickerOpen);
        _mirrorFlare?.DrawMirrorStatue(Vector3.zero, now, nearMirror && !_seatedOnBench, pickerOpen);

        if (pickerOpen) {
            _onPrepInterrupted?.Invoke();
            return;
        }

        var actions = GameManager.UnsafeInstance?.inputHandler?.inputActions;
        if (actions == null) return;

        if (_seatedOnBench) {
            bool pausedOrInv = (GameManager.UnsafeInstance && GameManager.UnsafeInstance.gameState != GlobalEnums.GameState.PLAYING)
                || Hkmp.Ui.Chat.ChatBox.IsInventoryOpen()
                || Hkmp.Ui.UiManager.InternalChatBox?.IsOpen == true;
            if (!pausedOrInv && (benchDist > BenchInteractRadius + 0.9f ||
                (Time.unscaledTime >= _nextStationInteractAt && (actions.jump.WasPressed || actions.down.WasPressed)))) {
                _nextStationInteractAt = Time.unscaledTime + 0.35f;
                StandUpFromBench();
            }
            return;
        }

        // Do not take a seat or clear Ready before a pending start decision is resolved.
        if (_inputLocked?.Invoke() == true) return;
        if (Time.unscaledTime >= _nextStationInteractAt && actions.up.WasPressed && !hero.controlReqlinquished) {
            if (nearMirror && (!nearBench || mirrorDist <= benchDist)) {
                _nextStationInteractAt = Time.unscaledTime + 0.35f;
                _onPrepInterrupted?.Invoke();
                if (_onOpenSkinPicker != null && _onOpenSkinPicker()) {
                    NativeFx.SpawnFocusBurst(_mirrorGo.transform.position + Vector3.up * 1.1f, 0.72f, 0.7f);
                    NativeFx.PlayBeaconChime(false);
                }
            } else if (nearBench) {
                _seatedOnBench = true;
                _nextStationInteractAt = Time.unscaledTime + 0.35f;
                var data = PlayerData.instance;
                _benchCharms = TrialCharmSnapshot.Capture(data?.equippedCharms);
                _benchOvercharmed = data != null && data.overcharmed;
                _onPrepInterrupted?.Invoke();
                if (data != null) data.atBench = true;
                hero.CharmUpdate();
                PlayMakerFSM.BroadcastEvent("CHARM EQUIP CHECK");
                EventRegister.SendEvent("UPDATE BLUE HEALTH");
                NativeFx.SpawnFocusBurst(_benchGo.transform.position + Vector3.up * 0.7f, 0.75f, 0.8f);
                NativeFx.PlaySfx(NativeFx.TryGetFocusHealClip(), 0.45f, 1.08f);
            }
        }
    }

    private void Update() {
        float dt = Time.deltaTime;
        float now = Time.time;

        if (!_sinking && _riseElapsed < RiseDuration) {
            _riseElapsed = Min(RiseDuration, _riseElapsed + dt);
            float u = SmoothStep(0f, 1f, _riseElapsed / RiseDuration);
            transform.position = Vector3.Lerp(_baseCenter - Vector3.up * SinkDepth, _baseCenter, u);
        }

        // 0) Always draw Exit Tablet BEFORE checking _config so SpawnEmergencyExit() (_config == null) renders!
        if (_exitTablet != null) {
            TickTablet(_exitTablet, dt);
            _exitTablet.Flare.DrawExitTablet(Vector3.zero, now, _exitTablet.LeverAngle, _exitTablet.HitFlash);
        }

        if (_config == null) return;
        bool pureKnight = _config.IsPureKnightMode;

        // 0b) Prep Bench & Skin Mirror Statue
        UpdatePrepStations(now);

        // 0c) Left (Host) & Right (Guest) Series Victory Pillars + Champion Halo
        byte winsTarget = _series != null ? _series.WinsTarget : _config.WinsTarget;
        int hostLit = _series != null ? _series.HostWins : 0;
        int guestLit = _series != null ? _series.GuestWins : 0;
        if (_awardAnimating) {
            if (_awardWinnerIsHost) hostLit = Max(0, hostLit - 1);
            else guestLit = Max(0, guestLit - 1);
        }
        bool seriesComplete = _series != null && _series.IsSeriesComplete && !_awardAnimating;
        bool hostMp = _series != null && winsTarget > 0 && !seriesComplete && hostLit == winsTarget - 1;
        bool guestMp = _series != null && winsTarget > 0 && !seriesComplete && guestLit == winsTarget - 1;
        _hostPillarFlare?.DrawVictoryPillar(Vector3.zero, now, winsTarget, hostLit,
            hostMp, seriesComplete && _series.IsHostChampion, isHost: true);
        _guestPillarFlare?.DrawVictoryPillar(Vector3.zero, now, winsTarget, guestLit,
            guestMp, seriesComplete && _series.IsGuestChampion, isHost: false);
        UpdateChampionHalo(now);

        // 1) Rule Tablets (Stocks, Jar Frequency, Series WinsTarget)
        TickTablet(_stocksTablet, dt);
        _stocksTablet?.Flare.DrawRuleTablet(Vector3.zero, now, isStocks: true,
            _config.MaxStocks, dimmed: false, _stocksTablet.LeverAngle, _stocksTablet.HitFlash);

        TickTablet(_jarTablet, dt);
        _jarTablet?.Flare.DrawRuleTablet(Vector3.zero, now, isStocks: false,
            _config.JarFrequencyTier + 1, dimmed: pureKnight, _jarTablet.LeverAngle, _jarTablet.HitFlash);

        TickTablet(_seriesTablet, dt);
        _seriesTablet?.Flare.DrawSeriesTablet(Vector3.zero, now, _config.WinsTarget,
            _seriesTablet.LeverAngle, _seriesTablet.HitFlash);

        // 2) Boss Pool Tablets
        for (int i = 0; i < _bossSlots.Count; i++) {
            var slot = _bossSlots[i];
            if (slot.Entry == null) continue;
            TickTablet(slot.Tablet, dt);
            bool on = _config.IsBossEnabled(slot.Entry.Kind);
            slot.Tablet.Flare.DrawBossTablet(Vector3.zero, now, on, slot.Tablet.LeverAngle,
                slot.Tablet.HitFlash, drawFallbackCrest: slot.Sprite == null);

            if (slot.Sprite != null) {
                slot.Sprite.color = on
                    ? new Color(0.92f, 0.97f, 1f, 0.96f)
                    : new Color(0.28f, 0.30f, 0.34f, 0.34f);
            }
        }

        // 3) Rotating Stone Dial controls (only active when > 6 bosses)
        if (_prevPageLever != null) {
            TickTablet(_prevPageLever, dt);
            _prevPageLever.Flare.DrawDialPageLever(Vector3.zero, now, false, _prevPageLever.HitFlash);
        }
        if (_nextPageLever != null) {
            TickTablet(_nextPageLever, dt);
            _nextPageLever.Flare.DrawDialPageLever(Vector3.zero, now, true, _nextPageLever.HitFlash);
        }
        if (_dotsFlare != null) {
            uint pageEnabledMask = ComputePageEnabledMask();
            _dotsFlare.DrawDialDots(Vector3.zero, now, _pageCount, _currentPage, pageEnabledMask);
        }

        // 4) Ready Statue
        TickTablet(_readyStatue, dt);
        _readyStatue?.Flare.DrawReadyStatue(Vector3.zero, now, _localReady, _remoteReady, _readyStatue.HitFlash);
    }

    private uint ComputePageEnabledMask() {
        uint mask = 0u;
        var entries = BrawlBossRegistry.All;
        for (int i = 0; i < entries.Count; i++) {
            if (_config.IsBossEnabled(entries[i].Kind)) {
                int p = i / SlotsPerPage;
                if (p < 32) mask |= (1u << p);
            }
        }
        return mask;
    }

    private static void TickTablet(TabletNode node, float dt) {
        if (node == null) return;
        node.HitFlash = Max(0f, node.HitFlash - dt * 4.8f);
        node.LeverAngle = MoveTowards(node.LeverAngle, node.TargetLeverAngle, dt * 420f);
    }

    private void OnDestroy() {
        StandUpFromBench();
        StopAwardAnimation();
        ClearChampionHalo();
        _exitTablet?.Flare?.Dispose();
        _benchFlare?.Dispose();
        _mirrorFlare?.Dispose();
        _hostPillarFlare?.Dispose();
        _guestPillarFlare?.Dispose();
        _stocksTablet?.Flare?.Dispose();
        _jarTablet?.Flare?.Dispose();
        _seriesTablet?.Flare?.Dispose();
        _readyStatue?.Flare?.Dispose();
        _prevPageLever?.Flare?.Dispose();
        _nextPageLever?.Flare?.Dispose();
        _dotsFlare?.Dispose();
        for (int i = 0; i < _bossSlots.Count; i++) {
            _bossSlots[i].Tablet?.Flare?.Dispose();
        }
    }

    private sealed class TabletNode {
        internal GameObject Root;
        internal SoulFlare Flare;
        internal float LeverAngle;
        internal float TargetLeverAngle;
        internal float HitFlash;
    }

    private sealed class BossSlotNode {
        internal TabletNode Tablet;
        internal GameObject StatueGo;
        internal tk2dSprite Sprite;
        internal BrawlBossEntry Entry;
    }

    // Local-hero nail-only hit responder: ignores area-of-effect spells AND partner's replicated RemoteNail
    // so only the local player's own nail swing toggles a lever or Ready statue.
    private sealed class LeverHitResponder : MonoBehaviour, IHitResponder {
        internal Action OnStrike;
        private float _nextHitAt;

        public void Hit(HitInstance hit) {
            if (Time.unscaledTime < _nextHitAt) return;
            if (hit.AttackType is not (AttackTypes.Nail or AttackTypes.NailBeam)) return;
            if (hit.DamageDealt <= 0 || !hit.Source) return;
            if (hit.Source.GetComponentInParent<Hkmp.Animation.RemoteNail>() != null) return;
            var hero = HeroController.SilentInstance;
            if (!hero) return;
            if (hit.AttackType == AttackTypes.Nail && !hit.Source.transform.IsChildOf(hero.transform)) return;
            _nextHitAt = Time.unscaledTime + 0.18f;
            OnStrike?.Invoke();
        }
    }
}
