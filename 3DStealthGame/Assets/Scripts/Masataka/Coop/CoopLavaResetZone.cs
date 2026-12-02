using UnityEngine;

/// <summary>溶岩に付ける。プレイヤーか登録済みCoreが触れたら、ホストが全員を初期位置に戻す。</summary>
[DisallowMultipleComponent, RequireComponent(typeof(BoxCollider))]
public sealed class CoopLavaResetZone : MonoBehaviour
{
    [SerializeField, Min(0.5f)] private float resetCooldown = 0.75f;
    private void Reset() { ConfigureTrigger(); }
    private void Awake() { ConfigureTrigger(); }
    private void ConfigureTrigger()
    {
        var box = GetComponent<BoxCollider>();
        if (box == null) return;
        box.isTrigger = true;
        var size = box.size;
        // A Plane's automatically fitted box can have zero thickness.
        if (size.y < 0.1f)
        { size.y = 0.5f / Mathf.Max(0.0001f, Mathf.Abs(transform.lossyScale.y)); box.size = size; }
    }
    private void OnTriggerEnter(Collider other) { Touch(other); }
    private void OnTriggerStay(Collider other) { Touch(other); }
    private void OnCollisionEnter(Collision collision) { Touch(collision.collider); }
    private void OnCollisionStay(Collision collision) { Touch(collision.collider); }
    private void Touch(Collider other)
    {
        if (isActiveAndEnabled && CoopGameSession.Instance != null)
            CoopGameSession.Instance.TryResetFromLava(other, resetCooldown);
    }
}
