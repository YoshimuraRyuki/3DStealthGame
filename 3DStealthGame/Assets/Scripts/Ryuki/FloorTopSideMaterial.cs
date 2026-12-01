using UnityEngine;

[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class FloorTopSideMaterial : MonoBehaviour
{
    [Header("マテリアル設定")]
    [Tooltip("床の上面（人が歩く面）のマテリアル")]
    [SerializeField] private Material topMaterial;

    [Tooltip("床の側面・下面のマテリアル")]
    [SerializeField] private Material sideMaterial;

    void Awake()
    {
        ApplySeparateMaterials();
    }

    /// <summary>
    /// メッシュを「上面」と「それ以外（側面・下面）」のサブメッシュに分割してマテリアルを適用する
    /// </summary>
    public void ApplySeparateMaterials()
    {
        MeshFilter meshFilter = GetComponent<MeshFilter>();
        MeshRenderer meshRenderer = GetComponent<MeshRenderer>();

        if (meshFilter == null || meshFilter.sharedMesh == null || meshRenderer == null) return;

        // 元の共有メッシュを壊さないように複製して編集
        Mesh mesh = Instantiate(meshFilter.sharedMesh);
        mesh.name = "SplitFloorMesh";

        Vector3[] normals = mesh.normals;
        int[] triangles = mesh.triangles;

        // サブメッシュ用のインデックスリスト（0: 上面, 1: 側面・下面）
        var topTriangles = new System.Collections.Generic.List<int>();
        var sideTriangles = new System.Collections.Generic.List<int>();

        // ポリゴン（3頂点）ごとに法線の向きをチェック
        for (int i = 0; i < triangles.Length; i += 3)
        {
            int idx0 = triangles[i];
            int idx1 = triangles[i + 1];
            int idx2 = triangles[i + 2];

            // 面の法線の平均を計算
            Vector3 avgNormal = (normals[idx0] + normals[idx1] + normals[idx2]).normalized;

            // 上向き（Yが0.9以上）なら上面リストへ、それ以外は側面リストへ
            if (avgNormal.y > 0.9f)
            {
                topTriangles.Add(idx0);
                topTriangles.Add(idx1);
                topTriangles.Add(idx2);
            }
            else
            {
                sideTriangles.Add(idx0);
                sideTriangles.Add(idx1);
                sideTriangles.Add(idx2);
            }
        }

        // サブメッシュ数を2つに設定
        mesh.subMeshCount = 2;
        mesh.SetTriangles(topTriangles.ToArray(), 0);
        mesh.SetTriangles(sideTriangles.ToArray(), 1);

        meshFilter.mesh = mesh;

        // マテリアルを配列で割り当て（未設定の場合は元のマテリアルを維持）
        Material defaultMat = meshRenderer.sharedMaterial;
        meshRenderer.materials = new Material[]
        {
            topMaterial != null ? topMaterial : defaultMat,
            sideMaterial != null ? sideMaterial : defaultMat
        };
    }
}