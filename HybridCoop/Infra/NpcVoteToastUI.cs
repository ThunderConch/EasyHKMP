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

            if (Core.CoopInput.AcceptPressed(acceptKey))
            {
                _visible = false;
                _onAccept?.Invoke();
            }
            else if (Core.CoopInput.DeclinePressed(declineKey))
            {
                _visible = false;
                _onDecline?.Invoke();
            }
        }

        private void OnGUI()
        {
            if (!_visible) return;
            var cfg = Core.HybridCoopManager.Instance?.Config;
            KeyCode acc = cfg?.AcceptKey ?? KeyCode.Y;
            KeyCode dec = cfg?.DeclineKey ?? KeyCode.N;
            Hkmp.Ui.CoopHud.Box(new Rect(Screen.width * 0.5f - 170f, 24f, 340f, 70f),
                !Hkmp.Ui.CoopText.Korean
                    ? $"{_description}  ({Mathf.CeilToInt(_remainingSeconds)}s)\n[{acc} / ↑+Map] Accept  ·  [{dec} / ↓+Map] Decline"
                    : $"{_description}  ({Mathf.CeilToInt(_remainingSeconds)}초)\n[{acc} / ↑+지도] 동의  ·  [{dec} / ↓+지도] 거절");
        }
    }
}
