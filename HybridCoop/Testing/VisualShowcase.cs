using System;
using System.Collections;
using System.IO;
using System.Reflection;
using EasyHKMP.HybridCoop.Core;
using UnityEngine;

namespace EasyHKMP.HybridCoop.Testing;

// Dev-only visual verification showcase triggered via Ctrl+Shift+F11.
// Purely visual: never mutates save data, player health, or network state.
// Captures 6 peak-frame PNGs into <ModDir>/debug-shots/ and destroys all temporary objects.
internal sealed class VisualShowcase : MonoBehaviour {
    private bool _running;

    private void Update() {
        if (_running) return;
        bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        if (!ctrl || !shift || !Input.GetKeyDown(KeyCode.F11)) return;

        var game = GameManager.UnsafeInstance;
        var hero = HeroController.SilentInstance;
        if (!game || !hero || !game.IsGameplayScene() || game.IsInSceneTransition) return;

        StartCoroutine(RunShowcase(hero));
    }

    private IEnumerator RunShowcase(HeroController hero) {
        _running = true;
        try {
            if (!hero.TryGetComponent<Renderer>(out var body)) yield break;

            string modDir = Path.GetDirectoryName(typeof(VisualShowcase).Assembly.Location) ?? ".";
            string outDir = Path.Combine(modDir, "debug-shots");
            Directory.CreateDirectory(outDir);

            // 1. Summon Gate (Ink & Soul pillar + native Focus dust)
            yield return CaptureSummonGate(hero, body, Path.Combine(outDir, "01_summon_gate.png"));

            // 2. Normal ReviveShade (vanilla Hollow Shade + tether + Soul pips)
            yield return CaptureShade(hero, body, enraged: false, Path.Combine(outDir, "02_shade_normal.png"));

            // 3. Enraged 4+ Down ReviveShade (deeper Void aura + glowing eyes + Void orb)
            yield return CaptureShade(hero, body, enraged: true, Path.Combine(outDir, "03_shade_enraged.png"));

            // 4. Soul Return (silky Soul ribbons arcing from Shade into shell)
            yield return CaptureSoulReturn(hero, body, Path.Combine(outDir, "04_soul_return.png"));

            // 5. Cloak Soul (floating carry wisp)
            yield return CaptureCloakSoul(hero, body, Path.Combine(outDir, "05_cloak_soul.png"));

            // 6. F10 Host Settings panel (Ink & Soul style)
            yield return CaptureHostSettings(Path.Combine(outDir, "06_host_settings.png"));

            Modding.Logger.Log($"[HybridCoop] VisualShowcase saved 6 screenshots to {outDir}");
        } finally {
            _running = false;
        }
    }

    private static IEnumerator CaptureSummonGate(HeroController hero, Renderer body, string path) {
        var go = new GameObject("Showcase SummonGate");
        var flare = new SoulFlare(go, body);
        var floor = hero.transform.position + new Vector3(2.8f, -0.72f, -0.18f);
        var dust = NativeFx.SpawnFocusDust(go.transform, floor + Vector3.up * 0.25f, 44f);
        try {
            float end = Time.unscaledTime + 0.65f;
            while (Time.unscaledTime < end) {
                flare.Gate(floor, Time.time, 0.50f, 1.2f, wait: false, rise: true);
                yield return null;
            }
            yield return Snap(path);
        } finally {
            if (dust) Destroy(dust.gameObject);
            flare.Dispose();
            Destroy(go);
        }
    }

    private static IEnumerator CaptureShade(HeroController hero, Renderer body, bool enraged, string path) {
        var go = new GameObject("Showcase Shade");
        go.transform.position = hero.transform.position + new Vector3(2.7f, 1.15f, 0f);
        var flare = new SoulFlare(go, body);
        var visual = NativeFx.AttachVanillaShadeVisual(go.transform, body);
        GameObject orbGo = null;
        SoulFlare orbFlare = null;
        if (enraged) {
            orbGo = new GameObject("Showcase ShadeOrb");
            orbGo.transform.position = go.transform.position + new Vector3(-1.35f, -0.15f, 0f);
            orbFlare = new SoulFlare(orbGo, body);
        }
        try {
            Vector3 shellLocal = new(0f, -1.15f, 0f);
            float end = Time.unscaledTime + 0.45f;
            while (Time.unscaledTime < end) {
                flare.DrawShade(Vector3.zero, shellLocal, Time.time, enraged ? 0.65f : 0f, 0f,
                    enraged ? 18 : 14, 24, -1f, enraged, visual != null);
                orbFlare?.DrawVoidOrb(Vector3.zero, Time.time);
                yield return null;
            }
            yield return Snap(path);
        } finally {
            orbFlare?.Dispose();
            if (orbGo) Destroy(orbGo);
            flare.Dispose();
            Destroy(go);
        }
    }

    private static IEnumerator CaptureSoulReturn(HeroController hero, Renderer body, string path) {
        var go = new GameObject("Showcase SoulReturn");
        var flare = new SoulFlare(go, body);
        try {
            Vector3 to = hero.transform.position + Vector3.up * 0.25f;
            Vector3 from = to + new Vector3(3.6f, 1.6f, 0f);
            float end = Time.unscaledTime + 0.35f;
            while (Time.unscaledTime < end) {
                flare.DrawSoulReturn(from, to, 0.54f, Time.time);
                yield return null;
            }
            yield return Snap(path);
        } finally {
            flare.Dispose();
            Destroy(go);
        }
    }

    private static IEnumerator CaptureCloakSoul(HeroController hero, Renderer body, string path) {
        var go = new GameObject("Showcase CloakSoul");
        var flare = new SoulFlare(go, body);
        try {
            Vector3 origin = hero.transform.position + Vector3.up * 0.45f;
            Vector3 wisp = hero.transform.position + new Vector3(1.15f, 0.35f, -0.1f);
            float end = Time.unscaledTime + 0.35f;
            while (Time.unscaledTime < end) {
                flare.Draw(origin, wisp, 1f, release: false, Time.time, 0f, 0.18f, 2f, 1f);
                yield return null;
            }
            yield return Snap(path);
        } finally {
            flare.Dispose();
            Destroy(go);
        }
    }

    private static IEnumerator CaptureHostSettings(string path) {
        var menu = HybridCoopManager.Instance?.HostConfig;
        if (!menu) yield break;
        menu.ForceShowcaseVisible = true;
        try {
            yield return new WaitForSecondsRealtime(0.25f);
            yield return Snap(path);
        } finally {
            menu.ForceShowcaseVisible = false;
        }
    }

    private static IEnumerator Snap(string path) {
        yield return new WaitForEndOfFrame();
        CaptureScreenshot(path);
        yield return new WaitForSecondsRealtime(0.2f);
    }

    private static MethodInfo _captureMethod;
    private static void CaptureScreenshot(string path) {
        try {
            _captureMethod ??=
                Type.GetType("UnityEngine.ScreenCapture, UnityEngine.ScreenCaptureModule")
                    ?.GetMethod("CaptureScreenshot", new[] { typeof(string) }) ??
                typeof(Application).GetMethod("CaptureScreenshot", new[] { typeof(string) });
            _captureMethod?.Invoke(null, new object[] { path });
        } catch (Exception e) {
            Modding.Logger.LogWarn("[HybridCoop] VisualShowcase capture failed: " + e.Message);
        }
    }
}
