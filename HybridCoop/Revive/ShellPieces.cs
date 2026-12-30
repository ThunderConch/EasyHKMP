using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EasyHKMP.HybridCoop.Revive;

// Split the live mask along asymmetric porcelain fracture lines radiating from an off-center
// crack point. Interpolate atlas UVs at each cut so the pieces reassemble seamlessly.
internal sealed class ShellPieces {
    // 5 irregular fracture angles (in radians) so shards read as broken porcelain, not a uniform pie.
    private static readonly float[] Cuts = { 0.18f, 1.28f, 2.52f, 3.74f, 5.06f };
    private static readonly float[] Speeds = { 1.12f, 0.88f, 1.24f, 0.94f, 1.06f };
    private static readonly float[] Spins = { 46f, -38f, 54f, -44f, 34f };

    private const int Count = 5;
    private readonly Transform[] _parts = new Transform[Count];
    private readonly Mesh[] _meshes = new Mesh[Count];
    private readonly Vector3[] _directions = new Vector3[Count];
    private readonly Vector3 _originOffset;
    private readonly Renderer _mask;

    internal ShellPieces(Renderer mask) {
        _mask = mask;
        var mesh = mask.GetComponent<MeshFilter>().sharedMesh;
        var vertices = mesh.vertices;
        var uv = mesh.uv;
        var indices = mesh.triangles;
        var bounds = mesh.bounds;
        var center = bounds.center;
        _originOffset = new Vector3(-bounds.size.x * 0.08f, bounds.size.y * 0.06f, 0f);
        var fractureOrigin = center + _originOffset;

        for (int i = 0; i < Count; i++) {
            float a = Cuts[i];
            float b = i + 1 < Count ? Cuts[i + 1] : Cuts[0] + 2f * PI;
            float mid = (a + b) * 0.5f;
            _directions[i] = new Vector3(Cos(mid), Sin(mid), 0f);

            var points = new List<Vector3>();
            var coords = new List<Vector2>();
            var triangles = new List<int>();
            var polygon = new List<(Vector3 p, Vector2 uv)>(6);
            var scratch = new List<(Vector3 p, Vector2 uv)>(6);

            void Cut(Vector3 normal) {
                scratch.Clear();
                for (int k = 0; k < polygon.Count; k++) {
                    var x = polygon[k];
                    var y = polygon[(k + 1) % polygon.Count];
                    float u = Vector3.Dot(x.p, normal), v = Vector3.Dot(y.p, normal);
                    if (u >= 0f) scratch.Add(x);
                    if ((u >= 0f) == (v >= 0f)) continue;
                    float t = u / (u - v);
                    scratch.Add((Vector3.Lerp(x.p, y.p, t), Vector2.Lerp(x.uv, y.uv, t)));
                }
                (polygon, scratch) = (scratch, polygon);
            }

            for (int j = 0; j < indices.Length; j += 3) {
                polygon.Clear();
                for (int k = 0; k < 3; k++) {
                    int index = indices[j + k];
                    polygon.Add((vertices[index] - fractureOrigin, uv[index]));
                }
                Cut(new Vector3(-Sin(a), Cos(a), 0f));
                Cut(new Vector3(Sin(b), -Cos(b), 0f));
                int start = points.Count;
                foreach (var vertex in polygon) {
                    points.Add(vertex.p + _originOffset);
                    coords.Add(vertex.uv);
                }
                for (int k = start + 2; k < points.Count; k++) {
                    triangles.Add(start);
                    triangles.Add(k - 1);
                    triangles.Add(k);
                }
            }

            var part = new GameObject("Shell fragment");
            _parts[i] = part.transform;
            part.transform.SetParent(mask.transform.parent, false);
            var piece = _meshes[i] = new Mesh { name = "Mask shard" };
            piece.SetVertices(points);
            piece.SetUVs(0, coords);
            piece.SetTriangles(triangles, 0);
            piece.colors = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Repeat(Color.white, points.Count));
            part.AddComponent<MeshFilter>().sharedMesh = piece;
            var renderer = part.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = mask.sharedMaterial;
            renderer.sortingLayerID = mask.sortingLayerID;
            renderer.sortingOrder = mask.sortingOrder;
        }
    }

    internal void Move(float spread, float curl) {
        _mask.enabled = spread <= 0.001f;
        for (int i = 0; i < Count; i++) {
            var part = _parts[i];
            part.gameObject.SetActive(spread > 0.001f);
            if (spread <= 0.001f) continue;

            var dir = Quaternion.Euler(0f, 0f, curl * 0.65f) * _directions[i];
            var offset = dir * (spread * 0.92f * Speeds[i]);
            var parent = part.parent;
            var worldOffset = parent.localRotation * offset;
            worldOffset.y = Max(worldOffset.y, -0.58f - parent.localPosition.y);
            part.localPosition = Quaternion.Inverse(parent.localRotation) * worldOffset;
            part.localRotation = Quaternion.Euler(0f, 0f, curl * 0.65f + spread * Spins[i]);
        }
    }

    internal void Dispose() {
        foreach (var mesh in _meshes) if (mesh) Object.Destroy(mesh);
    }
}
