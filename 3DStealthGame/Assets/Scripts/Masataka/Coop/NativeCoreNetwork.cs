using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Ryuki側のCore/PlayerCoreCarrierを既存の協力通信へ接続する。</summary>
public sealed class NativeCoreNetwork
{
    private sealed class Entry
    {
        public string Key;
        public Core Core;
        public Vector3 InitialPosition;
        public Quaternion InitialRotation;
        public NativeCoreState Desired;
        public float LastReceivedAt = -100f;
        public int AppliedMode = -1;
        public string AppliedOwner = "", AppliedEnemy = "";
    }
    private readonly CoopGameSession session;
    private readonly WebSocketClient network;
    private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
    private readonly Dictionary<Core, Entry> byCore = new Dictionary<Core, Entry>();
    private readonly Dictionary<string, float> nextHostUse = new Dictionary<string, float>();
    private bool initialized, receivedProtocol, warnedProtocol, sharedThreadPlayback;
    private float nextLocalUse;
    private int localInputFrame = -1;
    public bool InputConsumedThisFrame => localInputFrame == Time.frameCount;

    public NativeCoreNetwork(CoopGameSession session, WebSocketClient network)
    { this.session = session; this.network = network; }

    public void Initialize()
    {
        if (initialized) return;
        initialized = true;
        var candidates = new Dictionary<string, Core>(StringComparer.Ordinal);
        var duplicates = new HashSet<string>(StringComparer.Ordinal);
        foreach (Core core in UnityEngine.Object.FindObjectsOfType<Core>(true))
        {
            if (core.gameObject.scene != UnityEngine.SceneManagement.SceneManager.GetActiveScene()) continue;
            string key = CoopGameSession.Key("NC", core.transform.position);
            if (candidates.ContainsKey(key)) duplicates.Add(key); else candidates.Add(key, core);
        }
        foreach (var pair in candidates)
        {
            if (duplicates.Contains(pair.Key))
            {
                Debug.LogError("[CoreSync] コアの初期位置が重複しています: " + pair.Key);
                continue;
            }
            var entry = new Entry { Key = pair.Key, Core = pair.Value,
                InitialPosition = pair.Value.transform.position, InitialRotation = pair.Value.transform.rotation };
            entries.Add(pair.Key, entry);
            byCore.Add(pair.Value, entry);
            if (session.useUnifiedTransport && pair.Value.GetComponent<CoopThreadPushCore>() == null)
                pair.Value.gameObject.AddComponent<CoopThreadPushCore>();
        }
    }

    // 接続待ちでもローカル取得にフォールバックしない。二重所持を防ぐ。
    public static bool TryRouteInteract(PlayerCoreCarrier carrier)
    {
        var client = UnityEngine.Object.FindObjectOfType<WebSocketClient>();
        if (client == null || !client.enableCoreCoop) return false;
        CoopGameSession.Instance?.RequestNativeCoreInteract(carrier);
        return true;
    }

    public void RequestInteract(PlayerCoreCarrier carrier)
    {
        if (carrier == null || network == null || session.IntroPaused || !session.Ready || session.Cleared ||
            network.CoopPlayer(network.myId) != carrier.gameObject || Time.unscaledTime < nextLocalUse) return;
        if (!session.IsHost && !receivedProtocol) return;
        var controller = carrier.GetComponent<PlayerController>();
        if (controller == null || !controller.isLocalPlayer || !CanInteract(carrier, controller)) return;
        nextLocalUse = Time.unscaledTime + 0.2f;
        Core target = carrier.NetworkHeldCore != null ? carrier.NetworkHeldCore : FindNearby(carrier);
        if (target == null || !byCore.TryGetValue(target, out var entry)) return;
        localInputFrame = Time.frameCount;
        var request = new CoopRequest {
            session_id = network.CoopSessionId, sender_id = network.myId, native_core = true,
            op = carrier.NetworkHeldCore != null ? "release" : "pickup", target = entry.Key
        };
        if (session.IsHost) Handle(request, carrier.GetComponent<CoopPlayerStateController>());
        else network.SendCoop(request);
    }

    private static bool CanInteract(PlayerCoreCarrier carrier, PlayerController controller)
    {
        if (CoopGameSession.Instance != null && (!CoopGameSession.Instance.allowCorePickup || CoopGameSession.Instance.IsResetting)) return false;
        var state = carrier.GetComponent<CoopPlayerStateController>();
        return carrier.NetworkCanInteract && carrier.gameObject.activeInHierarchy &&
            !controller.isPlayerMoveStop && !controller.IsFading && !controller.isAction &&
            (state == null || !state.IsStunned);
    }

    private Core FindNearby(PlayerCoreCarrier carrier)
    {
        Core best = null;
        float distance = float.PositiveInfinity;
        foreach (Collider collider in Physics.OverlapSphere(carrier.transform.position,
            carrier.NetworkInteractRadius, carrier.NetworkCoreLayer, QueryTriggerInteraction.Collide))
        {
            Core core = collider.GetComponentInParent<Core>();
            if (!CanPick(core) || !byCore.ContainsKey(core)) continue;
            float candidate = (core.transform.position - carrier.transform.position).sqrMagnitude;
            if (candidate < distance) { distance = candidate; best = core; }
        }
        return best;
    }

    private static bool CanPick(Core core)
    {
        if (core == null || !core.gameObject.activeInHierarchy) return false;
        // プレイヤー間の受け渡しは従来通り、一度置いてから取得する。
        if (core.isCarried && core.carrier != null && core.carrier.GetComponent<PlayerCoreCarrier>() != null)
            return false;
        var enemy = core.carrier != null ? core.carrier.GetComponent<EnemyManager>() : null;
        return enemy == null || !enemy.gameObject.activeInHierarchy;
    }

    public bool Handle(CoopRequest request, CoopPlayerStateController state)
    {
        if (request == null || !request.native_core || !session.IsHost || !session.Ready || session.Cleared ||
            request.session_id != network.CoopSessionId || state == null || request.sender_id != state.PlayerId ||
            network.CoopPlayer(state.PlayerId) != state.gameObject) return false;
        var carrier = state.GetComponent<PlayerCoreCarrier>();
        var controller = state.GetComponent<PlayerController>();
        if (carrier == null || controller == null || !CanInteract(carrier, controller) ||
            (nextHostUse.TryGetValue(state.PlayerId, out float next) && Time.unscaledTime < next) ||
            !entries.TryGetValue(request.target ?? "", out var entry) || entry.Core == null) return false;
        Core core = entry.Core;
        if (request.op == "release")
        {
            if (carrier.NetworkHeldCore != core || !core.isCarried || core.carrier != carrier.transform) return false;
            carrier.ReleaseCore();
        }
        else if (request.op == "pickup")
        {
            if (carrier.HasCore || !CanPick(core) || FindNearby(carrier) != core ||
                Vector3.Distance(carrier.transform.position, core.transform.position) > carrier.NetworkInteractRadius) return false;
            // Core自身のアタッチ処理、元の減速と射撃禁止をそのまま使う。
            if (core.isCarried) core.ResetCore();
            core.AttachToEnemy(carrier.NetworkHoldPoint);
            carrier.ApplyNetworkCore(core);
        }
        else return false;
        nextHostUse[state.PlayerId] = Time.unscaledTime + 0.15f;
        return true;
    }

    public bool IsRegisteredCore(Core core) => core != null && byCore.ContainsKey(core);

    public CoopFallCoreSpawn[] FallSpawnPoints(Core only = null, bool useCheckpoint = false,
        Vector3 checkpoint = default(Vector3), Quaternion checkpointRotation = default(Quaternion))
    {
        var result = new List<CoopFallCoreSpawn>();
        foreach (Entry entry in entries.Values)
        {
            if (entry.Core == null || (only != null && entry.Core != only)) continue;
            result.Add(new CoopFallCoreSpawn { key = entry.Key,
                position = useCheckpoint ? checkpoint : entry.InitialPosition,
                rotation = useCheckpoint ? checkpointRotation : entry.InitialRotation });
        }
        return result.ToArray();
    }
    public bool IsResetTarget(Core core, CoopFallCoreSpawn[] targets)
    {
        if (core == null || targets == null || !byCore.TryGetValue(core, out var entry)) return false;
        foreach (var target in targets) if (target != null && target.key == entry.Key) return true;
        return false;
    }
    public bool CanApplyFallReset(CoopFallCoreSpawn[] targets)
    {
        if (targets == null) return false;
        foreach (var target in targets)
            if (target == null || !entries.TryGetValue(target.key ?? "", out var entry) || entry.Core == null) return false;
        return true;
    }
    public void ApplyFallReset(CoopFallCoreSpawn[] targets)
    {
        foreach (var target in targets)
        {
            Entry entry = entries[target.key];
            Core core = entry.Core;
            // Coreだけ解除すると敵のcarriedCoreが残る。既存の公開APIで両方を解除してから復帰。
            if (core.isCarried && core.carrier != null)
            {
                var enemy = core.carrier.GetComponentInParent<EnemyManager>();
                if (enemy != null) enemy.DropCarriedCore();
            }
            core.ResetCore(); core.gameObject.SetActive(true);
            var prediction = core.GetComponent<CoopCoreGuestPrediction>();
            if (prediction != null) prediction.ResetPrediction();
            var push = core.GetComponent<CoopThreadPushCore>();
            if (push != null) push.ReleaseContact();
            var body = core.GetComponent<Rigidbody>();
            if (!session.IsHost) FreezeReplica(core);
            if (body != null)
            {
                if (!body.isKinematic) { body.velocity = Vector3.zero; body.angularVelocity = Vector3.zero; }
                body.position = target.position; body.rotation = target.rotation;
            }
            core.transform.SetPositionAndRotation(target.position, target.rotation);
            entry.Desired = null; entry.LastReceivedAt = -100f;
            entry.AppliedMode = -1; entry.AppliedOwner = entry.AppliedEnemy = "";
        }
        foreach (var pair in network.CoopPlayers)
        {
            if (pair.Value == null) continue;
            var carrier = pair.Value.GetComponent<PlayerCoreCarrier>();
            if (carrier != null && IsResetTarget(carrier.NetworkHeldCore, targets)) carrier.ApplyNetworkCore(null);
        }
    }

    public void Tick()
    {
        if (!initialized || network == null) return;
        if (!session.IsHost) return;
        // 強奪はEnemyManagerが実行する。その結果に合わせて所持効果だけ整合させる。
        foreach (var pair in network.CoopPlayers)
        {
            if (pair.Value == null) continue;
            var carrier = pair.Value.GetComponent<PlayerCoreCarrier>();
            if (carrier == null || carrier.NetworkHeldCore == null) continue;
            Core core = carrier.NetworkHeldCore;
            if (!pair.Value.activeInHierarchy)
            {
                core.ResetCore();
                carrier.ApplyNetworkCore(null);
            }
            else if (!core.isCarried || core.carrier != carrier.transform)
                carrier.ApplyNetworkCore(null);
        }
    }

    public void BeforePlayerRemoved(string id)
    {
        if (network == null) return;
        GameObject actor = network.CoopPlayer(id);
        if (actor == null) return;
        var carrier = actor.GetComponent<PlayerCoreCarrier>();
        if (carrier == null || carrier.NetworkHeldCore == null) return;
        // Destroyされるプレイヤーの子として、コアまで消えるのを防ぐ。
        if (session.IsHost) carrier.ReleaseCore();
        else
        {
            Core core = carrier.NetworkHeldCore;
            core.ResetCore();
            carrier.ApplyNetworkCore(null);
            FreezeReplica(core);
        }
    }

    public NativeCoreState[] Capture()
    {
        var states = new List<NativeCoreState>();
        foreach (var pair in entries)
        {
            Entry entry = pair.Value;
            Core core = entry.Core;
            var state = new NativeCoreState { key = entry.Key, rotation = Quaternion.identity };
            if (core != null)
            {
                state.active = core.gameObject.activeSelf;
                state.position = core.transform.position;
                state.rotation = core.transform.rotation;
                if (core.isCarried && core.carrier != null)
                {
                    foreach (var player in network.CoopPlayers)
                        if (player.Value != null && player.Value.transform == core.carrier)
                        { state.mode = 1; state.owner = player.Key; break; }
                    if (state.mode == 0 && core.carrier.GetComponent<EnemyManager>() != null)
                    {
                        state.mode = 2;
                        state.enemy = network.CoopEnemyKey(core.carrier);
                    }
                }
            }
            if (core != null && state.mode == 0 && !core.isCarried)
            {
                var body = core.GetComponent<Rigidbody>();
                if (body != null && !body.isKinematic)
                {
                    // Transformは描画用補間で過去の位置になる場合がある。
                    state.position = body.position; state.rotation = body.rotation;
                    state.velocity = body.velocity; state.has_velocity = true;
                    state.sample_time = Time.unscaledTime; state.has_sample_time = true;
                }
            }
            states.Add(state);
        }
        return states.ToArray();
    }

    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    private static bool Valid(NativeCoreState state)
    {
        if (state == null || string.IsNullOrEmpty(state.key) || state.mode < 0 || state.mode > 2 ||
            (state.mode == 1 && string.IsNullOrEmpty(state.owner)) || (state.mode == 2 && string.IsNullOrEmpty(state.enemy))) return false;
        if (state.has_sample_time && !Finite(state.sample_time)) return false;
        if (state.has_velocity && (!Finite(state.velocity.x) || !Finite(state.velocity.y) || !Finite(state.velocity.z))) return false;
        Vector3 p = state.position;
        Quaternion q = state.rotation;
        return Finite(p.x) && Finite(p.y) && Finite(p.z) && Finite(q.x) && Finite(q.y) && Finite(q.z) && Finite(q.w) &&
            q.x*q.x + q.y*q.y + q.z*q.z + q.w*q.w > 0.0001f;
    }

    internal static bool ValidThreadStates(NativeCoreState[] states) => ThreadStateError(states) == null;
    internal static string ThreadStateError(NativeCoreState[] states)
    {
        if (states == null) return "native_cores が未設定";
        if (states.Length > 128) return "native_cores が上限超過";
        var keys = new HashSet<string>();
        for (int i = 0; i < states.Length; i++)
        {
            var state = states[i];
            if (state == null) return "native_cores[" + i + "] が空";
            if (!Valid(state)) return "native_cores[" + i + "] が不正: key=" + state.key +
                " mode=" + state.mode + " rotationNorm=" + (state.rotation.x*state.rotation.x + state.rotation.y*state.rotation.y + state.rotation.z*state.rotation.z + state.rotation.w*state.rotation.w);
            if (!keys.Add(state.key)) return "コアID重複: " + state.key;
        }
        return null;
    }
    internal bool CanPresentThreadFrame(NativeCoreState[] states)
    {
        if (!initialized || states == null || states.Length != entries.Count) return false;
        foreach (var state in states)
            if (!entries.TryGetValue(state.key, out var entry) || entry.Core == null) return false;
        return true;
    }
    public void Receive(int protocol, NativeCoreState[] states, bool exactThreadFrame = false)
    {
        if (session.IsHost) return;
        if (protocol != 1 || states == null)
        {
            if (entries.Count > 0 && !warnedProtocol)
            { warnedProtocol = true; Debug.LogWarning("[CoreSync] ホスト側にも同じコア同期パッチを反映してください。"); }
            return;
        }
        receivedProtocol = true; sharedThreadPlayback = exactThreadFrame;
        var keys = new HashSet<string>();
        var owners = new HashSet<string>();
        foreach (var state in states)
        {
            if (!Valid(state) || !keys.Add(state.key) || !entries.TryGetValue(state.key, out var entry)) continue;
            if (state.mode == 1 && !owners.Add(state.owner)) continue;
            entry.Desired = state;
            entry.LastReceivedAt = Time.unscaledTime;
        }
        ApplyDesired(true);
    }

    public void LateTick()
    {
        if (!initialized || network == null || !network.IsGuestPlayer()) return;
        ApplyDesired(false);
        // 地面上のコアもホストだけが物理演算し、ゲストでは二重に落下させない。
        foreach (var entry in entries.Values) if (entry.Core != null) FreezeReplica(entry.Core);
    }

    private void ApplyDesired(bool received)
    {
        // まず古い所持効果を解除し、その後新しい所持者へ反映する。
        foreach (var player in network.CoopPlayers)
        {
            if (player.Value == null) continue;
            var carrier = player.Value.GetComponent<PlayerCoreCarrier>();
            if (carrier == null || carrier.NetworkHeldCore == null || !byCore.TryGetValue(carrier.NetworkHeldCore, out var held)) continue;
            var desired = held.Desired;
            if (desired != null && (!desired.active || desired.mode != 1 || desired.owner != player.Key))
                carrier.ApplyNetworkCore(null);
        }
        foreach (var entry in entries.Values)
        {
            Core core = entry.Core;
            NativeCoreState state = entry.Desired;
            if (core == null || state == null) continue;
            if (core.gameObject.activeSelf != state.active) core.gameObject.SetActive(state.active);
            var prediction = core.GetComponent<CoopCoreGuestPrediction>();
            if (prediction == null && !sharedThreadPlayback && state.mode == 0 && state.active) prediction = core.gameObject.AddComponent<CoopCoreGuestPrediction>();
            bool changed = entry.AppliedMode != state.mode || entry.AppliedOwner != state.owner || entry.AppliedEnemy != state.enemy;
            if (prediction != null && (changed || state.mode != 0 || !state.active)) prediction.ResetPrediction();
            if (changed && (core.isCarried || core.transform.parent != null))
            {
                core.ResetCore();
                core.transform.position = state.position;
                core.transform.rotation = state.rotation;
            }
            if (!state.active)
            {
                entry.AppliedMode = -1;
                FreezeReplica(core);
                continue;
            }
            if (state.mode == 1)
            {
                GameObject actor = network.CoopPlayer(state.owner);
                var carrier = actor != null ? actor.GetComponent<PlayerCoreCarrier>() : null;
                if (carrier == null)
                {
                    core.transform.position = state.position;
                    core.transform.rotation = state.rotation;
                    FreezeReplica(core);
                    continue;
                }
                if (changed || core.transform.parent != carrier.NetworkHoldPoint)
                    core.AttachToEnemy(carrier.NetworkHoldPoint);
                carrier.ApplyNetworkCore(core);
            }
            else if (state.mode == 2)
            {
                EnemyManager enemy = network.CoopEnemy(state.enemy);
                if (enemy == null)
                {
                    core.transform.position = state.position;
                    core.transform.rotation = state.rotation;
                    FreezeReplica(core);
                    continue;
                }
                Transform point = enemy.coreHoldPoint != null ? enemy.coreHoldPoint : enemy.transform;
                if (changed || core.transform.parent != point) core.AttachToEnemy(point);
            }
            else
            {
                bool resetFree = changed || core.isCarried || core.transform.parent != null;
                if (resetFree)
                {
                    core.ResetCore();
                    core.transform.position = state.position;
                    core.transform.rotation = state.rotation;
                }
                if (sharedThreadPlayback)
                {
                    if (prediction != null) prediction.ResetPrediction();
                    core.transform.SetPositionAndRotation(state.position, state.rotation);
                    var replicaBody = core.GetComponent<Rigidbody>();
                    if (replicaBody != null) { replicaBody.position = state.position; replicaBody.rotation = state.rotation; }
                }
                else if (prediction != null && prediction.isActiveAndEnabled)
                    prediction.FollowHost(state.position, state.rotation, received, resetFree, entry.LastReceivedAt, state.velocity, state.has_velocity, state.sample_time, state.has_sample_time);
                else if (!resetFree && !received)
                {
                    float blend = 1f - Mathf.Exp(-60f * Time.unscaledDeltaTime);
                    core.transform.position = Vector3.Lerp(core.transform.position, state.position, blend);
                    core.transform.rotation = Quaternion.Slerp(core.transform.rotation, state.rotation, blend);
                }
            }
            entry.AppliedMode = state.mode;
            entry.AppliedOwner = state.owner;
            entry.AppliedEnemy = state.enemy;
            FreezeReplica(core);
        }
    }

    private static void FreezeReplica(Core core)
    {
        var body = core.GetComponent<Rigidbody>();
        if (body == null) return;
        if (!body.isKinematic) { body.velocity = Vector3.zero; body.angularVelocity = Vector3.zero; }
        body.isKinematic = true;
        body.interpolation = RigidbodyInterpolation.None;
        body.useGravity = false;
    }
}
