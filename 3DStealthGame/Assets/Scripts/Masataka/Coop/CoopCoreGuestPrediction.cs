using UnityEngine;

/// <summary>ホストの物理結果を履歴補間して表示する。ゲストの先行予測は標準で無効。</summary>
[DisallowMultipleComponent]
public sealed class CoopCoreGuestPrediction : MonoBehaviour
{
    [Tooltip("通常はオフ。ゲストの独自予測はホストとの食い違いを増やす場合があります。") ]
    public bool enableLocalPrediction = false;
    [Min(0f)] public float maxPredictionDistance = 0.75f;
    [Min(0.05f)] public float maxSnapshotAge = 0.4f;
    [Min(0f)] public float correctionDelay = 0.10f;
    [Min(1f)] public float correctionSharpness = 12f;
    [SerializeField] private Vector3 predictionOffset;
    public Vector3 PredictionOffset => predictionOffset;
    private CoopThreadPushCore pushCore;
    private Rigidbody body;
    [Header("ホスト位置の補間")]
    [Min(0f)] public float interpolationBackTime = 0.10f;
    [Min(0f)] public float maxExtrapolation = 0.08f; // 互換用。標準表示では外挿しない。
    [Min(1f)] public float followSharpness = 24f;
    [Min(0.1f)] public float maxFollowSpeed = 12f;
    [Header("低遅延表示")]
    public bool lowLatencyPlayback = true;
    [Min(0f)] public float playbackDelay = 0.03f;
    [Min(0f)] public float shortExtrapolation = 0.04f;
    private readonly CoopCoreMotionBuffer motion = new CoopCoreMotionBuffer();
    private Vector3 renderedHostPosition;
    private bool hasRenderedHostPosition, hasHostClock;
    private float hostClockOffset;
    private bool hasHostPosition;
    [Header("同期の診断（実行中）")]
    [SerializeField] private float debugSnapshotAge;
    [SerializeField] private float debugReceiveInterval;
    [SerializeField] private float debugDistanceToHost;
    public float SnapshotAgeSeconds => debugSnapshotAge;
    public float ReceiveIntervalSeconds => debugReceiveInterval;
    public float DistanceToHost => debugDistanceToHost;
    private Vector3 latestHostPosition;
    private float lastSnapshot, lastPush = -100f;

    private void Awake() { Cache(); }
    private void Cache()
    {
        if (pushCore == null) pushCore = GetComponent<CoopThreadPushCore>();
        if (body == null) body = GetComponent<Rigidbody>();
    }
    public bool CanPredict
    {
        get
        {
            Cache();
            var session = CoopGameSession.Instance;
            return enableLocalPrediction && isActiveAndEnabled && session != null && !session.IsHost && session.Ready && !session.Cleared && !session.IsResetting &&
                pushCore != null && pushCore.CanPush && body != null && body.isKinematic && hasHostPosition &&
                Time.unscaledTime - lastSnapshot <= Mathf.Max(0.05f, maxSnapshotAge);
        }
    }
    public void ResetPrediction()
    { predictionOffset = Vector3.zero; hasHostPosition = hasRenderedHostPosition = hasHostClock = false; lastPush = -100f; motion.Clear(); }

    internal bool Push(Vector3 normal, float speed, float penetration, float dt)
    {
        if (!CanPredict) return false;
        normal = CoopThreadPushMath.Flat(normal).normalized;
        if (normal.sqrMagnitude < 0.5f) return false;
        float distance = Mathf.Min(Mathf.Max(0f, pushCore.maxPushSpeed) * Mathf.Clamp(dt, 0f, 0.05f),
            Mathf.Max(Mathf.Max(0f, speed) * Mathf.Max(0f, dt), Mathf.Max(0f, penetration)));
        Vector3 desiredOffset = predictionOffset + normal * distance;
        float limit = Mathf.Max(0f, maxPredictionDistance);
        if (desiredOffset.magnitude > limit) desiredOffset = desiredOffset.normalized * limit;
        Vector3 step = desiredOffset - predictionOffset;
        Vector3 moved = SafeStep(step);
        if (moved.sqrMagnitude < 0.00000001f) return false;
        // 動的な物理演算は始めない。ホストの確定位置とは別に予測した変位だけを保つ。
        body.position += moved;
        transform.position = body.position;
        predictionOffset += moved;
        lastPush = Time.unscaledTime;
        return true;
    }

    internal void FollowHost(Vector3 position, Quaternion rotation, bool received, bool reset, float receivedAt,
        Vector3 velocity = default(Vector3), bool hasVelocity = false, float sampleTime = 0f, bool hasSampleTime = false)
    {
        Cache();
        if (reset) ResetPrediction();
        if (received)
        {
            if (hasHostPosition) debugReceiveInterval = Mathf.Max(0f, receivedAt - lastSnapshot);
            latestHostPosition = position;
            float timelineAt = receivedAt;
            if (hasSampleTime && !float.IsNaN(sampleTime) && !float.IsInfinity(sampleTime))
            {
                float observedOffset = receivedAt - sampleTime;
                if (!hasHostClock) { hostClockOffset = observedOffset; hasHostClock = true; }
                else if (observedOffset < hostClockOffset)
                {
                    motion.ShiftTime(observedOffset - hostClockOffset);
                    hostClockOffset = observedOffset;
                }
                timelineAt = sampleTime + hostClockOffset;
            }
            bool firstSample = !hasHostPosition;
            motion.Push(position, rotation, velocity, hasVelocity, timelineAt, reset);
            hasHostPosition = true; lastSnapshot = receivedAt;
            // 通信の間隔・距離による履歴の切り直しでは、表示位置まで瞬間移動させない。
            if (reset || firstSample)
            {
                predictionOffset = Vector3.zero; hasRenderedHostPosition = false;
                transform.SetPositionAndRotation(position, rotation);
                if (body != null) { body.position = position; body.rotation = rotation; }
            }
            return;
        }
        debugSnapshotAge = hasHostPosition ? Mathf.Max(0f, Time.unscaledTime - lastSnapshot) : 0f;
        debugDistanceToHost = (latestHostPosition - transform.position).magnitude;
        CoopCoreMotionBuffer.Pose pose; bool extrapolated;
        // 速度はホストのものだけを使用。ゲスト独自の押し予測は再開しない。
        float delay = lowLatencyPlayback ? Mathf.Max(0f, playbackDelay) : Mathf.Max(0.10f, interpolationBackTime);
        float extra = lowLatencyPlayback ? Mathf.Clamp(shortExtrapolation, 0f, 0.05f) : 0f;
        if (!motion.Sample(Time.unscaledTime, delay, extra, out pose, out extrapolated)) return;
        // 受信した瞬間に予測を消すと、補間表示が追いつく前にコアが後ろへ跳ねる。
        // 実際に表示したホスト位置が進んだ分だけ、同じ向きの予測を消し込む。
        if (hasRenderedHostPosition && predictionOffset.sqrMagnitude > 0.00000001f)
        {
            Vector3 change = CoopThreadPushMath.Flat(pose.Position - renderedHostPosition);
            Vector3 direction = predictionOffset.normalized;
            float acknowledged = Mathf.Clamp(Vector3.Dot(change, direction), 0f, predictionOffset.magnitude);
            predictionOffset -= direction * acknowledged;
        }
        renderedHostPosition = pose.Position; hasRenderedHostPosition = true;
        float dt = Mathf.Max(0f, Time.unscaledDeltaTime);
        if (!CanPredict || Time.unscaledTime - lastPush > Mathf.Max(0f, correctionDelay))
            predictionOffset *= Mathf.Exp(-Mathf.Max(1f, correctionSharpness) * dt);
        if (predictionOffset.sqrMagnitude < 0.000001f) predictionOffset = Vector3.zero;
        Vector3 delta = pose.Position + predictionOffset - transform.position;
        float sharpness = lowLatencyPlayback ? Mathf.Max(60f, followSharpness) : Mathf.Max(1f, followSharpness);
        float blend = 1f - Mathf.Exp(-sharpness * dt);
        Vector3 move = delta * blend;
        // 長いフレーム停止の復帰時も、最初の1フレームで飛ばないよう時間を制限する。
        float maxStep = Mathf.Max(0.1f, maxFollowSpeed) * Mathf.Min(dt, 1f / 30f);
        if (move.magnitude > maxStep) move = move.normalized * maxStep;
        // ホスト確定位置の表示をゲストのSweepで止めない。衝突はホストだけが解決する。
        transform.position += move;
        transform.rotation = Quaternion.Slerp(transform.rotation, pose.Rotation, blend);
        if (body != null) { body.position = transform.position; body.rotation = transform.rotation; }
    }

    private Vector3 SafeStep(Vector3 step)
    {
        if (body == null || step.sqrMagnitude < 0.00000001f) return Vector3.zero;
        float distance = step.magnitude;
        Vector3 normal = step / distance;
        foreach (RaycastHit hit in body.SweepTestAll(normal, distance + 0.01f, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider == null || hit.collider.attachedRigidbody == body ||
                Vector3.Dot(hit.normal, normal) >= -0.001f) continue;
            distance = Mathf.Min(distance, Mathf.Max(0f, hit.distance - 0.01f));
        }
        return normal * distance;
    }
    private void OnDisable() { ResetPrediction(); }
}
