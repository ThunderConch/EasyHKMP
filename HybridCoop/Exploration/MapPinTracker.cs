using System;
using System.Collections.Generic;
using EasyHKMP.HybridCoop.Core;
using UnityEngine;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace EasyHKMP.HybridCoop.Exploration
{
    /// <summary>Projects the partner and their recoverable Shade onto the game map.</summary>
    public class MapPinTracker : MonoBehaviour
    {
        private IHybridTransport _transport;
        private GameMap _map;
        private GameMap _projectionMap;
        private readonly Dictionary<string, Transform> _rooms = new(StringComparer.Ordinal);
        private SpriteRenderer _partnerPin, _echo;
        private SpriteRenderer _shadePin;
        private Vector2? _partnerMapPosition;
        private Vector2? _shadeMapPosition;
        private Vector3? _groundPosition;
        private float _positionReceivedAt;
        private MonotonicSequenceGate _shadeSeqGate;
        private uint _locallyClearedShadeId;

        /// <summary>Scene in the most recent partner position report.</summary>
        public string PartnerScene { get; private set; }
        /// <summary>Latest partner position in world coordinates.</summary>
        public Vector3 PartnerPosition { get; private set; }
        /// <summary>Last grounded position in this scene, available while the latest position report is less than 1.5 seconds old.</summary>
        public Vector3? LastKnownPartnerGroundPos =>
            PartnerScene == UnitySceneManager.GetActiveScene().name && Time.unscaledTime - _positionReceivedAt < 1.5f
                ? _groundPosition : null;
        /// <summary>Scene of the current partner Shade, or null when no Shade is tracked.</summary>
        public string PartnerShadeScene { get; private set; }
        /// <summary>World coordinates of the Shade while a Shade scene is set.</summary>
        public Vector3 PartnerShadePosition { get; private set; }
        /// <summary>Death identifier used to ignore updates for a Shade already cleared locally.</summary>
        public uint PartnerShadeId { get; private set; }

        /// <summary>Subscribes to partner disconnects and map events for the lifetime of this component.</summary>
        public void Initialize(IHybridTransport transport)
        {
            _transport = transport;
            transport.OnPartnerDisconnected += OnPartnerDisconnect;
            On.GameMap.WorldMap += OnWorldMap;
            On.GameMap.CloseQuickMap += OnCloseMap;
        }

        /// <summary>Refreshes the map pin and discards the previous ground position when the partner changes scenes.</summary>
        public void UpdatePartnerTransform(string scene, Vector3 pos, bool onGround, Vector2? mapPosition = null)
        {
            if (PartnerScene != scene)
                _groundPosition = null;
            PartnerScene = scene;
            PartnerPosition = pos;
            _positionReceivedAt = Time.unscaledTime;
            if (onGround)
                _groundPosition = pos;
            _partnerMapPosition = mapPosition;
            UpdatePins();
        }

        /// <summary>Updates the Shade pin or removes it when the reported scene is empty or None.</summary>
        public void UpdatePartnerShade(string scene, Vector3 pos, Vector2? mapPosition = null, uint shadeId = 0, uint shadeSeq = 0)
        {
            // S9: Reject out-of-order stale shade positions arriving after a newer clear/position update.
            if (!_shadeSeqGate.TryAccept(shadeSeq))
                return;
            if (string.IsNullOrEmpty(scene) || scene == "None")
            {
                PartnerShadeScene = null;
                PartnerShadeId = 0;
                _shadeMapPosition = null;
                UpdatePins();
                return;
            }
            if (shadeId != 0 && shadeId == _locallyClearedShadeId)
                return;
            PartnerShadeScene = scene;
            PartnerShadePosition = pos;
            PartnerShadeId = shadeId;
            _shadeMapPosition = mapPosition;
            UpdatePins();
        }

        internal void ClearPartnerShade()
        {
            if (PartnerShadeId != 0) _locallyClearedShadeId = PartnerShadeId;
            PartnerShadeScene = null;
            PartnerShadeId = 0;
            _shadeMapPosition = null;
            UpdatePins();
        }

        internal Vector2? GetLocalMapPosition(GameManager game, string scene, Vector2 position)
        {
            if (!game.gameMap || !game.gameMap.TryGetComponent<GameMap>(out var map))
                return null;

            string mapScene = GameManager.GetBaseSceneName(scene);
            float width = 0f;
            float height = 0f;
            bool inCurrentScene = scene == UnitySceneManager.GetActiveScene().name;
            if (inCurrentScene)
            {
                if (map.inRoom && !string.IsNullOrEmpty(map.doorScene))
                {
                    mapScene = map.doorScene;
                    position = new Vector2(map.doorX + map.doorOriginOffsetX, map.doorY + map.doorOriginOffsetY);
                    width = map.doorSceneWidth;
                    height = map.doorSceneHeight;
                }
                else
                {
                    width = game.GetSceneWidth();
                    height = game.GetSceneHeight();
                }
            }

            var room = FindRoom(map, mapScene);
            if (room == null || !room.TryGetComponent<SpriteRenderer>(out var renderer) || !renderer.sprite)
                return null;

            Vector3 size = renderer.sprite.bounds.size;
            var offset = (Vector2)room.localPosition + (Vector2)room.parent.localPosition;
            var normalized = new Vector2(width > 0f ? Mathf.Clamp01(position.x / width) : 0.5f,
                height > 0f ? Mathf.Clamp01(position.y / height) : 0.5f);
            return offset + Vector2.Scale(normalized - new Vector2(0.5f, 0.5f), size);
        }

        private Transform FindRoom(GameMap map, string scene)
        {
            if (_projectionMap != map)
            {
                _rooms.Clear();
                _projectionMap = map;
                foreach (var child in map.GetComponentsInChildren<SpriteRenderer>(true))
                {
                    var room = child.transform;
                    if (room.parent && room.parent.parent == map.transform && !_rooms.ContainsKey(room.name))
                        _rooms.Add(room.name, room);
                }
            }
            return _rooms.TryGetValue(scene, out var known) ? known : null;
        }

        private void OnWorldMap(On.GameMap.orig_WorldMap orig, GameMap self)
        {
            orig(self);
            if (_transport.IsConnected)
            {
                if (_map != self)
                {
                    DestroyPins();
                    _map = self;
                }
                UpdatePins();
            }
        }

        private void OnCloseMap(On.GameMap.orig_CloseQuickMap orig, GameMap self)
        {
            orig(self);
            if (_map == self)
                DestroyPins();
        }

        private void UpdatePins()
        {
            if (!_map || !_transport.IsConnected)
                return;

            if (!_partnerPin && _partnerMapPosition.HasValue)
                _partnerPin = CreatePin(_map.compassIcon, "HybridCoop Partner", new Color(0.76f, 0.91f, 1f));
            if (!_shadePin && _shadeMapPosition.HasValue)
                _shadePin = CreatePin(_map.shadeMarker, "HybridCoop Partner Shade", new Color(0.72f, 0.68f, 0.88f));

            PlacePin(_partnerPin, _partnerMapPosition);
            bool echo = HybridCoopManager.Instance?.PartnerWarp?.EchoVisible == true;
            if (echo && !_echo && _partnerPin)
            {
                _echo = CreatePin(_map.compassIcon, "HybridCoop Bench Echo", new Color(0.96f, 0.99f, 1f, 0.48f));
                if (_echo) _echo.sortingOrder = _partnerPin.sortingOrder - 1;
            }
            if (_echo)
            {
                _echo.transform.localScale = _map.compassIcon.transform.localScale * (1.6f + 0.32f * Mathf.Sin(Time.unscaledTime * 5f));
                PlacePin(_echo, echo ? _partnerMapPosition : null);
            }
            PlacePin(_shadePin, _shadeMapPosition);
        }

        private SpriteRenderer CreatePin(GameObject prefab, string pinName, Color color)
        {
            if (!prefab)
                return null;

            var original = prefab.GetComponentInChildren<SpriteRenderer>(true);
            if (!original || !original.sprite)
                return null;

            var pin = new GameObject(pinName);
            pin.transform.SetParent(_map.transform, false);
            pin.transform.localScale = prefab.transform.localScale;
            var sprite = pin.AddComponent<SpriteRenderer>();
            sprite.sprite = original.sprite;
            sprite.color = color;
            sprite.sortingLayerID = original.sortingLayerID;
            sprite.sortingOrder = original.sortingOrder + 1;
            return sprite;
        }

        private static void PlacePin(SpriteRenderer pin, Vector2? position)
        {
            if (!pin)
                return;

            pin.gameObject.SetActive(position.HasValue);
            if (position.HasValue)
                pin.transform.localPosition = new Vector3(position.Value.x, position.Value.y, -1.1f);
        }

        private void OnPartnerDisconnect(ushort _)
        {
            PartnerScene = null;
            PartnerShadeScene = null;
            PartnerShadeId = 0;
            _shadeSeqGate.Reset();
            _locallyClearedShadeId = 0;
            _partnerMapPosition = null;
            _shadeMapPosition = null;
            _groundPosition = null;
            DestroyPins();
        }

        private void DestroyPins()
        {
            if (_echo) Destroy(_echo.gameObject);
            _echo = null;
            if (_partnerPin) Destroy(_partnerPin.gameObject);
            if (_shadePin) Destroy(_shadePin.gameObject);
            _partnerPin = null;
            _shadePin = null;
            _map = null;
        }

        private void OnDestroy()
        {
            On.GameMap.WorldMap -= OnWorldMap;
            On.GameMap.CloseQuickMap -= OnCloseMap;
            if (_transport != null)
                _transport.OnPartnerDisconnected -= OnPartnerDisconnect;
            DestroyPins();
        }
    }
}
