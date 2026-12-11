using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Movement first. Enemy routing and core contact never roll back both players.</summary>
internal sealed class CoopTransportSolver
{
    internal sealed class Body
    {
        internal int Id;
        internal bool Player;
        internal Vector3 Position, CenterOffset;
        internal float Radius, MinY, MaxY;
        internal Body Copy() => (Body)MemberwiseClone();
        internal Vector3 Center => Position + CenterOffset;
    }
    internal sealed class Frame
    {
        internal Body[] Players, Cores;
        // Guide retains enemy wrapping history. Route is the actual shared thread,
        // including any local bends needed to avoid passing through a core.
        internal CoopThreadPathSolver Route, Guide;
        internal bool StraightResetRecovery;
        internal Frame Copy()
        {
            var f = new Frame { Players = new Body[Players.Length], Cores = new Body[Cores.Length],
                Route = Route.Clone(), Guide = (Guide ?? Route).Clone(), StraightResetRecovery = StraightResetRecovery };
            for (int i = 0; i < Players.Length; i++) f.Players[i] = Players[i].Copy();
            for (int i = 0; i < Cores.Length; i++) f.Cores[i] = Cores[i].Copy();
            return f;
        }
    }
    internal interface IWorld
    {
        Vector3 Constrain(Body body, Vector3 from, Vector3 desired);
        bool Route(CoopThreadPathSolver route, Vector3 first, Vector3 second);
    }
    internal float RopeRadius = 0.06f, AnchorHeight = 0.65f, HeightTolerance = 0.6f;
    internal float MaxLength = 12f, StepDistance = 0.04f, MaxCoreCorrection = 0.25f;
    internal int Iterations = 12, MaxSteps = 16;
    // Kept for the existing diagnostics API; shared transaction rejection is removed.
    internal int RejectedTrials => 0;
    internal string LastFailure { get; private set; }
    private const float Skin = 0.002f;
    private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
    private static bool Heights(Body a, Body b) => a.MinY < b.MaxY - Skin && b.MinY < a.MaxY - Skin;

    internal Frame Advance(Frame start, Vector3[] desired, IWorld world)
    {
        LastFailure = "";
        float maximum = 0f;
        foreach (var v in desired) maximum = Mathf.Max(maximum, Flat(v).magnitude);
        int steps = Mathf.Clamp((int)(maximum / Mathf.Max(0.005f, StepDistance)) + 1, 1, MaxSteps);
        var moves = new Vector3[desired.Length];
        for (int i = 0; i < moves.Length; i++)
        {
            moves[i] = Flat(desired[i]) / steps;
            float length = moves[i].magnitude;
            if (length > StepDistance) moves[i] *= StepDistance / length;
        }
        Frame current = start;
        for (int step = 0; step < steps; step++) current = AdvanceSmall(current, moves, world);
        return current;
    }

    private Frame AdvanceSmall(Frame start, Vector3[] moves, IWorld world)
    {
        Frame result = start.Copy();
        // Ordinary body contacts constrain only the body that is touching something.
        for (int i = 0; i < result.Players.Length; i++)
        {
            var p = result.Players[i];
            p.Position = world.Constrain(p, start.Players[i].Position, start.Players[i].Position + moves[i]);
        }
        for (int i = 0; i < result.Players.Length; i++)
        {
            var p = result.Players[i];
            p.Position = ConstrainBodies(p, start.Players[i].Position, p.Position, result, world);
        }
        if (result.Players.Length < 2) return result;
        LimitSeparation(start, result, world);
        Vector3 first = result.Players[0].Position + Vector3.up * AnchorHeight;
        Vector3 second = result.Players[1].Position + Vector3.up * AnchorHeight;
        var guide = result.Guide;
        if (!world.Route(guide, first, second))
        {
            // Enemy contacts are releasable. A broken wrapping history is not a
            // movement constraint, and must not retain a deleted enemy forever.
            guide = new CoopThreadPathSolver();
            if (!world.Route(guide, first, second))
            {
                guide.Reset();
                guide.Update(first, second, new List<CoopThreadPathSolver.Wall>(), 0);
                LastFailure = "敵への巻き付きを解除して継続";
            }
        }
        result.Guide = guide;
        var previous = start.Route.Points;
        var oldGuide = (start.Guide ?? start.Route).Points;
        // Only actual player displacement pushes the core. Enemy movement, defeat
        // and removal of pins are geometric changes, never a shooting force.
        var driven = PlayerDrivenPoints(previous, oldGuide, start, result, first, second);
        PushCores(start, result, previous, driven, world);
        if (result.StraightResetRecovery && ClearOfCores(guide.Points, result.Cores))
            result.StraightResetRecovery = false;
        // A requested reset is intentionally discontinuous: do not restore the old
        // core loop next tick, or teleport the core to make room for a straight line.
        // Normal protection resumes once the line has left any initial overlap.
        var safe = result.StraightResetRecovery ? CopyPoints(guide.Points, first, second) :
            CoopThreadCoreRouting.Protect(guide.Points, previous, result.Cores, RopeRadius, HeightTolerance, first, second);
        result.Route = guide.Clone();
        result.Route.SetTransportPoints(safe);
        return result;
    }

    private static List<Vector3> CopyPoints(IReadOnlyList<Vector3> source, Vector3 first, Vector3 second)
    {
        var result = new List<Vector3>();
        for (int i = 0; i < source.Count; i++) result.Add(source[i]);
        if (result.Count < 2) return new List<Vector3> { first, second };
        result[0] = first; result[result.Count - 1] = second; return result;
    }
    private bool ClearOfCores(IReadOnlyList<Vector3> points, Body[] cores)
    {
        foreach (var core in cores) for (int i = 0; i + 1 < points.Count; i++)
        {
            float t; Vector3 q = Closest(points[i], points[i + 1], core.Center, out t);
            if (q.y < core.MinY - HeightTolerance || q.y > core.MaxY + HeightTolerance) continue;
            float radius = (core.Radius + RopeRadius + 0.004f) / (float)Math.Cos(Math.PI / 12.0) + 0.004f;
            if (Flat(q - core.Center).sqrMagnitude <= radius * radius) return false;
        }
        return true;
    }

    private void LimitSeparation(Frame before, Frame result, IWorld world)
    {
        float allowed = Mathf.Max(MaxLength, Flat(before.Players[1].Position - before.Players[0].Position).magnitude);
        for (int pass = 0; pass < 4; pass++)
        {
            Vector3 delta = Flat(result.Players[1].Position - result.Players[0].Position);
            float distance = delta.magnitude;
            if (distance <= allowed + 0.00001f || distance < 0.00001f) break;
            Vector3 n = delta / distance;
            Vector3 a = Flat(result.Players[0].Position - before.Players[0].Position);
            Vector3 b = Flat(result.Players[1].Position - before.Players[1].Position);
            float awayA = Mathf.Max(0f, -Vector3.Dot(a, n)), awayB = Mathf.Max(0f, Vector3.Dot(b, n));
            float sum = awayA + awayB;
            if (sum < 0.000001f) break;
            float excess = distance - allowed;
            Vector3 targetA = result.Players[0].Position + n * (excess * awayA / sum);
            Vector3 targetB = result.Players[1].Position - n * (excess * awayB / sum);
            result.Players[0].Position = ConstrainBodies(result.Players[0], before.Players[0].Position, targetA, result, world);
            result.Players[1].Position = ConstrainBodies(result.Players[1], before.Players[1].Position, targetB, result, world);
        }
    }

    private static Vector3[] PlayerDrivenPoints(IReadOnlyList<Vector3> previous, IReadOnlyList<Vector3> guide,
        Frame before, Frame after, Vector3 first, Vector3 second)
    {
        if (previous.Count < 2) return new[] { first, second };
        Vector3 da = after.Players[0].Position - before.Players[0].Position;
        Vector3 db = after.Players[1].Position - before.Players[1].Position;
        var result = new Vector3[previous.Count];
        for (int i = 0; i < previous.Count; i++)
        {
            float best = float.PositiveInfinity, at = 0f; int segment = 0;
            for (int j = 0; j + 1 < guide.Count; j++)
            {
                float t; Vector3 q = Closest(guide[j], guide[j + 1], previous[i], out t);
                float gap = Flat(q - previous[i]).sqrMagnitude;
                if (gap < best) { best = gap; at = t; segment = j; }
            }
            Vector3 left = segment == 0 ? da : Vector3.zero;
            Vector3 right = segment + 2 >= guide.Count ? db : Vector3.zero;
            result[i] = previous[i] + Vector3.Lerp(left, right, at);
        }
        result[0] = previous[0] + da;
        result[result.Length - 1] = previous[previous.Count - 1] + db;
        return result;
    }

    private void PushCores(Frame before, Frame result, IReadOnlyList<Vector3> previous, Vector3[] driven, IWorld world)
    {
        if (previous.Count < 2 || previous.Count != driven.Length) return;
        for (int pass = 0; pass < Iterations; pass++)
        {
            bool changed = false;
            for (int index = 0; index < result.Cores.Length; index++)
            {
                var core = result.Cores[index]; float radius = (core.Radius + RopeRadius + 0.004f) / (float)Math.Cos(Math.PI / 12.0) + 0.004f;
                for (int segment = 0; segment + 1 < driven.Length; segment++)
                {
                    Vector3 ma = Flat(driven[segment] - previous[segment]);
                    Vector3 mb = Flat(driven[segment + 1] - previous[segment + 1]);
                    if (Mathf.Max(ma.sqrMagnitude, mb.sqrMagnitude) < 0.00000001f) continue;
                    float t; Vector3 q = Closest(driven[segment], driven[segment + 1], core.Center, out t);
                    if (q.y < core.MinY - HeightTolerance || q.y > core.MaxY + HeightTolerance) continue;
                    Vector3 delta = Flat(core.Center - q), entry;
                    bool crossing = SweptSegment(previous[segment], previous[segment + 1], driven[segment], driven[segment + 1],
                        before.Cores[index].Center, core.Center, radius, out entry);
                    Vector3 normal = delta.sqrMagnitude > 0.0000001f ? delta.normalized : entry;
                    if (crossing)
                    {
                        Vector3 plane = Vector3.Cross(Vector3.up, Flat(driven[segment + 1] - driven[segment])).normalized;
                        if (Vector3.Dot(plane, entry) < 0f) plane = -plane;
                        normal = plane.sqrMagnitude > 0.5f ? plane : entry;
                    }
                    if (normal.sqrMagnitude < 0.5f || Vector3.Dot(Vector3.Lerp(ma, mb, t), normal) <= 0.000001f) continue;
                    if (!crossing && delta.sqrMagnitude >= radius * radius) continue;
                    float signed = Vector3.Dot(delta, normal);
                    float lateral = Mathf.Max(0f, delta.sqrMagnitude - signed * signed);
                    if (lateral >= radius * radius) continue;
                    float depth = Mathf.Sqrt(radius * radius - lateral) - signed;
                    if (depth <= 0.0001f) continue;
                    Vector3 desired = core.Position + normal * (depth + Skin);
                    Vector3 total = Flat(desired - before.Cores[index].Position);
                    if (total.magnitude > MaxCoreCorrection) desired = before.Cores[index].Position + total.normalized * MaxCoreCorrection;
                    Vector3 accepted = ConstrainBodies(core, core.Position, desired, result, world);
                    if (Flat(accepted - core.Position).sqrMagnitude > 0.00000001f) changed = true;
                    core.Position = accepted;
                }
            }
            if (!changed) break;
        }
    }
    private static Vector3 ConstrainBodies(Body body, Vector3 from, Vector3 desired, Frame frame, IWorld world)
    {
        Vector3 target = desired;
        // Recheck after sliding: resolving one contact must not move into another.
        for (int pass = 0; pass < 3; pass++)
        {
            Vector3 prior = target;
            foreach (var other in frame.Players)
                if (other.Id != body.Id && Heights(body, other))
                    target = ClipCircle(from, target, body.CenterOffset, other.Center, body.Radius + other.Radius);
            foreach (var other in frame.Cores)
                if (other.Id != body.Id && Heights(body, other))
                    target = ClipCircle(from, target, body.CenterOffset, other.Center, body.Radius + other.Radius);
            target = world.Constrain(body, from, target);
            if (Flat(target - prior).sqrMagnitude < 0.00000001f) break;
        }
        return target;
    }

    // Capsule/circle style local contact. Pre-existing overlap permits tangent/outward
    // movement so a stationary pair elsewhere cannot lock the entire simulation.
    internal static Vector3 ClipCircle(Vector3 from, Vector3 desired, Vector3 offset, Vector3 other, float radius)
    {
        Vector3 position = from, remaining = Flat(desired - from);
        for (int pass = 0; pass < 3 && remaining.sqrMagnitude > 0.00000001f; pass++)
        {
            Vector3 separation = Flat(position + offset - other);
            float distance = separation.magnitude;
            if (distance < radius + 0.0001f)
            {
                if (distance < 0.00001f) return position + remaining;
                Vector3 normal = separation / distance;
                float into = Vector3.Dot(remaining, normal);
                if (into < 0f) remaining -= normal * into;
                return position + remaining;
            }
            float lengthSquared = remaining.sqrMagnitude;
            float dot = Vector3.Dot(separation, remaining);
            float discriminant = dot * dot - lengthSquared * (separation.sqrMagnitude - radius * radius);
            if (dot >= 0f || discriminant <= 0f) return position + remaining;
            float fraction = (-dot - Mathf.Sqrt(discriminant)) / lengthSquared;
            if (fraction < 0f || fraction > 1f) return position + remaining;
            // Small contact skin is local; do not cancel the other player's move.
            float safe = Mathf.Max(0f, fraction - 0.001f / Mathf.Sqrt(lengthSquared));
            position += remaining * safe;
            remaining *= 1f - safe;
            Vector3 n = Flat(position + offset - other).normalized;
            float toward = Vector3.Dot(remaining, n);
            if (toward < 0f) remaining -= n * toward;
        }
        return position;
    }
    internal static Vector3 Closest(Vector3 a, Vector3 b, Vector3 p, out float t)
    {
        Vector3 v = Flat(b - a);
        t = v.sqrMagnitude > 0.0000001f ? Mathf.Clamp01(Vector3.Dot(Flat(p - a), v) / v.sqrMagnitude) : 0f;
        return a + (b - a) * t;
    }
    internal static bool SweptSegment(Vector3 oldA, Vector3 oldB, Vector3 a, Vector3 b,
        Vector3 oldCenter, Vector3 center, float radius, out Vector3 normal)
    {
        normal = Vector3.zero;
        Vector3 ma = Flat(a - oldA), mb = Flat(b - oldB), mc = Flat(center - oldCenter);
        float bound = Mathf.Max((ma - mc).magnitude, (mb - mc).magnitude);
        if (bound < 0.000001f) return false;
        float at = 0f;
        for (int i = 0; i < 96; i++)
        {
            Vector3 sa = Vector3.Lerp(oldA, a, at), sb = Vector3.Lerp(oldB, b, at), c = Vector3.Lerp(oldCenter, center, at);
            float t; Vector3 d = Flat(c - Closest(sa, sb, c, out t)); float length = d.magnitude;
            if (length > 0.000001f) normal = d / length;
            if (length > 0.000001f && length <= radius + 0.0001f)
            {
                Vector3 n = d / length;
                if (Vector3.Dot(Vector3.Lerp(ma, mb, t) - mc, n) > 0.00001f) { normal = n; return true; }
            }
            if (at >= 1f) return false;
            float advance = length > radius + 0.0001f ? (length - radius) / bound : Mathf.Max(0.001f, radius * 0.05f / bound);
            at = Mathf.Min(1f, at + advance);
        }
        // An exhausted search is not proof of clearance. Reject/resolve conservatively,
        // rather than silently allowing a potential crossing through a topology jump.
        if (normal.sqrMagnitude < 0.5f) normal = Vector3.Cross(Vector3.up, Flat(oldB - oldA)).normalized;
        if (normal.sqrMagnitude < 0.5f) normal = Vector3.forward;
        return true;
    }
}
