using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EasyHKMP.HybridCoop.Revive;

// Split the live mask along radial fractures. Interpolate atlas UVs at each cut
// so the same pieces meet exactly again without a second texture.
internal sealed class ShellPieces {
    private const int Count = 7;
    private readonly Transform[] _parts = new Transform[Count];
    private readonly Mesh[] _meshes = new Mesh[Count];
    private readonly Vector3[] _directions = new Vector3[Count];
    private readonly Renderer _mask;

    internal ShellPieces(Renderer mask) {
        _mask = mask;
        var mesh = mask.GetComponent<MeshFilter>().sharedMesh;
        var vertices = mesh.vertices;
        var uv = mesh.uv;
        var indices = mesh.triangles;
        var center = mesh.bounds.center;
        for (int i = 0; i < Count; i++) {
            float a = Angle(i), b = Angle(i + 1);
            _directions[i] = new Vector3(Cos((a+b)/2), Sin((a+b)/2), 0);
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
                    if (u >= 0) scratch.Add(x);
                    if ((u >= 0) == (v >= 0)) continue;
                    float t = u / (u - v);
                    scratch.Add((Vector3.Lerp(x.p, y.p, t), Vector2.Lerp(x.uv, y.uv, t)));
                }
                (polygon, scratch) = (scratch, polygon);
            }
            for (int j = 0; j < indices.Length; j += 3) {
                polygon.Clear();
                for (int k = 0; k < 3; k++) {
                    int index = indices[j+k];
                    polygon.Add((vertices[index] - center, uv[index]));
                }
                Cut(new Vector3(-Sin(a), Cos(a), 0));
                Cut(new Vector3(Sin(b), -Cos(b), 0));
                int start = points.Count;
                foreach (var vertex in polygon) {
                    points.Add(vertex.p);
                    coords.Add(vertex.uv);
                }
                for (int k = start + 2; k < points.Count; k++) {
                    triangles.Add(start);
                    triangles.Add(k-1);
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

    private static float Angle(int i) => 2 * PI * (i % Count) / Count + 0.15f * Sin((i % Count) * 2.3f);

    internal void Move(float spread, float curl) {
        _mask.enabled = spread <= 0;
        for (int i = 0; i < Count; i++) {
            var part = _parts[i];
            part.gameObject.SetActive(spread > 0);
            if (spread <= 0) continue;
            var dir = Quaternion.Euler(0, 0, curl) * _directions[i];
            var offset = dir * (spread * (1.28f + 0.38f * Sin(i * 4f)));
            var parent = part.parent;
            var worldOffset = parent.localRotation * offset;
            worldOffset.y = Max(worldOffset.y, -0.58f - parent.localPosition.y);
            part.localPosition = Quaternion.Inverse(parent.localRotation) * worldOffset;
            part.localRotation = Quaternion.Euler(0, 0, curl + spread * (i % 2 == 0 ? 64 : -53));
        }
    }

    internal void Dispose() {
        foreach (var mesh in _meshes) if (mesh) Object.Destroy(mesh);
    }
}
