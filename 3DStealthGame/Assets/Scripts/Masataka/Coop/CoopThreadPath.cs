using System.Collections.Generic;
using UnityEngine;

/// <summary>描画・コア押し・長さ制限で共用する経路。壁の四隅と、敵の丸い外周に対応。</summary>
[DisallowMultipleComponent]
public sealed class CoopThreadPath : MonoBehaviour
{
    public static CoopThreadPath Active { get; private set; }
    public bool wrapWalls = true;
    public bool wrapTargets = true;
    public LayerMask wallLayers = ~0;
    [Min(0.01f)] public float cornerClearance = 0.08f;
    [Tooltip("壁に手が少し入ったとき、糸の端だけ壁の表面へ移す最大距離。プレイヤーは移動しません。")]
    [Min(0f)] public float handWallTolerance = 0.5f;
    [Min(0.5f)] public float searchMargin = 3f;
    [Range(1, 32)] public int maxCorners = 32;
    [Range(1, 128)] public int maxWalls = 64;
    [Header("実行中の診断")]
    [SerializeField] private string debugStatus = "端点待ち";
    [SerializeField] private int cornerCount;
    [SerializeField] private float routedLength;
    [SerializeField] private int wrapTargetCount;
    public int WrapTargetCount => wrapTargetCount;
    public string DebugStatus => debugStatus;
    public int CornerCount => cornerCount;
    public float RoutedLength => routedLength;
    public bool HasEndpoints { get; private set; }
    public bool IsValid { get; private set; }
    public int Revision => IsReplica ? replicaRevision : (transportOwned ? transportRevision : solver.Revision);
    public IReadOnlyList<Vector3> Points => IsReplica ? replicaPoints : (transportOwned ? (IReadOnlyList<Vector3>)transportPoints : solver.Points);
    public bool IsReplica { get; private set; }
    private int replicaRevision;
    private readonly List<Vector3> replicaPoints = new List<Vector3>();
    public void ApplyReplica(CoopThreadState state)
    {
        IsReplica = true; replicaPoints.Clear();
        IsValid = state != null && state.valid;
        if (IsValid) replicaPoints.AddRange(state.points);
        replicaRevision = state != null ? state.revision : 0;
        HasEndpoints = IsValid && replicaPoints.Count >= 2;
        cornerCount = Mathf.Max(0, replicaPoints.Count - 2);
        routedLength = CoopThreadPathSolver.Length(replicaPoints);
        debugStatus = IsValid ? "ホスト確定経路を表示" : "ホスト経路なし";
    }
    private bool transportOwned;
    private int transportRevision;
    private readonly List<Vector3> transportPoints = new List<Vector3>();
    internal void CommitTransport(CoopThreadPathSolver route)
    {
        transportOwned = true; IsReplica = false; transportPoints.Clear();
        if (route != null) transportPoints.AddRange(route.Points);
        IsValid = HasEndpoints = transportPoints.Count >= 2;
        transportRevision = route != null ? route.Revision : 0;
        cornerCount = Mathf.Max(0, transportPoints.Count - 2);
        routedLength = CoopThreadPathSolver.Length(transportPoints);
        debugStatus = IsValid ? "運搬シミュレーション確定経路" : "運搬の端点待ち";
    }
    internal List<CoopThreadPathSolver.Wall> TransportWalls(Vector3 a, Vector3 b, CoopThreadPathSolver history)
    {
        var result = new List<CoopThreadPathSolver.Wall>();
        if (wrapWalls)
        {
            Vector3 center = (a + b) * 0.5f;
            float radius = Vector3.Distance(a, b) * 0.5f + Mathf.Max(0.5f, searchMargin);
            var boxes = new List<BoxCollider>();
            foreach (var candidate in Physics.OverlapSphere(center, radius, wallLayers, QueryTriggerInteraction.Ignore))
            {
                var box = candidate as BoxCollider;
                if (box == null || !box.enabled || box.isTrigger || box.GetComponentInParent<PlayerController>() != null ||
                    box.GetComponentInParent<Core>() != null || box.GetComponentInParent<EnemyManager>() != null ||
                    box.GetComponentInParent<CoopThreadWrapTarget>() != null ||
                    (box.attachedRigidbody != null && !box.attachedRigidbody.isKinematic) ||
                    Mathf.Abs(Vector3.Dot(box.transform.up, Vector3.up)) < 0.999f) continue;
                if (box.bounds.max.y <= center.y + 0.01f || box.bounds.min.y >= center.y - 0.01f) continue;
                boxes.Add(box);
            }
            foreach (var pair in trackedWalls)
                if (pair.Value != null && pair.Value.enabled && pair.Value.gameObject.activeInHierarchy &&
                    history.HasPinsFor(pair.Key) && !boxes.Contains(pair.Value)) boxes.Add(pair.Value);
            boxes.Sort((x, y) => x.GetInstanceID().CompareTo(y.GetInstanceID()));
            foreach (var box in boxes)
            {
                if (result.Count >= maxWalls) break;
                Vector3 c = box.transform.TransformPoint(box.center);
                Vector3 x = CoopThreadPushMath.Flat(box.transform.TransformVector(Vector3.right * (box.size.x * 0.5f)));
                Vector3 z = CoopThreadPushMath.Flat(box.transform.TransformVector(Vector3.forward * (box.size.z * 0.5f)));
                x += x.normalized * Mathf.Max(0.01f, cornerClearance); z += z.normalized * Mathf.Max(0.01f, cornerClearance); c.y = center.y;
                var corners = new[] { c - x - z, c + x - z, c + x + z, c - x + z };
                Vector3 e = corners[1] - corners[0], f = corners[2] - corners[1];
                if (e.x * f.z - e.z * f.x < 0f) System.Array.Reverse(corners);
                result.Add(new CoopThreadPathSolver.Wall(box.GetInstanceID(), corners)); trackedWalls[box.GetInstanceID()] = box;
            }
        }
        if (wrapTargets)
            foreach (var target in CoopThreadWrapTarget.Active)
                if (target != null && target.isActiveAndEnabled && target.gameObject.activeInHierarchy &&
                    (target.InRange(a, b, searchMargin) || history.HasPinsFor(target.GetInstanceID())))
                    result.Add(target.Build((a.y + b.y) * 0.5f, cornerClearance));
        return result;
    }
    private CoopThreadVisual visual;
    private readonly CoopThreadPathSolver solver = new CoopThreadPathSolver();
    private readonly List<CoopThreadPathSolver.Wall> walls = new List<CoopThreadPathSolver.Wall>();
    private Transform oldFirst, oldSecond;
    private Vector3 oldStart, oldEnd, oldFirstRootPosition, oldSecondRootPosition;
    private bool hadPath;
    private struct TargetSample
    {
        internal CoopThreadWrapTarget Target;
        internal Vector3 Center;
        internal float Radius, HalfHeight;
        internal int Sides;
    }
    private readonly List<TargetSample> targetSamples = new List<TargetSample>();
    private readonly Dictionary<int, BoxCollider> trackedWalls = new Dictionary<int, BoxCollider>();
    private bool TargetsUnchanged()
    {
        if (!wrapTargets) return true;
        var active = CoopThreadWrapTarget.Active;
        if (active.Count != targetSamples.Count) return false;
        for (int i = 0; i < active.Count; i++)
        {
            var target = active[i]; var sample = targetSamples[i];
            if (target == null || target != sample.Target || (target.WorldCenter - sample.Center).sqrMagnitude > 0.00000001f ||
                target.radius != sample.Radius || target.sides != sample.Sides || target.halfHeight != sample.HalfHeight) return false;
        }
        return true;
    }
    private void CacheTargets()
    {
        targetSamples.Clear();
        foreach (var target in CoopThreadWrapTarget.Active)
            if (target != null) targetSamples.Add(new TargetSample { Target = target, Center = target.WorldCenter,
                Radius = target.radius, HalfHeight = target.halfHeight, Sides = target.sides });
    }

    private int lastFrame = -1;
    private void OnEnable()
    {
        if (Active == null) Active = this;
        ResetPath();
        if (GetComponent<CoopThreadEncirclementDetector>() == null)
            gameObject.AddComponent<CoopThreadEncirclementDetector>();
    }
    private void OnDisable() { if (Active == this) Active = null; ResetPath(); }
    public void ResetPath() { transportOwned = false; transportPoints.Clear(); replicaPoints.Clear(); solver.Reset(); trackedWalls.Clear(); targetSamples.Clear(); IsValid = HasEndpoints = hadPath = false; lastFrame = -1; cornerCount = wrapTargetCount = 0; routedLength = 0f; }
    public bool Refresh()
    {
        if (CoopGameSession.Instance != null && CoopGameSession.Instance.UnifiedTransportActive && CoopGameSession.Instance.IsHost)
            return transportOwned && IsValid;
        if (visual == null) visual = GetComponent<CoopThreadVisual>();
        var session = CoopGameSession.Instance;
        if (session != null && !session.IsHost)
        {
            Transform localFirst, localSecond;
            if (visual != null && visual.TryGetEndpoints(out localFirst, out localSecond))
            { oldFirst = localFirst; oldSecond = localSecond; }
            // ゲストは描画・判定用の経路を作り直さない。
            return IsReplica && IsValid;
        }
        Transform first, second;
        if (!isActiveAndEnabled || visual == null || !visual.TryGetEndpoints(out first, out second))
        { ResetPath(); debugStatus = "両端の手を取得できていない"; return false; }
        Vector3 a = first.position, b = second.position;
        if (!Finite(a) || !Finite(b)) { ResetPath(); debugStatus = "端点の座標が不正"; return false; }
        // 同じフレームの長さ制限・押し判定・描画で同じ経路を何度も解かない。
        // 敵が動いた/形状が変わった場合は、端点が静止していても再計算する。
        if (hadPath && IsValid && lastFrame == Time.frameCount && oldFirst == first && oldSecond == second &&
            (a - oldStart).sqrMagnitude == 0f && (b - oldEnd).sqrMagnitude == 0f && TargetsUnchanged()) return true;
        lastFrame = Time.frameCount; CacheTargets();
        Vector3 rootA = PlayerRoot(first).position, rootB = PlayerRoot(second).position;
        // 腕のアニメーションの大きな変化をプレイヤーのワープと誤認しない。
        if (hadPath && (oldFirst != first || oldSecond != second ||
            (rootA - oldFirstRootPosition).sqrMagnitude > 9f || (rootB - oldSecondRootPosition).sqrMagnitude > 9f)) solver.Reset();
        oldFirstRootPosition = rootA; oldSecondRootPosition = rootB;
        HasEndpoints = true; oldFirst = first; oldSecond = second;
        oldStart = a; oldEnd = b; hadPath = true;
        walls.Clear();
        wrapTargetCount = 0;
        if (wrapWalls)
        {
            Vector3 center = (a + b) * 0.5f;
            float radius = Vector3.Distance(a, b) * 0.5f + Mathf.Max(0.5f, searchMargin);
            var candidates = new List<BoxCollider>();
            foreach (var c in Physics.OverlapSphere(center, radius, wallLayers, QueryTriggerInteraction.Ignore))
            {
                var box = c as BoxCollider;
                if (box == null || !box.enabled || box.isTrigger ||
                    box.GetComponentInParent<PlayerController>() != null || box.GetComponentInParent<Core>() != null ||
                    box.GetComponentInParent<EnemyManager>() != null ||
                    box.GetComponentInParent<CoopThreadWrapTarget>() != null ||
                    (box.attachedRigidbody != null && !box.attachedRigidbody.isKinematic) ||
                    Mathf.Abs(Vector3.Dot(box.transform.up, Vector3.up)) < 0.999f) continue;
                // 床・天井は糸の高さに交差しなければ除外する。
                if (box.bounds.max.y <= center.y + 0.01f || box.bounds.min.y >= center.y - 0.01f) continue;
                candidates.Add(box);
            }
            foreach (var pair in trackedWalls)
            {
                var box = pair.Value;
                if (box == null || !box.enabled || !box.gameObject.activeInHierarchy || box.isTrigger ||
                    !solver.HasPinsFor(pair.Key) || candidates.Contains(box) ||
                    box.bounds.max.y <= center.y + 0.01f || box.bounds.min.y >= center.y - 0.01f) continue;
                candidates.Add(box);
            }
            candidates.Sort((x, y) =>
            {
                int n = x.bounds.center.x.CompareTo(y.bounds.center.x);
                if (n == 0) n = x.bounds.center.z.CompareTo(y.bounds.center.z);
                if (n == 0) n = x.GetInstanceID().CompareTo(y.GetInstanceID());
                return n;
            });
            if (candidates.Count > maxWalls)
            { IsValid = false; debugStatus = "壁が探索上限を超えた：Wall LayersかMax Wallsを調整"; return false; }
            trackedWalls.Clear();
            foreach (var box in candidates)
            {
                Vector3 c = box.transform.TransformPoint(box.center);
                Vector3 x = CoopThreadPushMath.Flat(box.transform.TransformVector(Vector3.right * (box.size.x * 0.5f)));
                Vector3 z = CoopThreadPushMath.Flat(box.transform.TransformVector(Vector3.forward * (box.size.z * 0.5f)));
                x += x.normalized * Mathf.Max(0.01f, cornerClearance); z += z.normalized * Mathf.Max(0.01f, cornerClearance);
                c.y = center.y;
                // XZで反時計回り。負のスケールも補正する。
                var corners = new[] { c - x - z, c + x - z, c + x + z, c - x + z };
                Vector3 e0 = corners[1] - corners[0], e1 = corners[2] - corners[1];
                if (e0.x * e1.z - e0.z * e1.x < 0f) System.Array.Reverse(corners);
                walls.Add(new CoopThreadPathSolver.Wall(box.GetInstanceID(), corners));
                trackedWalls[box.GetInstanceID()] = box;
            }
        }
        if (wrapTargets)
        {
            foreach (var target in CoopThreadWrapTarget.Active)
            {
                if (target == null || !target.isActiveAndEnabled || !target.gameObject.activeInHierarchy) continue;
                // 巻き付き済みの相手は、端点同士の直線から離れても勝手に消さない。
                if (!target.InRange(a, b, searchMargin) && !solver.HasPinsFor(target.GetInstanceID())) continue;
                walls.Add(target.Build((a.y + b.y) * 0.5f, cornerClearance));
                wrapTargetCount++;
            }
        }
        Vector3 surfaceA, surfaceB;
        bool firstOutside = CoopThreadPathSolver.TrySurfaceEndpoint(a, walls, Mathf.Max(0f, handWallTolerance), out surfaceA);
        bool secondOutside = CoopThreadPathSolver.TrySurfaceEndpoint(b, walls, Mathf.Max(0f, handWallTolerance), out surfaceB);
        if (!firstOutside || !secondOutside)
        {
            IsValid = false;
            debugStatus = "手が壁の奥にある：壁ColliderとHand Wall Toleranceを確認";
            return false;
        }
        IsValid = solver.Update(surfaceA, surfaceB, walls, Mathf.Clamp(maxCorners, 1, 32));
        cornerCount = Mathf.Max(0, solver.Points.Count - 2);
        routedLength = CoopThreadPathSolver.Length(solver.Points);
        debugStatus = IsValid ? (cornerCount == 0 ? "直線" : cornerCount + "個の角に引っかかり中") : "経路を作れない：端点が壁内部、または角数の上限";
        return IsValid;
    }
    public bool TryLimitVelocity(Transform player, Vector3 velocity, float dt, float maxLength, out Vector3 limited)
    {
        limited = velocity;
        if (!Refresh() || Points.Count < 2)
        {
            if (!HasEndpoints) return false;
            // 経路エラーでプレイヤーまで固めると壁から離れられない。復帰移動を許可する。
            return true;
        }
        if (oldFirst == null || oldSecond == null) return false;
        bool first = PlayerRoot(oldFirst) == player, second = PlayerRoot(oldSecond) == player;
        if (!first && !second) return false;
        Vector3 endpoint = first ? Points[0] : Points[Points.Count - 1];
        Vector3 anchor = first ? Points[1] : Points[Points.Count - 2];
        float receivedEndLength = CoopThreadPushMath.Flat(endpoint - anchor).magnitude;
        // ゲストの外向き移動制限には現在の手と、ホストが確定した次の角を使う。
        if (IsReplica) endpoint = first ? oldFirst.position : oldSecond.position;
        Vector3 delta = CoopThreadPushMath.Flat(endpoint - anchor);
        float length = delta.magnitude;
        if (length < 0.001f) return true;
        float fixedLength = routedLength - (IsReplica ? receivedEndLength : length);
        float remaining = Mathf.Max(0f, maxLength - 0.15f - fixedLength);
        Vector3 radial = delta / length;
        float outward = Vector3.Dot(velocity, radial);
        float allowed = Mathf.Max(0f, remaining - length) / Mathf.Max(0.001f, dt);
        // 超過しても引き戻す速度は作らない。外向きだけを止め、静止・内向きはそのまま。
        if (outward > allowed) limited -= radial * (outward - allowed);
        return true;
    }
    private static Transform PlayerRoot(Transform point)
    { var player = point.GetComponentInParent<PlayerController>(); return player != null ? player.transform : point; }
    private static bool Finite(Vector3 p) => !(float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsNaN(p.z) || float.IsInfinity(p.x) || float.IsInfinity(p.y) || float.IsInfinity(p.z));
}
