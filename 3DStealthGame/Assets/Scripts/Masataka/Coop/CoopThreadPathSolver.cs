using System.Collections.Generic;
using UnityEngine;

/// <summary>水平面の凸四角形を避ける経路。既存の角を保ち、不要になった角だけ外す。</summary>
internal sealed class CoopThreadPathSolver
{
    internal sealed class Wall
    {
        internal int Id;
        internal Vector3[] Corners;
        internal Wall(int id, Vector3[] corners) { Id = id; Corners = corners; }
    }
    private struct Pin
    {
        internal int Wall, Corner;
        internal Pin(int wall, int corner) { Wall = wall; Corner = corner; }
    }
    private readonly List<Pin> pins = new List<Pin>();
    private readonly List<Vector3> points = new List<Vector3>();
    internal IReadOnlyList<Vector3> Points => points;
    internal bool HasPinsFor(int wallId)
    { foreach (var pin in pins) if (pin.Wall == wallId) return true; return false; }

    private bool hasPreviousGeometry;
    private Vector3 previousStart, previousEnd;
    private readonly List<Wall> previousWalls = new List<Wall>();
    private readonly List<Wall> intermediateWalls = new List<Wall>();
    internal int Revision { get; private set; }
    internal CoopThreadPathSolver Clone()
    {
        var copy = new CoopThreadPathSolver();
        copy.pins.AddRange(pins); copy.points.AddRange(points); copy.Revision = Revision;
        copy.hasPreviousGeometry = hasPreviousGeometry; copy.previousStart = previousStart; copy.previousEnd = previousEnd;
        foreach (var wall in previousWalls) copy.previousWalls.Add(new Wall(wall.Id, (Vector3[])wall.Corners.Clone()));
        return copy;
    }
    internal void SetTransportPoints(IReadOnlyList<Vector3> value)
    {
        bool changed = points.Count != value.Count;
        if (!changed) for (int i = 0; i < points.Count; i++)
            if ((points[i] - value[i]).sqrMagnitude > 0.00000001f) { changed = true; break; }
        points.Clear(); for (int i = 0; i < value.Count; i++) points.Add(value[i]);
        if (changed) Revision++;
    }
    internal void Reset() { hasPreviousGeometry = false; previousWalls.Clear(); intermediateWalls.Clear(); if (pins.Count > 0) Revision++; pins.Clear(); points.Clear(); }
    private static float Cross(Vector3 a, Vector3 b) => a.x * b.z - a.z * b.x;
    private static float Distance(Vector3 a, Vector3 b) { a.y = b.y = 0f; return Vector3.Distance(a, b); }

    // 内側を少しだけ縮めて調べる。角や外周に接する線は通せるが、内部横断は通さない。
    internal static bool CutsWall(Vector3 a, Vector3 b, Wall wall)
    {
        float enter = 0f, exit = 1f;
        Vector3 move = b - a;
        for (int i = 0; i < wall.Corners.Length; i++)
        {
            Vector3 p = wall.Corners[i], edge = wall.Corners[(i + 1) % wall.Corners.Length] - p;
            float length = Mathf.Sqrt(edge.x * edge.x + edge.z * edge.z);
            if (length < 0.00001f) return false;
            float origin = Cross(edge, a - p) / length - 0.0001f;
            float direction = Cross(edge, move) / length;
            if (Mathf.Abs(direction) < 0.000001f) { if (origin < 0f) return false; continue; }
            float t = -origin / direction;
            if (direction > 0f) enter = Mathf.Max(enter, t); else exit = Mathf.Min(exit, t);
            if (enter >= exit - 0.000001f) return false;
        }
        return exit > 0f && enter < 1f && exit - enter > 0.000001f;
    }
    internal static bool Visible(Vector3 a, Vector3 b, IList<Wall> walls)
    {
        foreach (var wall in walls) if (CutsWall(a, b, wall)) return false;
        return true;
    }
    private static bool Inside(Vector3 point, Wall wall)
    {
        for (int i = 0; i < wall.Corners.Length; i++)
        {
            Vector3 edge = wall.Corners[(i + 1) % wall.Corners.Length] - wall.Corners[i];
            if (Cross(edge, point - wall.Corners[i]) <= 0.00001f) return false;
        }
        return true;
    }
    private static bool InsideAny(Vector3 point, IList<Wall> walls)
    { foreach (var wall in walls) if (Inside(point, wall)) return true; return false; }

    // 壁際では腕のアニメーションだけが壁に入る。プレイヤーは動かさず、糸の端を表面へ逃がす。
    // 重なった壁にも対応するため、候補がすべての壁の外側か確認してから採用する。
    internal static bool TrySurfaceEndpoint(Vector3 point, IList<Wall> walls, float maxCorrection, out Vector3 surface)
    {
        surface = point;
        if (!InsideAny(point, walls)) return true;
        float best = maxCorrection * maxCorrection;
        bool found = false;
        foreach (var wall in walls)
        {
            for (int i = 0; i < wall.Corners.Length; i++)
            {
                Vector3 a = wall.Corners[i], b = wall.Corners[(i + 1) % wall.Corners.Length];
                Vector3 edge = b - a; edge.y = 0f;
                float lengthSquared = edge.sqrMagnitude;
                if (lengthSquared < 0.000001f) continue;
                Vector3 delta = point - a; delta.y = 0f;
                float t = Mathf.Clamp01(Vector3.Dot(delta, edge) / lengthSquared);
                Vector3 outside = new Vector3(edge.z, 0f, -edge.x).normalized * 0.002f;
                Vector3 candidate = a + edge * t + outside; candidate.y = point.y;
                float distance = (candidate - point).sqrMagnitude;
                if (distance >= best || InsideAny(candidate, walls)) continue;
                surface = candidate; best = distance; found = true;
            }
        }
        return found;
    }
    private static bool Find(Pin pin, IList<Wall> walls, out Vector3 point)
    {
        foreach (var wall in walls) if (wall.Id == pin.Wall && pin.Corner < wall.Corners.Length)
        { point = wall.Corners[pin.Corner]; return true; }
        point = Vector3.zero; return false;
    }
    private void Rebuild(Vector3 a, Vector3 b, IList<Wall> walls)
    {
        points.Clear(); points.Add(a);
        foreach (var pin in pins) { Vector3 p; if (Find(pin, walls, out p)) points.Add(p); }
        points.Add(b);
    }
    private Wall PreviousWall(Wall current)
    {
        foreach (var old in previousWalls)
            if (old.Id == current.Id && old.Corners.Length == current.Corners.Length) return old;
        return null;
    }
    private static float FlatDistance(Vector3 a, Vector3 b)
    { a.y = b.y = 0f; return Vector3.Distance(a, b); }
    private void RememberGeometry(Vector3 a, Vector3 b, IList<Wall> walls)
    {
        previousStart = a; previousEnd = b; hasPreviousGeometry = true;
        for (int i = 0; i < walls.Count; i++)
        {
            var wall = walls[i];
            if (i >= previousWalls.Count) previousWalls.Add(new Wall(wall.Id, new Vector3[wall.Corners.Length]));
            var copy = previousWalls[i]; copy.Id = wall.Id;
            if (copy.Corners.Length != wall.Corners.Length) copy.Corners = new Vector3[wall.Corners.Length];
            System.Array.Copy(wall.Corners, copy.Corners, wall.Corners.Length);
        }
        if (previousWalls.Count > walls.Count) previousWalls.RemoveRange(walls.Count, previousWalls.Count - walls.Count);
    }
    internal bool Update(Vector3 a, Vector3 b, IList<Wall> walls, int maxPins)
    {
        float movement = 0f;
        if (hasPreviousGeometry)
        {
            movement = Mathf.Max(FlatDistance(a, previousStart), FlatDistance(b, previousEnd));
            foreach (var wall in walls)
            {
                var old = PreviousWall(wall);
                if (old == null) continue;
                for (int i = 0; i < wall.Corners.Length; i++)
                    movement = Mathf.Max(movement, FlatDistance(old.Corners[i], wall.Corners[i]));
            }
        }
        int steps = hasPreviousGeometry ? Mathf.Clamp((int)(movement / 0.08f) + 1, 1, 64) : 1;
        bool valid = true;
        if (steps == 1) valid = UpdateStep(a, b, walls, maxPins);
        else
        {
            // 現在位置だけでは、敵や手が1更新で糸を跨いだことを検出できない。
            // 前回の形を複製して保持し、同じIDの敵・壁と両端を途中まで動かしながら経路を解く。
            for (int i = 0; i < walls.Count; i++)
            {
                var wall = walls[i];
                if (i >= intermediateWalls.Count) intermediateWalls.Add(new Wall(wall.Id, new Vector3[wall.Corners.Length]));
                intermediateWalls[i].Id = wall.Id;
                if (intermediateWalls[i].Corners.Length != wall.Corners.Length)
                    intermediateWalls[i].Corners = new Vector3[wall.Corners.Length];
            }
            if (intermediateWalls.Count > walls.Count) intermediateWalls.RemoveRange(walls.Count, intermediateWalls.Count - walls.Count);
            for (int step = 1; step <= steps; step++)
            {
                float t = step / (float)steps;
                for (int i = 0; i < walls.Count; i++)
                {
                    var current = walls[i]; var old = PreviousWall(current);
                    for (int corner = 0; corner < current.Corners.Length; corner++)
                        intermediateWalls[i].Corners[corner] = old == null ? current.Corners[corner] :
                            Vector3.Lerp(old.Corners[corner], current.Corners[corner], t);
                }
                // 途中の一時的な重なりで失敗しても、最終位置で経路を復帰できるかまで調べる。
                valid = UpdateStep(Vector3.Lerp(previousStart, a, t), Vector3.Lerp(previousEnd, b, t), intermediateWalls, maxPins);
            }
        }
        RememberGeometry(a, b, walls);
        return valid;
    }
    private bool UpdateStep(Vector3 a, Vector3 b, IList<Wall> walls, int maxPins)
    {
        string before = Signature();
        for (int i = pins.Count - 1; i >= 0; i--)
        { Vector3 p; if (!Find(pins[i], walls, out p)) pins.RemoveAt(i); }
        Rebuild(a, b, walls);
        // 近道が壁を通らない場合だけ、引っかかりを解く。
        bool simplified = true;
        while (simplified)
        {
            simplified = false;
            for (int i = 0; i < pins.Count; i++)
                if (Visible(points[i], points[i + 2], walls))
                { pins.RemoveAt(i); Rebuild(a, b, walls); simplified = true; break; }
        }
        for (int pass = 0; pass <= maxPins; pass++)
        {
            int blocked = -1;
            for (int i = 0; i < points.Count - 1; i++)
                if (!Visible(points[i], points[i + 1], walls)) { blocked = i; break; }
            if (blocked < 0)
            {
                if (before != Signature()) Revision++;
                return true;
            }
            var detour = Shortest(points[blocked], points[blocked + 1], walls);
            if (detour == null || detour.Count == 0 || pins.Count + detour.Count > maxPins)
            { if (before != Signature()) Revision++; return false; }
            pins.InsertRange(blocked, detour);
            Rebuild(a, b, walls);
        }
        if (before != Signature()) Revision++;
        return false;
    }
    private string Signature()
    {
        var text = new System.Text.StringBuilder();
        foreach (var p in pins) text.Append(p.Wall).Append(':').Append(p.Corner).Append(';');
        return text.ToString();
    }
    private static List<Pin> Shortest(Vector3 start, Vector3 end, IList<Wall> walls)
    {
        var nodes = new List<Vector3> { start, end };
        var keys = new List<Pin> { new Pin(-1, -1), new Pin(-1, -1) };
        foreach (var wall in walls) for (int i = 0; i < wall.Corners.Length; i++)
        { nodes.Add(wall.Corners[i]); keys.Add(new Pin(wall.Id, i)); }
        int count = nodes.Count;
        var cost = new float[count]; var previous = new int[count]; var visited = new bool[count];
        for (int i = 0; i < count; i++) { cost[i] = float.PositiveInfinity; previous[i] = -1; }
        cost[0] = 0f;
        for (int step = 0; step < count; step++)
        {
            int current = -1;
            for (int i = 0; i < count; i++) if (!visited[i] && (current < 0 || cost[i] < cost[current])) current = i;
            if (current < 0 || float.IsPositiveInfinity(cost[current])) break;
            if (current == 1) break;
            visited[current] = true;
            for (int next = 1; next < count; next++)
            {
                if (visited[next] || !Visible(nodes[current], nodes[next], walls)) continue;
                float candidate = cost[current] + Distance(nodes[current], nodes[next]);
                if (candidate + 0.00001f < cost[next]) { cost[next] = candidate; previous[next] = current; }
            }
        }
        if (previous[1] < 0) return null;
        var result = new List<Pin>();
        for (int i = previous[1]; i > 0; i = previous[i]) result.Add(keys[i]);
        result.Reverse(); return result;
    }
    internal static float Length(IReadOnlyList<Vector3> path)
    { float length = 0f; for (int i = 1; i < path.Count; i++) length += Distance(path[i - 1], path[i]); return length; }
}
