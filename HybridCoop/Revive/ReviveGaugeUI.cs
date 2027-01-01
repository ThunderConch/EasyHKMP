using CoopText = Hkmp.Ui.CoopText;
using UnityEngine;

namespace EasyHKMP.HybridCoop.Revive
{
    /// <summary>
    /// 빈사 상태 연출(갈라진 껍질, 빠져나온 그림자, 영혼 회귀, 어둠 속 다가오는 빛)을 총괄합니다.
    /// </summary>
    public class ReviveGaugeUI : MonoBehaviour
    {
        private static bool _learnedRescue;
        private static bool _learnedDowned;

        private Transform _remotePartnerTransform;
        private FallenMask _local, _remote;
        private MaskRattle _rattle;
        private ReviveShade _partnerShade;
        private uint _partnerShadeEpisode;
        private bool _partnerDowned;
        private int _partnerDownCount;
        private int _partnerRemainingHits;
        private int _partnerMaxHits;
        private float _localDownedAt;
        private float _partnerDownedAt;
        private bool _wasLocalDowned;

        internal bool HasPartnerShade => _partnerShade != null;

        private void Awake()
        {
            _rattle = gameObject.AddComponent<MaskRattle>();
            gameObject.AddComponent<AwakeningOverlay>();
        }

        internal void Fracture(bool localHit = false) => _rattle.Fracture(localHit);
        internal void Release() => _rattle.Release();
        internal void FinishLocalReveal() => _local?.FinishRevealNow();

        internal bool Covers(Transform root) =>
            (_local && _local.Covers(root)) || (_remote && _remote.Covers(root));

        internal void Rattle(bool partner, bool last, bool isStrike = true)
        {
            if (partner && isStrike) _learnedRescue = true;
            _rattle.Strike(last);
            var pose = partner ? _remote : _local;
            if (pose) pose.Knock(last);

            if (last && partner && _partnerShade)
            {
                _partnerShade.DefeatAndReturnSoul();
                _partnerShade = null;
                _partnerShadeEpisode = 0;
            }
        }

        private void LateUpdate()
        {
            var hero = HeroController.SilentInstance;
            var coop = Core.HybridCoopManager.Instance;
            var downed = coop?.Downed;
            bool localDown = downed != null && downed.IsDowned;
            if (localDown && !_wasLocalDowned) _localDownedAt = Time.unscaledTime;
            if (!localDown && _wasLocalDowned) _learnedDowned = true;
            _wasLocalDowned = localDown;

            SyncPartnerShade(coop, downed);

            FallenMask.Sync(ref _local, hero ? hero.transform : null, localDown,
                localDown ? downed.RemainingHits : 0, localDown ? downed.MaxHitsForCurrentDown : 0,
                arriving: localDown && downed.IsReviveArriving);
            // When the partner's escaped Shade is active, the Shade displays the Soul pips above itself.
            FallenMask.Sync(ref _remote, _remotePartnerTransform, _partnerDowned,
                _partnerDowned && !_partnerShade ? _partnerRemainingHits : 0,
                _partnerDowned && !_partnerShade ? _partnerMaxHits : 0,
                arriving: false);
        }

        private void SyncPartnerShade(Core.HybridCoopManager coop, DownedController downed)
        {
            bool shouldExist = _partnerDowned && _remotePartnerTransform &&
                _remotePartnerTransform.gameObject.activeInHierarchy &&
                coop != null && downed != null && !downed.IsDowned;

            if (!shouldExist)
            {
                ClearPartnerShade();
                return;
            }

            // S10: If a newer partner down episode arrived before the previous Revived packet cleared
            // the old ReviveShade, immediately destroy and respawn the Shade bound to the new episode.
            if (_partnerShadeEpisode != 0 && _partnerShadeEpisode != downed.PartnerDownEpisode)
            {
                ClearPartnerShade();
                _partnerDownedAt = Time.unscaledTime;
                _partnerMaxHits = Mathf.Max(1, _partnerRemainingHits);
            }

            if (!_partnerShade && _remotePartnerTransform.TryGetComponent<Renderer>(out var body))
            {
                bool awakening = downed.IsPartnerAwakening;
                bool isBoss = !awakening && downed.IsBossReviveContext(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
                _partnerShadeEpisode = downed.PartnerDownEpisode;
                _partnerShade = ReviveShade.Spawn(
                    coop.Transport.PartnerPlayerId,
                    coop.Router,
                    _remotePartnerTransform,
                    body,
                    awakening,
                    isBoss,
                    _partnerDownCount,
                    _partnerRemainingHits,
                    _partnerMaxHits,
                    downed.PartnerDownEpisode);
            }
            else if (_partnerShade)
            {
                _partnerShade.UpdateProgress(_partnerRemainingHits, _partnerMaxHits);
            }
        }

        private void ClearPartnerShade()
        {
            if (_partnerShade) _partnerShade.Retire();
            _partnerShade = null;
            _partnerShadeEpisode = 0;
        }

        private void OnDisable()
        {
            ClearPartnerShade();
            FallenMask.Sync(ref _local, null, false);
            FallenMask.Sync(ref _remote, null, false);
        }

        /// <summary>Sets the partner transform used to position rescue effects.</summary>
        public void SetRemotePartner(Transform partnerTransform)
        {
            _remotePartnerTransform = partnerTransform;
        }

        /// <summary>Captures the initial rescue requirement on entry and tracks remaining damage until recovery.</summary>
        public void UpdatePartnerGauge(bool downed, int downCount, int remainingHits)
        {
            if (downed && !_partnerDowned)
            {
                _partnerDownedAt = Time.unscaledTime;
                _partnerMaxHits = Mathf.Max(1, remainingHits);
            }
            if (!downed)
            {
                ClearPartnerShade();
                _partnerMaxHits = 0;
            }
            _partnerDowned = downed;
            _partnerDownCount = downCount;
            _partnerRemainingHits = remainingHits;
        }

        private void OnGUI()
        {
            var downedCtrl = Core.HybridCoopManager.Instance?.Downed;
            if (_partnerDowned && _remotePartnerTransform != null)
            {
                if (downedCtrl?.IsPartnerAwakening == true)
                {
                    Hkmp.Ui.CoopHud.DelayedWhisper(
                        CoopText.Pick("Subdue the Shade with your nail", "대못으로 그림자를 제압하세요"),
                        Time.unscaledTime - _partnerDownedAt, 5.5f);
                    return;
                }
                if (!_learnedRescue)
                {
                    Hkmp.Ui.CoopHud.DelayedWhisper(
                        CoopText.Pick("Subdue partner's Shade to revive", "동료의 그림자를 제압해 부활"),
                        Time.unscaledTime - _partnerDownedAt, 3.8f);
                    return;
                }
            }

            if (downedCtrl != null && downedCtrl.IsDowned && HeroController.SilentInstance != null && !downedCtrl.IsAwakening && !_learnedDowned)
            {
                Hkmp.Ui.CoopHud.DelayedWhisper(
                    CoopText.Pick("Move your shell to choose a safe spot", "껍질을 옮겨 안전한 부활 위치를 잡으세요"),
                    Time.unscaledTime - _localDownedAt, 4.5f);
            }
        }
    }
}
