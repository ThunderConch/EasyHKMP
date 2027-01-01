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
        private float _timeoutSeconds;
        private float _shownAt;
        private Core.CoopInput.SummonAcceptGate _acceptGate;
        private Action _onAccept;
        private Action _onDecline;

        internal bool IsVisible => _visible;

        /// <summary>Displays an incoming invitation and invokes the decline callback when its unscaled countdown expires.</summary>
        public void ShowRequest(string bossSceneName, float timeoutSeconds, Action onAccept, Action onDecline)
        {
            _bossSceneName = RegionName(bossSceneName);
            _remainingSeconds = timeoutSeconds;
            _timeoutSeconds = Mathf.Max(1f, timeoutSeconds);
            _shownAt = Time.unscaledTime;
            _acceptGate = default;
            _onAccept = onAccept;
            _onDecline = onDecline;
            _visible = true;
            Core.NativeFx.PlayBeaconChime(urgent: true);
        }

        private static string RegionName(string scene)
        {
            if (scene == "Room_Final_Boss_Core") return Hkmp.Ui.CoopText.Pick("Black Egg Temple", "검은 알 사원");
            if (scene?.StartsWith("Deepnest_East_") == true) return Hkmp.Ui.CoopText.Pick("Kingdom’s Edge", "왕국의 끝자락");
            return (scene ?? "").Split('_')[0] switch
            {
                "Crossroads" => Hkmp.Ui.CoopText.Pick("Crossroads", "교차로"),
                "Fungus1" => Hkmp.Ui.CoopText.Pick("Greenpath", "녹색 거리"),
                "Fungus2" => Hkmp.Ui.CoopText.Pick("Fungal Wastes", "버섯 황무지"),
                "Fungus3" => Hkmp.Ui.CoopText.Pick("Fog Canyon / Gardens", "안개 협곡 / 정원"),
                "Ruins1" or "Ruins2" => Hkmp.Ui.CoopText.Pick("City of Tears", "눈물의 도시"),
                "Waterways" => Hkmp.Ui.CoopText.Pick("Royal Waterways", "왕도의 수로"),
                "Deepnest" => Hkmp.Ui.CoopText.Pick("Deepnest", "깊은둥지"),
                "Mines" => Hkmp.Ui.CoopText.Pick("Crystal Peak", "수정 봉우리"),
                "Hive" => Hkmp.Ui.CoopText.Pick("The Hive", "벌집"),
                "Abyss" => Hkmp.Ui.CoopText.Pick("Ancient Basin", "고대의 분지"),
                "Cliffs" => Hkmp.Ui.CoopText.Pick("Howling Cliffs", "울부짖는 벼랑"),
                "RestingGrounds" => Hkmp.Ui.CoopText.Pick("Resting Grounds", "안식의 땅"),
                "Grimm" => Hkmp.Ui.CoopText.Pick("Grimm’s Tent", "그림의 천막"),
                "GG" => Hkmp.Ui.CoopText.Pick("Godhome", "신들의 고향"),
                _ => Hkmp.Ui.CoopText.Pick("Boss arena", "보스방")
            };
        }

        /// <summary>Dismisses the invitation and releases both callbacks without sending a response.</summary>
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

            if (_acceptGate.TryAccept(acceptKey))
            {
                Core.CoopInput.ConsumeAccept();
                _visible = false;
                _onAccept?.Invoke();
            }
            else if (Core.CoopInput.DeclinePressed(declineKey))
            {
                Core.CoopInput.ConsumeDecline();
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
            Hkmp.Ui.CoopHud.Beacon(new Vector2(Screen.width - 36f * s, 38f * s), elapsed, urgency, _bossSceneName, captionLeft: true);

            var cfg = Core.HybridCoopManager.Instance?.Config;
            KeyCode acc = cfg?.AcceptKey ?? KeyCode.Y;
            KeyCode dec = cfg?.DeclineKey ?? KeyCode.N;
            Hkmp.Ui.CoopHud.DelayedWhisper(
                Hkmp.Ui.CoopText.Pick($"[{acc} / ↑+Map] Join boss  ·  [{dec} / ↓+Map] Decline",
                    $"[{acc} / ↑+지도] 보스 합류  ·  [{dec} / ↓+지도] 거절"),
                elapsed, Core.CoopInput.SummonAcceptGate.HintDelay);
            if (Event.current.type == EventType.Repaint) _acceptGate.OnHintPainted(elapsed);
        }
    }
}
