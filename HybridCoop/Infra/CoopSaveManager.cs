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
    public sealed class PlayerIndividualSaveData
    {
        public string SteamId;
        public List<BenchVisit> Benches = new();
        public int Geo;
        public string RespawnScene;
        public string RespawnMarker;
        public int? RespawnType;
        public bool? RespawnFacingRight;
        public List<int> EquippedCharms = new List<int>();
        public string LastScene;
        public float LastX;
        public float LastY;
        public int? MaxHealthBase;
        public int? HeartPieces;
        public int? VesselFragments;
        public int? MPReserveMax;
        public int? CharmSlots;
        public int? SimpleKeys;
    }

    public sealed class HybridCoopSaveFile
    {
        public int SlotId;
        public List<string> SharedBoolFlags = new List<string>();
        public List<string> CollectedUniquePickups = new List<string>();
        public Dictionary<string, int> CollectedPickupRewards = new Dictionary<string, int>();
        public Dictionary<string, int> SharedIntFlags = new Dictionary<string, int>();
        public List<string> SharedSceneFlags = new List<string>();
        public List<string> NpcDecisions = new List<string>();
        public List<PlayerIndividualSaveData> Players = new List<PlayerIndividualSaveData>();
        public HostConfigSettings HostConfig;
    }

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
        private Hook _modSettingsPathHook;
        private uint _saveEpoch;

        internal readonly Dictionary<string, BenchVisit> Benches = new(StringComparer.Ordinal);

        internal bool HasLoadedSlot => _protectedSlot > 0;
        internal bool MetadataLoadFailed { get; private set; }
        internal bool UsesDedicatedProfiles => _selectingDedicatedProfile || _playingDedicatedProfile;
        internal static string ProfilesDirectory => Path.Combine(Application.persistentDataPath, ProfileFolderName);

        public CoopSaveManager(IHybridTransport transport, ItemFlagSyncManager itemSync)
        {
            _transport = transport;
            _itemSync = itemSync;
            _adapter = transport as EasyHKMPTransportAdapter;
        }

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
            if (!_selectingDedicatedProfile || slotId <= 0) return false;
            if (!CoopSlotMetadataStore.TryPrepareFreshProfile(GetCoopSavePath(slotId, true)))
            {
                Logger.LogWarn($"[HybridCoop] Could not quarantine stale slot {slotId} metadata. New game cancelled.");
                return false;
            }

            _saveEpoch++;
            Benches.Clear();
            _protectedSlot = slotId;
            _freshProfileSlot = slotId;
            MetadataLoadFailed = false;
            _snapshot = new HybridCoopSaveFile { SlotId = slotId };
            _resumePosition = null;
            _initialSpawn = null;
            _itemSync.ResetProgress(keepPending: true);
            _sendProgressWhenReady = true;
            HybridCoopManager.Instance?.Config?.ResetRulesToDefaults();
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

            // N14: Quarantine co-op metadata BEFORE invoking native ClearSaveFile. If JSON cannot be moved
            // (e.g., locked/read-only), abort before deleting user{slot}.dat so a new profile can never inherit old metadata.
            string path = GetCoopSavePath(slotId, true);
            if (!CoopSlotMetadataStore.TryQuarantineBeforeClear(path, out string quarantined))
            {
                Logger.LogError($"[HybridCoop] Could not quarantine slot {slotId} metadata before clear; aborted slot clear to prevent stale metadata leak.");
                callback?.Invoke(false);
                return;
            }

            orig(game, slotId, cleared =>
            {
                bool ok = CoopSlotMetadataStore.CompleteClear(path, quarantined, cleared);
                if (ok && _protectedSlot == slotId)
                {
                    _snapshot = null;
                    if (_freshProfileSlot == slotId) _freshProfileSlot = 0;
                }
                callback?.Invoke(ok);
            });
        }

        private void OnRoomConnect()
        {
            if (!_adapter.ClientManager.IsHybridRoom)
                return;

            _protectVanillaSave = true;
            var manager = GameManager.instance;
            if (manager && manager.IsGameplayScene())
                LoadSnapshot(manager.profileID);
        }

        private void OnPartnerConnected(ushort partnerId)
        {
            if (_adapter.ClientManager.IsHybridRoom)
            {
                OnRoomConnect();
                _sendProgressWhenReady = true;
            }
        }

        private void OnHeroUpdate()
        {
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
                foreach (var marker in UnityEngine.Object.FindObjectsOfType<HazardRespawnMarker>())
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
            if (UsesDedicatedProfiles || _protectVanillaSave || _adapter?.ClientManager.IsHybridRoom == true)
            {
                _protectVanillaSave = true;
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

            var game = GameManager.instance;
            if ((UsesDedicatedProfiles || _protectVanillaSave || _adapter?.ClientManager.IsHybridRoom == true) &&
                _protectedSlot == 0 && game && game.IsGameplayScene())
            {
                _protectVanillaSave = true;
                LoadSnapshot(game.profileID);
            }
        }

        internal void ClearPendingProfile()
        {
            _saveEpoch++;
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
            _itemSync.ResetProgress();
            HybridCoopManager.Instance?.Config?.ResetRulesToDefaults();
            HybridCoopManager.Instance?.NpcVote?.RestoreDecisions(null);
        }

        private static string GetCoopSavePath(int slotId, bool dedicated) =>
            Path.Combine(dedicated ? ProfilesDirectory : Application.persistentDataPath, $"hybrid_coop_slot{slotId}.json");

        private void OnSaveGame(On.GameManager.orig_SaveGame_int_Action1 orig, GameManager game,
            int slotId, Action<bool> callback)
        {
            if (UsesDedicatedProfiles)
            {
                uint capturedEpoch = _saveEpoch;
                // N07: Capture snapshot model BEFORE async native save runs so late callbacks never capture a newer profile/state.
                if (!CoopSlotMetadataStore.TryCaptureForSave(() => BuildSnapshotModel(slotId, true),
                    callback, ReportMetadataFailure, out HybridCoopSaveFile capturedModel)) return;
                var bossSummon = HybridCoopManager.Instance?.BossSummon;
                void SaveNative() => orig(game, slotId, saved =>
                {
                    bool metaOk = true;
                    if (saved)
                    {
                        if (capturedEpoch == _saveEpoch && capturedModel != null)
                        {
                            // N16: Re-merge any benches discovered while the async .dat save was in flight.
                            string localSteamId = _transport.LocalSteamId ?? "local";
                            capturedModel.Players ??= new List<PlayerIndividualSaveData>();
                            var localEntry = capturedModel.Players.Find(p => p.SteamId == localSteamId);
                            if (localEntry == null)
                            {
                                localEntry = new PlayerIndividualSaveData { SteamId = localSteamId };
                                capturedModel.Players.Add(localEntry);
                            }
                            localEntry.Benches ??= new List<BenchVisit>();
                            CoopBenchMergePolicy.MergeMissingBenches(localEntry.Benches, Benches.Values, b => b.Key);

                            metaOk = PersistSnapshotModel(slotId, true, capturedModel);
                            if (metaOk)
                            {
                                if (_freshProfileSlot == slotId) _freshProfileSlot = 0;
                                Logger.Log($"[HybridCoop] Saved dedicated co-op slot {slotId}.");
                            }
                        }
                        else
                        {
                            Logger.LogWarn($"[HybridCoop] Skipped stale metadata save callback for slot {slotId} (epoch changed).");
                            metaOk = false;
                        }
                    }
                    // N09: Surface metadata write failure accurately via save callback.
                    callback?.Invoke(saved && metaOk);
                });

                if (bossSummon != null) bossSummon.WithPersonalBenchForSave(SaveNative);
                else SaveNative();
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
            if (!HasLoadedSlot || Benches.ContainsKey(visit.Key)) return;
            Benches.Add(visit.Key, visit);
            // N13: Write ONLY the updated bench list onto the already-committed snapshot so uncommitted
            // pickups/flags are NEVER persisted before a native .dat save actually succeeds.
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
            if (slotId <= 0 || MetadataLoadFailed) return false;
            string path = GetCoopSavePath(slotId, dedicated);
            // N13: Only ever base bench persistence on disk JSON (unless fresh profile) or an immutable clone of
            // the previously committed _snapshot (NEVER an uncommitted BuildSnapshotModel draft).
            if (!CoopSlotMetadataStore.TryCaptureForSave(() =>
                (_freshProfileSlot != slotId ? ReadSnapshot(path) : null)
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
            return PersistSnapshotModel(slotId, dedicated, existing);
        }

        private bool SaveSnapshot(int slotId, bool dedicated)
        {
            if (!CoopSlotMetadataStore.TryCaptureForSave(() => BuildSnapshotModel(slotId, dedicated),
                null, ReportMetadataFailure, out HybridCoopSaveFile model)) return false;
            return PersistSnapshotModel(slotId, dedicated, model);
        }

        private static IEnumerator CompleteSave(Action<bool> callback, bool written)
        {
            yield return null;
            callback(written);
        }

        private HybridCoopSaveFile BuildSnapshotModel(int slotId, bool dedicated)
        {
            if (slotId <= 0 || PlayerData.instance == null) return null;
            if (MetadataLoadFailed)
                throw new IOException("The profile was not loaded completely. Reload the profile before saving.");
            string path = GetCoopSavePath(slotId, dedicated);
            // Check disk access even when a cached copy exists. A read lock must block the DAT save too.
            var committed = ReadSnapshot(path);
            // N13: Always construct a detached clone so uncommitted pickups/flags NEVER mutate _snapshot
            // before native .dat SaveGame completes with saved == true.
            var save = (_protectedSlot == slotId && _snapshot != null ? CloneSnapshot(_snapshot) : null)
                ?? (_freshProfileSlot != slotId ? committed : null)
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
            var hero = HeroController.SilentInstance;
            if (hero && hero.cState.onGround && !hero.cState.dead && !BossArenaDetector.IsReviveRuleScene())
            {
                individual.LastScene = UnitySceneManager.GetActiveScene().name;
                individual.LastX = hero.transform.position.x;
                individual.LastY = hero.transform.position.y;
            }
            return save;
        }

        private bool PersistSnapshotModel(int slotId, bool dedicated, HybridCoopSaveFile save)
        {
            if (slotId <= 0 || save == null) return false;
            string path = GetCoopSavePath(slotId, dedicated);
            string writtenPath = path + ".tmp";
            try
            {
                File.WriteAllText(writtenPath, JsonConvert.SerializeObject(save, Formatting.Indented));
                if (File.Exists(path))
                    File.Replace(writtenPath, path, null);
                else
                    File.Move(writtenPath, path);
                _snapshot = CloneSnapshot(save);
                _protectedSlot = slotId;
                return true;
            }
            catch (Exception e)
            {
                try { if (File.Exists(writtenPath)) File.Delete(writtenPath); } catch { }
                Logger.LogError($"[HybridCoop] Could not write co-op slot {slotId}: {e.Message}");
                return false;
            }
        }

        private static HybridCoopSaveFile ReadSnapshot(string path)
        {
            string text = CoopSlotMetadataStore.ReadOptionalText(path);
            if (text == null) return null;
            try
            {
                return JsonConvert.DeserializeObject<HybridCoopSaveFile>(text)
                    ?? throw new InvalidDataException("Empty co-op metadata.");
            }
            catch (Exception ex) when (ex is JsonException or FormatException or InvalidDataException)
            {
                try
                {
                    string quarantine = $"{path}.corrupt.{DateTime.UtcNow:yyyyMMddHHmmss}.bak";
                    File.Move(path, quarantine);
                    Logger.LogWarn($"[HybridCoop] Quarantined corrupted co-op metadata to {quarantine}: {ex.Message}");
                }
                catch (Exception moveEx)
                {
                    Logger.LogWarn($"[HybridCoop] Could not quarantine corrupted co-op metadata {path}: {moveEx.Message}");
                    throw;
                }
                return null;
            }
        }

        private void LoadSnapshot(int slotId)
        {
            var player = PlayerData.instance;
            if (slotId <= 0 || _protectedSlot == slotId || player == null)
                return;

            _saveEpoch++;
            Benches.Clear();
            _protectedSlot = 0;
            _snapshot = null;
            _resumePosition = null;
            _initialSpawn = null;
            // N12: Reset host progression rules to defaults before loading so a prior slot's rules never leak.
            HybridCoopManager.Instance?.Config?.ResetRulesToDefaults();
            try
            {
                _snapshot = _freshProfileSlot == slotId
                    ? new HybridCoopSaveFile { SlotId = slotId }
                    : ReadSnapshot(GetCoopSavePath(slotId, UsesDedicatedProfiles));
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
                    HybridCoopManager.Instance?.NpcVote?.FlushPendingDecisions();
                    return;
                }

                _itemSync.RestoreProgress(_snapshot.SharedBoolFlags, _snapshot.CollectedUniquePickups,
                    _snapshot.SharedIntFlags, _snapshot.SharedSceneFlags, _snapshot.CollectedPickupRewards);
                var coop = HybridCoopManager.Instance;
                coop?.NpcVote?.RestoreDecisions(_snapshot.NpcDecisions, keepPending: true);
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

        public void Dispose()
        {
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
