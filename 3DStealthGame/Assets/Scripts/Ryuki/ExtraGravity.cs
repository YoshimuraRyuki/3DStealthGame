using UnityEngine;

public class ExtraGravity : MonoBehaviour
{
    public float extraGravity = 20f; // 追加する重力の強さ
    private Rigidbody rb;

    void Start()
    {
        rb = GetComponent<Rigidbody>();
    }

    void FixedUpdate()
    {
        // 下向きに一定の加速度を加える（Massに関係なく一定の速さで落ちる）
        rb.AddForce(Vector3.down * extraGravity, ForceMode.Acceleration);
    }
}