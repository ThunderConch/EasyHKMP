using EasyHKMP.HybridCoop.BossInstance;
using EasyHKMP.HybridCoop.Revive;
using Hkmp.Api.Client;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace EasyHKMP.HybridCoop.Core;

internal sealed class HybridCoopGameBridge : MonoBehaviour {
    private HybridCoopManager _coop;
    private EasyHKMPTransportAdapter _adapter;
    private GameObject _partnerObject;
    private RemoteDownedHitbox _hitbox;
    private tk2dBaseSprite _partnerSprite;
    private SpriteRenderer _partnerRenderer;
    private Color _originalSpriteTint;
    private Color _originalRendererTint;
    private bool? _fieldGhost;
    private bool _partnerDowned;
    private int _downCount;
    private int _remainingHits;
    private float _nextStyleCheck;

    internal void Initialize(HybridCoopManager coop, EasyHKMPTransportAdapter adapter) {
        _coop = coop;
        _adapter = adapter;
        adapter.ClientManager.PlayerEnterSceneEvent += OnPlayerEnterScene;
        adapter.ClientManager.PlayerLeaveSceneEvent += OnPlayerLeaveScene;
        adapter.OnPartnerConnected += OnPartnerConnected;
        adapter.OnPartnerDisconnected += OnPartnerDisconnected;
        coop.Downed.OnPartnerDownStateChanged += OnPartnerDownState;
        UnitySceneManager.activeSceneChanged += OnSceneChanged;
    }

    private void OnPartnerConnected(ushort id) => OnPlayerEnterScene(_adapter.ClientManager.GetPlayer(id));

    private void OnPlayerEnterScene(IClientPlayer player) {
        if (player == null || !_adapter.IsConnected || player.Id != _adapter.PartnerPlayerId ||
            !player.IsInLocalScene || !player.PlayerObject || player.PlayerObject == _partnerObject) return;

        DetachPartner();
        _partnerObject = player.PlayerObject;
        if (_partnerObject.TryGetComponent(out _partnerSprite)) _originalSpriteTint = _partnerSprite.color;
        if (_partnerObject.TryGetComponent(out _partnerRenderer)) _originalRendererTint = _partnerRenderer.color;
        var target = new GameObject("HybridCoop Revive Target");
        target.transform.SetParent(_partnerObject.transform, false);
        _hitbox = target.AddComponent<RemoteDownedHitbox>();
        _hitbox.Setup(player.Id, _coop.Router);
        _hitbox.SetDownedState(_partnerDowned);
        _coop.ReviveUI.SetRemotePartner(_partnerObject.transform);
        _coop.ReviveUI.UpdatePartnerGauge(_partnerDowned, _downCount, _remainingHits);
        RefreshStyle();
    }

    private void OnPlayerLeaveScene(IClientPlayer player) {
        if (player?.Id == _adapter.PartnerPlayerId) DetachPartner();
    }

    private void OnPartnerDisconnected(ushort id) {
        ClearDownState();
        DetachPartner();
    }

    private void OnSceneChanged(Scene previous, Scene next) {
        ClearDownState();
        DetachPartner();
    }

    private void OnPartnerDownState(ushort id, bool downed, int downCount, int remainingHits) {
        if (!_adapter.IsConnected || id != _adapter.PartnerPlayerId) return;

        _partnerDowned = downed;
        _downCount = downCount;
        _remainingHits = remainingHits;
        if (_hitbox) _hitbox.SetDownedState(downed);
        _coop.ReviveUI.UpdatePartnerGauge(downed, downCount, remainingHits);
    }

    private void Update() {
        if (!_partnerObject || Time.unscaledTime < _nextStyleCheck) return;
        _nextStyleCheck = Time.unscaledTime + 0.25f;
        RefreshStyle();
    }

    private void RefreshStyle() {
        bool fieldGhost = !BossArenaDetector.IsReviveRuleScene();
        if (_fieldGhost == fieldGhost) return;

        VisualClarityPatcher.ApplyPartnerGhostStyle(_partnerObject, fieldGhost);
        _fieldGhost = fieldGhost;
    }

    private void ClearDownState() {
        _partnerDowned = false;
        _downCount = 0;
        _remainingHits = 0;
    }

    private void RestoreColors() {
        if (_partnerSprite) _partnerSprite.color = _originalSpriteTint;
        if (_partnerRenderer) _partnerRenderer.color = _originalRendererTint;
        _partnerSprite = null;
        _partnerRenderer = null;
        _fieldGhost = null;
    }

    private void DetachPartner() {
        if (_hitbox) {
            _hitbox.SetDownedState(false);
            _hitbox.gameObject.SetActive(false);
            Destroy(_hitbox.gameObject);
        }

        RestoreColors();
        _partnerObject = null;
        _hitbox = null;
        if (_coop.ReviveUI) _coop.ReviveUI.SetRemotePartner(null);
    }

    internal void Dispose() {
        _adapter.ClientManager.PlayerEnterSceneEvent -= OnPlayerEnterScene;
        _adapter.ClientManager.PlayerLeaveSceneEvent -= OnPlayerLeaveScene;
        _adapter.OnPartnerConnected -= OnPartnerConnected;
        _adapter.OnPartnerDisconnected -= OnPartnerDisconnected;
        _coop.Downed.OnPartnerDownStateChanged -= OnPartnerDownState;
        UnitySceneManager.activeSceneChanged -= OnSceneChanged;
        DetachPartner();
    }
}
