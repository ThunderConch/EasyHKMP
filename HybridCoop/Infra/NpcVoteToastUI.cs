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
        private float _timeoutSeconds;
        private float _shownAt;
        private Action _onAccept;
        private Action _onDecline;

        /// <summary>Displays a timed choice and treats expiry as a decline.</summary>
        public void ShowVote(string description, float timeoutSeconds, Action onAccept, Action onDecline)
        {
            _description = description;
            _remainingSeconds = timeoutSeconds;
            _timeoutSeconds = Mathf.Max(1f, timeoutSeconds);
            _shownAt = Time.unscaledTime;
            _onAccept = onAccept;
            _onDecline = onDecline;
            _visible = true;
            Core.NativeFx.PlayBeaconChime(urgent: false);
        }

        /// <summary>Dismisses the prompt and releases its callbacks without selecting a choice.</summary>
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
            float elapsed = Time.unscaledTime - _shownAt;
            float urgency = 1f - Mathf.Clamp01(_remainingSeconds / _timeoutSeconds);
            float s = Hkmp.Ui.CoopHud.Scale;
            Hkmp.Ui.CoopHud.Beacon(new Vector2(Screen.width * 0.5f - 110f * s, 38f * s), elapsed, urgency, _description, captionLeft: false);

            var cfg = Core.HybridCoopManager.Instance?.Config;
            KeyCode acc = cfg?.AcceptKey ?? KeyCode.Y;
            KeyCode dec = cfg?.DeclineKey ?? KeyCode.N;
            Hkmp.Ui.CoopHud.DelayedWhisper(
                Hkmp.Ui.CoopText.Pick($"[{acc} / ↑+Map] Accept  ·  [{dec} / ↓+Map] Decline",
                    $"[{acc} / ↑+지도] 동의  ·  [{dec} / ↓+지도] 거절"),
                elapsed, 3.5f);
        }
    }
}
