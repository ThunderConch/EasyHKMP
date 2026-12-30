using System;
using System.Collections;
using System.Collections.Generic;
using EasyHKMP.HybridCoop.Core;
using Hkmp;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EasyHKMP.HybridCoop.TrialOfRivals;

// Hall-of-Gods / Colosseum diegetic prep room (zero text UI):
//   [Exit]  [◆◆◆]  [🏺🏺]  [Bench]     ◀  [Hornet] [False Knight] ...  ▶     [Ready Statue]
// Every tablet/statue lever responds to Nail attacks ONLY (AttackTypes.Nail / NailBeam)
// so area-of-effect spells never accidentally flip adjacent levers.
internal sealed class TrialPrepRoom : MonoBehaviour {
    private const int EnemiesLayer = 11;
    private const int SlotsPerPage = 6;
    private const float RiseDuration = 0.45f;
    private const float SinkDuration = 0.45f;
    private const float SinkDepth = 2.6f;
    private const float BenchInteractRadius = 1.65f;

    private Renderer _refBody;
    private Vector3 _baseCenter;
    private Action<TrialConfigTarget, byte> _onToggleRequest;
    private Action _onReadyToggle;
    private Action _onExitStrike;
    private Action _onBenchCharmsChanged;

    private TrialMatchConfig _config;
    private bool _localReady;
    private bool _remoteReady;
    private int _currentPage;
    private int _pageCount = 1;
    private bool _flipping;
    private bool _sinking;
    private float _riseElapsed;

    // Temporary prep bench state (allows native charm UI & Overcharming in the arena)
    private GameObject _benchGo;
    private SoulFlare _benchFlare;
    private bool _seatedOnBench;
    private int _benchCharmHash;
    private float _nextBenchToggleAt;

    private TabletNode _exitTablet;
    private TabletNode _stocksTablet;
    private TabletNode _jarTablet;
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
        TrialMatchConfig initialConfig,
        Action<TrialConfigTarget, byte> onToggleRequest,
        Action onReadyToggle,
        Action onExitStrike,
        Action onBenchCharmsChanged) {
        if (!refBody) return null;
        var go = new GameObject("TrialOfRivals PrepRoom");
        go.transform.position = arenaCenterFloor - Vector3.up * SinkDepth;

        var room = go.AddComponent<TrialPrepRoom>();
        room._baseCenter = arenaCenterFloor;
        room._refBody = refBody;
        room._config = initialConfig;
        room._onToggleRequest = onToggleRequest;
        room._onReadyToggle = onReadyToggle;
        room._onExitStrike = onExitStrike;
        room._onBenchCharmsChanged = onBenchCharmsChanged;
        room.BuildNodes();
        NativeFx.SpawnVoidBurst(arenaCenterFloor, 1.15f, 0.8f);
        NativeFx.PlaySfx(NativeFx.TryGetImpactTapClip(), 0.42f, 0.82f);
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

    internal void SyncConfig(TrialMatchConfig config, bool playClack) {
        _config = config;
        if (playClack) {
            NativeFx.PlaySfx(NativeFx.TryGetImpactTapClip(), 0.48f, 1.72f);
            NativeFx.PlayBeaconChime(false);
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
            int afterHash = ComputeCharmHash();
            if (afterHash != _benchCharmHash) {
                _onBenchCharmsChanged?.Invoke();
            }
        }
    }

    internal void SinkAndDestroy() {
        StandUpFromBench();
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
        int visibleSlots = Clamp(entries.Count, 1, SlotsPerPage);
        _pageCount = Max(1, (entries.Count + SlotsPerPage - 1) / SlotsPerPage);
        bool useDial = entries.Count > SlotsPerPage;

        // Keep every rule tablet and the Exit tablet well inside the arena's safe inner flat floor:
        //   [◆◆◆]  [🏺🏺]  [Bench]     ◀ [Boss Pool...] ▶     [Ready Statue]   [Exit]
        // Placing Exit outside the Ready Statue on the right keeps it far from the left TransitionPoint gate.
        _stocksTablet = CreateTabletNode("Rule_Stocks", new Vector3(-7.6f, 0f, 0f), () => {
            _stocksTablet.HitFlash = 1f;
            _onToggleRequest?.Invoke(TrialConfigTarget.Stocks, 0);
        });
        _jarTablet = CreateTabletNode("Rule_JarFreq", new Vector3(-5.6f, 0f, 0f), () => {
            _jarTablet.HitFlash = 1f;
            _onToggleRequest?.Invoke(TrialConfigTarget.JarFrequency, 0);
        });

        // Temporary Prep Bench (non-hittable; sit/stand via Up key to open native Charm UI).
        _benchGo = new GameObject("Prep_Bench");
        _benchGo.transform.SetParent(transform, false);
        _benchGo.transform.localPosition = new Vector3(-3.4f, 0f, 0f);
        _benchFlare = new SoulFlare(_benchGo, _refBody);

        // Center-Right: Boss Pool Zone (slot-based, auto-scales to 6-slot rotating stone dial when > 6)
        float slotSpacing = useDial ? 1.65f : 1.85f;
        float poolCenterX = useDial ? 3.8f : 1.6f;
        float startX = poolCenterX - (visibleSlots - 1) * slotSpacing * 0.5f;

        for (int i = 0; i < visibleSlots; i++) {
            int slotIndex = i;
            var slotPos = new Vector3(startX + i * slotSpacing, 0f, 0f);
            var slot = CreateBossSlotNode(slotIndex, slotPos);
            _bossSlots.Add(slot);
        }

        if (useDial) {
            float halfSpan = (visibleSlots - 1) * slotSpacing * 0.5f + slotSpacing;
            _prevPageLever = CreateTabletNode("Dial_Prev", new Vector3(poolCenterX - halfSpan, 0f, 0f), () => {
                _prevPageLever.HitFlash = 1f;
                StartDialFlip(-1);
            });
            _nextPageLever = CreateTabletNode("Dial_Next", new Vector3(poolCenterX + halfSpan, 0f, 0f), () => {
                _nextPageLever.HitFlash = 1f;
                StartDialFlip(1);
            });

            _dotsGo = new GameObject("Dial_Dots");
            _dotsGo.transform.SetParent(transform, false);
            _dotsGo.transform.localPosition = new Vector3(poolCenterX, -0.25f, 0f);
            _dotsFlare = new SoulFlare(_dotsGo, _refBody);
        }

        // Far-Right: Ready Statue + safe inner-right Exit Tablet
        float readyX = useDial ? poolCenterX + (visibleSlots - 1) * slotSpacing * 0.5f + slotSpacing + 2.0f : 6.0f;
        _readyStatue = CreateTabletNode("Ready_Statue", new Vector3(readyX, 0f, 0f), () => {
            _readyStatue.HitFlash = 1f;
            _onReadyToggle?.Invoke();
        });
        _exitTablet = CreateTabletNode("Prep_Exit", new Vector3(readyX + 2.2f, 0f, 0f), () => {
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
        col.size = new Vector2(1.30f, 2.20f);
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
            var srcSprite = prefab.GetComponent<tk2dSprite>();
            if (srcSprite && srcSprite.Collection) {
                slot.Sprite = tk2dSprite.AddComponent(slot.StatueGo, srcSprite.Collection, srcSprite.spriteId);
                NativeFx.DisableSpriteColliders(slot.Sprite);
                if (slot.Sprite.TryGetComponent<Renderer>(out var rend) && _refBody) {
                    rend.sortingLayerID = _refBody.sortingLayerID;
                    rend.sortingOrder = _refBody.sortingOrder + 5;
                }
                slot.StatueGo.transform.localScale = new Vector3(0.46f, 0.46f, 1f);
            }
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

        try {
            GameCameras.instance?.cameraShakeFSM?.SendEvent("SmallShake");
        } catch {
        }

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
        for (int i = 0; i < _bossSlots.Count; i++) {
            var slot = _bossSlots[i];
            bool on = slot.Entry != null && _config.IsBossEnabled(slot.Entry.Kind);
            slot.Tablet.TargetLeverAngle = on ? 30f : -30f;
        }
    }

    private void UpdatePrepBench(float now) {
        if (!_benchGo || _sinking) return;
        var hero = HeroController.SilentInstance;
        if (!hero) return;

        float dist = Vector2.Distance(hero.transform.position, _benchGo.transform.position);
        bool nearby = dist <= BenchInteractRadius;
        _benchFlare?.DrawPrepBench(Vector3.zero, now, _seatedOnBench, nearby);

        var actions = GameManager.UnsafeInstance?.inputHandler?.inputActions;
        if (actions == null) return;

        if (!_seatedOnBench) {
            if (nearby && Time.unscaledTime >= _nextBenchToggleAt && actions.up.WasPressed && !hero.controlReqlinquished) {
                _seatedOnBench = true;
                _nextBenchToggleAt = Time.unscaledTime + 0.35f;
                _benchCharmHash = ComputeCharmHash();
                _onBenchCharmsChanged?.Invoke(); // Automatically unready while seated on the bench swapping charms.
                if (PlayerData.instance != null) PlayerData.instance.atBench = true;
                hero.CharmUpdate();
                PlayMakerFSM.BroadcastEvent("CHARM EQUIP CHECK");
                EventRegister.SendEvent("UPDATE BLUE HEALTH");
                NativeFx.SpawnFocusBurst(_benchGo.transform.position + Vector3.up * 0.7f, 0.75f, 0.8f);
                NativeFx.PlaySfx(NativeFx.TryGetFocusHealClip(), 0.45f, 1.08f);
            }
        } else {
            // Stand up automatically if player walks away or presses Jump/Down outside inventory UI.
            bool pausedOrInv = GameManager.UnsafeInstance && GameManager.UnsafeInstance.gameState != GlobalEnums.GameState.PLAYING;
            if (!pausedOrInv && (dist > BenchInteractRadius + 0.9f ||
                (Time.unscaledTime >= _nextBenchToggleAt && (actions.jump.WasPressed || actions.down.WasPressed)))) {
                _nextBenchToggleAt = Time.unscaledTime + 0.35f;
                StandUpFromBench();
            }
        }
    }

    private static int ComputeCharmHash() {
        var data = PlayerData.instance;
        if (data?.equippedCharms == null) return 0;
        int h = data.overcharmed ? 397 : 17;
        for (int i = 0; i < data.equippedCharms.Count; i++) {
            h = h * 31 + data.equippedCharms[i];
        }
        return h;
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

        // 0b) Prep Bench
        UpdatePrepBench(now);

        // 1) Rule Tablets
        TickTablet(_stocksTablet, dt);
        _stocksTablet?.Flare.DrawRuleTablet(Vector3.zero, now, isStocks: true,
            _config.MaxStocks, dimmed: false, _stocksTablet.LeverAngle, _stocksTablet.HitFlash);

        TickTablet(_jarTablet, dt);
        _jarTablet?.Flare.DrawRuleTablet(Vector3.zero, now, isStocks: false,
            _config.JarFrequencyTier + 1, dimmed: pureKnight, _jarTablet.LeverAngle, _jarTablet.HitFlash);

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
        _exitTablet?.Flare?.Dispose();
        _benchFlare?.Dispose();
        _stocksTablet?.Flare?.Dispose();
        _jarTablet?.Flare?.Dispose();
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

    // Nail-only hit responder so area-of-effect spells never accidentally toggle adjacent tablets.
    private sealed class LeverHitResponder : MonoBehaviour, IHitResponder {
        internal Action OnStrike;
        private float _nextHitAt;

        public void Hit(HitInstance hit) {
            if (Time.unscaledTime < _nextHitAt) return;
            if (hit.AttackType is not (AttackTypes.Nail or AttackTypes.NailBeam)) return;
            if (hit.DamageDealt <= 0) return;
            _nextHitAt = Time.unscaledTime + 0.18f;
            OnStrike?.Invoke();
        }
    }
}
