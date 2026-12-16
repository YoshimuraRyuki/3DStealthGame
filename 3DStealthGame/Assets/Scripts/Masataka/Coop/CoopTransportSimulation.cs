using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Single owner of horizontal player/core movement. Vertical gravity stays with PhysX.</summary>
[DisallowMultipleComponent, DefaultExecutionOrder(250)]
public sealed partial class CoopTransportSimulation : MonoBehaviour, CoopTransportSolver.IWorld
{
    [Min(0.1f)] public float inputTimeout = 0.5f;
    [Min(0.005f)] public float maxSubstepDistance = 0.04f;
    [Min(0.001f)] public float threadRadius = 0.06f;
    [Min(0f)] public float anchorHeight = 0.65f;
    [Min(0f)] public float coreHeightTolerance = 0.6f;
    public LayerMask collisionLayers = ~0;
    [Header("診断（自動更新）")]
    [SerializeField] private string debugStatus = "初期化待ち";
    [SerializeField] private int rejectedTrials, lastInputAck;
    public string DebugStatus => debugStatus;
    public int LastInputAck => lastInputAck;
    public bool OwnsMovement => isActiveAndEnabled && session != null && session.useUnifiedTransport;
    private CoopGameSession session;
    private WebSocketClient network;
    private CoopThreadPath path;
    private CoopThreadPathSolver route = new CoopThreadPathSolver();
    private CoopThreadPathSolver guide = new CoopThreadPathSolver();
    private bool straightResetRecovery;
    private readonly HashSet<int> releasedWrapTargets = new HashSet<int>();
    private List<CoopThreadPathSolver.Wall> stepWalls;
    private readonly CoopTransportSolver solver = new CoopTransportSolver();
    private readonly Dictionary<int, Controlled> controlled = new Dictionary<int, Controlled>();
    private readonly Dictionary<string, Input> inputs = new Dictionary<string, Input>();
    private readonly List<Controlled> actors = new List<Controlled>(), cores = new List<Controlled>();
    private readonly CoopInputSendClock inputSendClock = new CoopInputSendClock();
    private Vector3 lastSentInputDirection;
    private int inputSequence, epoch = -1;
    private bool warnedProtocol;
    [SerializeField] private bool recordDiagnostics = true;
    private readonly Queue<TraceFrame> trace = new Queue<TraceFrame>();
    [Serializable] private sealed class TraceFile { public TraceFrame[] frames; }
    [Serializable] private sealed class TraceFrame
    {
        public float time;
        public int epoch, rejected;
        public string reason;
        public Vector3[] players, before_players, inputs, cores, before_cores, thread;
        public float[] player_radii, core_radii;
        public TraceWall[] walls;
    }
    [Serializable] private sealed class TraceWall { public int id; public Vector3[] points; }
    [ContextMenu("運搬診断をJSONへ保存")]
    public void ExportDiagnostics()
    {
        string file = System.IO.Path.Combine(Application.persistentDataPath, "transport-trace-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json");
        try
        {
            System.IO.File.WriteAllText(file, JsonUtility.ToJson(new TraceFile { frames = trace.ToArray() }, true));
            Debug.Log("[Transport] 診断を書き出しました: " + file);
        }
        catch (Exception e) { Debug.LogWarning("[Transport] 診断保存失敗: " + e.Message); }
    }
    private void Record(CoopTransportSolver.Frame before, CoopTransportSolver.Frame frame, Vector3[] requested)
    {
        if (!recordDiagnostics) return;
        var sample = new TraceFrame { time = Time.unscaledTime, epoch = epoch, rejected = rejectedTrials,
            reason = solver.LastFailure, players = new Vector3[frame.Players.Length], cores = new Vector3[frame.Cores.Length],
            inputs = (Vector3[])requested.Clone(), thread = new Vector3[frame.Route.Points.Count],
            before_players = new Vector3[before.Players.Length], before_cores = new Vector3[before.Cores.Length],
            player_radii = new float[frame.Players.Length], core_radii = new float[frame.Cores.Length],
            walls = new TraceWall[stepWalls != null ? stepWalls.Count : 0] };
        for (int i = 0; i < sample.players.Length; i++) sample.players[i] = frame.Players[i].Position;
        for (int i = 0; i < sample.cores.Length; i++) sample.cores[i] = frame.Cores[i].Position;
        for (int i = 0; i < sample.thread.Length; i++) sample.thread[i] = frame.Route.Points[i];
        for (int i = 0; i < sample.before_players.Length; i++) { sample.before_players[i] = before.Players[i].Position; sample.player_radii[i] = before.Players[i].Radius; }
        for (int i = 0; i < sample.before_cores.Length; i++) { sample.before_cores[i] = before.Cores[i].Position; sample.core_radii[i] = before.Cores[i].Radius; }
        for (int i = 0; i < sample.walls.Length; i++) sample.walls[i] = new TraceWall { id = stepWalls[i].Id, points = (Vector3[])stepWalls[i].Corners.Clone() };
        if (trace.Count >= 240) trace.Dequeue(); trace.Enqueue(sample);
    }
    private sealed class Input { internal Vector3 Direction; internal int Sequence; internal float At; internal double ReceivedRealtime; }
    private sealed class Controlled
    {
        internal GameObject Object;
        internal Rigidbody Body;
        internal PlayerController Player;
        internal CoopThreadPushCore Core;
        internal string Id;
        internal bool OldKinematic, OldGravity;
        internal RigidbodyConstraints OldConstraints;
        internal RigidbodyInterpolation OldInterpolation;
        internal Bounds Bounds;
        internal Collider Shape;
        internal int SimulationLayers;
        internal Vector3 Velocity, LastPosition;
    }
    private void Awake()
    {
        session = GetComponent<CoopGameSession>(); network = FindObjectOfType<WebSocketClient>();
        epoch = session != null ? session.ResetRevision : 0;
        path = GetComponent<CoopThreadPath>(); if (path == null) path = gameObject.AddComponent<CoopThreadPath>();
    }
    private void Update()
    {
        if (!OwnsMovement) { ReleaseControl(); return; }
        if (network == null) return;
        RefreshActors();
        if (session.IsHost) return;
        if (!session.Ready) return;
        var local = network.myPlayer != null ? network.myPlayer.GetComponent<PlayerController>() : null;
        Vector3 direction = local != null && local.TransportCanMove && !session.IntroPaused ? local.TransportInput : Vector3.zero;
        bool changed = (direction - lastSentInputDirection).sqrMagnitude > 0.00000001f;
        if (!inputSendClock.ShouldSend(Time.unscaledTime, changed)) return;
        lastSentInputDirection = direction;
        int sentSequence = ++inputSequence;
        network.RecordTransportInputSent(sentSequence, session.ResetRevision);
        network.SendCoop(new CoopRequest { session_id = network.CoopSessionId, op = "transport_move",
            direction = direction, transport_sequence = sentSequence, transport_epoch = session.ResetRevision });
    }
    internal void ReceiveInput(CoopRequest request)
    {
        if (!OwnsMovement || !session.IsHost || network == null || request == null ||
            request.session_id != network.CoopSessionId || request.transport_epoch != session.ResetRevision ||
            request.transport_sequence <= 0 || string.IsNullOrEmpty(request.sender_id) || request.sender_id == network.myId ||
            network.CoopPlayer(request.sender_id) == null || !Finite(request.direction)) return;
        Input old;
        if (inputs.TryGetValue(request.sender_id, out old) && request.transport_sequence <= old.Sequence) return;
        Vector3 direction = request.direction; direction.y = 0f;
        if (direction.sqrMagnitude > 1f) direction = direction.normalized;
        inputs[request.sender_id] = new Input { Direction = direction, Sequence = request.transport_sequence, At = Time.unscaledTime, ReceivedRealtime = InputClock };
    }
    private void FixedUpdate()
    {
        if (!OwnsMovement) { ReleaseControl(); return; }
        if (network == null) return;
        RefreshActors();
        if (!session.IsHost) return;
        if (!session.Ready || session.IntroPaused || session.Cleared || session.IsResetting)
        { foreach (var actor in actors) actor.Velocity = Vector3.zero; debugStatus = "開始待ち・復帰中・終了中"; return; }
        if (epoch != session.ResetRevision) ResetSimulation();
        if (actors.Count == 0) return;
        RefreshCores();
        var frame = new CoopTransportSolver.Frame { Players = new CoopTransportSolver.Body[actors.Count],
            Cores = new CoopTransportSolver.Body[cores.Count], Route = route, Guide = guide, StraightResetRecovery = straightResetRecovery };
        var desired = new Vector3[actors.Count];
        float dt = Mathf.Max(0.001f, Time.fixedDeltaTime);
        for (int i = 0; i < actors.Count; i++)
        {
            var a = actors[i]; frame.Players[i] = Model(a, true);
            Vector3 direction = Vector3.zero;
            if (a.Player.isLocalPlayer) direction = a.Player.TransportInput;
            else
            {
                Input value;
                if (inputs.TryGetValue(a.Id, out value) && Time.unscaledTime - value.At <= inputTimeout) direction = value.Direction;
            }
            bool blocked = !a.Player.TransportCanMove;
            var state = a.Object.GetComponent<CoopPlayerStateController>();
            blocked |= state != null && state.IsStunned;
            if (blocked) { direction = Vector3.zero; a.Velocity = Vector3.zero; }
            else a.Velocity = Vector3.MoveTowards(a.Velocity, direction * Mathf.Max(0f, a.Player.walkSpeed),
                (direction.sqrMagnitude > 0f ? a.Player.TransportAcceleration : a.Player.TransportDeceleration) * dt);
            desired[i] = a.Velocity * dt;
        }
        for (int i = 0; i < cores.Count; i++) frame.Cores[i] = Model(cores[i], false);
        solver.RopeRadius = Mathf.Max(0.001f, threadRadius); solver.AnchorHeight = anchorHeight;
        solver.HeightTolerance = coreHeightTolerance; solver.StepDistance = Mathf.Max(0.005f, maxSubstepDistance);
        solver.MaxLength = session.Chain != null ? Mathf.Max(0.1f, session.Chain.maxDistance - 0.15f) : 12f;
        stepWalls = actors.Count == 2 ? path.TransportWalls(frame.Players[0].Position + Vector3.up * anchorHeight,
            frame.Players[1].Position + Vector3.up * anchorHeight, guide) : new List<CoopThreadPathSolver.Wall>();
        if (actors.Count == 2 && releasedWrapTargets.Count > 0)
        {
            Vector3 first = frame.Players[0].Position + Vector3.up * anchorHeight;
            Vector3 second = frame.Players[1].Position + Vector3.up * anchorHeight;
            var live = new HashSet<int>();
            foreach (var wall in stepWalls) live.Add(wall.Id);
            releasedWrapTargets.RemoveWhere(id => !live.Contains(id));
            for (int i = stepWalls.Count - 1; i >= 0; i--)
            {
                var wall = stepWalls[i];
                if (!releasedWrapTargets.Contains(wall.Id)) continue;
                if (CoopThreadPathSolver.CutsWall(first, second, wall)) stepWalls.RemoveAt(i);
                else releasedWrapTargets.Remove(wall.Id);
            }
        }
        // Initialize routing once, without publishing a failed trial's pins.
        if (actors.Count == 2 && guide.Points.Count < 2)
        {
            var initial = guide.Clone();
            if (((CoopTransportSolver.IWorld)this).Route(initial, frame.Players[0].Position + Vector3.up * anchorHeight,
                frame.Players[1].Position + Vector3.up * anchorHeight)) { guide = initial; route = initial.Clone(); frame.Route = route; frame.Guide = guide; }
        }
        var result = solver.Advance(frame, desired, this);
        rejectedTrials = solver.RejectedTrials;
        for (int i = 0; i < actors.Count; i++)
        {
            var a = actors[i]; Vector3 displacement = result.Players[i].Position - frame.Players[i].Position;
            a.Velocity = new Vector3(displacement.x / dt, 0f, displacement.z / dt);
            a.Body.position = result.Players[i].Position; a.Object.transform.position = a.Body.position;
            if (a.Velocity.sqrMagnitude > 0.0001f)
                a.Body.rotation = Quaternion.Slerp(a.Body.rotation, Quaternion.LookRotation(a.Velocity, Vector3.up), 1f - Mathf.Exp(-18f * dt));
            a.Player.PresentTransport(a.Velocity);
            network.NotifyTransportMovement(a.Object, a.Velocity);
            RecordHostInputApplied(a); // 計測のみ。移動結果は変更しない。
        }
        for (int i = 0; i < cores.Count; i++)
        { cores[i].Body.position = result.Cores[i].Position; cores[i].Object.transform.position = cores[i].Body.position; }
        route = result.Route; guide = result.Guide ?? result.Route.Clone();
        straightResetRecovery = result.StraightResetRecovery; Record(frame, result, desired);
        if (actors.Count == 2) path.CommitTransport(route);
        debugStatus = string.IsNullOrEmpty(solver.LastFailure) ? "移動→糸→コア：ホストで確定" : solver.LastFailure;
        Physics.SyncTransforms();
    }
    /// <summary>撃破などの確定イベント用。位置や速度は変えず、糸の巻き付きだけを即時解除。</summary>
    public void ResetThreadToStraight()
    {
        if (!OwnsMovement || session == null || !session.IsHost || network == null) return;
        RefreshActors();
        route.Reset(); guide.Reset();
        releasedWrapTargets.Clear();
        foreach (var target in CoopThreadWrapTarget.Active)
            if (target != null && target.isActiveAndEnabled && target.gameObject.activeInHierarchy)
                releasedWrapTargets.Add(target.GetInstanceID());
        straightResetRecovery = true;
        if (actors.Count == 2)
        {
            Vector3 first = actors[0].Body.position + Vector3.up * anchorHeight;
            Vector3 second = actors[1].Body.position + Vector3.up * anchorHeight;
            guide.Update(first, second, new List<CoopThreadPathSolver.Wall>(), 0);
            route = guide.Clone();
            if (path != null) path.CommitTransport(route);
        }
        else if (path != null) path.CommitTransport(null);
        debugStatus = "撃破イベント：糸を直線へリセット";
    }
    internal void ResetSimulation()
    {
        inputSendClock.Reset(); appliedInputs.Clear();
        epoch = session != null ? session.ResetRevision : -1; route.Reset(); guide.Reset(); inputs.Clear(); straightResetRecovery = false; releasedWrapTargets.Clear();
        foreach (var c in controlled.Values) c.Velocity = Vector3.zero;
        if (path != null) path.CommitTransport(null);
    }
    private void RefreshActors()
    {
        actors.Clear();
        foreach (var pair in network.CoopPlayers)
        {
            var obj = pair.Value; if (obj == null || !obj.activeInHierarchy) continue;
            var player = obj.GetComponent<PlayerController>(); var body = obj.GetComponent<Rigidbody>();
            if (player == null || body == null) continue;
            var c = Control(obj, body); c.Player = player; c.Id = pair.Key;
            actors.Add(c);
            if (!session.IsHost) SetReplica(c);
            else { body.isKinematic = false; body.useGravity = true; FreezeHorizontal(c); }
        }
        actors.Sort((a, b) => string.CompareOrdinal(a.Object.tag, b.Object.tag));
    }
    private void RefreshCores()
    {
        cores.Clear(); var keep = new HashSet<int>();
        foreach (var actor in actors) keep.Add(actor.Object.GetInstanceID());
        foreach (var push in CoopThreadPushCore.Active)
        {
            if (push == null || !push.CanPush || !session.IsTransportCore(push.GetComponent<Core>())) continue;
            var body = push.GetComponent<Rigidbody>(); Bounds bounds;
            if (body == null || !push.TryBounds(out bounds)) continue;
            var c = Control(push.gameObject, body); c.Core = push; c.Bounds = bounds;
            body.isKinematic = false; body.useGravity = true; FreezeHorizontal(c);
            cores.Add(c); keep.Add(c.Object.GetInstanceID());
        }
        cores.Sort((a, b) => a.Object.GetInstanceID().CompareTo(b.Object.GetInstanceID()));
        var remove = new List<int>();
        foreach (var pair in controlled) if (!keep.Contains(pair.Key)) { Restore(pair.Value); remove.Add(pair.Key); }
        foreach (int id in remove) controlled.Remove(id);
    }
    private Controlled Control(GameObject obj, Rigidbody body)
    {
        Controlled c; int key = obj.GetInstanceID();
        if (controlled.TryGetValue(key, out c)) return c;
        c = new Controlled { Object = obj, Body = body, OldKinematic = body.isKinematic, OldGravity = body.useGravity,
            OldConstraints = body.constraints, OldInterpolation = body.interpolation, LastPosition = body.position };
        controlled.Add(key, c); return c;
    }
    private static void FreezeHorizontal(Controlled c)
    {
        var body = c.Body;
        body.constraints |= RigidbodyConstraints.FreezePositionX | RigidbodyConstraints.FreezePositionZ;
        if (c.Player != null || (c.Core != null && c.Core.freezeRotation)) body.constraints |= RigidbodyConstraints.FreezeRotation;
        body.interpolation = RigidbodyInterpolation.None;
        if (!body.isKinematic) body.velocity = new Vector3(0f, body.velocity.y, 0f);
    }
    private static void SetReplica(Controlled c)
    {
        if (!c.Body.isKinematic) { c.Body.velocity = Vector3.zero; c.Body.angularVelocity = Vector3.zero; }
        c.Body.isKinematic = true; c.Body.useGravity = false; c.Body.interpolation = RigidbodyInterpolation.None;
    }
    private static void Restore(Controlled c)
    {
        if (c.Body == null) return;
        // A newly acquired core is already under EnemyManager/Core ownership; do not unfreeze it.
        var core = c.Object != null ? c.Object.GetComponent<Core>() : null;
        c.Body.constraints = c.OldConstraints; c.Body.interpolation = c.OldInterpolation;
        if (core == null || !core.isCarried) { c.Body.isKinematic = c.OldKinematic; c.Body.useGravity = c.OldGravity; }
    }
    private CoopTransportSolver.Body Model(Controlled c, bool player)
    {
        Bounds bounds;
        c.Shape = null; c.SimulationLayers = collisionLayers;
        foreach (var collider in c.Object.GetComponentsInChildren<Collider>())
        {
            if (!collider.enabled || collider.isTrigger || collider.attachedRigidbody != c.Body) continue;
            if (c.Shape == null || collider is CapsuleCollider) c.Shape = collider;
            if (collider is CapsuleCollider) break;
        }
        if (!player) bounds = c.Bounds;
        else
        {
            // Use the physical body, not a union with auxiliary colliders/attachments.
            bounds = c.Shape != null ? c.Shape.bounds :
                new Bounds(c.Body.position + Vector3.up * 0.8f, new Vector3(0.6f, 1.6f, 0.6f));
            c.Bounds = bounds;
        }
        float radius = !player && c.Core.radiusOverride > 0f ? c.Core.radiusOverride : Mathf.Max(bounds.extents.x, bounds.extents.z);
        return new CoopTransportSolver.Body { Id = c.Object.GetInstanceID(), Player = player, Position = c.Body.position,
            CenterOffset = bounds.center - c.Body.position, Radius = Mathf.Max(0.05f, radius), MinY = bounds.min.y, MaxY = bounds.max.y };
    }
    Vector3 CoopTransportSolver.IWorld.Constrain(CoopTransportSolver.Body model, Vector3 from, Vector3 desired)
    {
        Vector3 move = desired - from; move.y = 0f;
        if (move.sqrMagnitude < 0.00000001f) return from;
        Controlled owner;
        if (!controlled.TryGetValue(model.Id, out owner)) return from;
        Vector3 position = from, remaining = move;
        const float skin = 0.002f;
        // Normal contact-and-slide is local to this body. An enemy contact does not
        // reject the shared transport transaction or the other player's input.
        for (int pass = 0; pass < 3 && remaining.sqrMagnitude > 0.00000001f; pass++)
        {
            float distance = remaining.magnitude, clear = distance;
            Vector3 direction = remaining / distance, normal = Vector3.zero;
            foreach (var hit in CastBody(owner, model, position, direction, distance + skin))
            {
                if (Ignore(hit.collider, model)) continue;
                Vector3 contact = hit.normal; contact.y = 0f;
                Vector3 separation; float depth;
                if (Penetration(owner, hit.collider, position, out separation, out depth) && depth > 0.0001f)
                {
                    // PhysX may report a zero-distance cast for an existing overlap.
                    // Let tangent/outward motion leave it instead of trapping the body.
                    contact = separation; contact.y = 0f;
                }
                if (contact.sqrMagnitude < 0.000001f) continue;
                contact = contact.normalized;
                if (Vector3.Dot(contact, direction) >= -0.001f) continue;
                float accepted = Mathf.Max(0f, hit.distance - skin);
                if (accepted < clear) { clear = accepted; normal = contact; }
            }
            Vector3 target = position + direction * clear;
            bool retryContact = false;
            // Correct only a new/increasing overlap of this body. Unchanged contacts
            // elsewhere must not veto a perfectly valid movement.
            foreach (var collider in OverlapBody(owner, model, target))
            {
                if (Ignore(collider, model)) continue;
                Vector3 outward, oldNormal; float depth, oldDepth;
                if (!Penetration(owner, collider, target, out outward, out depth)) continue;
                if (!Penetration(owner, collider, position, out oldNormal, out oldDepth)) oldDepth = 0f;
                if (depth <= oldDepth + 0.0001f) continue;
                outward.y = 0f;
                if (outward.sqrMagnitude < 0.000001f) continue;
                outward = outward.normalized;
                Vector3 traveled = target - position;
                float into = Vector3.Dot(traveled, outward);
                if (into >= 0f) continue;
                // Conservative local retry by removing the inward component.
                target -= outward * into;
                normal = outward;
                retryContact = true;
            }
            if (retryContact)
            {
                // Recast the projected candidate before committing it. In a corner,
                // a correction away from one wall may otherwise enter another.
                remaining = target - position;
                continue;
            }
            Vector3 moved = target - position;
            position = target;
            remaining -= moved;
            if (normal.sqrMagnitude < 0.5f) break;
            float inward = Vector3.Dot(remaining, normal);
            if (inward < 0f) remaining -= normal * inward;
        }
        return position;
    }
    private static RaycastHit[] CastBody(Controlled owner, CoopTransportSolver.Body model, Vector3 position, Vector3 direction, float distance)
    {
        Vector3 center = position + model.CenterOffset;
        Vector3 half = owner.Bounds.extents;
        if (owner.Player != null)
        {
            float radius = Mathf.Max(0.02f, Mathf.Max(half.x, half.z) - 0.002f);
            float height = Mathf.Max(0f, half.y - radius);
            return Physics.CapsuleCastAll(center + Vector3.up * height, center - Vector3.up * height,
                radius, direction, distance, owner.SimulationLayers, QueryTriggerInteraction.Ignore);
        }
        half.x = Mathf.Max(0.02f, half.x - 0.002f); half.y = Mathf.Max(0.02f, half.y - 0.002f); half.z = Mathf.Max(0.02f, half.z - 0.002f);
        return Physics.BoxCastAll(center, half, direction, Quaternion.identity, distance, owner.SimulationLayers, QueryTriggerInteraction.Ignore);
    }
    private static Collider[] OverlapBody(Controlled owner, CoopTransportSolver.Body model, Vector3 position)
    {
        Vector3 center = position + model.CenterOffset;
        Vector3 half = owner.Bounds.extents;
        if (owner.Player != null)
        {
            float radius = Mathf.Max(0.02f, Mathf.Max(half.x, half.z) - 0.002f);
            float height = Mathf.Max(0f, half.y - radius);
            return Physics.OverlapCapsule(center + Vector3.up * height, center - Vector3.up * height,
                radius, owner.SimulationLayers, QueryTriggerInteraction.Ignore);
        }
        return Physics.OverlapBox(center, half, Quaternion.identity, owner.SimulationLayers, QueryTriggerInteraction.Ignore);
    }
    private static bool Penetration(Controlled owner, Collider other, Vector3 position, out Vector3 outward, out float depth)
    {
        outward = Vector3.zero; depth = 0f;
        if (owner.Shape == null) return false;
        return Physics.ComputePenetration(owner.Shape,
            owner.Shape.transform.position + position - owner.Body.position, owner.Shape.transform.rotation,
            other, other.transform.position, other.transform.rotation, out outward, out depth);
    }
    private bool Ignore(Collider collider, CoopTransportSolver.Body model)
    {
        if (collider == null || !collider.enabled || collider.isTrigger) return true;
        Controlled owner;
        if (controlled.TryGetValue(model.Id, out owner))
        {
            if (collider.attachedRigidbody == owner.Body) return true;
            if (Physics.GetIgnoreLayerCollision(owner.Object.layer, collider.gameObject.layer) ||
                (owner.Shape != null && Physics.GetIgnoreCollision(owner.Shape, collider))) return true;
        }
        // Floors remain under vertical PhysX control; horizontal sweeps ignore their top surface.
        if (collider.bounds.max.y <= model.MinY + 0.025f || collider.bounds.min.y >= model.MaxY - 0.025f) return true;
        foreach (var item in actors) if (collider.attachedRigidbody == item.Body) return true;
        foreach (var item in cores) if (collider.attachedRigidbody == item.Body) return true;
        return false;
    }
    bool CoopTransportSolver.IWorld.Route(CoopThreadPathSolver candidate, Vector3 first, Vector3 second)
    {
        if (path == null) return false;
        var walls = stepWalls ?? path.TransportWalls(first, second, candidate);
        Vector3 a, b;
        // Match the existing hand/wall tolerance. A moving enemy can put the
        // logical anchor slightly inside its wrapping polygon without physical overlap.
        float tolerance = Mathf.Max(0.02f, path.handWallTolerance);
        if (!CoopThreadPathSolver.TrySurfaceEndpoint(first, walls, tolerance, out a) ||
            !CoopThreadPathSolver.TrySurfaceEndpoint(second, walls, tolerance, out b)) return false;
        int maxCorners = Mathf.Clamp(path.maxCorners, 1, 32);
        if (candidate.Update(a, b, walls, maxCorners)) return true;
        // Moving targets can invalidate the retained pin order. Rebuild only after
        // that history has failed, rather than retrying the same broken order forever.
        // The transport solver still validates the old-to-new path against every core.
        candidate.Reset();
        return candidate.Update(a, b, walls, maxCorners);
    }
    internal CoopTransportPlayerState[] CapturePlayers()
    {
        RefreshActors(); var result = new CoopTransportPlayerState[actors.Count];
        for (int i = 0; i < actors.Count; i++)
        {
            var a = actors[i]; Input input; int ack = inputs.TryGetValue(a.Id, out input) ? input.Sequence : 0;
            result[i] = new CoopTransportPlayerState { id = a.Id, position = a.Body.position, rotation = a.Body.rotation,
                velocity = a.Velocity, input_ack = ack };
            AddInputTiming(result[i], a.Id);
        }
        return result;
    }
    internal bool CanPresent(CoopTransportPlayerState[] states)
    {
        if (states == null || network == null) return false;
        foreach (var p in states) if (network.CoopPlayer(p.id) == null) return false;
        return true;
    }
    internal void ApplyPlayers(CoopTransportPlayerState[] states)
    {
        RefreshActors();
        foreach (var p in states)
        {
            var obj = network.CoopPlayer(p.id); if (obj == null) continue;
            var body = obj.GetComponent<Rigidbody>(); if (body == null) continue;
            body.position = p.position; body.rotation = p.rotation; obj.transform.SetPositionAndRotation(p.position, p.rotation);
            var player = obj.GetComponent<PlayerController>(); if (player != null) player.PresentTransport(p.velocity);
            if (p.id == network.myId) lastInputAck = p.input_ack;
        }
    }
    internal void WarnMissingProtocol()
    {
        if (warnedProtocol) return; warnedProtocol = true;
        Debug.LogError("[Transport] ホスト・ゲストのUnityとGoを今回の同じ版へ更新してください。移動同期方式が違います。");
    }
    internal static bool ValidPlayers(CoopTransportPlayerState[] states)
    {
        if (states == null || states.Length > 2) return false;
        var ids = new HashSet<string>();
        foreach (var p in states)
            if (p == null || string.IsNullOrEmpty(p.id) || !ids.Add(p.id) || !Finite(p.position) || !Finite(p.velocity) ||
                !Finite(new Vector3(p.rotation.x, p.rotation.y, p.rotation.z)) || float.IsNaN(p.rotation.w) || float.IsInfinity(p.rotation.w) ||
                p.rotation.x * p.rotation.x + p.rotation.y * p.rotation.y + p.rotation.z * p.rotation.z + p.rotation.w * p.rotation.w < 0.001f) return false;
        return true;
    }
    private static bool Finite(Vector3 p) => !(float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsNaN(p.z) || float.IsInfinity(p.x) || float.IsInfinity(p.y) || float.IsInfinity(p.z));
    private void ReleaseControl()
    {
        inputSendClock.Reset(); appliedInputs.Clear();
        foreach (var c in controlled.Values) Restore(c);
        bool wasControlled = controlled.Count > 0;
        controlled.Clear(); actors.Clear(); cores.Clear(); route.Reset(); guide.Reset(); inputs.Clear(); straightResetRecovery = false; releasedWrapTargets.Clear();
        if (wasControlled && path != null) path.ResetPath();
    }
    private void OnDisable() { ReleaseControl(); }
}
