using System.Collections.Generic;
using UnityEngine;

/// <summary>糸の実際の線分同士が交差してできた輪を、XZ平面で調べる。</summary>
internal static class CoopThreadLoopMath
{
    internal sealed class Loop
    {
        internal readonly List<Vector3> Points = new List<Vector3>();
        internal float Area, Height;
    }
    private static float Cross(Vector3 a, Vector3 b) => a.x * b.z - a.z * b.x;
    private static bool Finite(Vector3 p) => !(float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsNaN(p.z) ||
        float.IsInfinity(p.x) || float.IsInfinity(p.y) || float.IsInfinity(p.z));

    internal static bool Intersection(Vector3 a, Vector3 b, Vector3 c, Vector3 d,
        float heightTolerance, out Vector3 point)
    {
        point = Vector3.zero;
        Vector3 r = CoopThreadPushMath.Flat(b - a), s = CoopThreadPushMath.Flat(d - c);
        float divisor = Cross(r, s);
        if (r.sqrMagnitude < 0.00000001f || s.sqrMagnitude < 0.00000001f ||
            Mathf.Abs(divisor) <= 0.000001f * Mathf.Sqrt(r.sqrMagnitude * s.sqrMagnitude)) return false;
        Vector3 delta = c - a;
        float t = Cross(delta, s) / divisor, u = Cross(delta, r) / divisor;
        if (t < -0.00001f || t > 1.00001f || u < -0.00001f || u > 1.00001f) return false;
        Vector3 first = Vector3.Lerp(a, b, t), second = Vector3.Lerp(c, d, u);
        if (Mathf.Abs(first.y - second.y) > Mathf.Max(0f, heightTolerance)) return false;
        point = (first + second) * 0.5f;
        return true;
    }

    internal static void FindLoops(IReadOnlyList<Vector3> path, float heightTolerance, float minArea, List<Loop> result)
    {
        result.Clear();
        if (path == null || path.Count < 4) return;
        for (int i = 0; i < path.Count; i++) if (!Finite(path[i])) return;
        for (int i = 0; i + 1 < path.Count; i++)
        {
            // 隣接する線分の共有端点を、閉じた輪と誤認しない。
            for (int j = i + 2; j + 1 < path.Count; j++)
            {
                Vector3 crossing;
                if (!Intersection(path[i], path[i + 1], path[j], path[j + 1], heightTolerance, out crossing)) continue;
                var loop = new Loop(); loop.Points.Add(crossing);
                for (int k = i + 1; k <= j; k++) loop.Points.Add(path[k]);
                double twiceArea = 0; float height = 0;
                for (int k = 0; k < loop.Points.Count; k++)
                {
                    Vector3 p = loop.Points[k] - crossing;
                    Vector3 q = loop.Points[(k + 1) % loop.Points.Count] - crossing;
                    twiceArea += (double)p.x * q.z - (double)p.z * q.x;
                    height += loop.Points[k].y;
                }
                loop.Area = (float)System.Math.Abs(twiceArea * 0.5);
                loop.Height = height / loop.Points.Count;
                if (loop.Area > Mathf.Max(0.000001f, minArea)) result.Add(loop);
            }
        }
    }

    internal static bool Contains(Loop loop, Vector3 point)
    {
        bool inside = false;
        for (int i = 0, j = loop.Points.Count - 1; i < loop.Points.Count; j = i++)
        {
            Vector3 a = loop.Points[j], b = loop.Points[i];
            float t;
            Vector3 closest = CoopThreadPushMath.Closest(a, b, point, out t);
            // 輪の線上は「内側」として扱わない。
            if (CoopThreadPushMath.Flat(point - closest).sqrMagnitude < 0.000025f) return false;
            if ((a.z > point.z) != (b.z > point.z) &&
                point.x < (b.x - a.x) * (point.z - a.z) / (b.z - a.z) + a.x) inside = !inside;
        }
        return inside;
    }
}
