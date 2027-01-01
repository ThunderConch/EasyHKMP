using UnityCompat = Hkmp.Util.UnityCompat;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using EasyHKMP.HybridCoop.Core;
using EasyHKMP.HybridCoop.Exploration;
using GlobalEnums;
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
        private HybridCoopSaveFile _snapshot;
        private PlayerIndividualSaveData _resumePosition;
        private PlayerIndividualSaveData _initialSpawn;
        private bool _sendProgressWhenReady;
        private bool _selectingDedicatedProfile;
        private bool _playingDedicatedProfile;
        private Hook _modSettingsPathHook;

        internal readonly Dictionary<string, BenchVisit> Benches = new(StringComparer.Ordinal);

        internal bool HasLoadedSlot => _protectedSlot > 0;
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

        internal void PrepareNewProfile(int slotId)
        {
            if (!_selectingDedicatedProfile || slotId <= 0) return;
            Benches.Clear();
            _protectedSlot = slotId;
            _snapshot = new HybridCoopSaveFile { SlotId = slotId };
            _resumePosition = null;
            _initialSpawn = null;
            _itemSync.ResetProgress();
            HybridCoopManager.Instance?.NpcVote?.RestoreDecisions(null);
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

            string path = GetCoopSavePath(slotId, true);
            orig(game, slotId, cleared =>
            {
                if (cleared)
                {
                    try { File.Delete(path); }
                    catch (IOException ex) { Logger.LogError($"[HybridCoop] Could not clear slot {slotId} metadata: {ex.Message}"); }
                    catch (UnauthorizedAccessException ex) { Logger.LogError($"[HybridCoop] Could not clear slot {slotId} metadata: {ex.Message}"); }
                }
                callback?.Invoke(cleared);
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
            if (UsesDedicatedProfiles || _protectVanillaSave || _adapter?.ClientManager.IsHybridRoom == true)
            {
                _protectVanillaSave = true;
                LoadSnapshot(slotId);
                if (UsesDedicatedProfiles) Logger.Log($"[HybridCoop] Loaded dedicated co-op slot {slotId}.");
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
            _selectingDedicatedProfile = false;
            _playingDedicatedProfile = false;
            _protectVanillaSave = false;
            Benches.Clear();
            _protectedSlot = 0;
            _snapshot = null;
            _resumePosition = null;
            _initialSpawn = null;
            _sendProgressWhenReady = false;
            _itemSync.ResetProgress();
            HybridCoopManager.Instance?.NpcVote?.RestoreDecisions(null);
        }

        private static string GetCoopSavePath(int slotId, bool dedicated) =>
            Path.Combine(dedicated ? ProfilesDirectory : Application.persistentDataPath, $"hybrid_coop_slot{slotId}.json");

        private void OnSaveGame(On.GameManager.orig_SaveGame_int_Action1 orig, GameManager game,
            int slotId, Action<bool> callback)
        {
            if (UsesDedicatedProfiles)
            {
                var bossSummon = HybridCoopManager.Instance?.BossSummon;
                void SaveNative() => orig(game, slotId, saved =>
                {
                    if (saved)
                    {
                        Logger.Log($"[HybridCoop] Saved dedicated co-op slot {slotId}.");
                        SaveSnapshot(slotId, true);
                    }
                    callback?.Invoke(saved);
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
            // The native bench save can complete before PlayerData.atBench becomes true.
            SaveSnapshot(_protectedSlot, UsesDedicatedProfiles);
        }

        private bool SaveSnapshot(int slotId, bool dedicated)
        {
            if (slotId <= 0 || PlayerData.instance == null) return false;
            try
            {
                WriteSnapshot(slotId, dedicated);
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

        private void WriteSnapshot(int slotId, bool dedicated)
        {
            string path = GetCoopSavePath(slotId, dedicated);
            var save = _protectedSlot == slotId && _snapshot != null ? _snapshot :
                ReadSnapshot(path) ?? new HybridCoopSaveFile { SlotId = slotId };
            save.SharedBoolFlags = new List<string>(_itemSync.SharedBoolFlags);
            save.CollectedUniquePickups = new List<string>(_itemSync.CollectedUniquePickups);
            save.SharedIntFlags = new Dictionary<string, int>(_itemSync.SharedIntFlags);
            save.SharedSceneFlags = new List<string>(_itemSync.SharedSceneFlags);

            var coop = HybridCoopManager.Instance;
            if (coop?.NpcVote != null)
                save.NpcDecisions = new List<string>(coop.NpcVote.Decisions);
            if (coop?.Config != null)
                save.HostConfig = coop.Config;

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

            string writtenPath = path + ".tmp";
            File.WriteAllText(writtenPath, JsonConvert.SerializeObject(save, Formatting.Indented));
            if (File.Exists(path))
                File.Replace(writtenPath, path, null);
            else
                File.Move(writtenPath, path);
            _snapshot = save;
            _protectedSlot = slotId;
        }

        private static HybridCoopSaveFile ReadSnapshot(string path) => File.Exists(path)
            ? JsonConvert.DeserializeObject<HybridCoopSaveFile>(File.ReadAllText(path))
            : null;

        private void LoadSnapshot(int slotId)
        {
            var player = PlayerData.instance;
            if (slotId <= 0 || _protectedSlot == slotId || player == null)
                return;

            Benches.Clear();
            _protectedSlot = slotId;
            try
            {
                _snapshot = ReadSnapshot(GetCoopSavePath(slotId, UsesDedicatedProfiles));
                if (_snapshot == null)
                    return;

                _itemSync.RestoreProgress(_snapshot.SharedBoolFlags, _snapshot.CollectedUniquePickups,
                    _snapshot.SharedIntFlags, _snapshot.SharedSceneFlags);
                var coop = HybridCoopManager.Instance;
                coop?.NpcVote?.RestoreDecisions(_snapshot.NpcDecisions);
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
                Logger.LogError($"[HybridCoop] Could not load co-op slot {slotId}: {e.Message}");
            }
        }

        /// <summary>Releases the mod settings path detour and unsubscribes profile and room hooks.</summary>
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
