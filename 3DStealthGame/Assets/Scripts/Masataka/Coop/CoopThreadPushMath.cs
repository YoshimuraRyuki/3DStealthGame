using UnityEngine;

/// <summary>床の上で動く線分と円の接触。描画・Rigidbody・通信には依存しない。</summary>
internal static class CoopThreadPushMath
{
    internal static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
    internal static Vector3 Closest(Vector3 a, Vector3 b, Vector3 p, out float t)
    {
        Vector3 line = Flat(b - a);
        t = line.sqrMagnitude > 0.000001f ? Mathf.Clamp01(Vector3.Dot(Flat(p - a), line) / line.sqrMagnitude) : 0f;
        return a + (b - a) * t;
    }
    internal static bool Contact(Vector3 oldA, Vector3 oldB, Vector3 a, Vector3 b, Vector3 center,
        float radius, float dt, Vector3 previousNormal, out Vector3 normal, out float speed)
    {
        return ContactMovingCore(oldA, oldB, a, b, center, center, radius, dt, previousNormal, out normal, out speed);
    }
    internal static bool ContactMovingCore(Vector3 oldA, Vector3 oldB, Vector3 a, Vector3 b,
        Vector3 oldCenter, Vector3 center, float radius, float dt, Vector3 previousNormal,
        out Vector3 normal, out float speed)
    {
        normal = Vector3.zero; speed = 0f;
        if (dt <= 0f || radius <= 0f || Flat(b - a).sqrMagnitude < 0.01f) return false;
        float t, oldT;
        Vector3 q = Closest(a, b, center, out t);
        Vector3 oldQ = Closest(oldA, oldB, oldCenter, out oldT);
        Vector3 delta = Flat(center - q), oldDelta = Flat(oldCenter - oldQ);
        Vector3 ropeVelocity = Flat(q - (oldA + (oldB - oldA) * t)) / dt;
        bool wasTouching = previousNormal.sqrMagnitude > 0.1f;
        normal = (t > 0.001f && t < 0.999f) ? Vector3.Cross(Vector3.up, Flat(b - a)).normalized : delta.normalized;
        Vector3 reference = wasTouching ? previousNormal : oldDelta;
        if (reference.sqrMagnitude < 0.000001f) reference = -ropeVelocity;
        if (Vector3.Dot(normal, reference) < 0f) normal = -normal;
        if (normal.sqrMagnitude < 0.1f) return false;
        float distance = delta.magnitude, signed = Vector3.Dot(delta, normal);
        bool crossed = Vector3.Dot(oldDelta, normal) > 0f && signed <= 0f &&
            oldT > 0.001f && oldT < 0.999f && t > 0.001f && t < 0.999f;
        bool stillPushing = wasTouching && signed < radius &&
            (distance < radius * 2f || (signed < 0f && t > 0.001f && t < 0.999f));
        if (distance > radius + 0.03f && !crossed && !stillPushing) return false;
        Vector3 coreVelocity = Flat(center - oldCenter) / dt;
        float approach = Vector3.Dot(ropeVelocity - coreVelocity, normal);
        // 置いた瞬間の重なりや、糸が離れる動きだけではコアを押し出さない。
        if (!wasTouching && approach <= 0.001f) return false;
        if (approach < -0.02f && signed >= radius - 0.03f) return false;
        float correction = Mathf.Max(0f, radius - signed) * 0.6f / dt;
        speed = Mathf.Max(0f, Vector3.Dot(ropeVelocity, normal)) + correction;
        return speed > 0.001f;
    }
}
