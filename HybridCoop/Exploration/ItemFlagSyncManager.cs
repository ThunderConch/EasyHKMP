using UnityCompat = Hkmp.Util.UnityCompat;
using System;
using System.Collections.Generic;
using System.IO;
using EasyHKMP.HybridCoop.Core;
using GlobalEnums;
using Hkmp.Game;
using Hkmp.Game.Client.Room;
using Hkmp.Game.Client.Save;
using HutongGames.PlayMaker;
using Modding;
using UnityEngine;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace EasyHKMP.HybridCoop.Exploration
{
    /// <summary>Wire tags that determine how to interpret each shared progress key and integer value.</summary>
    public enum SyncPayloadKind : byte
    {
        /// <summary>Replicates an acquired player flag.</summary>
        PlayerBool,
        /// <summary>Replicates the reached level of an integer upgrade.</summary>
        PlayerInt,
        /// <summary>Identifies an activated persistent object by scene and object ID.</summary>
        ScenePersistentBool,
        /// <summary>Associates a one-time scene pickup with its counted reward type.</summary>
        UniquePickupId,
        /// <summary>Requests a host reservation for a shared stock item.</summary>
        ShopPurchaseRequest,
        /// <summary>Confirms the reservation for a specific checkout request.</summary>
        ShopPurchaseConfirm,
        /// <summary>Denies checkout for the specified reservation request.</summary>
        ShopPurchaseReject,
        /// <summary>Reports a successful local checkout to the host.</summary>
        ShopPurchaseCommit,
        /// <summary>Releases the matching reservation after a cancelled checkout.</summary>
        ShopPurchaseAbort,
        /// <summary>Announces that the shared stock item has been sold.</summary>
        ShopPurchaseCompleted,
        /// <summary>Requests a fresh batch of recorded progress from the partner.</summary>
        RequestSnapshot
    }

    /// <summary>Replicates shared player and scene progress while keeping one-time pickup grants idempotent.</summary>
    public class ItemFlagSyncManager
    {
        private const int MaxKeyLength = 380;
        private const int MaxPendingChanges = 2048;
        private const int ChangesPerBatch = 8;
        private const float BatchInterval = 0.08f;
        private static readonly HashSet<string> ProgressBools = new(StringComparer.Ordinal)
        {
            "canDash", "canWallJump", "canSuperDash", "canShadowDash", "hasSpell", "hasNailArt", "hasAllNailArts",
            "lurienDefeated", "hegemolDefeated", "monomonDefeated", "openedPalaceGrounds", "hasMenderKey",
            "hasWaterwaysKey", "hasSpaKey", "whitePalaceOrb_1", "whitePalaceOrb_2", "whitePalaceOrb_3",
            "whitePalace05_lever", "whitePalaceMidWarp", "whitePalaceSecretRoomVisited",
            "crossroadsMawlekWall", "dungDefenderWallBroken", "waterwaysGate", "deepnestWall", "oneWayArchive",
            "openedCityGate", "openedRestingGrounds02", "openedGardensStagStation"
        };
        private static readonly string[] CountedPickups =
        {
            SharedItemTable.HeartPieces, SharedItemTable.VesselFragments, "simpleKeys", "charmSlots"
        };

        private readonly IHybridTransport _transport;
        private readonly HybridPacketRouter _router;
        private bool _isApplyingRemoteSync;
        private readonly Dictionary<string, int> _pickupRewards = new(StringComparer.Ordinal);
        private readonly Queue<(SyncPayloadKind Kind, string Key, int Value)> _pendingChanges = new();
        private readonly Queue<(SyncPayloadKind Kind, string Key, int Value)> _snapshotToSend = new();
        private readonly SaveChanges _saveChanges = new();
        private float _nextBatch;

        /// <summary>Scene and object IDs of counted pickups that must not grant another reward.</summary>
        public readonly HashSet<string> CollectedUniquePickups = new(StringComparer.Ordinal);
        /// <summary>Player flags recorded as acquired for later progress snapshots.</summary>
        public readonly HashSet<string> SharedBoolFlags = new(StringComparer.Ordinal);
        /// <summary>Activated persistent scene objects, keyed by scene name and object ID.</summary>
        public readonly HashSet<string> SharedSceneFlags = new(StringComparer.Ordinal);
        /// <summary>Highest recorded level for each shared integer upgrade.</summary>
        public readonly Dictionary<string, int> SharedIntFlags = new(StringComparer.Ordinal);
        /// <summary>Maps each known pickup ID to its reward index in the counted pickup table.</summary>
        public IReadOnlyDictionary<string, int> PickupRewards => _pickupRewards;

        internal event Action<SyncPayloadKind, string, ushort, int> OnShopPurchasePacket;
        internal Func<string, bool> IsLocalShopPurchase;

        /// <summary>Registers the item channel and starts observing local progress and disconnect events.</summary>
        public ItemFlagSyncManager(IHybridTransport transport, HybridPacketRouter router)
        {
            _transport = transport;
            _router = router;
            _router.RegisterHandler(HybridPacketId.ItemFlagSync, HandleSyncPacket);
            ModHooks.SetPlayerBoolHook += OnSetPlayerBool;
            ModHooks.SetPlayerIntHook += OnSetPlayerInt;
            ModHooks.HeroUpdateHook += OnHeroUpdate;
            On.HeroController.TakeGeo += OnTakeGeo;
            On.SceneData.SaveMyState_PersistentBoolData += OnSaveSceneBool;
            transport.OnPartnerDisconnected += OnPartnerDisconnect;
        }

        private bool HasCoopSlot => _transport is not EasyHKMPTransportAdapter
            || HybridCoopManager.Instance?.SaveManager?.HasLoadedSlot == true;

        private bool CanApplyProgress => !EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession
            && HybridCoopManager.Instance?.TrialOfRivals?.IsLoadoutActive != true
            && (_transport is not EasyHKMPTransportAdapter
                || (HasCoopSlot && GameManager.UnsafeInstance && GameManager.instance.gameState == GameState.PLAYING
                    && !GameManager.instance.IsInSceneTransition));

        private bool CanTrackProgress => HasCoopSlot
            && !EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession
            && HybridCoopManager.Instance?.TrialOfRivals?.IsLoadoutActive != true
            && (_transport is EasyHKMPTransportAdapter adapter
                ? adapter.ClientManager.IsHybridRoom : _transport.IsConnected);

        private void OnTakeGeo(On.HeroController.orig_TakeGeo orig, HeroController self, int amount)
        {
            // Some stock or toll FSMs use this method as a side effect when refreshed.
            if (!_isApplyingRemoteSync)
                orig(self, amount);
        }

        private bool OnSetPlayerBool(string name, bool value)
        {
            if (!_isApplyingRemoteSync && CanTrackProgress && value && IsSyncedBoolKey(name)
                && IsLocalShopPurchase?.Invoke(name) != true)
            {
                if (name == "gotCharm_40" && PlayerData.instance != null &&
                    GrimmBanishPolicy.ShouldSkipCharm40Grant(PlayerData.instance.destroyedNightmareLantern,
                        PlayerData.instance.grimmChildLevel))
                {
                    return value;
                }
                if (SharedBoolFlags.Add(name))
                    SendFlag(SyncPayloadKind.PlayerBool, name, 1);
            }
            return value;
        }

        private int OnSetPlayerInt(string name, int value)
        {
            if (_isApplyingRemoteSync && name == "geo" && PlayerData.instance != null)
                return PlayerData.instance.GetIntInternal(name);

            if (_isApplyingRemoteSync || !CanTrackProgress || PlayerData.instance == null)
                return value;

            if (IsSyncedInt(name, value))
            {
                if (!SharedIntFlags.TryGetValue(name, out int old) || value > old)
                {
                    SharedIntFlags[name] = value;
                    SendFlag(SyncPayloadKind.PlayerInt, name, value);
                }
                return value;
            }

            int reward = Array.IndexOf(CountedPickups, name);
            if (reward < 0)
                return value;

            int current = PlayerData.instance.GetIntInternal(name);
            if (value != current + 1)
                return value;

            var fsm = FsmExecutionStack.ExecutingFsm?.FsmComponent;
            var item = fsm ? fsm.GetComponentInParent<PersistentBoolItem>() : null;
            if (!item)
                return value;

            PersistentItemKey key = PersistentItemKey.Of(item).GetCurrent();
            if (!IsKnownPickup(key, reward))
                return value;

            string id = key.SceneName + "|" + key.Id;
            if (!CollectedUniquePickups.Add(id))
                return current;

            _pickupRewards[id] = reward;
            SendFlag(SyncPayloadKind.UniquePickupId, id, reward);
            return value;
        }

        private void OnSaveSceneBool(On.SceneData.orig_SaveMyState_PersistentBoolData orig,
            SceneData self, PersistentBoolData data)
        {
            orig(self, data);
            if (_isApplyingRemoteSync || !CanTrackProgress || data == null
                || !data.activated || data.semiPersistent)
                return;

            string encoded = data.sceneName + "|" + data.id;
            if (TryGetProgressSceneFlag(encoded, out _) && SharedSceneFlags.Add(encoded))
                SendFlag(SyncPayloadKind.ScenePersistentBool, encoded, 1);
        }

        /// <summary>Checks whether a player boolean belongs to the set of shared progress flags.</summary>
        public static bool IsSyncedBoolKey(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;

            return ProgressBools.Contains(name) || SharedItemTable.OneTime.Contains(name)
                || SharedItemTable.StagStations.ContainsKey(name) || IsShopStockKey(name)
                || (SaveDataMapping.Instance.PlayerDataVarProperties.TryGetValue(name, out var details)
                    && details.VarType == "System.Boolean" && details.Sync && details.Enemy && details.Boss
                    && !name.StartsWith("zote", StringComparison.OrdinalIgnoreCase)
                    && !name.StartsWith("grimm", StringComparison.OrdinalIgnoreCase));
        }

        internal static bool IsShopStockKey(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;

            if (SharedItemTable.Marks.TryGetValue(name, out string reward))
                return Array.IndexOf(CountedPickups, reward) >= 0;

            return name is "slyNotch1" or "slyNotch2" or "salubraBlessing" or "hasLantern" or "hasQuill"
                || SharedItemTable.AreaMaps.ContainsKey(name) || Array.IndexOf(SharedItemTable.PinsAndMarkers, name) >= 0
                || (name.StartsWith("gotCharm_", StringComparison.Ordinal) && SharedItemTable.OneTime.Contains(name))
                || (name.StartsWith("bought", StringComparison.Ordinal)
                    && SaveDataMapping.Instance.PlayerDataVarProperties.TryGetValue(name, out var details)
                    && details.VarType == "System.Boolean" && !details.Enemy);
        }

        private static bool IsSyncedInt(string name, int value) => name switch
        {
            "fireballLevel" or "quakeLevel" or "screamLevel" => value is >= 1 and <= 2,
            "royalCharmState" => value == 4,
            _ => false
        };

        private static bool TryGetSceneKey(string encoded, out PersistentItemKey key)
        {
            key = null;
            int separator = encoded.IndexOf('|');
            if (separator <= 0 || separator >= encoded.Length - 1)
                return false;
            key = new PersistentItemKey
            {
                SceneName = encoded.Substring(0, separator),
                Id = encoded.Substring(separator + 1)
            }.GetCurrent();
            return true;
        }

        private static bool TryGetProgressSceneFlag(string encoded, out PersistentItemKey key) =>
            TryGetSceneKey(encoded, out key)
                && SaveDataMapping.Instance.PersistentBoolVarProperties.TryGetValue(key, out var properties)
                && properties.Sync && (!properties.Enemy || properties.Boss) && !properties.Reset
                && !SharedItemTable.IsItem(key.Id)
                && key.Id.IndexOf("Chest", StringComparison.OrdinalIgnoreCase) < 0
                && key.Id.IndexOf("Geo", StringComparison.OrdinalIgnoreCase) < 0;

        private static bool IsKnownPickup(PersistentItemKey key, int reward) =>
            reward >= 0 && reward < CountedPickups.Length
            && SharedItemTable.CanHold(key.Id, CountedPickups[reward], 1)
            && SaveDataMapping.Instance.PersistentBoolIndices.TryGetValue(key, out _);

        /// <summary>Sends one reliable item message, skipping empty keys and keys longer than 380 characters.</summary>
        public void SendFlag(SyncPayloadKind kind, string key, int intValue)
        {
            if (string.IsNullOrEmpty(key) || key.Length > MaxKeyLength)
                return;

            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write((byte)kind);
            writer.Write(key);
            writer.Write(intValue);
            _router.SendReliable(HybridPacketId.ItemFlagSync, stream.ToArray());
        }

        private void HandleSyncPacket(ushort senderId, byte[] payload)
        {
            if (!_transport.IsConnected || senderId != _transport.PartnerPlayerId || payload.Length < 7)
                return;

            using var stream = new MemoryStream(payload);
            using var reader = new BinaryReader(stream);
            var kind = (SyncPayloadKind)reader.ReadByte();
            string key = reader.ReadString();
            int value = reader.ReadInt32();
            if (key.Length == 0 || key.Length > MaxKeyLength || stream.Position != stream.Length)
                return;

            if (EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession)
            {
                if (kind == SyncPayloadKind.ShopPurchaseRequest && IsShopStockKey(key))
                    SendFlag(SyncPayloadKind.ShopPurchaseReject, key, value);
                return;
            }

            if (kind == SyncPayloadKind.RequestSnapshot)
            {
                ResendProgress();
                HybridCoopManager.Instance?.NpcVote?.BroadcastDecisions();
                return;
            }

            if (kind is >= SyncPayloadKind.ShopPurchaseRequest and <= SyncPayloadKind.ShopPurchaseCompleted)
            {
                if (IsShopStockKey(key))
                    OnShopPurchasePacket?.Invoke(kind, key, senderId, value);
                return;
            }

            if (!CanApplyProgress)
            {
                QueueChange(kind, key, value);
                return;
            }
            ApplyProgressPacket(kind, key, value);
        }

        private void ApplyProgressPacket(SyncPayloadKind kind, string key, int value)
        {
            ApplyRemote(() =>
            {
                switch (kind)
                {
                    case SyncPayloadKind.PlayerBool when value == 1 && IsSyncedBoolKey(key):
                        ApplyBool(key, true);
                        break;
                    case SyncPayloadKind.PlayerInt when IsSyncedInt(key, value):
                        ApplyInt(key, value);
                        break;
                    case SyncPayloadKind.ScenePersistentBool when value == 1 && TryGetProgressSceneFlag(key, out var scene):
                        if (SharedSceneFlags.Add(key))
                            ApplySceneFlag(scene, false);
                        break;
                    case SyncPayloadKind.UniquePickupId when TryGetSceneKey(key, out var pickup) && IsKnownPickup(pickup, value):
                        if (CollectedUniquePickups.Add(key))
                        {
                            _pickupRewards[key] = value;
                            bool alreadyInNativeSave = SceneData.instance?.FindMyState(new PersistentBoolData
                            {
                                sceneName = pickup.SceneName,
                                id = pickup.Id
                            })?.activated == true;
                            ApplySceneFlag(pickup, true);
                            // Guard against duplicate +1 grant when a prior .dat save succeeded while JSON metadata failed/reset.
                            if (!alreadyInNativeSave)
                                AddCounter(CountedPickups[value]);
                        }
                        break;
                }
            });
        }

        internal void ApplyShopPurchase(string key, bool grantReward)
        {
            if (grantReward && !CanApplyProgress)
                QueueChange(SyncPayloadKind.PlayerBool, key, 1);
            else
                ApplyRemote(() => ApplyBool(key, grantReward));
        }

        private void QueueChange(SyncPayloadKind kind, string key, int value)
        {
            if (_pendingChanges.Count == MaxPendingChanges)
                _pendingChanges.Dequeue();
            _pendingChanges.Enqueue((kind, key, value));
        }

        /// <summary>Applies queued progress in receive order when the game can safely accept changes.</summary>
        public void FlushPendingProgress()
        {
            if (_pendingChanges.Count == 0 || !CanApplyProgress)
                return;
            while (_pendingChanges.Count > 0)
            {
                var pending = _pendingChanges.Dequeue();
                ApplyProgressPacket(pending.Kind, pending.Key, pending.Value);
            }
        }

        /// <summary>Replays saved progress into the current profile without echoing the changes to the partner.</summary>
        public void RestoreProgress(IEnumerable<string> flags, IEnumerable<string> pickups,
            IDictionary<string, int> ints = null, IEnumerable<string> scenes = null,
            IDictionary<string, int> pickupRewards = null)
        {
            if (EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession)
                return;
            ApplyRemote(() =>
            {
                foreach (string flag in flags ?? Array.Empty<string>())
                    if (IsSyncedBoolKey(flag)) ApplyBool(flag, false);

                foreach (string pickup in pickups ?? Array.Empty<string>())
                {
                    if (string.IsNullOrEmpty(pickup) || !TryGetSceneKey(pickup, out var item))
                        continue;
                    int reward = PickupRewardResolver.Resolve(pickup, pickupRewards, CountedPickups.Length,
                        r => IsKnownPickup(item, r));
                    if (reward < 0) continue;
                    CollectedUniquePickups.Add(pickup);
                    _pickupRewards[pickup] = reward;
                    ApplySceneFlag(item, true);
                }

                if (ints != null)
                    foreach (var entry in ints)
                        if (IsSyncedInt(entry.Key, entry.Value)) ApplyInt(entry.Key, entry.Value);
                foreach (string flag in scenes ?? Array.Empty<string>())
                {
                    if (string.IsNullOrEmpty(flag) || !TryGetProgressSceneFlag(flag, out var item))
                        continue;
                    SharedSceneFlags.Add(flag);
                    ApplySceneFlag(item, false);
                }
            });
        }

        /// <summary>Asks the connected partner to resend their recorded shared progress.</summary>
        public void RequestPartnerSnapshot()
        {
            if (EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession || !_transport.IsConnected)
                return;
            SendFlag(SyncPayloadKind.RequestSnapshot, "_", 1);
        }

        /// <summary>Rebuilds the outgoing batch queue from the current flags, upgrades and known pickup rewards.</summary>
        public void ResendProgress()
        {
            if (EasyHKMP.HybridCoop.TrialOfRivals.TrialOfRivalsManager.IsTrialOnlySession)
                return;
            _snapshotToSend.Clear();
            _nextBatch = 0f;
            foreach (string flag in SharedBoolFlags)
                _snapshotToSend.Enqueue((SyncPayloadKind.PlayerBool, flag, 1));
            foreach (var entry in SharedIntFlags)
                _snapshotToSend.Enqueue((SyncPayloadKind.PlayerInt, entry.Key, entry.Value));
            foreach (string flag in SharedSceneFlags)
                _snapshotToSend.Enqueue((SyncPayloadKind.ScenePersistentBool, flag, 1));
            foreach (var entry in _pickupRewards)
                _snapshotToSend.Enqueue((SyncPayloadKind.UniquePickupId, entry.Key, entry.Value));
        }

        private void OnHeroUpdate()
        {
            FlushPendingProgress();
            if (_snapshotToSend.Count == 0 || !_transport.IsConnected || Time.unscaledTime < _nextBatch)
                return;

            _nextBatch = Time.unscaledTime + BatchInterval;
            for (int i = 0; i < ChangesPerBatch && _snapshotToSend.Count != 0; i++)
            {
                var change = _snapshotToSend.Dequeue();
                SendFlag(change.Kind, change.Key, change.Value);
            }
        }

        /// <summary>Clears tracked progress and unsent batches, optionally retaining incoming changes during profile selection.</summary>
        public void ResetProgress(bool keepPending = false)
        {
            SharedBoolFlags.Clear();
            SharedIntFlags.Clear();
            SharedSceneFlags.Clear();
            CollectedUniquePickups.Clear();
            _pickupRewards.Clear();
            if (!keepPending)
                _pendingChanges.Clear();
            _snapshotToSend.Clear();
        }

        private void OnPartnerDisconnect(ushort _)
        {
            _pendingChanges.Clear();
            _snapshotToSend.Clear();
        }

        private void ApplyRemote(Action action)
        {
            bool previous = _isApplyingRemoteSync;
            _isApplyingRemoteSync = true;
            try { action(); }
            finally { _isApplyingRemoteSync = previous; }
        }

        private void ApplyBool(string name, bool grantReward)
        {
            var data = PlayerData.instance;
            if (data == null)
            {
                SharedBoolFlags.Add(name);
                return;
            }

            // After Grimm Troupe banishment, ignore late gotCharm_40 syncs until Nymm grants Carefree Melody (level 5) (N11).
            if (name == "gotCharm_40" &&
                GrimmBanishPolicy.ShouldSkipCharm40Grant(data.destroyedNightmareLantern, data.grimmChildLevel))
            {
                SharedBoolFlags.Remove(name);
                return;
            }

            // Giving an item away suppresses its local grant, but partners still need the acquisition history.
            if (!CoopProgressPolicy.RecordAcquisition(SharedBoolFlags, name, SharedItemTable.GivenAway, data.GetBoolInternal))
                return;

            bool alreadyTrue = data.GetBoolInternal(name);
            if (alreadyTrue)
            {
                // Still reconcile legacy slots where fragment bools were set without updating royalCharmState / gotCharm_36.
                if (name is "gotQueenFragment" or "gotKingFragment")
                    ReconcileRoyalCharm(data);
                return;
            }

            data.SetBool(name, true);
            if (DerivedData.AllowedNames.TryGetValue(name, out string allowed))
                data.SetBool(allowed, true);

            if (name.StartsWith("gotCharm_", StringComparison.Ordinal))
            {
                data.SetBoolInternal("newCharm_" + name.Substring("gotCharm_".Length), true);
                data.hasCharm = true;
                data.CountCharms();
            }
            else if (name is "gotQueenFragment" or "gotKingFragment")
            {
                ReconcileRoyalCharm(data);
            }
            else if (name is "hasCyclone" or "hasDashSlash" or "hasUpwardSlash")
            {
                data.hasNailArt = true;
                data.hasAllNailArts = data.hasCyclone && data.hasDashSlash && data.hasUpwardSlash;
            }
            else if (name == "hasAcidArmour")
            {
                PlayMakerFSM.BroadcastEvent("GET ACID ARMOUR");
            }
            else if (name == "hasLantern" && HeroController.instance && GameManager.UnsafeInstance)
            {
                HeroController.instance.SetDarkness(GameManager.instance.sm ? GameManager.instance.sm.darknessLevel : 0);
            }
            else if (SharedItemTable.AreaMaps.ContainsKey(name) || name.StartsWith("hasPin", StringComparison.Ordinal))
            {
                bool pin = name.StartsWith("hasPin", StringComparison.Ordinal);
                if (pin) data.hasPin = true;
                else data.hasMap = true;
                var game = GameManager.UnsafeInstance;
                if (game && game.gameMap && game.gameMap.GetComponent<GameMap>() is { } map)
                    map.SetupMap(pin);
            }

            if (GameManager.UnsafeInstance && GameManager.instance.gameState == GameState.PLAYING)
                _saveChanges.ApplyPlayerDataSaveChange(name);

            if (grantReward && IsShopStockKey(name))
            {
                if (SharedItemTable.Marks.TryGetValue(name, out string counter))
                    AddCounter(counter);
                else if (name is "slyNotch1" or "slyNotch2")
                    AddCounter("charmSlots");
            }
        }

        private void ApplyInt(string name, int value)
        {
            if (!SharedIntFlags.TryGetValue(name, out int previous) || value > previous)
                SharedIntFlags[name] = value;

            var data = PlayerData.instance;
            if (data == null)
                return;

            if (data.GetIntInternal(name) >= value)
            {
                // Even if royalCharmState is already 4, reconcile corrupted/legacy slots where gotCharm_36 or cost is stale (N03).
                if (name == "royalCharmState" && value >= 4)
                    ReconcileRoyalCharm(data);
                return;
            }

            data.SetInt(name, value);
            if (name is "fireballLevel" or "quakeLevel" or "screamLevel")
                data.hasSpell = true;
            if (name == "royalCharmState")
            {
                ReconcileRoyalCharm(data);
            }
        }

        private static void ReconcileRoyalCharm(PlayerData data)
        {
            int state = data.royalCharmState;
            bool got36 = data.gotCharm_36;
            int cost36 = data.charmCost_36;
            int slotsFilled = data.charmSlotsFilled;
            RoyalCharmPolicy.Reconcile(data.gotQueenFragment, data.gotKingFragment,
                ref state, ref got36, ref cost36, data.equippedCharm_36, ref slotsFilled);
            data.royalCharmState = state;
            data.charmCost_36 = cost36;
            data.charmSlotsFilled = slotsFilled;
            if (got36)
            {
                bool wasNew = !data.gotCharm_36;
                data.SetBoolInternal("gotCharm_36", true);
                if (wasNew) data.SetBoolInternal("newCharm_36", true);
                data.hasCharm = true;
                data.CountCharms();
            }
            data.CalculateNotchesUsed();
            GameManager.UnsafeInstance?.RefreshOvercharm();
            DerivedData.UpdateVoidHeart();
            PlayMakerFSM.BroadcastEvent("CHARM INDICATOR CHECK");
        }

        private void ApplySceneFlag(PersistentItemKey key, bool hidePickup)
        {
            SceneData.instance?.SaveMyState(new PersistentBoolData
            {
                sceneName = key.SceneName,
                id = key.Id,
                activated = true
            });
            if (GameManager.GetBaseSceneName(UnitySceneManager.GetActiveScene().name) != key.SceneName)
                return;

            var activePickup = FsmExecutionStack.ExecutingFsm?.FsmComponent;
            foreach (var item in UnityCompat.FindAll<PersistentBoolItem>())
            {
                if (!PersistentItemKey.Of(item).GetCurrent().Equals(key))
                    continue;

                if (hidePickup)
                {
                    if (!activePickup || !activePickup.transform.IsChildOf(item.transform))
                        item.gameObject.SetActive(false);
                    continue;
                }

                var fsm = FSMUtility.FindFSMWithPersistentBool(item.GetComponents<PlayMakerFSM>());
                var activated = fsm ? fsm.FsmVariables.FindFsmBool("Activated") : null;
                if (activated != null && !activated.Value && !SaveChanges.SetOff(fsm))
                    activated.Value = true;
                else if (item.TryGetComponent<VinePlatform>(out var vine) && !ReflectionHelper.GetField<VinePlatform, bool>(vine, "activated"))
                    RoomObjects.CutVine(vine);
                else if (item.TryGetComponent<Breakable>(out var wall) && !ReflectionHelper.GetField<Breakable, bool>(wall, "isBroken"))
                    wall.Break(70f, 110f, 1f);
            }
            if (!hidePickup)
                _saveChanges.ApplyPersistentValueSaveChange(key);
        }

        private static void AddCounter(string counter)
        {
            var data = PlayerData.instance;
            if (data == null || Array.IndexOf(CountedPickups, counter) < 0)
                return;

            data.SetIntInternal(counter, data.GetIntInternal(counter) + 1);
            if (counter == SharedItemTable.HeartPieces)
            {
                data.heartPieceCollected = true;
                if (data.heartPieces >= 4)
                {
                    data.heartPieces -= 4;
                    if (HeroController.instance) HeroController.instance.AddToMaxHealth(1);
                    else data.AddToMaxHealth(1);
                    PlayMakerFSM.BroadcastEvent("MAX HP UP");
                }
            }
            else if (counter == SharedItemTable.VesselFragments)
            {
                data.vesselFragmentCollected = true;
                if (data.vesselFragments >= 3)
                {
                    data.vesselFragments -= 3;
                    if (HeroController.instance) HeroController.instance.AddToMaxMPReserve(33);
                    else data.AddToMaxMPReserve(33);
                    PlayMakerFSM.BroadcastEvent("NEW SOUL ORB");
                }
            }
            else if (counter == "charmSlots" && GameManager.UnsafeInstance)
            {
                GameManager.instance.RefreshOvercharm();
            }
        }

        /// <summary>Stops observing player data, scene changes, Geo deductions and partner disconnects.</summary>
        public void Dispose()
        {
            ModHooks.SetPlayerBoolHook -= OnSetPlayerBool;
            ModHooks.SetPlayerIntHook -= OnSetPlayerInt;
            ModHooks.HeroUpdateHook -= OnHeroUpdate;
            On.HeroController.TakeGeo -= OnTakeGeo;
            On.SceneData.SaveMyState_PersistentBoolData -= OnSaveSceneBool;
            _transport.OnPartnerDisconnected -= OnPartnerDisconnect;
        }
    }
}
