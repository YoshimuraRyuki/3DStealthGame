using UnityEngine;

public class LavaScroll : MonoBehaviour
{
    [Header("マグマの流れる速度 (X: 横, Y: 縦)")]
    public Vector2 scrollSpeed = new Vector2(0.05f, 0.05f);

    private Renderer rend;

    void Start()
    {
        rend = GetComponent<Renderer>();
    }

    void Update()
    {
        // 時間経過に合わせてテクスチャのOffsetをずらす
        Vector2 offset = Time.time * scrollSpeed;
        rend.material.mainTextureOffset = offset;
    }
}