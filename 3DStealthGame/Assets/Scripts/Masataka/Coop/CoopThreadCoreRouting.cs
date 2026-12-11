using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Local thread bends protect cores; failure of enemy routing never blocks player input.</summary>
internal static class CoopThreadCoreRouting
{
    private sealed class Circle
    {
        internal Vector3 Center;
        internal float Radius, MinY, MaxY;
    }
    private const double Turn = Math.PI * 2.0;
    private const double MaxAngle = Math.PI / 6.0;
    private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
    private static double Positive(double v) { v %= Turn; return v < 0 ? v + Turn : v; }
    private static Vector3 Direction(double angle) => new Vector3((float)Math.Cos(angle), 0f, (float)Math.Sin(angle));

    internal static List<Vector3> Protect(IReadOnlyList<Vector3> desired, IReadOnlyList<Vector3> previous,
        CoopTransportSolver.Body[] cores, float ropeRadius, float heightTolerance, Vector3 first, Vector3 second)
    {
        var path = new List<Vector3>();
        if (desired.Count >= 2) for (int i = 0; i < desired.Count; i++) path.Add(desired[i]);
        else { path.Add(first); path.Add(second); }
        path[0] = first; path[path.Count - 1] = second;
        var circles = Circles(cores, ropeRadius, heightTolerance, path);
        // Non-overlapping bounding circles also cover overlapping core clusters, avoiding
        // oscillation between mutually incompatible individual core projections.
        for (int pass = 0; pass < 3; pass++)
        {
            bool changed = false;
            foreach (var circle in circles)
            {
                float outer = circle.Radius / (float)Math.Cos(MaxAngle * 0.5) + 0.0005f;
                Vector3 preference = ClosestDirection(previous, circle.Center);
                if (preference.sqrMagnitude < 0.5f) preference = -Vector3.forward;
                for (int i = 0; i < path.Count; i++)
                {
                    if (!Height(path[i], circle)) continue;
                    Vector3 d = Flat(path[i] - circle.Center);
                    if (d.sqrMagnitude >= outer * outer) continue;
                    Vector3 v = circle.Center + (d.sqrMagnitude > 0.000001f ? d.normalized : preference) * (outer + 0.0005f);
                    v.y = path[i].y; path[i] = v; changed = true;
                }
                int nearest = NearestSegment(path, circle);
                bool force = pass == 0 && nearest >= 0 && WouldCross(previous, path, circle) && Gap(path, circle) > outer + 0.001f;
                var next = new List<Vector3> { path[0] };
                for (int i = 0; i + 1 < path.Count; i++)
                {
                    float t; Vector3 q = CoopTransportSolver.Closest(path[i], path[i + 1], circle.Center, out t);
                    bool cuts = Height(q, circle) && Flat(q - circle.Center).sqrMagnitude < circle.Radius * circle.Radius;
                    if (cuts || (force && i == nearest))
                    {
                        AddArc(next, path[i], path[i + 1], circle.Center, outer, preference);
                        changed = true;
                    }
                    next.Add(path[i + 1]);
                }
                path = next;
            }
            if (!changed) break;
        }
        return path;
    }

    private static List<Circle> Circles(CoopTransportSolver.Body[] cores, float ropeRadius, float tolerance, List<Vector3> path)
    {
        float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
        foreach (var p in path) { minY = Mathf.Min(minY, p.y); maxY = Mathf.Max(maxY, p.y); }
        var result = new List<Circle>();
        foreach (var core in cores)
            if (core.MaxY + tolerance >= minY && core.MinY - tolerance <= maxY)
                result.Add(new Circle { Center = core.Center, Radius = core.Radius + ropeRadius + 0.004f,
                    MinY = core.MinY - tolerance, MaxY = core.MaxY + tolerance });
        bool merged = true;
        while (merged)
        {
            merged = false;
            for (int i = 0; i < result.Count && !merged; i++) for (int j = i + 1; j < result.Count; j++)
            {
                var a = result[i]; var b = result[j]; Vector3 delta = Flat(b.Center - a.Center); float d = delta.magnitude;
                // Include arc construction margins in the cluster overlap test.
                if (d > (a.Radius + b.Radius) * 1.05f + 0.002f) continue;
                if (a.Radius < d + b.Radius)
                {
                    if (b.Radius >= d + a.Radius) { a.Center = b.Center; a.Radius = b.Radius; }
                    else
                    {
                        float radius = (d + a.Radius + b.Radius) * 0.5f;
                        if (d > 0.000001f) a.Center += delta * ((radius - a.Radius) / d);
                        a.Radius = radius;
                    }
                }
                a.MinY = Mathf.Min(a.MinY, b.MinY); a.MaxY = Mathf.Max(a.MaxY, b.MaxY);
                result.RemoveAt(j); merged = true; break;
            }
        }
        return result;
    }
    private static bool Height(Vector3 p, Circle circle) => p.y >= circle.MinY && p.y <= circle.MaxY;
    private static int NearestSegment(IReadOnlyList<Vector3> points, Circle circle)
    {
        int result = -1; float gap = float.PositiveInfinity;
        for (int i = 0; i + 1 < points.Count; i++)
        {
            float t; Vector3 p = CoopTransportSolver.Closest(points[i], points[i + 1], circle.Center, out t);
            if (!Height(p, circle)) continue;
            float d = Flat(p - circle.Center).sqrMagnitude;
            if (d < gap) { gap = d; result = i; }
        }
        return result;
    }
    private static float Gap(IReadOnlyList<Vector3> points, Circle circle)
    {
        int index = NearestSegment(points, circle); if (index < 0) return float.PositiveInfinity;
        float t; return Flat(CoopTransportSolver.Closest(points[index], points[index + 1], circle.Center, out t) - circle.Center).magnitude;
    }
    private static Vector3 ClosestDirection(IReadOnlyList<Vector3> points, Vector3 center)
    {
        Vector3 result = Vector3.zero; float gap = float.PositiveInfinity;
        for (int i = 0; i + 1 < points.Count; i++)
        {
            float t; Vector3 p = CoopTransportSolver.Closest(points[i], points[i + 1], center, out t);
            float d = Flat(p - center).sqrMagnitude;
            if (d < gap) { gap = d; result = Flat(p - center).normalized; }
        }
        return result;
    }
    private static Vector3 Sample(IReadOnlyList<Vector3> points, float t)
    {
        float left = CoopThreadPathSolver.Length(points) * t;
        for (int i = 0; i + 1 < points.Count; i++)
        {
            float length = Flat(points[i + 1] - points[i]).magnitude;
            if (left <= length && length > 0.000001f) return Vector3.Lerp(points[i], points[i + 1], left / length);
            left -= length;
        }
        return points[points.Count - 1];
    }
    private static bool WouldCross(IReadOnlyList<Vector3> old, IReadOnlyList<Vector3> current, Circle circle)
    {
        if (old.Count < 2) return false;
        Vector3 oldA = old[0], newA = current[0];
        for (int i = 1; i <= 32; i++)
        {
            Vector3 oldB = Sample(old, i / 32f), newB = Sample(current, i / 32f), normal;
            if (Height(newA, circle) && CoopTransportSolver.SweptSegment(oldA, oldB, newA, newB,
                circle.Center, circle.Center, circle.Radius, out normal)) return true;
            oldA = oldB; newA = newB;
        }
        return false;
    }
    private static void AddArc(List<Vector3> result, Vector3 a, Vector3 b, Vector3 center, float radius, Vector3 preference)
    {
        Vector3 da = Flat(a - center), db = Flat(b - center);
        double alpha = Math.Atan2(da.z, da.x), beta = Math.Atan2(db.z, db.x);
        double ta = Math.Acos(Math.Min(1.0, radius / Math.Max(radius, da.magnitude)));
        double tb = Math.Acos(Math.Min(1.0, radius / Math.Max(radius, db.magnitude)));
        double ccwStart = alpha + ta, ccw = Positive(beta - tb - ccwStart);
        double cwStart = alpha - ta, cw = -Positive(cwStart - beta - tb);
        float scoreCCW = Vector3.Dot(Direction(ccwStart + ccw * .5), preference);
        float scoreCW = Vector3.Dot(Direction(cwStart + cw * .5), preference);
        bool positive = scoreCCW > scoreCW + .0001f || (Math.Abs(scoreCCW - scoreCW) < .0001f && ccw <= -cw);
        double start = positive ? ccwStart : cwStart, sweep = positive ? ccw : cw;
        int count = Math.Max(1, (int)Math.Ceiling(Math.Abs(sweep) / MaxAngle));
        for (int i = 0; i <= count; i++)
        {
            Vector3 point = center + Direction(start + sweep * i / count) * radius;
            point.y = a.y + (b.y - a.y) * (i / (float)count);
            result.Add(point);
        }
    }
}
