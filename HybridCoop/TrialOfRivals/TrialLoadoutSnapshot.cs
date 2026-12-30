using System.Collections.Generic;
using UnityEngine;

namespace EasyHKMP.HybridCoop.TrialOfRivals;

// Captures a lossless snapshot of PlayerData before entering Trial of Rivals, applies
// standardized PvP stats (9 masks, Pure Nail 21, all abilities/spells/charms, 11 notches)
// using SetBoolInternal (never firing ModHooks.SetPlayerBoolHook), and restores 100% of
// the player's real save state on exit—zero save pollution.
internal sealed class TrialLoadoutSnapshot {
    private bool _captured;
    private int _maxHealth;
    private int _maxHealthBase;
    private int _health;
    private int _healthBlue;
    private int _joniHealthBlue;
    private int _nailDamage;
    private int _nailSmithUpgrades;
    private int _charmSlots;
    private int _mpReserveMax;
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
    private List<int> _equippedCharms;

    internal bool IsActive => _captured;

    internal void ApplyStandardizedLoadout() {
        var data = PlayerData.instance;
        var hero = HeroController.SilentInstance;
        if (data == null || !hero || _captured) return;

        _captured = true;
        _maxHealth = data.maxHealth;
        _maxHealthBase = data.maxHealthBase;
        _health = data.health;
        _healthBlue = data.healthBlue;
        _joniHealthBlue = data.joniHealthBlue;
        _nailDamage = data.nailDamage;
        _nailSmithUpgrades = data.nailSmithUpgrades;
        _charmSlots = data.charmSlots;
        _mpReserveMax = data.MPReserveMax;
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
        }
        _equippedCharms = data.equippedCharms != null ? new List<int>(data.equippedCharms) : new List<int>();

        // Apply standardized Trial of Rivals loadout without triggering ModHooks.SetPlayerBoolHook.
        data.maxHealthBase = 9;
        data.maxHealth = 9;
        data.nailDamage = 21;
        data.nailSmithUpgrades = 4;
        data.charmSlots = 11;
        data.MPReserveMax = 99;
        data.fireballLevel = 2;
        data.quakeLevel = 2;
        data.screamLevel = 2;

        data.hasCharm = true;
        data.hasSpell = true;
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

        hero.MaxHealth();
        hero.CharmUpdate();
        PlayMakerFSM.BroadcastEvent("UPDATE NAIL DAMAGE");
    }

    internal void Restore() {
        if (!_captured) return;
        _captured = false;
        var data = PlayerData.instance;
        var hero = HeroController.SilentInstance;
        if (data == null) return;

        data.maxHealthBase = _maxHealthBase;
        data.maxHealth = _maxHealth;
        data.health = Mathf.Clamp(_health, 1, Mathf.Max(1, _maxHealth));
        data.healthBlue = _healthBlue;
        data.joniHealthBlue = _joniHealthBlue;
        data.nailDamage = _nailDamage;
        data.nailSmithUpgrades = _nailSmithUpgrades;
        data.charmSlots = _charmSlots;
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
            data.SetBoolInternal($"equippedCharm_{i}", false);
        }
        data.equippedCharms?.Clear();
        if (_equippedCharms != null) {
            foreach (int id in _equippedCharms) {
                data.equippedCharms?.Add(id);
                data.SetBoolInternal($"equippedCharm_{id}", true);
            }
        }

        if (hero) {
            hero.CharmUpdate();
            PlayMakerFSM.BroadcastEvent("UPDATE NAIL DAMAGE");
        }
    }
}
