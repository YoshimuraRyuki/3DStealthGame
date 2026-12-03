using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

/// <summary>既存Coreへ追加する押し運び設定。Core/所持処理は削除・置換しない。</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Core), typeof(Rigidbody))]
public sealed class CoopThreadPushCore : MonoBehaviour
{
    internal static readonly List<CoopThreadPushCore> Active = new List<CoopThreadPushCore>();
    [Header("糸で押す試作")]
    [Tooltip("0ならColliderのワールド範囲から半径を計算。SphereCollider推奨。")]
    [Min(0f)] public float radiusOverride;
    [Min(0.1f)] public float maxPushSpeed = 8f;
    [Min(0.1f)] public float acceleration = 80f;
    [Tooltip("押すのをやめたときの減速。大きいほど止まりやすい。")]
    [Min(0f)] public float braking = 8f;
    public bool freezeRotation = true;
    [Tooltip("プレイヤーはコアに当たって止まるが、衝突の力をコアへ伝えない。糸の力は有効。")]
    public bool blockPlayerBodies = true;
    [Header("糸への食い込み補正")]
    [Tooltip("1物理フレームで補正する最大距離。0なら従来どおり力だけで押す。")]
    [Min(0f)] public float maxSeparationPerStep = 0.12f;
    [Header("実行中の診断（自動更新）")]
    [SerializeField] private string debugStatus = "糸側の判定待ち";
    [SerializeField] private float debugGap;
    [SerializeField] private Vector3 debugVelocity;
    [SerializeField] private bool debugKinematic;
    [SerializeField] private RigidbodyConstraints debugConstraints;
    public string DebugStatus => debugStatus;
    public float DebugGap => debugGap;
    public Vector3 DebugVelocity => debugVelocity;
    public bool DebugKinematic => debugKinematic;
    public RigidbodyConstraints DebugConstraints => debugConstraints;
    internal void SetDebugStatus(string message, float gap = 0f)
    {
        debugStatus = message; debugGap = gap;
        debugVelocity = body != null ? body.velocity : Vector3.zero;
        debugKinematic = body != null && body.isKinematic;
        debugConstraints = body != null ? body.constraints : RigidbodyConstraints.None;
    }

    private Core core;
    private Rigidbody body;
    private Collider[] colliders;
    private bool configured, oldGravity, oldKinematic;
    private float oldDrag, oldAngularDrag, oldDepenetration;
    private RigidbodyConstraints oldConstraints;
    private CollisionDetectionMode oldCollision;
    private RigidbodyInterpolation oldInterpolation;
    internal Vector3 ContactNormal;
    private sealed class CollisionPair
    {
        internal Collider CoreCollider, PlayerCollider;
        internal bool WasIgnored;
        internal long Key;
    }
    private readonly List<CollisionPair> collisionPairs = new List<CollisionPair>();
    private readonly HashSet<long> collisionKeys = new HashSet<long>();
    private readonly Dictionary<Collider, bool> modifiedFlags = new Dictionary<Collider, bool>();
    private WebSocketClient playerNetwork;
    private sealed class ContactSnapshot
    {
        internal readonly HashSet<int> Cores, Players;
        internal ContactSnapshot(HashSet<int> cores, HashSet<int> players) { Cores = cores; Players = players; }
    }
    private static readonly ContactSnapshot EmptyContacts = new ContactSnapshot(new HashSet<int>(), new HashSet<int>());
    // 物理コールバックはワーカースレッドでも呼ばれる。公開済みの集合は変更しない。
    private volatile ContactSnapshot contactSnapshot = EmptyContacts;

    private void FixedUpdate()
    {
        if (!blockPlayerBodies || !CanPush) { RestorePlayerCollisions(); return; }
        var coreIds = new HashSet<int>();
        var playerIds = new HashSet<int>();
        foreach (var c in colliders)
        {
            if (!Usable(c) || c.isTrigger || c.attachedRigidbody != body) continue;
            coreIds.Add(c.GetInstanceID());
            if (!modifiedFlags.ContainsKey(c)) modifiedFlags.Add(c, c.hasModifiableContacts);
            c.hasModifiableContacts = true;
        }
        if (playerNetwork == null) playerNetwork = FindObjectOfType<WebSocketClient>();
        // 動的に生成された相手プレイヤーも、物理ステップの前に登録する。
        if (playerNetwork != null)
        {
            foreach (var entry in playerNetwork.CoopPlayers)
                if (entry.Value != null) RegisterPlayer(entry.Value.GetComponent<PlayerController>(), playerIds);
        }
        else foreach (var player in FindObjectsOfType<PlayerController>()) RegisterPlayer(player, playerIds);

        // 前のすり抜け版の状態が残っていても、ここでは衝突を有効にする。
        for (int i = collisionPairs.Count - 1; i >= 0; i--)
        {
            var pair = collisionPairs[i];
            if (pair.CoreCollider == null || pair.PlayerCollider == null)
            { collisionKeys.Remove(pair.Key); collisionPairs.RemoveAt(i); continue; }
            if (Usable(pair.CoreCollider) && Usable(pair.PlayerCollider) &&
                Physics.GetIgnoreCollision(pair.CoreCollider, pair.PlayerCollider))
                Physics.IgnoreCollision(pair.CoreCollider, pair.PlayerCollider, false);
        }
        contactSnapshot = new ContactSnapshot(coreIds, playerIds);
    }
    private static bool Usable(Collider collider) => collider != null && collider.enabled && collider.gameObject.activeInHierarchy;
    private void RegisterPlayer(PlayerController player, HashSet<int> playerIds)
    {
        if (player == null || colliders == null) return;
        foreach (var playerCollider in player.GetComponentsInChildren<Collider>(true))
        {
            // 取得判定のTriggerと、所持中にプレイヤーの子になったCoreは除く。
            if (!Usable(playerCollider) || playerCollider.isTrigger || playerCollider.GetComponentInParent<Core>() != null) continue;
            playerIds.Add(playerCollider.GetInstanceID());
            foreach (var coreCollider in colliders)
            {
                if (!Usable(coreCollider) || coreCollider.isTrigger || coreCollider == playerCollider || coreCollider.attachedRigidbody != body) continue;
                long key = ((long)coreCollider.GetInstanceID() << 32) ^ (uint)playerCollider.GetInstanceID();
                if (!collisionKeys.Add(key)) continue;
                collisionPairs.Add(new CollisionPair { Key = key, CoreCollider = coreCollider, PlayerCollider = playerCollider,
                    WasIgnored = Physics.GetIgnoreCollision(coreCollider, playerCollider) });
                Physics.IgnoreCollision(coreCollider, playerCollider, false);
            }
        }
    }
    private void RestorePlayerCollisions()
    {
        contactSnapshot = EmptyContacts;
        foreach (var pair in collisionPairs)
            if (Usable(pair.CoreCollider) && Usable(pair.PlayerCollider))
                Physics.IgnoreCollision(pair.CoreCollider, pair.PlayerCollider, pair.WasIgnored);
        collisionPairs.Clear(); collisionKeys.Clear();
        foreach (var pair in modifiedFlags) if (pair.Key != null) pair.Key.hasModifiableContacts = pair.Value;
        modifiedFlags.Clear();
    }
    private void ModifyPlayerContacts(PhysicsScene scene, NativeArray<ModifiableContactPair> pairs)
    {
        var snapshot = contactSnapshot;
        if (snapshot.Cores.Count == 0 || snapshot.Players.Count == 0) return;
        for (int i = 0; i < pairs.Length; i++)
        {
            var pair = pairs[i];
            bool firstIsCore = snapshot.Cores.Contains(pair.colliderInstanceID) && snapshot.Players.Contains(pair.otherColliderInstanceID);
            bool secondIsCore = snapshot.Cores.Contains(pair.otherColliderInstanceID) && snapshot.Players.Contains(pair.colliderInstanceID);
            if (!firstIsCore && !secondIsCore) continue;
            var mass = pair.massProperties;
            if (firstIsCore) { mass.inverseMassScale = 0f; mass.inverseInertiaScale = 0f; }
            else { mass.otherInverseMassScale = 0f; mass.otherInverseInertiaScale = 0f; }
            pair.massProperties = mass;
            pairs[i] = pair;
        }
    }

    private void Awake() { Cache(); }
    private void Cache()
    {
        if (core == null) core = GetComponent<Core>();
        if (body == null) body = GetComponent<Rigidbody>();
        colliders = GetComponentsInChildren<Collider>();
    }
    private void OnEnable()
    {
        Cache(); if (!Active.Contains(this)) Active.Add(this);
        Physics.ContactModifyEvent += ModifyPlayerContacts;
        Physics.ContactModifyEventCCD += ModifyPlayerContacts;
        FixedUpdate();
    }
    internal bool TryBounds(out Bounds bounds)
    {
        bounds = new Bounds(); bool found = false;
        foreach (Collider c in colliders)
        {
            if (c == null || !c.enabled || c.isTrigger || c.attachedRigidbody != body || !c.gameObject.activeInHierarchy) continue;
            if (!found) { bounds = c.bounds; found = true; } else bounds.Encapsulate(c.bounds);
        }
        return found;
    }
    internal bool CanPush => isActiveAndEnabled && core != null && body != null && !core.isCarried;
    internal void ConfigureHost()
    {
        if (configured || body == null) return;
        oldDrag = body.drag; oldAngularDrag = body.angularDrag; oldGravity = body.useGravity;
        oldKinematic = body.isKinematic;
        oldConstraints = body.constraints; oldCollision = body.collisionDetectionMode;
        oldInterpolation = body.interpolation;
        oldDepenetration = body.maxDepenetrationVelocity; configured = true;
        // Rigidbodyが壁・床との衝突を解決する。Transformで押し抜かない。
        body.isKinematic = false; body.useGravity = true;
        body.drag = Mathf.Max(0f, braking); body.angularDrag = 8f;
        if (freezeRotation) body.constraints |= RigidbodyConstraints.FreezeRotation;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.maxDepenetrationVelocity = 3f;
    }
    internal void Push(Vector3 normal, float targetSpeed, float dt)
    {
        if (!CanPush || body.isKinematic) return;
        body.drag = Mathf.Max(0f, braking);
        float current = Vector3.Dot(body.velocity, normal);
        // 糸へ向かうコア自身の速度を止める。押す加速だけだと慣性で反対側へ抜ける。
        if (current < 0f) { body.velocity -= normal * current; current = 0f; }
        float desired = Mathf.Clamp(targetSpeed * (1f + body.drag * dt), 0f, Mathf.Max(0.1f, maxPushSpeed));
        float change = Mathf.Clamp(desired - current, 0f, Mathf.Max(0.1f, acceleration) * dt);
        if (change > 0f) body.AddForce(normal * change, ForceMode.VelocityChange);
    }
    internal float SeparateFromThread(Vector3 normal, float penetration)
    {
        if (!CanPush || body.isKinematic || penetration <= 0f || maxSeparationPerStep <= 0f) return 0f;
        normal = CoopThreadPushMath.Flat(normal).normalized;
        if (normal.sqrMagnitude < 0.1f) return 0f;
        float distance = Mathf.Min(penetration, maxSeparationPerStep);
        bool playerBlocked;
        float forward = ClearDistance(normal, distance, out playerBlocked);
        Vector3 move = normal * forward;
        float progress = forward;
        // Hand-end contacts can aim into the owner's body. Keep the physical obstacle,
        // but try short diagonal sweeps to slide around it instead of losing the rope.
        // This runs only for an actual rope correction blocked by a player, never for body contact alone.
        if (playerBlocked && forward < distance - 0.00001f)
        {
            Vector3 side = Vector3.Cross(Vector3.up, normal);
            for (int i = 0; i < 4; i++)
            {
                float lateral = i < 2 ? 1f : 3f;
                if ((i & 1) != 0) lateral = -lateral;
                Vector3 direction = (normal + side * lateral).normalized;
                bool unused;
                float clear = ClearDistance(direction, distance, out unused);
                float advance = clear * Vector3.Dot(direction, normal);
                if (advance <= progress + 0.00001f) continue;
                progress = advance; move = direction * clear;
            }
        }
        if (progress <= 0.00001f) return 0f;
        body.position += move;
        // Caller subtracts this amount from the forward push: lateral travel is not forward progress.
        return progress;
    }
    private float ClearDistance(Vector3 direction, float distance, out bool playerBlocked)
    {
        float clear = distance;
        playerBlocked = false;
        // Every candidate is swept with the actual rigidbody shape. Walls and players both remain solid.
        foreach (RaycastHit hit in body.SweepTestAll(direction, distance + 0.01f, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider == null || hit.collider.attachedRigidbody == body) continue;
            if (Vector3.Dot(hit.normal, direction) >= -0.001f) continue;
            float allowed = Mathf.Max(0f, hit.distance - 0.01f);
            if (allowed >= clear) continue;
            clear = allowed;
            // Only the nearest obstruction decides whether alternative directions are tried.
            playerBlocked = hit.collider.GetComponentInParent<PlayerController>() != null;
        }
        return clear;
    }
    internal void ReleaseContact() { ContactNormal = Vector3.zero; }
    internal void StopSimulating()
    {
        ReleaseContact();
        if (!configured || body == null) return;
        body.drag = oldDrag; body.angularDrag = oldAngularDrag; body.constraints = oldConstraints;
        body.collisionDetectionMode = oldCollision; body.maxDepenetrationVelocity = oldDepenetration;
        body.interpolation = oldInterpolation;
        // ゲストの同期用Kinematic状態・所持状態には手を出さない。
        var session = CoopGameSession.Instance;
        if ((session == null || session.IsHost) && core != null && !core.isCarried)
        { body.isKinematic = oldKinematic; body.useGravity = oldGravity; }
        configured = false;
    }
    private void OnDisable()
    {
        Physics.ContactModifyEvent -= ModifyPlayerContacts;
        Physics.ContactModifyEventCCD -= ModifyPlayerContacts;
        Active.Remove(this); RestorePlayerCollisions(); StopSimulating();
    }
}
