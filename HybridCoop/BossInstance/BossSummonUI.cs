using System;
using UnityEngine;

namespace EasyHKMP.HybridCoop.BossInstance
{
    /// <summary>
    /// 보스방 합류 요청 15초 비차단형 카운트다운 배너 UI.
    /// </summary>
    public class BossSummonUI : MonoBehaviour
    {
        private bool _visible;
        private string _bossSceneName;
        private float _remainingSeconds;
        private Action _onAccept;
        private Action _onDecline;

        internal bool IsVisible => _visible;

        public void ShowRequest(string bossSceneName, float timeoutSeconds, Action onAccept, Action onDecline)
        {
            _bossSceneName = bossSceneName;
            _remainingSeconds = timeoutSeconds;
            _onAccept = onAccept;
            _onDecline = onDecline;
            _visible = true;
        }

        public void Hide()
        {
            _visible = false;
            _onAccept = null;
            _onDecline = null;
        }

        private void Update()
        {
            if (!_visible) return;

            _remainingSeconds -= Time.unscaledDeltaTime;
            if (_remainingSeconds <= 0f)
            {
                _visible = false;
                _onDecline?.Invoke();
                return;
            }

            var cfg = Core.HybridCoopManager.Instance?.Config;
            KeyCode acceptKey = cfg != null ? cfg.AcceptKey : KeyCode.Y;
            KeyCode declineKey = cfg != null ? cfg.DeclineKey : KeyCode.N;

            if (Input.GetKeyDown(acceptKey))
            {
                _visible = false;
                _onAccept?.Invoke();
            }
            else if (Input.GetKeyDown(declineKey))
            {
                _visible = false;
                _onDecline?.Invoke();
            }
        }

        private void OnGUI()
        {
            if (!_visible) return;
            var cfg = Core.HybridCoopManager.Instance?.Config;
            GUI.Box(new Rect(Screen.width - 330f, 20f, 310f, 70f),
                $"[보스전 합류 요청] {_bossSceneName}\n" +
                $"무료 동시 입장 ([{cfg?.AcceptKey ?? KeyCode.Y}] 수락 / [{cfg?.DeclineKey ?? KeyCode.N}] 거절)\n" +
                $"남은 시간: {Mathf.CeilToInt(_remainingSeconds)}초");
        }
    }
}
