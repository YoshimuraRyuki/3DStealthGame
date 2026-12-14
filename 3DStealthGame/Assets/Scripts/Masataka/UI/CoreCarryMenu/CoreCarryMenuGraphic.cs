using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>メニュー専用。ハートと糸は解像度に依存しない簡単なUIメッシュ。</summary>
public sealed class CoreCarryMenuGraphic : MaskableGraphic
{
    public bool heart;
    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear(); Rect r = rectTransform.rect;
        if (heart)
        {
            vh.AddVert(r.center, color, Vector2.zero);
            const int count = 96;
            for (int i = 0; i <= count; i++)
            {
                float t = i * Mathf.PI * 2f / count;
                float x = 16f * Mathf.Pow(Mathf.Sin(t), 3f);
                float y = 13f * Mathf.Cos(t) - 5f * Mathf.Cos(2f * t) - 2f * Mathf.Cos(3f * t) - Mathf.Cos(4f * t);
                vh.AddVert(r.center + new Vector2(x / 34f * r.width, (y + 2.5f) / 34f * r.height), color, Vector2.zero);
                if (i > 0) vh.AddTriangle(0, i, i + 1);
            }
        }
        else
        {
            const int segments = 64;
            for (int i = 0; i < segments; i++)
            {
                Vector2 a = ThreadPoint(r, i / (float)segments), b = ThreadPoint(r, (i + 1f) / segments);
                Vector2 delta = (b - a).normalized, n = new Vector2(-delta.y, delta.x) * 1.5f;
                int start = vh.currentVertCount;
                vh.AddVert(a - n, color, Vector2.zero); vh.AddVert(a + n, color, Vector2.zero);
                vh.AddVert(b + n, color, Vector2.zero); vh.AddVert(b - n, color, Vector2.zero);
                vh.AddTriangle(start, start + 1, start + 2); vh.AddTriangle(start, start + 2, start + 3);
            }
        }
    }
    private static Vector2 ThreadPoint(Rect r, float t)
    { return new Vector2(Mathf.Lerp(r.xMin, r.xMax, t), r.center.y - Mathf.Sin(t * Mathf.PI) * r.height * .4f); }
}

