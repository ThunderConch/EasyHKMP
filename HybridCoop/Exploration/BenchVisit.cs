using System;
using System.Globalization;

namespace EasyHKMP.HybridCoop.Exploration;

// Persist only an actual local seat, never a partner's coordinates or a respawn point.
/// <summary>A bench where the local player actually sat, used to unlock warp destinations.</summary>
public sealed class BenchVisit {
    /// <summary>Scene containing the visited bench.</summary>
    public string Scene;
    /// <summary>Name of the bench object within the scene.</summary>
    public string Marker;
    /// <summary>World coordinates of the seat, rounded to hundredths only when computing its key.</summary>
    public float X, Y;

    internal bool Valid => !string.IsNullOrEmpty(Scene) && Scene.Length <= 80 &&
        !string.IsNullOrEmpty(Marker) && Marker.Length <= 128 && Math.Abs(X) < 10000 && Math.Abs(Y) < 10000;

    internal string Key => string.Format(CultureInfo.InvariantCulture, "{0}:{1}:{2}:{3}:{4}",
        Scene.Length, Scene, Marker, Math.Round(X * 100), Math.Round(Y * 100));
}

// Each continuous sit has a distinct generation, including a return to the very same seat.
internal sealed class BenchSession {
    internal string Key { get; private set; }
    internal uint Generation { get; private set; }

    internal void Observe(string key) {
        if (key == Key) return;
        Key = key;
        unchecked { Generation++; }
    }

    internal bool Matches(string key, uint generation) =>
        !string.IsNullOrEmpty(Key) && Key == key && Generation == generation;
}
