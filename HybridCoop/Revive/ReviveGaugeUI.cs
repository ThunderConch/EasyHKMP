using CoopText = Hkmp.Ui.CoopText;
using UnityEngine;

namespace EasyHKMP.HybridCoop.Revive
{
    /// <summary>
    /// 빈사 상태 연출(갈라진 가면, 영혼 피프)을 관리합니다.
    /// 즉각 텍스트를 띄우지 않고 가면·피프의 반짝임으로 먼저 알린 뒤,
    /// 일정 시간 행동이 없을 때만 할로우 나이트 집중 튜토리얼처럼 서서히 속삭임 문구를 띄웁니다.
    /// </summary>
    public class ReviveGaugeUI : MonoBehaviour
    {
        private static bool _learnedRescue;
        private static bool _learnedDowned;

        private Transform _remotePartnerTransform;
        private FallenMask _local, _remote;
        private MaskRattle _rattle;
        private bool _partnerDowned;
        private int _partnerRemainingHits;
        private int _partnerMaxHits;
        private float _localDownedAt;
        private float _partnerDownedAt;
        private bool _wasLocalDowned;

        private void Awake() => _rattle = gameObject.AddComponent<MaskRattle>();
        internal void Fracture() => _rattle.Fracture();
        internal void Release() => _rattle.Release();

        internal bool Covers(Transform root) =>
            (_local && _local.Covers(root)) || (_remote && _remote.Covers(root));

        internal void Rattle(bool partner, bool last, bool isStrike = true)
        {
            if (partner && isStrike) _learnedRescue = true;
            _rattle.Strike(last);
            var pose = partner ? _remote : _local;
            if (pose) pose.Knock(last);
        }

        private void LateUpdate()
        {
            var hero = HeroController.SilentInstance;
            var downed = Core.HybridCoopManager.Instance?.Downed;
            bool localDown = downed != null && downed.IsDowned;
            if (localDown && !_wasLocalDowned) _localDownedAt = Time.unscaledTime;
            if (!localDown && _wasLocalDowned) _learnedDowned = true;
            _wasLocalDowned = localDown;

            FallenMask.Sync(ref _local, hero ? hero.transform : null, localDown,
                localDown ? downed.RemainingHits : 0, localDown ? downed.MaxHitsForCurrentDown : 0);
            FallenMask.Sync(ref _remote, _remotePartnerTransform, _partnerDowned,
                _partnerDowned ? _partnerRemainingHits : 0, _partnerDowned ? _partnerMaxHits : 0);
        }

        private void OnDisable()
        {
            FallenMask.Sync(ref _local, null, false);
            FallenMask.Sync(ref _remote, null, false);
        }

        public void SetRemotePartner(Transform partnerTransform)
        {
            _remotePartnerTransform = partnerTransform;
        }

        public void UpdatePartnerGauge(bool downed, int downCount, int remainingHits)
        {
            if (downed && !_partnerDowned) _partnerDownedAt = Time.unscaledTime;
            _partnerDowned = downed;
            _partnerMaxHits = downed && downCount == 0 ? 1 : (downCount > 0 ? DownedController.HitsForDown(downCount) : 0);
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
                        CoopText.Pick("Strike with your nail to awaken", "대못으로 타격해 깨우기"),
                        Time.unscaledTime - _partnerDownedAt, 4.0f);
                    return;
                }
                if (!_learnedRescue)
                {
                    Hkmp.Ui.CoopHud.DelayedWhisper(
                        CoopText.Pick("Strike with nail or spell to revive", "대못·주문으로 타격해 구출"),
                        Time.unscaledTime - _partnerDownedAt, 3.5f);
                    return;
                }
            }

            if (downedCtrl != null && downedCtrl.IsDowned && HeroController.SilentInstance != null)
            {
                if (downedCtrl.IsAwakening)
                {
                    Hkmp.Ui.CoopHud.DelayedWhisper(
                        CoopText.Pick("Awaiting partner's nail", "동료의 대못을 기다리는 중"),
                        Time.unscaledTime - _localDownedAt, 5.0f);
                }
                else if (!_learnedDowned)
                {
                    Hkmp.Ui.CoopHud.DelayedWhisper(
                        CoopText.Pick("Partner can strike to revive", "동료의 대못으로 부활"),
                        Time.unscaledTime - _localDownedAt, 4.5f);
                }
            }
        }
    }
}
