using UnityEngine;

/// <summary>ゲストの糸押しだけを先行表示し、ホストの移動を受け取ったら予測分を消し込む。</summary>
[DisallowMultipleComponent]
public sealed class CoopCoreGuestPrediction : MonoBehaviour
{
    [Min(0f)] public float maxPredictionDistance = 0.75f;
    [Min(0.05f)] public float maxSnapshotAge = 0.4f;
    [Min(0f)] public float correctionDelay = 0.10f;
    [Min(1f)] public float correctionSharpness = 12f;
    [SerializeField] private Vector3 predictionOffset;
    public Vector3 PredictionOffset => predictionOffset;
    private CoopThreadPushCore pushCore;
    private Rigidbody body;
    private Vector3 hostPosition;
    private bool hasHostPosition;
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
            return isActiveAndEnabled && session != null && !session.IsHost && session.Ready && !session.Cleared && !session.IsResetting &&
                pushCore != null && pushCore.CanPush && body != null && body.isKinematic && hasHostPosition &&
                Time.unscaledTime - lastSnapshot <= Mathf.Max(0.05f, maxSnapshotAge);
        }
    }
    public void ResetPrediction()
    { predictionOffset = Vector3.zero; hasHostPosition = false; lastPush = -100f; }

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

    internal void FollowHost(Vector3 position, Quaternion rotation, bool received, bool reset, float receivedAt)
    {
        Cache();
        if (reset) ResetPrediction();
        if (!hasHostPosition)
        { hostPosition = position; hasHostPosition = true; }
        lastSnapshot = receivedAt;
        if (received)
        {
            Vector3 change = CoopThreadPushMath.Flat(position - hostPosition);
            if ((position - hostPosition).sqrMagnitude > 2.25f)
            {
                ResetPrediction(); hasHostPosition = true;
                transform.position = position;
                if (body != null) body.position = position;
            }
            else if (predictionOffset.sqrMagnitude > 0.00000001f)
            {
                Vector3 direction = predictionOffset.normalized;
                float acknowledged = Mathf.Clamp(Vector3.Dot(change, direction), 0f, predictionOffset.magnitude);
                predictionOffset -= direction * acknowledged;
            }
            hostPosition = position;
            return;
        }
        float dt = Mathf.Max(0f, Time.unscaledDeltaTime);
        if (!CanPredict || Time.unscaledTime - lastPush > Mathf.Max(0f, correctionDelay))
            predictionOffset *= Mathf.Exp(-Mathf.Max(1f, correctionSharpness) * dt);
        if (predictionOffset.sqrMagnitude < 0.000001f) predictionOffset = Vector3.zero;
        Vector3 target = position + predictionOffset;
        Vector3 move = (target - transform.position) * (1f - Mathf.Exp(-60f * dt));
        // 予測とその直後の補正は壁・プレイヤーを掃引して、壁を押し抜かない。
        // 予測終了後は確定したホスト位置へ通常追従し、相違が永久に残るのを防ぐ。
        if (Time.unscaledTime - lastPush < 0.5f) move = SafeStep(move);
        transform.position += move;
        transform.rotation = Quaternion.Slerp(transform.rotation, rotation, 1f - Mathf.Exp(-60f * dt));
        if (body != null) body.position = transform.position;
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
