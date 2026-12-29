using System;
using UnityEngine;

namespace EasyHKMP.HybridCoop.Infra
{
    /// <summary>
    /// [파트 4] NPC 분기 선택지 30초 비차단형(Non-blocking) 토스트 배너 UI.
    /// 전투·점프 조작을 전혀 방해하지 않습니다.
    /// </summary>
    public class NpcVoteToastUI : MonoBehaviour
    {
        private bool _visible;
        private string _description;
        private float _remainingSeconds;
        private Action _onAccept;
        private Action _onDecline;

        public void ShowVote(string description, float timeoutSeconds, Action onAccept, Action onDecline)
        {
            _description = description;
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

            var manager = Core.HybridCoopManager.Instance;
            if (manager?.BossSummonUI?.IsVisible == true) return;
            var cfg = manager?.Config;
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
            Hkmp.Ui.CoopHud.Box(new Rect(Screen.width * 0.5f - 170f, 24f, 340f, 70f),
                !Hkmp.Ui.CoopText.Korean
                    ? $"NPC decision\n{_description}\n[{cfg?.AcceptKey ?? KeyCode.Y}] Accept / [{cfg?.DeclineKey ?? KeyCode.N}] Decline ({Mathf.CeilToInt(_remainingSeconds)}s)"
                    : $"[NPC 분기 동의 요청]\n{_description}\n" +
                $"[{cfg?.AcceptKey ?? KeyCode.Y}] 동의 / [{cfg?.DeclineKey ?? KeyCode.N}] 거절 (남은 시간: {Mathf.CeilToInt(_remainingSeconds)}초)");
        }
    }
}
