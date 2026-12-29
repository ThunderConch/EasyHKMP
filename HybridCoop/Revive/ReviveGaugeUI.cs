using CoopText = Hkmp.Ui.CoopText;
using UnityEngine;

namespace EasyHKMP.HybridCoop.Revive
{
    /// <summary>
    /// 빈사 상태 캐릭터 머리 위에 남은 타수 블록(3/6/9/12)을 표시하는 경량 월드 스페이스 UI.
    /// 외부 AssetBundle 없이 OnGUI로 즉시 동작합니다.
    /// </summary>
    public class ReviveGaugeUI : MonoBehaviour
    {
        private Transform _remotePartnerTransform;
        private FallenMask _local, _remote;
        private MaskRattle _rattle;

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
            FallenMask.Sync(ref _local, hero ? hero.transform : null, downed != null && downed.IsDowned);
            FallenMask.Sync(ref _remote, _remotePartnerTransform, _partnerDowned);
        }

        private void OnDisable()
        {
            FallenMask.Sync(ref _local, null, false);
            FallenMask.Sync(ref _remote, null, false);
        }
        private bool _partnerDowned;
        private int _partnerRemainingHits;
        private int _partnerMaxHits;

        public void SetRemotePartner(Transform partnerTransform)
        {
            _remotePartnerTransform = partnerTransform;
        }

        public void UpdatePartnerGauge(bool downed, int downCount, int remainingHits)
        {
            _partnerDowned = downed;
            _partnerMaxHits = Mathf.Min(downCount * 3, 12);
            _partnerRemainingHits = remainingHits;
        }

        private void OnGUI()
        {
            var cam = Camera.main;
            if (cam == null) return;

            var downedCtrl = Core.HybridCoopManager.Instance?.Downed;
            if (downedCtrl != null && downedCtrl.IsDowned && HeroController.SilentInstance != null)
            {
                DrawGaugeOver(cam, HeroController.SilentInstance.transform.position + Vector3.up * 2.16f,
                    downedCtrl.RemainingHits, downedCtrl.MaxHitsForCurrentDown, CoopText.Pick("Downed · Waiting for rescue", "빈사  ·  구출 대기"));
            }

            if (_partnerDowned && _remotePartnerTransform != null)
            {
                DrawGaugeOver(cam, _remotePartnerTransform.position + Vector3.up * 2.16f,
                    _partnerRemainingHits, _partnerMaxHits, CoopText.Pick("Strike with your nail to revive!", "빈사  ·  대못으로 구출"));
            }
        }

        private void DrawGaugeOver(Camera cam, Vector3 worldPos, int remaining, int maxHits, string label)
        {
            if (maxHits <= 0) return;
            Vector3 screenPos = cam.WorldToScreenPoint(worldPos);
            if (screenPos.z < 0) return;

            float guiX = screenPos.x - 60f;
            float guiY = Screen.height - screenPos.y - 56f * Hkmp.Ui.CoopHud.Scale;

            Hkmp.Ui.CoopHud.Box(new Rect(guiX, guiY, 120f, 36f), $"{label}\n[{remaining} / {maxHits} {CoopText.Pick("hits", "타")}]");
        }
    }
}
