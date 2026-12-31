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
        private const float GamepadConfirmHoldSeconds = 0.60f;
        private bool _visible;
        internal bool IsVisible => _visible;
        private int _openedFrame = -1;
        private string _description;
        private float _remainingSeconds;
        private float _timeoutSeconds;
        private float _shownAt;
        private float _gamepadAcceptHold;
        private bool _gamepadWasHeldOnOpen;
        private Action _onAccept;
        private Action _onDecline;
        private string _outcomeText;
        private float _outcomeUntil;

        internal void ShowOutcome(string text)
        {
            _outcomeText = text;
            _outcomeUntil = Time.unscaledTime + 2.4f;
        }

        public void ShowVote(string description, float timeoutSeconds, Action onAccept, Action onDecline)
        {
            _description = description;
            _remainingSeconds = timeoutSeconds;
            _timeoutSeconds = Mathf.Max(1f, timeoutSeconds);
            _shownAt = Time.unscaledTime;
            _gamepadAcceptHold = 0f;
            _gamepadWasHeldOnOpen = Core.CoopInput.IsVoteAcceptGamepadHeld();
            _onAccept = onAccept;
            _onDecline = onDecline;
            _visible = true;
            _openedFrame = Time.frameCount;
            Core.NativeFx.PlayBeaconChime(urgent: false);
        }

        public void Hide()
        {
            _visible = false;
            _gamepadAcceptHold = 0f;
            _gamepadWasHeldOnOpen = false;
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
            // Require a fresh press on a frame after the irreversible vote prompt opened.
            if (Time.frameCount <= _openedFrame) return;
            var cfg = manager?.Config;
            KeyCode acceptKey = cfg != null ? cfg.AcceptKey : KeyCode.Y;
            KeyCode declineKey = cfg != null ? cfg.DeclineKey : KeyCode.N;

            // Keyboard uses Y (distinct from Carry G). Gamepad requires a deliberate 0.60s hold of Up+QuickMap
            // so a quick Carry tap can NEVER accidentally confirm an irreversible NPC branch (5-11).
            bool accepted = Core.CoopInput.IsVoteAcceptKeyPressed(acceptKey);
            if (!accepted)
            {
                bool gpHeld = Core.CoopInput.IsVoteAcceptGamepadHeld();
                if (!gpHeld)
                {
                    _gamepadWasHeldOnOpen = false;
                    _gamepadAcceptHold = 0f;
                }
                else if (!_gamepadWasHeldOnOpen)
                {
                    _gamepadAcceptHold += Time.unscaledDeltaTime;
                    if (_gamepadAcceptHold >= GamepadConfirmHoldSeconds)
                        accepted = true;
                }
            }

            if (accepted)
            {
                Core.CoopInput.ConsumeAccept();
                _gamepadAcceptHold = 0f;
                _visible = false;
                _onAccept?.Invoke();
            }
            else if (Core.CoopInput.DeclinePressed(declineKey))
            {
                Core.CoopInput.ConsumeDecline();
                _gamepadAcceptHold = 0f;
                _visible = false;
                _onDecline?.Invoke();
            }
        }

        private void OnGUI()
        {
            if (!_visible)
            {
                if (!string.IsNullOrEmpty(_outcomeText) && Time.unscaledTime < _outcomeUntil)
                {
                    float age = 2.4f - (_outcomeUntil - Time.unscaledTime);
                    Hkmp.Ui.CoopHud.Whisper(_outcomeText, age);
                }
                return;
            }
            float elapsed = Time.unscaledTime - _shownAt;
            float urgency = 1f - Mathf.Clamp01(_remainingSeconds / _timeoutSeconds);
            float s = Hkmp.Ui.CoopHud.Scale;
            float yOffset = Core.HybridCoopManager.Instance?.BossSummonUI?.IsVisible == true ? 82f * s : 38f * s;
            Hkmp.Ui.CoopHud.Beacon(new Vector2(Screen.width * 0.5f - 110f * s, yOffset), elapsed, urgency, _description, captionLeft: false);

            var cfg = Core.HybridCoopManager.Instance?.Config;
            KeyCode acc = cfg?.AcceptKey ?? KeyCode.Y;
            KeyCode dec = cfg?.DeclineKey ?? KeyCode.N;
            if (Core.HybridCoopManager.Instance?.BossSummonUI?.IsVisible != true)
            {
                if (_gamepadAcceptHold > 0.02f)
                {
                    int pct = Mathf.Clamp(Mathf.RoundToInt(_gamepadAcceptHold / GamepadConfirmHoldSeconds * 100f), 1, 100);
                    Hkmp.Ui.CoopHud.Whisper(
                        Hkmp.Ui.CoopText.Pick($"Confirming decision... {pct}%", $"결정 동의 중... {pct}%"), 0.5f);
                }
                else
                {
                    Hkmp.Ui.CoopHud.DelayedWhisper(
                        Hkmp.Ui.CoopText.Pick($"[{acc} / Hold ↑+Map] Accept  ·  [{dec} / ↓+Map] Decline",
                            $"[{acc} / ↑+지도 길게] 동의  ·  [{dec} / ↓+지도] 거절"),
                        elapsed, 1.2f);
                }
            }
        }
    }
}
