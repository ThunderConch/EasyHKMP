using UnityEngine;
using static UnityEngine.Mathf;

namespace EasyHKMP.HybridCoop.Core;

internal sealed partial class SoulFlare {
    internal void Fracture(bool rising, float time, Vector3 center) {
        _points.Clear();
        _colors.Clear();
        _indices.Clear();
        if (rising && time < 0.58f) {
            float t = time / 0.58f;
            Disk(center, 2.6f, Ink, Sin(PI*t) * 0.82f);
            for (int i = 0; i < 14; i++) {
                for (int j = 0; j <= 16; j++) {
                    float u = j / 16f, f = Clamp01(t * 1.32f - u * 0.28f);
                    float a = i * 2.4f + 2.1f * f;
                    var d = Dir(a);
                    var p = center + d * ((1-f*f) * (2.2f + 0.65f*Sin(i)));
                    Pair(p, d * (0.043f * (1-u)), i%3 == 0 ? Pearl : Blue, (1-u)*Sin(PI*f), j);
                }
            }
            Disk(center, 1.6f*t, Blue, t*t);
            Disk(center, 0.78f*t, Pearl, t*t);
        } else {
            float t = Clamp01((time - (rising ? 0.58f : 0)) / (rising ? 0.67f : 0.69f));
            float k = 1-t;
            var origin = rising ? center : new Vector3(0,0.4f,0);
            if (rising) {
                Impact(origin, t, 3.35f, Blue);
                Disk(origin, 5.1f, Pearl, k*k*0.87f);
                Ray(origin, PI/2, k*7, 0.32f*k, Pearl, k);
            } else {
                Disk(origin, 3.1f, Ink, k);
                Disk(origin, 1.4f, Pearl, k*k);
                for (int i = 0; i < 12; i++)
                    Ray(origin, i*2.4f, (2.2f+Sin(i))*k, 0.14f*k, Ink, k);
            }
            for (int i = 0; i < 43; i++) {
                float angle = i*2.4f;
                var d = Dir(angle);
                var pos = origin + d * ((1-k*k)*(1.8f+Sin(i)*0.96f)*(rising ? 1.55f : 1));
                pos.y += (rising ? 1.7f*t*t : 1.9f*t-2.4f*t*t);
                if (pos.y < -1) continue;
                var color = rising || i%4 == 0 ? Pearl : Ink;
                Disk(pos, k*(0.085f+0.05f*Cos(i)), color, k, 0.85f);
                Ray(pos, angle+PI, k*0.54f, k*0.057f, color, k);
            }
        }
        Submit();
    }
}
