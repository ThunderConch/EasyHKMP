using CoopText = Hkmp.Ui.CoopText;
using UnityEngine;

namespace EasyHKMP.HybridCoop.Revive
{
    /// <summary>
    /// 빈사 상태 연출(갈라진 가면, 영혼 피프)을 관리하며,
    /// 텍스트 안내 문구는 세션 최초 1회에만 짧게 표시해 전투 몰입을 유지합니다.
    /// </summary>
    public class ReviveGaugeUI : MonoBehaviour
    {
        private static bool _shownLocalHint;
        private static bool _shownPartnerHint;

        private Transform _remotePartnerTransform;
        private FallenMask _local, _remote;
        private MaskRattle _rattle;
        private bool _partnerDowned;
        private int _partnerRemainingHits;
        private int _partnerMaxHits;
        private float _localHintUntil;
        private float _partnerHintUntil;
        private bool _wasLocalDowned;

        private void Awake() => _rattle = gameObject.AddComponent<MaskRattle>();
        internal void Fracture() => _rattle.Fracture();
        internal void Release() => _rattle.Release();

        internal bool Covers(Transform root) =>
            (_local && _local.Covers(root)) || (_remote && _remote.Covers(root));

        internal void Rattle(bool partner, bool last)
        {
            _rattle.Strike(last);
            var pose = partner ? _remote : _local;
            if (pose) pose.Knock(last);
        }

        private void LateUpdate()
        {
            var hero = HeroController.SilentInstance;
            var downed = Core.HybridCoopManager.Instance?.Downed;
            bool localDown = downed != null && downed.IsDowned;
            if (localDown && !_wasLocalDowned && !_shownLocalHint)
            {
                _shownLocalHint = true;
                _localHintUntil = Time.unscaledTime + 2.8f;
            }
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
            if (downed && !_partnerDowned && !_shownPartnerHint)
            {
                _shownPartnerHint = true;
                _partnerHintUntil = Time.unscaledTime + 3.2f;
            }
            _partnerDowned = downed;
            _partnerMaxHits = downCount > 0 ? DownedController.HitsForDown(downCount) : 0;
            _partnerRemainingHits = remainingHits;
        }

        private void OnGUI()
        {
            var cam = Camera.main;
            if (cam == null) return;

            var downedCtrl = Core.HybridCoopManager.Instance?.Downed;
            if (downedCtrl != null && downedCtrl.IsDowned && HeroController.SilentInstance != null &&
                Time.unscaledTime < _localHintUntil)
            {
                DrawHintOver(cam, HeroController.SilentInstance.transform.position + Vector3.up * 2.1f,
                    CoopText.Pick("Downed · Partner can strike to revive", "빈사 · 동료의 대못으로 부활"));
            }

            if (_partnerDowned && _remotePartnerTransform != null && Time.unscaledTime < _partnerHintUntil)
            {
                DrawHintOver(cam, _remotePartnerTransform.position + Vector3.up * 2.1f,
                    CoopText.Pick("Strike with nail or spell to revive", "대못·주문으로 타격해 구출"));
            }
        }

        private static void DrawHintOver(Camera cam, Vector3 worldPos, string label)
        {
            Vector3 screenPos = cam.WorldToScreenPoint(worldPos);
            if (screenPos.z < 0) return;

            float width = 220f * Hkmp.Ui.CoopHud.Scale;
            float height = 28f * Hkmp.Ui.CoopHud.Scale;
            float guiX = screenPos.x - width * 0.5f;
            float guiY = Screen.height - screenPos.y - 46f * Hkmp.Ui.CoopHud.Scale;

            Hkmp.Ui.CoopHud.Box(new Rect(guiX, guiY, width, height), label);
        }
    }
}
