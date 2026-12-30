using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EasyHKMP.HybridCoop.Core;

// Dual-pass painterly mesh renderer: a soft Void-ink layer underneath an Additive Soul-light layer,
// sampled from a shared 2x2 hand-feathered brush atlas (glow, ribbon, streak, halo) so custom co-op
// effects match Hollow Knight's restrained Ink & Soul aesthetic instead of hard-edged flat polygons.
internal sealed partial class SoulFlare {
    private sealed class Layer {
        internal readonly List<Vector3> Points = new(1024);
        internal readonly List<Vector2> Uvs = new(1024);
        internal readonly List<Color32> Colors = new(1024);
        internal readonly List<int> Indices = new(2048);
        internal readonly Mesh Mesh;
        internal readonly Material Material;
        internal readonly MeshRenderer Renderer;
        internal readonly GameObject Child;

        internal Layer(GameObject host, string meshName, Material material, int sortingLayerID, int sortingOrder, GameObject ownedChild = null) {
            Child = ownedChild;
            Material = material;
            Mesh = new Mesh { name = meshName };
            Mesh.MarkDynamic();
            Renderer = host.AddComponent<MeshRenderer>();
            Renderer.sortingLayerID = sortingLayerID;
            Renderer.sortingOrder = sortingOrder;
            Renderer.sharedMaterial = material;
            host.AddComponent<MeshFilter>().sharedMesh = Mesh;
        }

        internal void Clear() {
            Points.Clear();
            Uvs.Clear();
            Colors.Clear();
            Indices.Clear();
        }

        internal void Submit() {
            Mesh.Clear();
            if (Points.Count == 0) return;
            Mesh.SetVertices(Points);
            Mesh.SetUVs(0, Uvs);
            Mesh.SetColors(Colors);
            Mesh.SetTriangles(Indices, 0);
        }

        internal void Dispose() {
            if (Mesh) Object.Destroy(Mesh);
            if (Material) Object.Destroy(Material);
            if (Child) Object.Destroy(Child);
        }
    }

    private static Texture2D _brushAtlas;

    // Restrained Hollow Knight Ink & Soul palette (cool ivory-white core, pale mist, deep void ink).
    private static readonly Color Ink = new(0.015f, 0.018f, 0.042f);
    private static readonly Color Pearl = new(0.96f, 0.99f, 1f);
    private static readonly Color Blue = new(0.76f, 0.89f, 0.98f);
    private static readonly Color Mist = new(0.58f, 0.78f, 0.93f);
    private static readonly Color Ember = new(0.96f, 0.56f, 0.38f);

    // 2x2 atlas UV rectangles with 1px inner margin to prevent bilinear bleeding across tiles.
    private static readonly Rect UvGlow = new(0.016f, 0.016f, 0.468f, 0.468f);
    private static readonly Rect UvRibbon = new(0.516f, 0.016f, 0.468f, 0.468f);
    private static readonly Rect UvStreak = new(0.016f, 0.516f, 0.468f, 0.468f);
    private static readonly Rect UvRing = new(0.516f, 0.516f, 0.468f, 0.468f);

    private readonly Layer _ink;
    private readonly Layer _light;

    internal SoulFlare(GameObject root, Renderer body) {
        var atlas = GetBrushAtlas();

        var inkObj = new GameObject("Ink layer");
        inkObj.transform.SetParent(root.transform, false);
        var inkMat = new Material(Shader.Find("Sprites/Default")) { mainTexture = atlas };
        _ink = new Layer(inkObj, "Soul ink layer", inkMat, body.sortingLayerID, body.sortingOrder + 4, inkObj);

        var additiveShader =
            Shader.Find("Legacy Shaders/Particles/Additive") ??
            Shader.Find("Particles/Additive") ??
            Shader.Find("Mobile/Particles/Additive") ??
            Shader.Find("Sprites/Default");
        var lightMat = new Material(additiveShader) { mainTexture = atlas };
        if (lightMat.HasProperty("_TintColor")) {
            lightMat.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f));
        }
        _light = new Layer(root, "Soul light layer", lightMat, body.sortingLayerID, body.sortingOrder + 6);
    }

    internal void Dispose() {
        _ink.Dispose();
        _light.Dispose();
    }

    private static Texture2D GetBrushAtlas() {
        if (_brushAtlas) return _brushAtlas;
        const int size = 128;
        const int half = 64;
        var pixels = new Color32[size * size];

        for (int y = 0; y < size; y++) {
            for (int x = 0; x < size; x++) {
                int tx = x / half;
                int ty = y / half;
                int lx = x % half;
                int ly = y % half;

                float u = (lx + 0.5f) / half;
                float v = (ly + 0.5f) / half;
                float a = 0f;

                if (lx > 0 && lx < half - 1 && ly > 0 && ly < half - 1) {
                    if (tx == 0 && ty == 0) {
                        // Tile (0,0): Soft painterly radial glow with subtle organic brush grain.
                        float dx = u * 2f - 1f, dy = v * 2f - 1f;
                        float r = Sqrt(dx * dx + dy * dy);
                        if (r < 1f) {
                            float ang = Atan2(dy, dx);
                            float grain = 0.91f + 0.09f * Sin(ang * 3f + r * 4.5f) * Cos(ang * 5f - r * 3f);
                            a = SmoothStep(1f, 0.02f, r) * Exp(-2.65f * r * r) * grain;
                        }
                    } else if (tx == 1 && ty == 0) {
                        // Tile (1,0): Feathered silk/soul ribbon (soft edges along V, smooth along U).
                        float edge = Sin(PI * v);
                        float core = Pow(Max(0f, edge), 1.9f);
                        float wisp = 0.87f + 0.13f * Sin(u * PI * 4f + 0.6f) * Sin(v * PI * 2f);
                        a = core * wisp;
                    } else if (tx == 0 && ty == 1) {
                        // Tile (0,1): Painterly tapered brush flick along U (rounded head, wispy tail).
                        float width = u < 0.22f
                            ? SmoothStep(0f, 1f, u / 0.22f)
                            : Pow(Clamp01(1f - (u - 0.22f) / 0.78f), 1.35f);
                        if (width > 0.002f) {
                            float d = Abs(v - 0.5f) * 2f / width;
                            if (d < 1f) {
                                a = Pow(1f - d * d, 1.55f) * SmoothStep(0f, 0.14f, u) * SmoothStep(1f, 0.04f, u);
                            }
                        }
                    } else {
                        // Tile (1,1): Delicate hand-painted halo ring with subtle brush thickness variation.
                        float dx = u * 2f - 1f, dy = v * 2f - 1f;
                        float r = Sqrt(dx * dx + dy * dy);
                        if (r < 0.98f) {
                            float ang = Atan2(dy, dx);
                            float thickness = 0.095f + 0.026f * Sin(ang * 3f + 0.7f);
                            float band = Exp(-Pow((r - 0.74f) / thickness, 2f));
                            float brush = 0.78f + 0.22f * Cos(ang * 2f - 0.4f);
                            a = band * brush * SmoothStep(0.98f, 0.88f, r);
                        }
                    }
                }

                byte alpha = (byte)Clamp(RoundToInt(a * 255f), 0, 255);
                pixels[y * size + x] = new Color32(255, 255, 255, alpha);
            }
        }

        _brushAtlas = new Texture2D(size, size, TextureFormat.RGBA32, false) {
            name = "HybridCoop Soul Brush Atlas",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };
        _brushAtlas.SetPixels32(pixels);
        _brushAtlas.Apply(false, true);
        return _brushAtlas;
    }

    private void BeginFrame() {
        _ink.Clear();
        _light.Clear();
    }

    private void Submit() {
        _ink.Renderer.sortingLayerID = _light.Renderer.sortingLayerID;
        _ink.Renderer.sortingOrder = _light.Renderer.sortingOrder - 2;
        _ink.Submit();
        _light.Submit();
    }

    private static Vector3 Dir(float a) => new(Cos(a), Sin(a), 0f);

    private static bool IsDark(Color c) => c.r + c.g + c.b < 0.25f;

    private Layer PickLayer(Color color) => IsDark(color) ? _ink : _light;

    private static void AddQuad(Layer layer, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Rect uv, Color color, float alpha) {
        if (alpha < 0.003f) return;
        int n = layer.Points.Count;
        color.a = Clamp01(alpha);
        Color32 c = color;

        layer.Points.Add(p0);
        layer.Points.Add(p1);
        layer.Points.Add(p2);
        layer.Points.Add(p3);

        layer.Uvs.Add(new Vector2(uv.xMin, uv.yMin));
        layer.Uvs.Add(new Vector2(uv.xMax, uv.yMin));
        layer.Uvs.Add(new Vector2(uv.xMax, uv.yMax));
        layer.Uvs.Add(new Vector2(uv.xMin, uv.yMax));

        layer.Colors.Add(c);
        layer.Colors.Add(c);
        layer.Colors.Add(c);
        layer.Colors.Add(c);

        layer.Indices.Add(n);
        layer.Indices.Add(n + 1);
        layer.Indices.Add(n + 2);
        layer.Indices.Add(n);
        layer.Indices.Add(n + 2);
        layer.Indices.Add(n + 3);
    }

    private void Glow(Vector3 p, float radius, Color color, float alpha, float aspectY = 1f) {
        if (radius <= 0.001f || alpha < 0.003f) return;
        var layer = PickLayer(color);
        var rx = new Vector3(radius, 0f, 0f);
        var ry = new Vector3(0f, radius * aspectY, 0f);
        AddQuad(layer, p - rx - ry, p + rx - ry, p + rx + ry, p - rx + ry, UvGlow, color, alpha);
    }

    private void Halo(Vector3 p, float radius, Color color, float alpha, float aspectY = 1f, float rotation = 0f) {
        if (radius <= 0.001f || alpha < 0.003f) return;
        var layer = PickLayer(color);
        float c = Cos(rotation), s = Sin(rotation);
        var rx = new Vector3(c * radius, s * radius * aspectY, 0f);
        var ry = new Vector3(-s * radius, c * radius * aspectY, 0f);
        AddQuad(layer, p - rx - ry, p + rx - ry, p + rx + ry, p - rx + ry, UvRing, color, alpha);
    }

    private void Streak(Vector3 p, float angle, float length, float halfWidth, Color color, float alpha) {
        if (length <= 0.001f || halfWidth <= 0.0005f || alpha < 0.003f) return;
        var layer = PickLayer(color);
        Vector3 dir = Dir(angle);
        Vector3 cross = new(-dir.y * halfWidth, dir.x * halfWidth, 0f);
        Vector3 tip = p + dir * length;
        AddQuad(layer, p - cross, tip - cross, tip + cross, p + cross, UvStreak, color, alpha);
    }

    private void RibbonPoint(Layer layer, Vector3 p, Vector3 halfOffset, Color color, float alpha, float uNorm, int i) {
        int n = layer.Points.Count;
        color.a = Clamp01(alpha);
        Color32 c = color;
        float u = Lerp(UvRibbon.xMin, UvRibbon.xMax, Clamp01(uNorm));

        layer.Points.Add(p + halfOffset);
        layer.Points.Add(p - halfOffset);
        layer.Uvs.Add(new Vector2(u, UvRibbon.yMax));
        layer.Uvs.Add(new Vector2(u, UvRibbon.yMin));
        layer.Colors.Add(c);
        layer.Colors.Add(c);

        if (i == 0) return;
        layer.Indices.Add(n - 2);
        layer.Indices.Add(n - 1);
        layer.Indices.Add(n);
        layer.Indices.Add(n);
        layer.Indices.Add(n - 1);
        layer.Indices.Add(n + 1);
    }

    private void Impact(Vector3 p, float t, float scale, Color tint) {
        if (t < 0f || t >= 1f) return;
        float k = 1f - t;
        float ease = 1f - k * k;
        float r = scale * (0.18f + 0.82f * ease);

        // Soft Void cushion underneath so the white Soul flash pops cleanly in bright rooms too.
        Glow(p, scale * (0.72f + 0.32f * ease), Ink, k * k * 0.42f);
        Glow(p, scale * (0.58f + 0.2f * ease), tint, k * k * 0.65f);
        Glow(p, scale * 0.36f * k, Pearl, k * 0.9f);

        // Two delicate painterly expanding halos (primary crisp white, trailing pale mist).
        Halo(p, r, Pearl, k * 0.85f, 1f, t * 0.4f);
        Halo(p, r * 0.78f, tint, k * k * 0.55f, 1f, -t * 0.6f);

        // Crisp 4-point Hollow Knight Soul gleam + restrained outward ink/soul flicks.
        float star = scale * k * k;
        for (int i = 0; i < 4; i++) {
            Streak(p, i * PI / 2f, star * (i % 2 == 0 ? 1.35f : 0.85f), 0.065f * k, Pearl, k * 0.85f);
        }
        for (int i = 0; i < 12; i++) {
            float a = i * (PI / 6f) + 0.19f * Sin(i * 3.1f);
            float dist = scale * (0.16f + 0.68f * ease * (0.8f + 0.25f * Cos(i * 2.7f)));
            bool dark = i % 3 == 2;
            Streak(p + Dir(a) * dist, a, scale * (0.28f + 0.14f * Sin(i * 5f)) * k, 0.042f * k,
                dark ? Ink : Pearl, k * (dark ? 0.65f : 0.8f));
        }
    }

    private static Vector3 Path(Vector3 a, Vector3 b, float u, float side) {
        float arch = Sin(PI * u);
        return Vector3.Lerp(a, b, u) + new Vector3(side * arch * (1.25f - 0.82f * u), arch * (1.2f + 0.75f * u), 0f);
    }

    internal void Invite(Vector3 from, Vector3 to, float time) {
        BeginFrame();
        from.z = to.z = Min(from.z, to.z) - 0.1f;
        float length = Vector3.Distance(from, to);
        float side = Sign(to.x - from.x);
        if (side == 0f) side = 1f;
        Vector3 center = (from + to) * 0.5f + Vector3.up * (length < 1.2f ? 0.96f : 0.24f);
        float pulse = 0.5f + 0.5f * Sin(time * 4.2f);

        Glow(center, 0.72f, Ink, 0.34f);
        for (int k = 0; k < 2; k++) {
            var hand = (k == 0 ? from : to) + new Vector3((k == 0 ? side : -side) * 0.28f, -0.22f, 0f);
            for (int i = 0; i <= 24; i++) {
                float s = i / 24f;
                float sway = Sin(s * PI) * (0.18f * Cos(time * 2.8f + k * PI) - 0.14f);
                Vector3 p = Vector3.Lerp(hand, center, s) + Vector3.up * sway;
                float wave = Pow(0.5f + 0.5f * Cos(s * 6f - time * 4.2f), 4f);
                float env = Sin(PI * s);
                RibbonPoint(_light, p, Vector3.up * (0.032f + 0.048f * wave) * env,
                    Pearl, (0.28f + 0.45f * wave) * env, s, i);
            }
        }

        Halo(center, 0.42f + 0.06f * pulse, Blue, 0.42f + 0.2f * pulse, 1f, time * 0.5f);
        Glow(center, 0.52f, Blue, 0.38f + 0.22f * pulse);
        Glow(center, 0.22f, Pearl, 0.85f);
        for (int i = 0; i < 4; i++) {
            Streak(center, i * PI / 2f, (i % 2 == 0 ? 0.28f : 0.4f) * (0.85f + 0.25f * pulse), 0.042f, Pearl, 0.75f);
        }
        Submit();
    }

    internal void Draw(Vector3 from, Vector3 to, float t, bool release, float clock, float danger, float beat, float burst, float side) {
        BeginFrame();
        from.z = to.z;
        Color tint = Color.Lerp(Blue, Ember, danger);
        float travel = SmoothStep(0f, 1f, (t - 0.13f) / 0.62f);
        float u = release ? 1f - travel : travel;
        var soul = Path(from, to, u, side);

        if (t < 1f) {
            float swell = Sin(PI * t);
            Glow(soul, 1.85f, Ink, 0.38f * swell);
            Glow(soul, 1.35f, tint, 0.34f * swell);

            // 4 graceful trailing silk wisps (2 void ink, 2 pale soul) instead of noisy thick loops.
            for (int j = 0; j < 4; j++) {
                float phase = j * 1.57f + t * 3.2f;
                bool dark = j % 2 == 0;
                var layer = dark ? _ink : _light;
                var color = dark ? Ink : Pearl;
                for (int i = 0; i <= 24; i++) {
                    float s = i / 24f;
                    float path = Clamp01(u + (release ? 1f : -1f) * s * 0.55f);
                    var curl = Dir(phase + s * 2.1f);
                    var p = Path(from, to, path, side) + curl * (s * s * (0.62f + 0.22f * Cos(j * 2f)) * swell);
                    float w = Sin(PI * s) * swell * (dark ? 0.11f : 0.068f);
                    RibbonPoint(layer, p, Dir(phase + s * 2.1f + PI * 0.5f) * w,
                        color, swell * (1f - s * s) * (dark ? 0.42f : 0.68f), s, i);
                }
            }

            for (int i = 0; i < 14; i++) {
                float q = Repeat(i * 0.371f - t * 1.2f, 1f);
                float a = i * 2.4f + q * 1.1f;
                bool dark = i % 3 == 0;
                Streak(soul + Dir(a) * (0.14f + 1.45f * q * q), a + 0.4f,
                    0.12f + q * 0.28f, 0.028f + 0.012f * Cos(i),
                    dark ? Ink : Pearl, Sin(q * PI) * swell * (dark ? 0.5f : 0.72f));
            }
            Impact(release ? from : to, (t - 0.69f) / 0.31f, 1.45f, Blue);
        }

        float opacity = release ? 1f - travel : SmoothStep(0f, 1f, t * 5f);
        float size = 0.22f + 0.11f * Sin(PI * t) + 0.10f * beat + 0.018f * Sin(clock * 4.5f);
        opacity *= 1f - danger * (1f - beat) * 0.55f;

        // Compact, luminous Soul Wisp floating beside the carrier's cloak.
        Glow(soul, size * 2.8f, Ink, 0.44f * opacity);
        Glow(soul, size * 2.4f, tint, (0.45f + beat * 0.35f) * opacity);

        // Two soft rising silk flames trailing gently behind the wisp.
        for (int j = 0; j < 2; j++) {
            var color = j == 0 ? tint : Pearl;
            for (int i = 0; i <= 18; i++) {
                float s = i / 18f;
                float curl = Sin(5.2f * s - clock * 4.6f + j * 1.7f);
                float x = 0.36f * s + 0.14f * s * curl + (j - 0.5f) * s * 0.12f;
                float y = s * (j == 1 ? 0.88f : 0.62f + 0.1f * Sin(clock * 3.8f + j));
                var p = soul + new Vector3(side * x, y, 0f);
                float w = size * (j == 1 ? 0.68f : 0.52f) * (1f - s * 0.85f);
                RibbonPoint(_light, p, new Vector3(1f, -side * 0.2f, 0f) * w,
                    color, opacity * (1f - s * s) * (j == 1 ? 0.72f : 0.5f), s, i);
            }
        }

        // Delicate rising soul motes.
        for (int i = 0; i < 6; i++) {
            float age = Repeat(clock * 0.75f + i * 0.381f, 1f);
            var p = soul + new Vector3(side * age * (0.52f + 0.24f * Sin(i * 4f)), age * (0.68f + 0.42f * Cos(i)), 0f);
            Glow(p, 0.068f * (1f - 0.4f * age), Pearl, Sin(age * PI) * opacity * 0.8f);
        }

        Glow(soul, size * 1.05f, Pearl, opacity * 0.92f);
        if (danger > 0.15f && beat > 0.05f) {
            Halo(soul, size * (1.2f + (1f - beat) * 1.8f), Ember, beat * danger * 0.75f);
        }

        Impact(to, burst, 2.25f, Ember);
        Submit();
    }
}
