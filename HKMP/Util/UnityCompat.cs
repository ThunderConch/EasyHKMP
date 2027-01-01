using UnityEngine;

namespace Hkmp.Util;

// Keep pre-12620 references buildable. Callers that take the first match rely on
// FindObjectsOfType's instance-ID ordering, including when inactive objects are requested.
internal static class UnityCompat {
    internal static T[] FindAll<T>(bool inactive = false) where T : Object {
#if GAME_12620
        return Object.FindObjectsByType<T>(inactive ? FindObjectsInactive.Include : FindObjectsInactive.Exclude,
            FindObjectsSortMode.InstanceID);
#else
        return Object.FindObjectsOfType<T>(inactive);
#endif
    }

    internal static Vector2 Velocity(Rigidbody2D body) {
#if GAME_12620
        return body.linearVelocity;
#else
        return body.velocity;
#endif
    }

    internal static void SetVelocity(Rigidbody2D body, Vector2 velocity) {
#if GAME_12620
        body.linearVelocity = velocity;
#else
        body.velocity = velocity;
#endif
    }

    internal static bool IsKinematic(Rigidbody2D body) => body.bodyType == RigidbodyType2D.Kinematic;

    internal static void SetKinematic(Rigidbody2D body, bool kinematic) =>
        body.bodyType = kinematic ? RigidbodyType2D.Kinematic : RigidbodyType2D.Dynamic;
}
