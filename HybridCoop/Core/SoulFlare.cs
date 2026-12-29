using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EasyHKMP.HybridCoop.Core;

// A single vertex-coloured mesh for the moving soul, ink filaments and impact rings.
internal sealed partial class SoulFlare {
    private readonly List<Vector3> _points = new(4096);
    private readonly List<Color32> _colors = new(4096);
    private readonly List<int> _indices = new(8192);
    private readonly Mesh _mesh = new() { name = "Cloak current" };
    private readonly Material _material;
    private static readonly Color Ink = new(0.012f, 0.016f, 0.055f);
    private static readonly Color Pearl = new(0.86f, 0.98f, 1f);
    private static readonly Color Blue = new(0.25f, 0.71f, 1f);
    private static readonly Color Ember = new(1f, 0.32f, 0.17f);

    internal SoulFlare(GameObject root, Renderer body) {
        _mesh.MarkDynamic();
        _material = new Material(Shader.Find("Sprites/Default")) { mainTexture = Texture2D.whiteTexture };
        var renderer = root.AddComponent<MeshRenderer>();
        renderer.sortingLayerID = body.sortingLayerID;
        renderer.sortingOrder = body.sortingOrder + 6;
        renderer.sharedMaterial = _material;
        root.AddComponent<MeshFilter>().sharedMesh = _mesh;
    }

    internal void Dispose() {
        Object.Destroy(_mesh);
        Object.Destroy(_material);
    }

    private static Vector3 Dir(float a) => new(Cos(a), Sin(a), 0);
    private void Point(Vector3 p, Color color, float alpha) {
        _points.Add(p);
        color.a = Clamp01(alpha);
        _colors.Add(color);
    }

    private void Triangle(int a, int b, int c) {
        _indices.Add(a);
        _indices.Add(b);
        _indices.Add(c);
    }

    private void Disk(Vector3 p, float radius, Color color, float alpha, float edge = 0f) {
        if (alpha < 0.002f || radius <= 0) return;
        int n = _points.Count;
        Point(p, color, alpha);
        for (int i = 0; i <= 32; i++) {
            Point(p + Dir(i * PI / 16f) * radius, color, edge * alpha);
            if (i > 0) Triangle(n, n + i, n + i + 1);
        }
    }

    private void Pair(Vector3 p, Vector3 offset, Color color, float alpha, int i) {
        int n = _points.Count;
        Point(p + offset, color, alpha);
        Point(p - offset, color, alpha);
        if (i == 0) return;
        Triangle(n - 2, n - 1, n);
        Triangle(n, n - 1, n + 1);
    }

    private void Ray(Vector3 p, float a, float length, float width, Color color, float alpha) {
        int n = _points.Count;
        Vector3 dir = Dir(a), cross = Dir(a + PI / 2) * width;
        Point(p, color, alpha);
        Point(p + dir * length * 0.23f + cross, color, alpha);
        Point(p + dir * length, color, 0.1f * alpha);
        Point(p + dir * length * 0.23f - cross, color, alpha);
        Triangle(n, n + 1, n + 2);
        Triangle(n, n + 2, n + 3);
    }

    private void Impact(Vector3 p, float t, float scale, Color tint) {
        if (t < 0f || t >= 1f) return;
        float k = 1f - t, r = (1f - k * k) * scale;
        Disk(p, scale * 1.6f, Ink, k * 0.95f);
        Disk(p, scale * 0.82f, tint, k);
        Disk(p, scale * 0.38f * k, Pearl, k, k);
        for (int i = 0; i <= 80; i++) {
            float a = i * PI / 40f;
            var dir = Dir(a);
            Pair(p + dir * r, dir * (0.006f + 0.035f * k * k), Pearl, k * (0.7f + 0.3f * Sin(a * 5)), i);
        }
        for (int i = 0; i < 36; i++) {
            float a = i * 2.4f, len = scale * (0.45f + 0.32f * Sin(15f * i));
            Ray(p + Dir(a) * (0.14f + r * (0.6f + 0.35f * Cos(i))), a, len * k, 0.052f * k,
                i % 3 == 2 ? Ink : Pearl, k);
        }
        for (int i = 0; i < 4; i++)
            Ray(p, i * PI / 2, scale * k * k * (i % 2 == 0 ? 2f : 1.2f), 0.074f * k, Color.white, k);
    }

    private static Vector3 Path(Vector3 a, Vector3 b, float u, float side) {
        float arch = Sin(PI * u);
        return Vector3.Lerp(a, b, u) + new Vector3(side * arch * (1.45f - 0.92f * u), arch * (1.45f + u), 0);
    }

    internal void Invite(Vector3 from, Vector3 to, float time) {
        _points.Clear();
        _colors.Clear();
        _indices.Clear();
        from.z = to.z = Mathf.Min(from.z, to.z) - 0.1f;
        float length = Vector3.Distance(from, to);
        float side = Mathf.Sign(to.x - from.x);
        Vector3 center = (from + to) / 2f + Vector3.up * (length < 1.2f ? 1.04f : 0.22f);
        float pulse = 0.5f + 0.5f * Sin(time * 5f);
        Disk(center, 1.1f, Ink, 0.76f);
        for (int k = 0; k < 2; k++) {
            var hand = (k == 0 ? from : to) + new Vector3((k == 0 ? side : -side) * 0.32f, -0.32f, 0);
            for (int i = 0; i <= 30; i++) {
                float s = i / 30f;
                Vector3 p = Vector3.Lerp(hand, center, s) + Vector3.up * (Sin(s * PI) * (0.24f * Cos(time * 3f + k * PI) - 0.23f));
                float wave = Pow(0.5f + 0.5f * Cos(s * 7f - time * 5f), 6f);
                Pair(p, Vector3.up * (0.016f + 0.046f * wave), Pearl, (0.32f + wave) * Sin(PI * s), i);
            }
        }
        Disk(center, 0.69f, Blue, 0.6f + pulse * 0.4f);
        for (int i = 0; i < 4; i++) Ray(center, i * PI / 2, (i % 2 == 0 ? 0.31f : 0.46f) * (0.8f + 0.4f * pulse), 0.061f, Pearl, 1);
        Disk(center, 0.105f, Color.white, 1, 0.8f);
        Submit();
    }

    internal void Draw(Vector3 from, Vector3 to, float t, bool release, float clock, float danger, float beat, float burst, float side) {
        _points.Clear();
        _colors.Clear();
        _indices.Clear();
        from.z = to.z;
        Color tint = Color.Lerp(Blue, Ember, danger);
        float travel = SmoothStep(0, 1, (t - 0.13f) / 0.62f);
        float u = release ? 1f - travel : travel;
        var soul = Path(from, to, u, side);
        if (t < 1f) {
            float swell = Sin(PI * t);
            Disk(soul, 5.4f, Ink, 0.68f * swell);
            Disk(soul, 2.5f, Ink, 0.64f * swell);
            for (int j = 0; j < 9; j++) {
                float angle = j * 2.4f + t * 4f;
                for (int i = 0; i <= 32; i++) {
                    float s = i / 32f;
                    float path = Clamp01(u + (release ? 1 : -1) * s * 0.75f);
                    var curl = Dir(angle + s * 2.5f);
                    var p = Path(from, to, path, side) + curl * (s * s * (1.25f + 0.65f * Cos(j)) * swell);
                    float w = Sin(PI * s) * swell * (j % 2 == 0 ? 0.09f : 0.026f);
                    Pair(p, Dir(angle + s * 2.5f + 1f) * w, j % 2 == 0 ? Ink : Pearl, swell * (1f - s * s), i);
                }
            }
            for (int i = 0; i < 46; i++) {
                float q = Repeat(i * 0.371f - t * 1.4f, 1f);
                float a = i * 2.4f + q * 1.6f;
                Ray(soul + Dir(a) * (0.15f + 3.7f * q * q), a + q * 0.62f, 0.08f + q * 0.48f,
                    0.018f + 0.018f * Cos(i), i % 3 == 0 ? Ink : Pearl, Sin(q * PI) * swell);
            }
            Impact(release ? from : to, (t - 0.69f) / 0.31f, 1.95f, Blue);
        }
        float opacity = release ? 1f - travel : SmoothStep(0f, 1f, t * 5f);
        float size = 0.23f + 0.16f * Sin(PI * t) + 0.13f * beat + 0.02f * Sin(clock * 5f);
        opacity *= 1f - danger * (1f - beat) * 0.7f;
        Disk(soul, size * 4.8f, Ink, 0.84f * opacity);
        Disk(soul, size * 3.6f, tint, (0.55f + beat * 0.45f) * opacity);
        // Layer tapered, offset flames over the halo. The tip follows the direction of travel.
        for (int j = 0; j < 4; j++) {
            for (int i = 0; i <= 22; i++) {
                float s = i / 22f;
                float curl = Sin(6f * s - clock * 5f + j * 1.5f);
                float x = 0.44f * s + 0.19f * s * curl + (j - 1.5f) * s * 0.19f;
                float y = s * (j == 2 ? 1.06f : 0.61f + 0.15f * Sin(clock * 4f + j));
                var p = soul + new Vector3(side * x, y, 0);
                float width = size * (j == 2 ? 0.87f : 0.48f) * (1f - s) * (1f - s * 0.3f);
                Pair(p, new Vector3(1f,-side * 0.22f,0) * width, j == 2 ? Pearl : tint, opacity * (1f - s * s), i);
            }
        }
        for (int i = 0; i < 6; i++) {
            float age = Repeat(clock * 0.83f + i * 0.381f, 1f);
            var p = soul + new Vector3(side * age * (0.71f + 0.38f * Sin(i * 4f)), age * (0.77f + 0.65f * Cos(i)), 0);
            Disk(p, 0.038f, Pearl, Sin(age * PI) * opacity, 0.65f);
        }
        Disk(soul, size * 1.25f, tint, opacity, 0.16f);
        Disk(soul, size * 0.86f, Color.white, opacity, 0.95f);
        Impact(to, burst, 3.35f, Ember);
        Submit();
    }

    private void Submit() {
        _mesh.Clear();
        _mesh.SetVertices(_points);
        _mesh.SetColors(_colors);
        _mesh.SetTriangles(_indices, 0);
    }
}
