using UnityEngine;
using System.Collections.Generic;

/// <summary>糸の移動で地面上のCoreを押す第一段階。共有経路の各線分で押す。敵撃破は扱わない。</summary>
[DisallowMultipleComponent, DefaultExecutionOrder(400)]
[RequireComponent(typeof(CoopThreadVisual))]
public sealed class CoopThreadCorePusher : MonoBehaviour
{
    [Header("床の上の判定")]
    [Tooltip("端で接触が切れにくくする余裕。大きすぎると離れていても押せる。")]
    [Min(0f)] public float contactPadding = 0.08f;
    [Min(0.001f)] public float ropeRadius = 0.06f;
    [Tooltip("ワープや接続直後は押す力を出さず、位置を取り直す。")]
    [Min(0.1f)] public float teleportDistance = 1.5f;
    [Min(0f)] public float heightTolerance = 0.8f;
    public LayerMask obstacleLayers = ~0;
    [Header("実行中の診断（自動更新）")]
    [SerializeField] private string debugStatus = "物理更新待ち";
    [SerializeField] private int debugCoreCount;
    [SerializeField] private Vector3 debugFirstPoint, debugSecondPoint;
    public string DebugStatus => debugStatus;
    public Vector3 DebugFirstPoint => debugFirstPoint;
    public Vector3 DebugSecondPoint => debugSecondPoint;
    private string blockedBy;
    private CoopThreadVisual visual;
    private Transform previousFirst, previousSecond;
    private Vector3 previousRootA, previousRootB;
    private bool hasHistory;
    private readonly List<Vector3> oldPath = new List<Vector3>();
    private readonly Dictionary<CoopThreadPushCore, int> contactSegments = new Dictionary<CoopThreadPushCore, int>();
    private readonly Dictionary<CoopThreadPushCore, Vector3> previousCoreCenters = new Dictionary<CoopThreadPushCore, Vector3>();
    private int pathRevision;
    private CoopThreadPath path;

    private void Awake() { visual = GetComponent<CoopThreadVisual>(); }
    private void OnEnable() { if (visual == null) visual = GetComponent<CoopThreadVisual>(); if (visual != null) visual.SetPushPreview(this, true); }
    private void FixedUpdate()
    {
        var session = CoopGameSession.Instance;
        debugCoreCount = CoopThreadPushCore.Active.Count;
        bool guest = session != null && !session.IsHost;
        if (guest)
        { debugStatus = "ゲスト：糸とコアはホスト確定更新を表示"; ResetHistory(); return; }
        if (session != null && (!session.Ready || session.Cleared || session.IsResetting))
        {
            debugStatus = session.Cleared ? "終了状態のため停止" : "協力セッションのReady待ち";
            ResetHistory(); return;
        }
        // 協力セッションがまだ生成されていない接続直後も、ゲストでは押さない。
        if (session == null)
        {
            var client = FindObjectOfType<WebSocketClient>();
            if (client != null && client.enableCoreCoop) { debugStatus = "CoopGameSessionの生成待ち"; ResetHistory(); return; }
        }
        Transform first, second;
        if (visual == null || !visual.isActiveAndEnabled || !visual.TryGetEndpoints(out first, out second))
        { debugStatus = "糸の両端が未取得：Visualの有効状態とPlayer1/Player2の手を確認"; ResetHistory(); return; }
        Transform firstRoot = Root(first), secondRoot = Root(second);
        Vector3 a = first.position;
        Vector3 b = second.position;
        debugFirstPoint = a; debugSecondPoint = b;
        if (firstRoot == secondRoot || !Finite(a) || !Finite(b)) { debugStatus = "端点が同じプレイヤーか、不正な座標"; ResetHistory(); return; }
        path = GetComponent<CoopThreadPath>();
        if (path == null || !path.Refresh())
        { debugStatus = "壁回避経路の取得待ち"; ResetHistory(); return; }
        var points = path.Points;
        float dt = Time.fixedDeltaTime;
        bool sameTopology = hasHistory && oldPath.Count == points.Count && pathRevision == path.Revision;
        bool reset = !hasHistory || firstRoot != previousFirst || secondRoot != previousSecond ||
            ShouldResetForMove(firstRoot, previousRootA, teleportDistance) ||
            ShouldResetForMove(secondRoot, previousRootB, teleportDistance);
        bool rootsMoved = (CoopThreadPushMath.Flat(firstRoot.position - previousRootA).sqrMagnitude +
            CoopThreadPushMath.Flat(secondRoot.position - previousRootB).sqrMagnitude) > 0.000001f;
        bool ropeMoved = !sameTopology;
        if (!ropeMoved) for (int i = 0; i < points.Count; i++)
            if ((points[i] - oldPath[i]).sqrMagnitude > 0.000001f) { ropeMoved = true; break; }
        bool localMoved = MovedLocally(firstRoot, previousRootA) || MovedLocally(secondRoot, previousRootB);
        debugStatus = debugCoreCount == 0 ? "対象コア0個：生成元PrefabのCoopThreadPushCoreと有効状態を確認" :
            (reset ? "初回・ワープ・接続先変更：履歴を準備中" : "コア側のDebug Statusを確認");
        int pushed = 0;
        for (int i = 0; i < CoopThreadPushCore.Active.Count; i++)
        {
            CoopThreadPushCore core = CoopThreadPushCore.Active[i];
            if (core == null) continue;
            if (!core.CanPush) { core.SetDebugStatus("対象外：所持中、Core/Rigidbody不足、または無効状態"); core.StopSimulating(); previousCoreCenters.Remove(core); continue; }
            CoopCoreGuestPrediction prediction = null;
            if (guest)
            {
                prediction = core.GetComponent<CoopCoreGuestPrediction>();
                if (prediction == null) prediction = core.gameObject.AddComponent<CoopCoreGuestPrediction>();
                if (!prediction.CanPredict || !localMoved)
                { core.SetDebugStatus("ゲスト：ホスト状態または自分の移動待ち"); core.ReleaseContact(); contactSegments.Remove(core); continue; }
            }
            else core.ConfigureHost();
            Bounds bounds;
            if (!core.TryBounds(out bounds)) { core.SetDebugStatus("有効な非Trigger Colliderなし。同じRigidbodyに属しているか確認"); core.ReleaseContact(); continue; }
            float radius = (core.radiusOverride > 0f ? core.radiusOverride : Mathf.Max(bounds.extents.x, bounds.extents.z)) + ropeRadius + Mathf.Max(0f, contactPadding);
            Vector3 oldCenter;
            if (!previousCoreCenters.TryGetValue(core, out oldCenter)) oldCenter = bounds.center;
            previousCoreCenters[core] = bounds.center;
            if (reset) { core.SetDebugStatus("初回・ワープ：履歴準備中"); core.ReleaseContact(); continue; }
            bool coreMoved = CoopThreadPushMath.Flat(bounds.center - oldCenter).sqrMagnitude > 0.000001f;
            int priorSegment; bool hadContact = contactSegments.TryGetValue(core, out priorSegment);
            blockedBy = "";
            bool found = false; float bestGap = float.PositiveInfinity;
            // 腕振りの前後差を糸の移動速度にしない。ゲストは自分の移動分だけを先行予測する。
            Vector3 motionA = CoopThreadPushMath.Flat(firstRoot.position - previousRootA);
            Vector3 motionB = CoopThreadPushMath.Flat(secondRoot.position - previousRootB);
            if (guest)
            {
                var firstPlayer = firstRoot.GetComponent<PlayerController>();
                var secondPlayer = secondRoot.GetComponent<PlayerController>();
                if (firstPlayer == null || !firstPlayer.isLocalPlayer) motionA = Vector3.zero;
                if (secondPlayer == null || !secondPlayer.isLocalPlayer) motionB = Vector3.zero;
            }
            Vector3 chosenNormal = Vector3.zero, chosenContact = Vector3.zero;
            float chosenSpeed = 0f, retainedDepth = -1f, retainedMotionSpeed = 0f; int chosenSegment = -1;
            for (int segment = 0; segment + 1 < points.Count; segment++)
            {
                Vector3 sa = points[segment], sb = points[segment + 1];
                float t;
                Vector3 contact = CoopThreadPushMath.Closest(sa, sb, bounds.center, out t);
                if (Mathf.Abs(contact.y - bounds.center.y) > bounds.extents.y + ropeRadius + contactPadding + heightTolerance) continue;
                float gap = CoopThreadPushMath.Flat(bounds.center - contact).magnitude - radius;
                Vector3 priorNormal = hadContact && (priorSegment == segment || !sameTopology) ? core.ContactNormal : Vector3.zero;
                if (!rootsMoved && !ropeMoved && !coreMoved && priorNormal.sqrMagnitude < 0.1f) continue;
                Vector3 normal; float speed;
                // 接触面の向きは実際の前回の線から取る。端点の腕振りで線が跨いだ場合も見落とさない。
                Vector3 oldA = !guest && sameTopology ? oldPath[segment] : (segment == 0 ? sa - motionA : sa);
                Vector3 oldB = !guest && sameTopology ? oldPath[segment + 1] : (segment + 2 == points.Count ? sb - motionB : sb);
                if (gap >= bestGap) continue;
                bool hit = CoopThreadPushMath.ContactMovingCore(oldA, oldB, sa, sb,
                    oldCenter, bounds.center, radius, dt, priorNormal, out normal, out speed);
                float endDepth = -1f, endMotionSpeed = 0f; Vector3 endNormal;
                Vector3 heldNormal = priorNormal.sqrMagnitude > 0.1f ? priorNormal : (hit ? normal : Vector3.zero);
                // A delayed step can leave the core behind a hand before the ordinary
                // correction catches up. Retain only a swept/proven or previously acquired contact
                // on the same segment; an unrelated core cannot establish contact this way.
                if (sameTopology && (t <= 0.001f || t >= 0.999f) &&
                    TryRetainEnd(sa, sb, bounds.center, radius, heldNormal, out endNormal, out endDepth))
                {
                    normal = endNormal;
                    Vector3 move = CoopThreadPushMath.Flat(contact - Vector3.Lerp(oldA, oldB, t));
                    endMotionSpeed = Mathf.Max(0f, Vector3.Dot(move, normal) / Mathf.Max(0.001f, dt));
                    speed = endMotionSpeed + endDepth * 0.6f / Mathf.Max(0.001f, dt);
                    hit = true;
                }
                else endDepth = -1f;
                if (!hit) continue;
                blockedBy = "";
                if (!Visible(sa, contact, core) || !Visible(sb, contact, core)) continue;
                found = true; bestGap = gap; chosenNormal = normal; chosenContact = contact;
                chosenSpeed = speed; chosenSegment = segment;
                retainedDepth = endDepth; retainedMotionSpeed = endMotionSpeed;
            }
            if (found)
            {
                core.ContactNormal = chosenNormal; contactSegments[core] = chosenSegment;
                float depth = retainedDepth >= 0f ? retainedDepth :
                    Mathf.Max(0f, radius - Vector3.Dot(CoopThreadPushMath.Flat(bounds.center - chosenContact), chosenNormal));
                if (guest)
                {
                    if (prediction.Push(chosenNormal, chosenSpeed, depth, dt)) pushed++;
                    core.SetDebugStatus("ゲスト：糸押しを予測表示中", bestGap);
                    continue;
                }
                float corrected = core.SeparateFromThread(chosenNormal, depth);
                chosenSpeed = Mathf.Max(0f, chosenSpeed - corrected * 0.6f / Mathf.Max(0.001f, dt));
                // Catch-up remains bounded by the existing per-step position setting.
                // Do not convert a retained backlog into launch speed when the hand stops.
                if (retainedDepth >= 0f) chosenSpeed = Mathf.Min(chosenSpeed, retainedMotionSpeed);
                core.Push(chosenNormal, chosenSpeed, dt); pushed++;
                core.SetDebugStatus("曲がった糸で押し中：線分=" + chosenSegment, bestGap);
            }
            else
            {
                core.SetDebugStatus(string.IsNullOrEmpty(blockedBy) ? "接触・移動待ち（高さ・距離を確認）" : "障害物で停止：" + blockedBy);
                core.ReleaseContact(); contactSegments.Remove(core);
            }
        }
        if (pushed > 0) debugStatus = guest ? pushed + "個のコアをゲスト予測中" : pushed + "個のコアへ押す処理を実行";
        previousFirst = firstRoot; previousSecond = secondRoot;
        oldPath.Clear(); for (int i = 0; i < points.Count; i++) oldPath.Add(points[i]);
        pathRevision = path.Revision;
        hasHistory = true;
        previousRootA = firstRoot.position; previousRootB = secondRoot.position;
    }
    // Network interpolation can make a remote avatar advance in a large step.
    // Distance alone cannot identify that as a teleport. Real team resets explicitly clear history.
    internal static bool ShouldResetForMove(Transform actor, Vector3 previous, float limit)
    {
        if (actor == null) return true;
        if ((actor.position - previous).sqrMagnitude <= limit * limit) return false;
        var controller = actor.GetComponent<PlayerController>();
        return controller == null || controller.isLocalPlayer;
    }
    internal static bool TryRetainEnd(Vector3 a, Vector3 b, Vector3 center, float radius,
        Vector3 previousNormal, out Vector3 normal, out float depth)
    {
        normal = Vector3.zero; depth = 0f;
        if (previousNormal.sqrMagnitude < 0.1f || radius <= 0f) return false;
        Vector3 axis = CoopThreadPushMath.Flat(b - a);
        if (axis.sqrMagnitude < 0.01f) return false;
        normal = Vector3.Cross(Vector3.up, axis).normalized;
        if (Vector3.Dot(normal, previousNormal) < 0f) normal = -normal;
        if (Vector3.Dot(normal, previousNormal.normalized) <= 0.5f) return false;
        float t;
        Vector3 delta = CoopThreadPushMath.Flat(center - CoopThreadPushMath.Closest(a, b, center, out t));
        float signed = Vector3.Dot(delta, normal);
        float lateralSquared = Mathf.Max(0f, delta.sqrMagnitude - signed * signed);
        if (lateralSquared >= radius * radius) return false;
        float support = Mathf.Sqrt(Mathf.Max(0f, radius * radius - lateralSquared));
        depth = Mathf.Max(0f, support - signed);
        // Keep a small contact skin while following the surface; otherwise repeated
        // detach/reacquire cycles at the round end add sideways launch impulses.
        return signed <= support + 0.03f;
    }
    private static bool MovedLocally(Transform actor, Vector3 previous)
    {
        var player = actor.GetComponent<PlayerController>();
        return player != null && player.isLocalPlayer &&
            CoopThreadPushMath.Flat(actor.position - previous).sqrMagnitude > 0.000001f;
    }
    private static Transform Root(Transform hand)
    {
        var player = hand.GetComponentInParent<PlayerController>();
        return player != null ? player.transform : hand;
    }
    private bool Visible(Vector3 a, Vector3 b, CoopThreadPushCore target)
    {
        Vector3 delta = b - a;
        if (delta.sqrMagnitude < 0.000001f) return true;
        foreach (RaycastHit hit in Physics.RaycastAll(a, delta.normalized, delta.magnitude, obstacleLayers, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider.GetComponentInParent<PlayerController>() != null ||
                hit.collider.GetComponentInParent<Core>() != null ||
                hit.transform == target.transform || hit.transform.IsChildOf(target.transform)) continue;
            blockedBy = hit.collider.name;
            return false;
        }
        return true;
    }
    private static bool Finite(Vector3 p) => !(float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsNaN(p.z) || float.IsInfinity(p.x) || float.IsInfinity(p.y) || float.IsInfinity(p.z));
    internal void ResetHistory()
    {
        hasHistory = false; oldPath.Clear(); contactSegments.Clear(); previousCoreCenters.Clear();
        foreach (var core in CoopThreadPushCore.Active) if (core != null) core.ReleaseContact();
    }
    private void OnDisable()
    {
        debugStatus = "CoopThreadCorePusherが無効";
        ResetHistory();
        foreach (var core in CoopThreadPushCore.Active) if (core != null)
        {
            core.StopSimulating();
            var prediction = core.GetComponent<CoopCoreGuestPrediction>();
            if (prediction != null) prediction.ResetPrediction();
        }
        if (visual != null) visual.SetPushPreview(this, false);
    }
}
