using System.Collections.Generic;
using UnityEngine;

namespace EasyHKMP.HybridCoop.TrialOfRivals;

// Captures a lossless snapshot of PlayerData before entering Trial of Rivals, applies
// standardized PvP stats (9 masks, Pure Nail 21, all abilities/spells/charms, 11 notches)
// using SetBoolInternal (never firing ModHooks.SetPlayerBoolHook), and restores 100% of
// the player's real save state on exit—restoring health/soul AFTER CharmUpdate() because
// CharmUpdate() internally invokes MaxHealth().
internal sealed class TrialLoadoutSnapshot {
    private PlayerData _blueTarget;
    private int _blueSlot;
    private int _blueHealth;
    private int _blueHudExtra; // Masks the HUD shows beyond the count handed to a save.
    private float _blueAt;
    private bool _captured;
    private bool _restoring;
    private float _retryAfter;
    private int _capturedProfileId;
    private PlayerData _capturedData;
    private int _maxHealth;
    private int _maxHealthBase;
    private int _health;
    private int _healthBlue;
    private int _joniHealthBlue;
    private int _mpCharge;
    private int _mpReserve;
    private int _mpReserveMax;
    private int _maxMp;
    private int _nailDamage;
    private int _nailSmithUpgrades;
    private int _charmSlots;
    private int _charmSlotsFilled;
    private int _royalCharmState;
    private int _charmCost36;
    private int _grimmChildLevel;
    private int _fireballLevel;
    private int _quakeLevel;
    private int _screamLevel;
    private bool _hasCharm, _hasSpell;
    private bool _brokenCharm23, _brokenCharm24, _brokenCharm25;
    private bool _hasDash, _canDash, _hasShadowDash, _canShadowDash;
    private bool _hasWalljump, _canWallJump, _hasDoubleJump, _hasSuperDash, _canSuperDash;
    private bool _hasNailArt, _hasCyclone, _hasDashSlash, _hasUpwardSlash;
    private bool _hasDreamNail, _overcharmed;
    private readonly bool[] _gotCharms = new bool[41];
    private readonly bool[] _equippedFlags = new bool[41];
    private List<int> _equippedCharms;

    internal bool IsActive => _captured;
    internal bool SaveLocked => _captured || _blueTarget != null;
    internal bool NeedsDeferredRestore { get; private set; }

    internal void ApplyStandardizedLoadout() {
        var data = PlayerData.instance;
        var hero = HeroController.SilentInstance;
        var gm = GameManager.UnsafeInstance;
        if (data == null || !hero || !gm || gm.profileID <= 0 || SaveLocked)
            throw new System.InvalidOperationException("Trial requires a loaded profile and an idle snapshot.");
        int slot = gm.profileID;
        _maxHealth = data.maxHealth;
        _maxHealthBase = data.maxHealthBase;
        _health = data.health;
        _healthBlue = data.healthBlue;
        _joniHealthBlue = data.joniHealthBlue;
        _mpCharge = data.MPCharge;
        _mpReserve = data.MPReserve;
        _mpReserveMax = data.MPReserveMax;
        _maxMp = data.maxMP;
        _nailDamage = data.nailDamage;
        _nailSmithUpgrades = data.nailSmithUpgrades;
        _charmSlots = data.charmSlots;
        _charmSlotsFilled = data.charmSlotsFilled;
        _royalCharmState = data.royalCharmState;
        _charmCost36 = data.charmCost_36;
        _grimmChildLevel = data.grimmChildLevel;
        _fireballLevel = data.fireballLevel;
        _quakeLevel = data.quakeLevel;
        _screamLevel = data.screamLevel;

        _hasCharm = data.hasCharm;
        _hasSpell = data.hasSpell;
        _brokenCharm23 = data.brokenCharm_23;
        _brokenCharm24 = data.brokenCharm_24;
        _brokenCharm25 = data.brokenCharm_25;

        _hasDash = data.hasDash; _canDash = data.canDash;
        _hasShadowDash = data.hasShadowDash; _canShadowDash = data.canShadowDash;
        _hasWalljump = data.hasWalljump; _canWallJump = data.canWallJump;
        _hasDoubleJump = data.hasDoubleJump;
        _hasSuperDash = data.hasSuperDash; _canSuperDash = data.canSuperDash;
        _hasNailArt = data.hasNailArt;
        _hasCyclone = data.hasCyclone;
        _hasDashSlash = data.hasDashSlash;
        _hasUpwardSlash = data.hasUpwardSlash;
        _hasDreamNail = data.hasDreamNail;
        _overcharmed = data.overcharmed;

        for (int i = 1; i <= 40; i++) {
            _gotCharms[i] = data.GetBoolInternal($"gotCharm_{i}");
            _equippedFlags[i] = data.GetBoolInternal($"equippedCharm_{i}");
        }
        _equippedCharms = data.equippedCharms != null ? new List<int>(data.equippedCharms) : new List<int>();

        // Until the last read succeeds, no valid rollback image exists.
        Core.HybridCoopManager.Instance?.SaveManager?.BumpTrialSaveEpoch();
        _capturedData = data;
        _capturedProfileId = slot;
        _captured = true;
        NeedsDeferredRestore = false;
        try {
            // Apply standardized Trial of Rivals loadout without triggering ModHooks.SetPlayerBoolHook.
            data.maxHealthBase = 9;
            data.maxHealth = 9;
            data.nailDamage = 21;
            data.nailSmithUpgrades = 4;
            data.charmSlots = 11;
            data.maxMP = 99;
            data.MPReserveMax = 99;
            data.fireballLevel = 2;
            data.quakeLevel = 2;
            data.screamLevel = 2;

            data.hasCharm = true;
            data.hasSpell = true;
            data.royalCharmState = Mathf.Max(data.royalCharmState, 4); // Void Heart so slot 36 is complete in early saves.
            data.charmCost_36 = 0; // TE-08: Match Void Heart state (cost 0) so Kingsoul cost 5 never eats 5 notches.
            data.grimmChildLevel = Mathf.Max(data.grimmChildLevel, 4); // Mature Grimmchild so slot 40 is usable in early saves.
            data.brokenCharm_23 = false;
            data.brokenCharm_24 = false;
            data.brokenCharm_25 = false;

            data.hasDash = data.canDash = true;
            data.hasShadowDash = data.canShadowDash = true;
            data.hasWalljump = data.canWallJump = true;
            data.hasDoubleJump = true;
            data.hasSuperDash = data.canSuperDash = true;
            data.hasNailArt = data.hasCyclone = data.hasDashSlash = data.hasUpwardSlash = true;
            data.hasDreamNail = true;

            for (int i = 1; i <= 40; i++) {
                data.SetBoolInternal($"gotCharm_{i}", true);
            }

            // TE-09: Clear initial overcharm on arena entry by trimming tail charms down to <= 11 notches
            // (players may still intentionally overcharm at the Prep Bench per GDD).
            data.CalculateNotchesUsed();
            while (data.charmSlotsFilled > data.charmSlots && data.equippedCharms != null && data.equippedCharms.Count > 0) {
                int removeIdx = data.equippedCharms.Count - 1;
                int cid = data.equippedCharms[removeIdx];
                if (cid == 36 && data.equippedCharms.Count > 1) {
                    removeIdx = data.equippedCharms.Count - 2;
                    cid = data.equippedCharms[removeIdx];
                }
                data.equippedCharms.RemoveAt(removeIdx);
                data.SetBoolInternal($"equippedCharm_{cid}", false);
                data.CalculateNotchesUsed();
            }
            data.overcharmed = data.charmSlotsFilled > data.charmSlots;

            hero.CharmUpdate();
            RefreshMaskSlots();
            PlayMakerFSM.BroadcastEvent("CHARM EQUIP CHECK");
            EventRegister.SendEvent("UPDATE BLUE HEALTH");
            PlayMakerFSM.BroadcastEvent("UPDATE NAIL DAMAGE");
        } catch (System.Exception ex) {
            Restore();
            Modding.Logger.LogError($"[TrialOfRivals] Failed applying standardized loadout; rolled back or queued retry: {ex}");
            throw;
        }
    }

    private static void RefreshMaskSlots() {
        var hud = GameCameras.instance?.hudCanvas;
        if (!hud) return;
        foreach (var fsm in hud.GetComponentsInChildren<PlayMakerFSM>(true)) {
            // MAX HP UP alone leaves empty trial slots on a smaller original save.
            if (fsm && fsm.isActiveAndEnabled && fsm.FsmName == "health_display" &&
                System.Array.Exists(fsm.FsmStates, state => state.Name == "Check Max HP"))
                fsm.SetState("Check Max HP");
        }
    }

    private void ForgetCapture() {
        _captured = false;
        _retryAfter = 0f;
        NeedsDeferredRestore = false;
        _capturedProfileId = 0;
        _capturedData = null;
    }

    // The game may reuse the same PlayerData object when loading a different save.
    internal void OnProfileLoaded(int _) {
        _blueTarget = null;
        ForgetCapture();
    }

    internal void Restore() {
        if (!_captured || _restoring || Time.unscaledTime < _retryAfter) return;
        _restoring = true;
        NeedsDeferredRestore = true;
        try {
            RestoreCaptured();
        } catch (System.Exception ex) {
            // Retain the save lock and retry even if the failure was in a setter,
            // not the usual transient loss of PlayerData during a scene change.
            _retryAfter = Time.unscaledTime + 0.5f;
            Modding.Logger.LogWarn($"[TrialOfRivals] Loadout restore deferred: {ex.Message}");
        } finally {
            _restoring = false;
        }
    }

    private void RestoreCaptured() {
        var data = PlayerData.instance;
        var hero = HeroController.SilentInstance;
        int currentProfile = GameManager.UnsafeInstance ? GameManager.UnsafeInstance.profileID : 0;
        var target = TrialProfileIdentity.Check(_capturedData, _capturedProfileId, data, currentProfile);
        if (target == TrialRestoreTarget.Wait) return;
        if (target == TrialRestoreTarget.Replaced) {
            ForgetCapture();
            return;
        }

        // Apply ALL core PlayerData fields BEFORE releasing _captured / NeedsDeferredRestore
        // so an exception mid-restore never silently unlocks saving with standardized Trial stats!
        data.maxHealthBase = _maxHealthBase;
        data.maxHealth = _maxHealth;
        data.joniHealthBlue = _joniHealthBlue;
        data.nailDamage = _nailDamage;
        data.nailSmithUpgrades = _nailSmithUpgrades;
        data.charmSlots = _charmSlots;
        data.royalCharmState = _royalCharmState;
        data.charmCost_36 = _charmCost36;
        data.grimmChildLevel = _grimmChildLevel;
        data.maxMP = _maxMp;
        data.MPReserveMax = _mpReserveMax;
        data.fireballLevel = _fireballLevel;
        data.quakeLevel = _quakeLevel;
        data.screamLevel = _screamLevel;

        data.hasCharm = _hasCharm;
        data.hasSpell = _hasSpell;
        data.brokenCharm_23 = _brokenCharm23;
        data.brokenCharm_24 = _brokenCharm24;
        data.brokenCharm_25 = _brokenCharm25;

        data.hasDash = _hasDash; data.canDash = _canDash;
        data.hasShadowDash = _hasShadowDash; data.canShadowDash = _canShadowDash;
        data.hasWalljump = _hasWalljump; data.canWallJump = _canWallJump;
        data.hasDoubleJump = _hasDoubleJump;
        data.hasSuperDash = _hasSuperDash; data.canSuperDash = _canSuperDash;
        data.hasNailArt = _hasNailArt;
        data.hasCyclone = _hasCyclone;
        data.hasDashSlash = _hasDashSlash;
        data.hasUpwardSlash = _hasUpwardSlash;
        data.hasDreamNail = _hasDreamNail;
        data.overcharmed = _overcharmed;

        for (int i = 1; i <= 40; i++) {
            data.SetBoolInternal($"gotCharm_{i}", _gotCharms[i]);
            data.SetBoolInternal($"equippedCharm_{i}", _equippedFlags[i]);
        }
        data.equippedCharms ??= new List<int>();
        data.equippedCharms.Clear();
        data.equippedCharms.AddRange(_equippedCharms);
        data.CalculateNotchesUsed();
        data.charmSlotsFilled = _charmSlotsFilled;

        int targetHp = Mathf.Clamp(_health, 1, Mathf.Max(1, _maxHealth));
        int targetBlue = Mathf.Max(0, _healthBlue);
        int targetMp = Mathf.Clamp(_mpCharge, 0, Mathf.Max(0, _maxMp));
        int targetRes = Mathf.Clamp(_mpReserve, 0, Mathf.Max(0, _mpReserveMax));

        data.health = targetHp;
        data.healthBlue = targetBlue;
        data.MPCharge = targetMp;
        data.MPReserve = targetRes;

        // CharmUpdate and HUD events can mutate the same fields as a real heal.
        // Keep saving blocked while they run, including during nested callbacks.
        bool pendingBlue = false;
        try {
            if (hero) {
                hero.CharmUpdate();
                RefreshMaskSlots();
                PlayMakerFSM.BroadcastEvent("CHARM EQUIP CHECK");
                PlayMakerFSM.BroadcastEvent("UPDATE NAIL DAMAGE");
                pendingBlue = SyncHudVitals(hero, data, targetHp, targetBlue, targetMp, targetRes);
            }
        } catch (System.Exception ex) {
            Modding.Logger.LogWarn($"[TrialOfRivals] HUD refresh failed after core restore: {ex.Message}");
        } finally {
            if (_captured && ReferenceEquals(_capturedData, data)) {
                data.health = targetHp;
                if (pendingBlue) {
                    _blueTarget = data;
                    _blueSlot = _capturedProfileId;
                    _blueHealth = targetBlue;
                    _blueHudExtra = 0;
                    _blueAt = Time.unscaledTime + 0.15f;
                } else {
                    data.healthBlue = targetBlue;
                }
                data.MPCharge = targetMp;
                data.MPReserve = targetRes;
                ForgetCapture();
            }
        }
    }

    private static bool SyncHudVitals(HeroController hero, PlayerData data, int targetHp, int targetBlue, int targetMp, int targetRes) {
        if (!hero || data == null) return false;
        bool pendingBlue = false;

        if (data.equippedCharm_27) {
            // Joni's Blessing: PlayerData.UpdateBlueHealth() (just run by CharmUpdate()) left data.healthBlue
            // at the clean non-Joni baseline (0/2/4/6). Keep that baseline when firing UPDATE BLUE HEALTH so
            // PlayMaker clears old Trial masks and spawns ONLY one vanilla Joni set (never 2x doubling!).
            int excess = data.health - targetHp;
            if (excess > 0) {
                int savedBaselineBlue = data.healthBlue;
                data.healthBlue = 0;
                for (int i = 0; i < excess; i++) hero.TakeHealth(1);
                data.healthBlue = savedBaselineBlue;
            }
            data.health = targetHp;
            EventRegister.SendEvent("UPDATE BLUE HEALTH");
            pendingBlue = true;
        } else {
            // Non-Joni: TakeHealth consumes blue masks first; clear them so TakeHealth(1) trims exact white masks,
            // then rebuild exact saved Lifeblood masks via UPDATE BLUE HEALTH.
            data.healthBlue = 0;
            int excess = data.health - targetHp;
            for (int i = 0; i < excess; i++) {
                hero.TakeHealth(1);
            }
            data.health = targetHp;
            data.healthBlue = targetBlue;
            EventRegister.SendEvent("UPDATE BLUE HEALTH");
        }

        hero.SetMPCharge(targetMp);
        data.MPReserve = targetRes;
        try {
            GameCameras.instance?.soulOrbFSM?.SendEvent("MP LOSE");
            GameCameras.instance?.soulVesselFSM?.SendEvent("MP RESERVE DOWN");
        } catch {
            // Optional HUD FSM refresh.
        }
        return pendingBlue;
    }

    // The room can close during a duel, and the game then saves in the same frame as the restore. By that time
    // only the blue masks are still being redrawn. Their real count is known, so that save must not be refused.
    internal bool BlocksSaving() {
        if (_captured) return true;
        if (_blueTarget == null) return false;
        var data = PlayerData.instance;
        var gm = GameManager.UnsafeInstance;
        var target = TrialProfileIdentity.Check(_blueTarget, _blueSlot, data, gm ? gm.profileID : 0);
        if (target == TrialRestoreTarget.Same) {
            _blueHudExtra += data.healthBlue - _blueHealth;
            data.healthBlue = _blueHealth;
        }
        return target == TrialRestoreTarget.Wait;
    }

    // Keep saves and re-entry gated across PlayMaker's deferred Joni refresh.
    // A scene-loading timeout can restore data without touching an unstable HUD.
    internal void ReconcileBlue(float now, bool shuttingDown = false) {
        if (_blueTarget == null || (!shuttingDown && now < _blueAt)) return;
        var gm = GameManager.UnsafeInstance;
        var data = PlayerData.instance;
        var hero = HeroController.SilentInstance;
        var target = TrialProfileIdentity.Check(_blueTarget, _blueSlot, data, gm ? gm.profileID : 0);
        if (target == TrialRestoreTarget.Replaced || (gm && gm.gameState == GlobalEnums.GameState.MAIN_MENU)) {
            _blueTarget = null;
            return;
        }
        if (target == TrialRestoreTarget.Wait) return;
        bool settled = !shuttingDown && hero && !gm.IsInSceneTransition && !hero.cState.transitioning &&
            gm.gameState == GlobalEnums.GameState.PLAYING;
        if (!settled && !shuttingDown && now < _blueAt + 10f) return;
        if (!data.equippedCharm_27) {
            _blueTarget = null;
            return;
        }
        try {
            if (!settled) return;
            data.healthBlue = Mathf.Max(0, data.healthBlue + _blueHudExtra);
            int diff = _blueHealth - data.healthBlue;
            if (diff < 0) {
                for (int i = 0; i < -diff; i++) hero.TakeHealth(1);
                try { Modding.ReflectionHelper.SetField(hero, "joniBeam", false); } catch { }
            } else if (diff > 0) {
                for (int i = 0; i < diff; i++) EventRegister.SendEvent("ADD BLUE HEALTH");
            }
        } catch (System.Exception ex) {
            Modding.Logger.LogWarn($"[TrialOfRivals] Blue mask HUD refresh failed: {ex.Message}");
        } finally {
            if (ReferenceEquals(data, _blueTarget)) data.healthBlue = _blueHealth;
            _blueTarget = null;
        }
    }
}
