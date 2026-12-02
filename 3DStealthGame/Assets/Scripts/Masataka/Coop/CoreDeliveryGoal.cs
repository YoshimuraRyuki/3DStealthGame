using UnityEngine;

/// <summary>Coreの中心が入ったかを調べるゴール。プレイヤーや所持中のコアでは成立しない。</summary>
[DisallowMultipleComponent, RequireComponent(typeof(BoxCollider))]
public sealed class CoreDeliveryGoal : MonoBehaviour
{
    private BoxCollider box;
    private void Awake() { box = GetComponent<BoxCollider>(); box.isTrigger = true; }
    public bool Contains(Core core)
    {
        if (!isActiveAndEnabled || !gameObject.activeInHierarchy || core == null ||
            !core.gameObject.activeInHierarchy || core.isCarried) return false;
        if (box == null) box = GetComponent<BoxCollider>();
        if (box == null || !box.enabled) return false;
        Vector3 center = core.transform.position;
        var push = core.GetComponent<CoopThreadPushCore>();
        Bounds bounds;
        if (push != null && push.TryBounds(out bounds)) center = bounds.center;
        Vector3 point = box.transform.InverseTransformPoint(center) - box.center;
        Vector3 half = box.size * 0.5f;
        return Mathf.Abs(point.x) <= Mathf.Abs(half.x) && Mathf.Abs(point.y) <= Mathf.Abs(half.y) &&
            Mathf.Abs(point.z) <= Mathf.Abs(half.z);
    }
    private void OnDrawGizmosSelected()
    {
        var collider = GetComponent<BoxCollider>(); if (collider == null) return;
        Gizmos.color = Color.green; Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.DrawWireCube(collider.center, collider.size);
    }
}
