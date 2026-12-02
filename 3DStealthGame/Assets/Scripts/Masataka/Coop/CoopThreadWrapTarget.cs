using System.Collections.Generic;
using UnityEngine;

/// <summary>物理Colliderとは独立した、糸だけが回り込む丸い外周。</summary>
[DisallowMultipleComponent]
public sealed class CoopThreadWrapTarget : MonoBehaviour
{
    internal static readonly List<CoopThreadWrapTarget> Active = new List<CoopThreadWrapTarget>();
    [Tooltip("敵の足元を基準にした中心。高さを体の中央へ合わせる。")]
    public Vector3 localCenter = new Vector3(0f, 0.8f, 0f);
    [Tooltip("ワールド単位での半径。Colliderの形状やサイズは変更しない。")]
    [Min(0.05f)] public float radius = 0.6f;
    [Range(8, 32)] public int sides = 16;
    [Tooltip("糸の高さが中心からこの範囲内なら巻き付き対象とする。")]
    [Min(0.05f)] public float halfHeight = 1.2f;
    public Vector3 WorldCenter => transform.TransformPoint(localCenter);
    private Vector3[] corners;

    private void OnEnable() { if (!Active.Contains(this)) Active.Add(this); }
    private void OnDisable() { Active.Remove(this); }
    internal bool InRange(Vector3 a, Vector3 b, float margin)
    {
        if (!isActiveAndEnabled || !gameObject.activeInHierarchy) return false;
        Vector3 c = WorldCenter;
        if (Mathf.Abs(c.y - (a.y + b.y) * 0.5f) > Mathf.Max(0.05f, halfHeight)) return false;
        float t;
        Vector3 nearest = CoopThreadPushMath.Closest(a, b, c, out t);
        float reach = Mathf.Max(0.05f, radius) + Mathf.Max(0f, margin);
        return CoopThreadPushMath.Flat(c - nearest).sqrMagnitude <= reach * reach;
    }
    internal CoopThreadPathSolver.Wall Build(float height, float clearance)
    {
        int count = Mathf.Clamp(sides, 8, 32);
        if (corners == null || corners.Length != count) corners = new Vector3[count];
        Vector3 center = WorldCenter; center.y = height;
        // 辺が円の内側へ食い込まないよう、指定半径に外接する正多角形にする。
        float outer = (Mathf.Max(0.05f, radius) + Mathf.Max(0f, clearance)) / Mathf.Cos(Mathf.PI / count);
        for (int i = 0; i < count; i++)
        {
            float angle = i * (Mathf.PI * 2f / count);
            // 角の番号はワールド方向に固定。敵が向きを変えても巻き付いた点を振り回さない。
            corners[i] = center + new Vector3(Mathf.Cos(angle) * outer, 0f, Mathf.Sin(angle) * outer);
        }
        return new CoopThreadPathSolver.Wall(GetInstanceID(), corners);
    }
    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 0.3f, 0.3f, 1f);
        var outline = Build(WorldCenter.y, 0f);
        for (int i = 0; i < outline.Corners.Length; i++)
            Gizmos.DrawLine(outline.Corners[i], outline.Corners[(i + 1) % outline.Corners.Length]);
    }
}
