using UnityCompat = Hkmp.Util.UnityCompat;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using EasyHKMP.HybridCoop.Core;
using EasyHKMP.HybridCoop.Exploration;
using GlobalEnums;
using SharedItemTable = Hkmp.Game.SharedItemTable;
using Hkmp.Util;
using Modding;
using MonoMod.RuntimeDetour;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.SceneManagement;
using Logger = Modding.Logger;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace EasyHKMP.HybridCoop.Infra
{
    /// <summary>Personal inventory, respawn and resume state for one player within a co-op slot.</summary>
    public sealed class PlayerIndividualSaveData
    {
        /// <summary>Player lookup key, falling back to the local profile key when no Steam ID is available.</summary>
        public string SteamId;
        /// <summary>Benches personally visited by this player that can serve as warp destinations.</summary>
        public List<BenchVisit> Benches = new();
        /// <summary>Geo carried by this player when the profile was captured.</summary>
        public int Geo;
        /// <summary>Scene used for normal respawns after death.</summary>
        public string RespawnScene;
        /// <summary>Name of the respawn marker in the saved respawn scene.</summary>
        public string RespawnMarker;
        /// <summary>Game respawn mode, or null to keep the value loaded from the game save.</summary>
        public int? RespawnType;
        /// <summary>Facing direction on respawn, with null preserving the game save setting.</summary>
        public bool? RespawnFacingRight;
        /// <summary>Charm IDs equipped by this player at capture time.</summary>
        public List<int> EquippedCharms = new List<int>();
        /// <summary>Scene to consider for resuming play at the last saved position.</summary>
        public string LastScene;
        /// <summary>Horizontal world coordinate of the candidate resume point.</summary>
        public float LastX;
        /// <summary>Vertical world coordinate of the candidate resume point.</summary>
        public float LastY;
        /// <summary>Base mask capacity before temporary health modifiers.</summary>
        public int? MaxHealthBase;
        /// <summary>Mask shard count saved separately from completed masks.</summary>
        public int? HeartPieces;
        /// <summary>Vessel fragment count saved separately from reserve Soul capacity.</summary>
        public int? VesselFragments;
        /// <summary>Maximum reserve capacity in Soul units.</summary>
        public int? MPReserveMax;
        /// <summary>Number of charm notches available for equipping charms.</summary>
        public int? CharmSlots;
        /// <summary>Unspent Simple Keys held by this player.</summary>
        public int? SimpleKeys;
    }

    /// <summary>Co-op metadata for one game slot, combining shared progress with per-player records.</summary>
    public sealed class HybridCoopSaveFile
    {
        /// <summary>Game save slot associated with this co-op metadata.</summary>
        public int SlotId;
        /// <summary>Acquired boolean progress flags to replay when loading the slot.</summary>
        public List<string> SharedBoolFlags = new List<string>();
        /// <summary>Collected scene and object IDs used to prevent duplicate pickup rewards.</summary>
        public List<string> CollectedUniquePickups = new List<string>();
        /// <summary>Reward index for each identified pickup, disambiguating objects with multiple possible rewards.</summary>
        public Dictionary<string, int> CollectedPickupRewards = new Dictionary<string, int>();
        /// <summary>Recorded levels of shared progression upgrades.</summary>
        public Dictionary<string, int> SharedIntFlags = new Dictionary<string, int>();
        /// <summary>Persistent scene activations to restore for both players.</summary>
        public List<string> SharedSceneFlags = new List<string>();
        /// <summary>Recorded outcomes of co-op NPC votes.</summary>
        public List<string> NpcDecisions = new List<string>();
        /// <summary>Personal profiles selected by player ID when restoring this slot.</summary>
        public List<PlayerIndividualSaveData> Players = new List<PlayerIndividualSaveData>();
        /// <summary>Snapshot of the host configuration saved with this slot.</summary>
        public HostConfigSettings HostConfig;
    }

    /// <summary>Routes co-op profile files and restores shared progress and personal state across sessions.</summary>
    public class CoopSaveManager
    {
        private const string ProfileFolderName = "HybridCoop";

        // The save hook remains active after a disconnect because returning to the title can save again.
        private readonly IHybridTransport _transport;
        private readonly ItemFlagSyncManager _itemSync;
        private readonly EasyHKMPTransportAdapter _adapter;
        private bool _protectVanillaSave;
        private int _protectedSlot;
        private int _freshProfileSlot;
        private HybridCoopSaveFile _snapshot;
        private PlayerIndividualSaveData _resumePosition;
        private PlayerIndividualSaveData _initialSpawn;
        private bool _sendProgressWhenReady;
        private bool _selectingDedicatedProfile;
        private bool _playingDedicatedProfile;
        private uint _trialSaveEpoch;
        private Hook _modSettingsPathHook;
        private readonly CoopSlotOperation _operation = new();
        private bool _deferredBench;

        internal void BumpTrialSaveEpoch() => _trialSaveEpoch++;

        internal readonly Dictionary<string, BenchVisit> Benches = new(StringComparer.Ordinal);

        internal bool HasLoadedSlot => _protectedSlot > 0;
        internal bool MetadataLoadFailed { get; private set; }
        internal bool UsesDedicatedProfiles => _selectingDedicatedProfile || _playingDedicatedProfile;
        internal static string ProfilesDirectory => Path.Combine(Application.persistentDataPath, ProfileFolderName);

        /// <summary>Binds player identity and item synchronization for subsequent profile operations.</summary>
        public CoopSaveManager(IHybridTransport transport, ItemFlagSyncManager itemSync)
        {
            _transport = transport;
            _itemSync = itemSync;
            _adapter = transport as EasyHKMPTransportAdapter;
        }

        /// <summary>Installs profile path, save, load, respawn and session event hooks.</summary>
        public void RegisterHooks()
        {
            var modSettingsPath = typeof(GameManager).GetMethod("ModdedSavePath", BindingFlags.Static | BindingFlags.NonPublic)
                ?? throw new MissingMethodException(typeof(GameManager).FullName, "ModdedSavePath");
            _modSettingsPathHook = new Hook(modSettingsPath, GetModSettingsPath);
            ModHooks.GetSaveFileNameHook += GetProfileFileName;
            On.GameManager.ClearSaveFile += OnClearSave;
            On.GameManager.SaveGame_int_Action1 += OnSaveGame;
            On.GameManager.ReadyForRespawn += OnReadyForRespawn;
            On.HeroController.LocateSpawnPoint += OnLocateSpawnPoint;
            On.HeroController.Respawn += OnHeroRespawn;
            ModHooks.SavegameLoadHook += OnLoadGame;
            ModHooks.HeroUpdateHook += OnHeroUpdate;
            ModHooks.GetPlayerStringHook += GetSpawnScene;
            ModHooks.GetPlayerIntHook += GetSpawnType;
            UnitySceneManager.activeSceneChanged += OnSceneChanged;
            if (_adapter != null)
            {
                _adapter.ClientManager.ConnectEvent += OnRoomConnect;
                _adapter.OnPartnerConnected += OnPartnerConnected;
            }
        }

        internal void BeginProfileSelection()
        {
            Directory.CreateDirectory(ProfilesDirectory);
            _selectingDedicatedProfile = true;
        }

        internal void FinishProfileSelection(bool selected)
        {
            if (!_selectingDedicatedProfile) return;
            _playingDedicatedProfile = selected;
            _selectingDedicatedProfile = false;
        }

        internal bool TryPrepareNewProfile(int slotId)
        {
            if (!_selectingDedicatedProfile || slotId <= 0 || _operation.Busy) return false;
            string path = GetCoopSavePath(slotId, true);
            if (!CoopSlotMetadataStore.TryPrepareFreshProfile(path + ".pending") ||
                !CoopSlotMetadataStore.TryPrepareFreshProfile(path))
            {
                Logger.LogWarn($"[HybridCoop] Could not quarantine stale slot {slotId} metadata. New game cancelled.");
                return false;
            }

            _trialSaveEpoch++;
            Benches.Clear();
            _protectedSlot = slotId;
            _freshProfileSlot = slotId;
            MetadataLoadFailed = false;
            _snapshot = new HybridCoopSaveFile { SlotId = slotId };
            _resumePosition = null;
            _initialSpawn = null;
            // Reset per-slot host rules to defaults while preserving personal key bindings (N12).
            HybridCoopManager.Instance?.Config?.ResetRulesToDefaults();
            // Preserve already-received host progress & NPC decisions queued during slot selection and re-request a snapshot.
            _itemSync.ResetProgress(keepPending: true);
            _sendProgressWhenReady = true;
            HybridCoopManager.Instance?.NpcVote?.RestoreDecisions(null, keepPending: true);
            return true;
        }

        private string GetProfileFileName(int slotId) => UsesDedicatedProfiles
            ? Path.Combine(ProfileFolderName, $"user{slotId}.dat") : null;

        private string GetModSettingsPath(Func<int, string> orig, int slotId) => UsesDedicatedProfiles
            ? Path.Combine(ProfilesDirectory, $"user{slotId}.modded.json") : orig(slotId);

        private void OnClearSave(On.GameManager.orig_ClearSaveFile orig, GameManager game, int slotId, Action<bool> callback)
        {
            if (!UsesDedicatedProfiles)
            {
                orig(game, slotId, callback);
                return;
            }

            if (!_operation.TryBegin(out var token))
            {
                callback?.Invoke(false);
                return;
            }
            string path = GetCoopSavePath(slotId, true);
            string pending = path + ".pending";
            if (!CoopSlotMetadataStore.TryQuarantineBeforeClear(pending, out string draft) ||
                !CoopSlotMetadataStore.TryQuarantineBeforeClear(path, out string quarantined))
            {
                _operation.Finish(token);
                CoopSlotMetadataStore.CompleteClear(pending, draft, false);
                Logger.LogError($"[HybridCoop] Could not quarantine slot {slotId} metadata. Clear cancelled.");
                callback?.Invoke(false);
                return;
            }

            void FinishClear(bool cleared)
            {
                if (!_operation.Finish(token)) return;
                CoopSlotMetadataStore.CompleteClear(pending, draft, cleared);
                bool ok = CoopSlotMetadataStore.CompleteClear(path, quarantined, cleared);
                if (ok && _protectedSlot == slotId)
                {
                    _trialSaveEpoch++;
                    _protectedSlot = 0;
                    _snapshot = null;
                    _resumePosition = _initialSpawn = null;
                    Benches.Clear();
                    if (_freshProfileSlot == slotId) _freshProfileSlot = 0;
                }
                callback?.Invoke(ok);
            }

            try { orig(game, slotId, FinishClear); }
            catch
            {
                FinishClear(false);
                throw;
            }
        }

        private void OnRoomConnect()
        {
            if (EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession)
                return;
            if (!_adapter.ClientManager.IsHybridRoom)
                return;

            _protectVanillaSave = true;
            var manager = GameManager.instance;
            if (manager && manager.IsGameplayScene())
                LoadSnapshot(manager.profileID);
        }

        private void OnPartnerConnected(ushort partnerId)
        {
            if (EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession)
                return;
            if (_adapter.ClientManager.IsHybridRoom)
            {
                OnRoomConnect();
                _sendProgressWhenReady = true;
            }
        }

        private void OnHeroUpdate()
        {
            if (EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession)
                return;
            if (!_sendProgressWhenReady && _resumePosition == null)
                return;
            var game = GameManager.instance;
            var hero = HeroController.instance;
            if (!HasLoadedSlot || !game || !hero || game.gameState != GameState.PLAYING ||
                game.IsInSceneTransition || hero.cState.dead || hero.cState.transitioning)
                return;

            if (_sendProgressWhenReady && _transport.IsConnected)
            {
                _sendProgressWhenReady = false;
                _itemSync.FlushPendingProgress();
                _itemSync.ResendProgress();
                _itemSync.RequestPartnerSnapshot();
                HybridCoopManager.Instance?.NpcVote?.FlushPendingDecisions();
                HybridCoopManager.Instance?.NpcVote?.BroadcastDecisions();
            }

            var saved = _resumePosition;
            _resumePosition = null;
            if (!CanResumeAt(saved) || saved.LastScene != UnitySceneManager.GetActiveScene().name ||
                BossArenaDetector.IsReviveRuleScene())
                return;

            var position = new Vector2(saved.LastX, saved.LastY);
            var ground = Physics2D.Raycast(position, Vector2.down, 2f, 1 << 8);
            if (ground.collider && ground.collider.GetComponentInParent<DamageHero>() == null)
            {
                hero.transform.position = new Vector3(position.x, position.y, hero.transform.position.z);
                if (hero.TryGetComponent<Rigidbody2D>(out var body)) body.position = position;
            }
        }

        private static bool CanResumeAt(PlayerIndividualSaveData saved) => saved != null &&
            !string.IsNullOrEmpty(saved.LastScene) && Application.CanStreamedLevelBeLoaded(saved.LastScene) &&
            !SceneUtil.IsNonGameplayScene(saved.LastScene) && !BossArenaDetector.IsDreamEncounter(saved.LastScene) &&
            !saved.LastScene.StartsWith("White_Palace", StringComparison.Ordinal) &&
            !saved.LastScene.StartsWith("Room_Colosseum", StringComparison.Ordinal) &&
            !float.IsNaN(saved.LastX) && !float.IsInfinity(saved.LastX) &&
            !float.IsNaN(saved.LastY) && !float.IsInfinity(saved.LastY);

        private void OnReadyForRespawn(On.GameManager.orig_ReadyForRespawn orig, GameManager game, bool isFirstLevelForPlayer)
        {
            if ((UsesDedicatedProfiles || _protectVanillaSave) && isFirstLevelForPlayer && CanResumeAt(_resumePosition))
            {
                _initialSpawn = _resumePosition;
                _resumePosition = null;
            }
            orig(game, isFirstLevelForPlayer);
        }

        private string GetSpawnScene(string name, string value) =>
            _initialSpawn != null && name == nameof(PlayerData.respawnScene) ? _initialSpawn.LastScene : value;

        private int GetSpawnType(string name, int value) =>
            _initialSpawn != null && name == nameof(PlayerData.respawnType) ? 0 : value;

        private Transform OnLocateSpawnPoint(On.HeroController.orig_LocateSpawnPoint orig, HeroController hero)
        {
            if (_initialSpawn == null || _initialSpawn.LastScene != UnitySceneManager.GetActiveScene().name)
                return orig(hero);

            var position = new Vector2(_initialSpawn.LastX, _initialSpawn.LastY);
            var ground = Physics2D.Raycast(position, Vector2.down, 3f, 1 << 8);
            if (!ground.collider || ground.collider.GetComponentInParent<DamageHero>() != null)
            {
                float nearestDistance = float.PositiveInfinity;
                Transform nearest = null;
                foreach (var marker in UnityCompat.FindAll<HazardRespawnMarker>())
                {
                    float distance = ((Vector2)marker.transform.position - position).sqrMagnitude;
                    if (distance >= nearestDistance) continue;
                    nearestDistance = distance;
                    nearest = marker.transform;
                }
                if (nearest == null) return orig(hero);
                position = nearest.position;
            }

            var spawn = new GameObject("HybridCoop Save Spawn");
            spawn.transform.position = position;
            PlayerData.instance.SetHazardRespawn(position, true);
            return spawn.transform;
        }

        private IEnumerator OnHeroRespawn(On.HeroController.orig_Respawn orig, HeroController hero)
        {
            var routine = orig(hero);
            while (routine.MoveNext()) yield return routine.Current;
            _initialSpawn = null;
        }

        private void OnLoadGame(int slotId)
        {
            if (EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession)
                return;
            if (UsesDedicatedProfiles || _protectVanillaSave || _adapter?.ClientManager.IsHybridRoom == true)
            {
                _protectVanillaSave = true;
                // A real reload can reuse the same slot number with a different PlayerData.
                if (_freshProfileSlot != slotId) _protectedSlot = 0;
                LoadSnapshot(slotId);
                if (UsesDedicatedProfiles && !MetadataLoadFailed)
                    Logger.Log($"[HybridCoop] Loaded dedicated co-op slot {slotId}.");
            }
        }

        private void OnSceneChanged(Scene previous, Scene next)
        {
            if (next.name == "Menu_Title")
            {
                ClearPendingProfile();
                return;
            }

            if (EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession)
                return;

            var game = GameManager.instance;
            if ((UsesDedicatedProfiles || _protectVanillaSave || _adapter?.ClientManager.IsHybridRoom == true) &&
                _protectedSlot == 0 && game && game.IsGameplayScene())
            {
                _protectVanillaSave = true;
                LoadSnapshot(game.profileID);
            }
        }

        /// <summary>
        /// Ensures ending a solo-signpost Trial-Only session leaves zero residual co-op save interception
        /// on the player's vanilla solo save slot.
        /// </summary>
        internal void ClearTrialOnlySaveProtection()
        {
            if (!UsesDedicatedProfiles)
            {
                _protectVanillaSave = false;
                _protectedSlot = 0;
                _sendProgressWhenReady = false;
                _resumePosition = null;
            }
        }

        internal void ClearPendingProfile()
        {
            _trialSaveEpoch++;
            MetadataLoadFailed = false;
            _selectingDedicatedProfile = false;
            _playingDedicatedProfile = false;
            _protectVanillaSave = false;
            Benches.Clear();
            _protectedSlot = 0;
            _freshProfileSlot = 0;
            _snapshot = null;
            _resumePosition = null;
            _initialSpawn = null;
            _sendProgressWhenReady = false;
            HybridCoopManager.Instance?.Config?.ResetRulesToDefaults();
            _itemSync.ResetProgress();
            HybridCoopManager.Instance?.NpcVote?.RestoreDecisions(null, keepPending: false);
        }

        private static string GetCoopSavePath(int slotId, bool dedicated) =>
            Path.Combine(dedicated ? ProfilesDirectory : Application.persistentDataPath, $"hybrid_coop_slot{slotId}.json");

        private void OnSaveGame(On.GameManager.orig_SaveGame_int_Action1 orig, GameManager game,
            int slotId, Action<bool> callback)
        {
            // Never persist temporary standardized Trial of Rivals loadout onto any save file.
            if (HybridCoopManager.Instance?.TrialOfRivals?.BlocksSaving == true)
            {
                if (callback != null)
                    MonoBehaviourUtil.Instance.StartCoroutine(CompleteSave(callback, false));
                return;
            }

            // Solo-signpost Trial-Only session: leave the solo save strictly untouched by co-op snapshots.
            if (EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession)
            {
                orig(game, slotId, callback);
                return;
            }

            if (UsesDedicatedProfiles)
            {
                if (slotId <= 0 || slotId != _protectedSlot || !_operation.TryBegin(out var token))
                {
                    callback?.Invoke(false);
                    return;
                }
                uint epoch = _trialSaveEpoch;
                var player = PlayerData.instance;
                string owner = _transport.LocalSteamId ?? "local";
                _deferredBench = false;
                CoopSaveJournal journal = null;
                HybridCoopSaveFile Capture()
                {
                    var model = BuildSnapshotModel(slotId, true);
                    if (model != null)
                        journal = CoopSaveJournal.Begin(GetCoopSavePath(slotId, true), DatPath(slotId),
                            JsonConvert.SerializeObject(model, Formatting.Indented));
                    return model;
                }

                if (!CoopSlotMetadataStore.TryCaptureForSave(Capture, ok =>
                    {
                        _operation.Finish(token);
                        callback?.Invoke(ok);
                    }, ReportMetadataFailure, out HybridCoopSaveFile captured)) return;

                void Complete(bool saved)
                {
                    if (!_operation.Finish(token)) return;
                    bool ok = false;
                    try
                    {
                        bool current = UsesDedicatedProfiles && CoopSlotOperation.CanCommit(
                            slotId, _protectedSlot, epoch, _trialSaveEpoch, player, PlayerData.instance) &&
                            HybridCoopManager.Instance?.TrialOfRivals?.BlocksSaving != true;
                        if (saved && current)
                        {
                            var local = captured.Players.Find(p => p.SteamId == owner);
                            CoopBenchMergePolicy.MergeMissingBenches(local.Benches, Benches.Values, b => b.Key);
                            journal.Commit(JsonConvert.SerializeObject(captured, Formatting.Indented));
                            _snapshot = captured;
                            if (_freshProfileSlot == slotId) _freshProfileSlot = 0;
                            ok = true;
                        }
                        else
                        {
                            journal.Cancel(keepDraft: saved);
                            if (current && _deferredBench) SaveBenchListOnly(slotId, true);
                        }
                    }
                    catch (Exception ex)
                    {
                        ReportMetadataFailure(ex);
                    }
                    finally
                    {
                        _deferredBench = false;
                        callback?.Invoke(ok);
                    }
                }

                var summon = HybridCoopManager.Instance?.BossSummon;
                void SaveNative() => orig(game, slotId, Complete);
                try
                {
                    if (summon != null) summon.WithPersonalBenchForSave(SaveNative);
                    else SaveNative();
                }
                catch
                {
                    Complete(false);
                    throw;
                }
                return;
            }

            if (!_protectVanillaSave && _adapter?.ClientManager.IsHybridRoom != true)
            {
                orig(game, slotId, callback);
                return;
            }

            game.SaveLevelState();
            bool written = SaveSnapshot(slotId, false);
            if (callback != null)
                MonoBehaviourUtil.Instance.StartCoroutine(CompleteSave(callback, written));
        }

        internal void RecordBench(BenchVisit visit)
        {
            if (HybridCoopManager.Instance?.TrialOfRivals?.IsLoadoutActive == true ||
                EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession) return;
            if (!HasLoadedSlot || Benches.ContainsKey(visit.Key)) return;
            Benches.Add(visit.Key, visit);
            if (_operation.Busy)
            {
                _deferredBench = true;
                return;
            }
            // The native bench save can complete before PlayerData.atBench becomes true, OR can fail.
            // Persist ONLY the newly visited bench list into the already-committed snapshot so uncommitted
            // unique pickups/flags are NEVER written before native .dat save returns saved == true (N13).
            SaveBenchListOnly(_protectedSlot, UsesDedicatedProfiles);
        }

        private static HybridCoopSaveFile CloneSnapshot(HybridCoopSaveFile src) =>
            src == null ? null : JsonConvert.DeserializeObject<HybridCoopSaveFile>(JsonConvert.SerializeObject(src));

        private void ReportMetadataFailure(Exception error)
        {
            Logger.LogError($"[HybridCoop] Could not prepare co-op save: {error.Message}");
            Hkmp.Ui.UiManager.InternalChatBox?.AddMessage(MetadataLoadFailed
                ? Hkmp.Ui.CoopText.Pick("Co-op profile could not be read. Reopen the profile before saving.",
                    "코옵 프로필을 읽을 수 없습니다. 프로필을 다시 연 뒤 저장하세요.")
                : Hkmp.Ui.CoopText.Pick("Co-op save failed. Check access to your save folder and retry.",
                    "코옵 저장에 실패했습니다. 저장 폴더의 접근 권한을 확인하고 다시 시도하세요."));
        }

        private bool SaveBenchListOnly(int slotId, bool dedicated)
        {
            if (HybridCoopManager.Instance?.TrialOfRivals?.BlocksSaving == true ||
                EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession) return false;
            if (slotId <= 0 || MetadataLoadFailed) return false;
            string path = GetCoopSavePath(slotId, dedicated);
            // N13: Only ever base bench persistence on disk JSON (unless fresh profile) or an immutable clone of
            // the previously committed _snapshot (NEVER an uncommitted BuildSnapshotModel draft).
            if (!CoopSlotMetadataStore.TryCaptureForSave(() =>
                ReadSnapshot(path, slotId, dedicated)
                ?? (_protectedSlot == slotId && _snapshot != null ? CloneSnapshot(_snapshot) : null)
                ?? new HybridCoopSaveFile { SlotId = slotId },
                null, ReportMetadataFailure, out HybridCoopSaveFile existing)) return false;
            string steamId = _transport.LocalSteamId ?? "local";
            existing.Players ??= new List<PlayerIndividualSaveData>();
            var individual = existing.Players.Find(p => p.SteamId == steamId);
            if (individual == null)
            {
                individual = new PlayerIndividualSaveData { SteamId = steamId };
                existing.Players.Add(individual);
            }
            individual.Benches ??= new List<BenchVisit>();
            CoopBenchMergePolicy.ApplyBenchOnly(individual.Benches, Benches.Values);
            return SaveCapturedSnapshot(slotId, dedicated, existing);
        }

        private bool SaveSnapshot(int slotId, bool dedicated)
        {
            if (HybridCoopManager.Instance?.TrialOfRivals?.BlocksSaving == true ||
                EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession) return false;
            if (slotId <= 0 || PlayerData.instance == null) return false;
            if (!CoopSlotMetadataStore.TryCaptureForSave(() => BuildSnapshotModel(slotId, dedicated),
                null, ReportMetadataFailure, out HybridCoopSaveFile save)) return false;
            return SaveCapturedSnapshot(slotId, dedicated, save);
        }

        private bool SaveCapturedSnapshot(int slotId, bool dedicated, HybridCoopSaveFile save)
        {
            if (save == null || slotId <= 0) return false;
            if (HybridCoopManager.Instance?.TrialOfRivals?.BlocksSaving == true ||
                EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession) return false;
            string path = GetCoopSavePath(slotId, dedicated);
            try
            {
                CoopSaveJournal.WriteAtomic(path, JsonConvert.SerializeObject(save, Formatting.Indented));
                _snapshot = CloneSnapshot(save);
                _protectedSlot = slotId;
                return true;
            }
            catch (Exception e)
            {
                Logger.LogError($"[HybridCoop] Could not write co-op slot {slotId}: {e.Message}");
                return false;
            }
        }

        private static IEnumerator CompleteSave(Action<bool> callback, bool written)
        {
            yield return null;
            callback(written);
        }

        private HybridCoopSaveFile BuildSnapshotModel(int slotId, bool dedicated)
        {
            if (slotId <= 0 || PlayerData.instance == null ||
                HybridCoopManager.Instance?.TrialOfRivals?.BlocksSaving == true) return null;
            if (MetadataLoadFailed)
                throw new IOException("The profile was not loaded completely. Reload the profile before saving.");
            string path = GetCoopSavePath(slotId, dedicated);
            // Check disk access even when a cached copy exists. A read lock must block the DAT save too.
            var committed = ReadSnapshot(path, slotId, dedicated);
            // N13: Always construct a detached clone so uncommitted pickups/flags NEVER mutate _snapshot
            // before native .dat SaveGame completes with saved == true.
            var save = committed
                ?? (_protectedSlot == slotId && _snapshot != null ? CloneSnapshot(_snapshot) : null)
                ?? new HybridCoopSaveFile { SlotId = slotId };
            save.SharedBoolFlags = new List<string>(_itemSync.SharedBoolFlags);
            save.CollectedUniquePickups = new List<string>(_itemSync.CollectedUniquePickups);
            save.CollectedPickupRewards = new Dictionary<string, int>();
            foreach (var entry in _itemSync.PickupRewards)
                save.CollectedPickupRewards[entry.Key] = entry.Value;
            save.SharedIntFlags = new Dictionary<string, int>(_itemSync.SharedIntFlags);
            save.SharedSceneFlags = new List<string>(_itemSync.SharedSceneFlags);

            var coop = HybridCoopManager.Instance;
            if (coop?.NpcVote != null)
                save.NpcDecisions = new List<string>(coop.NpcVote.Decisions);
            if (coop?.Config != null)
            {
                var cfgCopy = new HostConfigSettings();
                cfgCopy.CopyFrom(coop.Config);
                save.HostConfig = cfgCopy;
            }

            string steamId = _transport.LocalSteamId ?? "local";
            var player = PlayerData.instance;
            save.Players ??= new List<PlayerIndividualSaveData>();
            var individual = save.Players.Find(p => p.SteamId == steamId);
            if (individual == null)
            {
                individual = new PlayerIndividualSaveData { SteamId = steamId };
                save.Players.Add(individual);
            }

            individual.Benches = new List<BenchVisit>(Benches.Values);
            individual.Geo = player.geo;
            individual.RespawnScene = player.respawnScene;
            individual.RespawnMarker = player.respawnMarkerName;
            individual.RespawnType = player.respawnType;
            individual.RespawnFacingRight = player.respawnFacingRight;
            coop?.BossSummon?.PreserveIndividualBench(individual);
            individual.EquippedCharms = new List<int>(player.equippedCharms);
            individual.MaxHealthBase = player.maxHealthBase;
            individual.HeartPieces = player.heartPieces;
            individual.VesselFragments = player.vesselFragments;
            individual.MPReserveMax = player.MPReserveMax;
            individual.CharmSlots = player.charmSlots;
            individual.SimpleKeys = player.simpleKeys;
            var hero = HeroController.instance;
            if (hero && hero.cState.onGround && !hero.cState.dead && !BossArenaDetector.IsReviveRuleScene())
            {
                individual.LastScene = UnitySceneManager.GetActiveScene().name;
                individual.LastX = hero.transform.position.x;
                individual.LastY = hero.transform.position.y;
            }
            return save;
        }

        private static string DatPath(int slotId) => Path.Combine(ProfilesDirectory, $"user{slotId}.dat");

        private static HybridCoopSaveFile ParseSnapshot(string text, int slotId)
        {
            var model = JsonConvert.DeserializeObject<HybridCoopSaveFile>(text);
            if (model == null) throw new InvalidDataException("Empty co-op metadata.");
            CoopSaveJournal.CheckProfile(slotId, model.SlotId, model.Players, p => p.SteamId);
            return model;
        }

        private static HybridCoopSaveFile ReadSnapshot(string path, int slotId, bool dedicated)
        {
            if (dedicated)
                CoopSaveJournal.Recover(path, DatPath(slotId), json => ParseSnapshot(json, slotId));
            return CoopSlotMetadataStore.ReadOrSetAside(path, text => ParseSnapshot(text, slotId), kept =>
            {
                Logger.LogWarn($"[HybridCoop] Damaged co-op data of slot {slotId} was kept as {Path.GetFileName(kept)}");
                Hkmp.Ui.UiManager.InternalChatBox?.AddMessage(Hkmp.Ui.CoopText.Pick(
                    "The co-op data of this profile was damaged. It was kept as a backup and the game save is used.",
                    "이 프로필의 코옵 기록이 손상되어 백업으로 보관하고, 게임 저장 기준으로 계속합니다."));
            });
        }

        private void LoadSnapshot(int slotId)
        {
            if (EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession ||
                HybridCoopManager.Instance?.TrialOfRivals?.IsLoadoutActive == true)
                return;
            var player = PlayerData.instance;
            if (slotId <= 0 || _protectedSlot == slotId || player == null)
                return;

            _trialSaveEpoch++;
            Benches.Clear();
            _protectedSlot = 0;
            _snapshot = null;
            _resumePosition = null;
            _initialSpawn = null;
            try
            {
                var coop = HybridCoopManager.Instance;
                // Always reset per-slot host rules to defaults first so settings never bleed from a prior slot (N12).
                coop?.Config?.ResetRulesToDefaults();

                if (_operation.Busy)
                    throw new IOException("The previous co-op save or clear is still completing.");
                _itemSync.ResetProgress(keepPending: true);
                HybridCoopManager.Instance?.NpcVote?.RestoreDecisions(null, keepPending: true);
                _snapshot = _freshProfileSlot == slotId
                    ? new HybridCoopSaveFile { SlotId = slotId }
                    : ReadSnapshot(GetCoopSavePath(slotId, UsesDedicatedProfiles), slotId, UsesDedicatedProfiles);
                _protectedSlot = slotId;
                MetadataLoadFailed = false;
                if (UsesDedicatedProfiles && _freshProfileSlot != slotId)
                {
                    CoopProgressPolicy.MergeDedicatedSpells(_itemSync.SharedIntFlags, player.GetIntInternal);
                    CoopProgressPolicy.MergeDedicatedAcquisitions(_itemSync.SharedBoolFlags, _itemSync.SharedIntFlags,
                        SharedItemTable.OneTime, SharedItemTable.GivenAway, player.GetBoolInternal,
                        player.royalCharmState, player.destroyedNightmareLantern, player.grimmChildLevel);
                }
                if (_snapshot == null || _freshProfileSlot == slotId)
                {
                    coop?.NpcVote?.FlushPendingDecisions();
                    return;
                }

                _itemSync.RestoreProgress(_snapshot.SharedBoolFlags, _snapshot.CollectedUniquePickups,
                    _snapshot.SharedIntFlags, _snapshot.SharedSceneFlags, _snapshot.CollectedPickupRewards);
                coop?.NpcVote?.RestoreDecisions(_snapshot.NpcDecisions, keepPending: true);
                coop?.NpcVote?.FlushPendingDecisions();
                if (coop?.Config != null && _snapshot.HostConfig != null)
                    coop.Config.CopyFrom(_snapshot.HostConfig);

                string steamId = _transport.LocalSteamId ?? "local";
                var individual = _snapshot.Players?.Find(p => p.SteamId == steamId);
                if (individual == null)
                    return;

                if (individual.Benches != null)
                    foreach (var bench in individual.Benches)
                        if (bench != null && bench.Valid) Benches[bench.Key] = bench;
                _resumePosition = individual;
                if (UsesDedicatedProfiles) return;
                player.geo = individual.Geo;
                if (!string.IsNullOrEmpty(individual.RespawnScene) &&
                    Application.CanStreamedLevelBeLoaded(individual.RespawnScene))
                {
                    player.respawnScene = individual.RespawnScene;
                    player.respawnMarkerName = individual.RespawnMarker;
                    player.respawnType = individual.RespawnType ?? player.respawnType;
                    player.respawnFacingRight = individual.RespawnFacingRight ?? player.respawnFacingRight;
                }
                if (individual.EquippedCharms != null)
                {
                    player.equippedCharms = new List<int>(individual.EquippedCharms);
                    for (int charm = 1; charm <= 40; charm++)
                        player.SetBoolInternal($"equippedCharm_{charm}", player.equippedCharms.Contains(charm));
                }

                if (individual.MaxHealthBase is int maxHealthBase)
                {
                    player.maxHealthBase = maxHealthBase;
                    player.maxHealth = maxHealthBase;
                    player.health = Mathf.Min(player.health, player.maxHealth);
                }
                player.heartPieces = individual.HeartPieces ?? player.heartPieces;
                player.vesselFragments = individual.VesselFragments ?? player.vesselFragments;
                player.MPReserveMax = individual.MPReserveMax ?? player.MPReserveMax;
                player.charmSlots = individual.CharmSlots ?? player.charmSlots;
                player.simpleKeys = individual.SimpleKeys ?? player.simpleKeys;
            }
            catch (Exception e)
            {
                MetadataLoadFailed = true;
                _protectedSlot = 0;
                _snapshot = null;
                _resumePosition = null;
                Logger.LogError($"[HybridCoop] Could not load co-op slot {slotId}: {e.Message}");
            }
        }

        /// <summary>Releases the mod settings path detour and unsubscribes profile and room hooks.</summary>
        public void Dispose()
        {
            _trialSaveEpoch++;
            _modSettingsPathHook?.Dispose();
            ModHooks.GetSaveFileNameHook -= GetProfileFileName;
            On.GameManager.ClearSaveFile -= OnClearSave;
            On.GameManager.SaveGame_int_Action1 -= OnSaveGame;
            On.GameManager.ReadyForRespawn -= OnReadyForRespawn;
            On.HeroController.LocateSpawnPoint -= OnLocateSpawnPoint;
            On.HeroController.Respawn -= OnHeroRespawn;
            ModHooks.SavegameLoadHook -= OnLoadGame;
            ModHooks.HeroUpdateHook -= OnHeroUpdate;
            ModHooks.GetPlayerStringHook -= GetSpawnScene;
            ModHooks.GetPlayerIntHook -= GetSpawnType;
            UnitySceneManager.activeSceneChanged -= OnSceneChanged;
            if (_adapter != null)
            {
                _adapter.ClientManager.ConnectEvent -= OnRoomConnect;
                _adapter.OnPartnerConnected -= OnPartnerConnected;
            }
        }
    }
}
