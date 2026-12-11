using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

// Cosmetic floor only. No colliders, gameplay, networking, or navigation changes.
// Grid coordinates use Unity X/Z. Origin is the local center of cell (0,0), at floor height.
[DisallowMultipleComponent]
public sealed class CloudFloorV61Builder : MonoBehaviour
{
    #region 雲生成の設定

    [SerializeField] private TextAsset meshData;
    [SerializeField] private Material cloudMaterial;
    [SerializeField, Range(1, 12)] private int chunkSize = 6;
    [SerializeField] private int patternSeed = 12345;
    [Header("単体プレビュー用（本番サイズはElementGeneratorのFloor Scale）")]
    [SerializeField, Min(.001f)] private float tileSize = 5f;
    [SerializeField] private Vector3 gridOrigin;
    [SerializeField] private Vector2Int[] previewCells = {
        new Vector2Int(0,0), new Vector2Int(1,0), new Vector2Int(2,0),
        new Vector2Int(0,1), new Vector2Int(1,1), new Vector2Int(2,1), new Vector2Int(3,1),
        new Vector2Int(1,2), new Vector2Int(2,2), new Vector2Int(3,2)
    };
    public float TileSize => Mathf.Max(.001f, tileSize);
    public Transform GeneratedVisualRoot => transform.Find(VisualRoot);
    private const int Q = 100000;
    private static readonly Vector2Int[] Directions = { Vector2Int.right, Vector2Int.up, Vector2Int.left, Vector2Int.down };
    private const string VisualRoot = "__CloudV61Visuals";
    private sealed class Tile { public Vector3[] v, n; public int[] f; public Vector3Int[] key; public bool[] seam; }
    private struct Cell { public Vector2Int p; public Tile tile; }

    #endregion

    #region 雲生成APIと接続メッシュの構築

    [ContextMenu("Build preview clouds")]
    public void BuildPreview() { Rebuild(previewCells, gridOrigin, tileSize); }

    // Call once after the existing map has been generated. Supply actual walkable grid cells.
    // Does not alter the supplied cells or any existing object.
    public void Rebuild(IEnumerable<Vector2Int> floorCells, Vector3 origin, float size)
    { TryRebuild(floorCells, origin, size); }

    public bool TryRebuild(IEnumerable<Vector2Int> floorCells, Vector3 origin, float size)
    {
        if (floorCells == null || !meshData || !cloudMaterial || size <= 0f)
        { Debug.LogWarning("Cloud V61: assign mesh data, material, and a positive tile size.", this); return false; }
        Tile[,] templates;
        try { templates = ReadData(); }
        catch (Exception e) { Debug.LogError("Cloud V61 mesh data: " + e.Message, this); return false; }
        var cells = new HashSet<Vector2Int>(floorCells);
        ClearVisuals();
        if (cells.Count == 0) return false;
        var chunks = new Dictionary<Vector2Int, List<Cell>>();
        var seamNormals = new Dictionary<Vector3Int, Vector3>();
        int chunkWidth = Mathf.Clamp(chunkSize, 1, 12);
        foreach (var p in cells)
        {
            int mask = 0;
            for (int i = 0; i < 4; i++) if (cells.Contains(p + Directions[i])) mask |= 1 << i;
            int variant = Variant(p);
            var t = templates[mask, variant];
            var ck = new Vector2Int(Mathf.FloorToInt(p.x / (float)chunkWidth), Mathf.FloorToInt(p.y / (float)chunkWidth));
            if (!chunks.TryGetValue(ck, out var group)) { group = new List<Cell>(); chunks.Add(ck, group); }
            group.Add(new Cell { p = p, tile = t });
            // Average normals across chunks, too; otherwise chunk boundaries may show a line.
            for (int j = 0; j < t.v.Length; j++) if (t.seam[j])
            {
                var k = GlobalKey(t.key[j], p);
                seamNormals.TryGetValue(k, out var old); seamNormals[k] = old + t.n[j];
            }
        }
        var root = new GameObject(VisualRoot); root.transform.SetParent(transform, false); root.transform.localPosition = origin;
        foreach (var pair in chunks)
        {
            var lookup = new Dictionary<Vector3Int, int>();
            var positions = new List<Vector3>(); var normals = new List<Vector3>();
            var uv = new List<Vector2>(); var triangles = new List<int>();
            var chunkOrigin = pair.Key * chunkWidth;
            foreach (var c in pair.Value)
            {
                Tile t = c.tile; var remap = new int[t.v.Length];
                for (int j = 0; j < t.v.Length; j++)
                {
                    var key = GlobalKey(t.key[j], c.p);
                    if (!lookup.TryGetValue(key, out int index))
                    {
                        index = positions.Count; lookup.Add(key, index);
                        float x = key.x / (float)Q, z = key.z / (float)Q;
                        float h, gx, gz;
                        CloudHeight(x, z, out h, out gx, out gz);
                        positions.Add(new Vector3((x - chunkOrigin.x) * size, (key.y / (float)Q + h) * size, (z - chunkOrigin.y) * size));
                        var normal = t.n[j];
                        if (t.seam[j] && seamNormals.TryGetValue(key, out var averaged) && averaged.sqrMagnitude > 1e-10f) normal = averaged.normalized;
                        normal = new Vector3(normal.x - gx * normal.y, normal.y, normal.z - gz * normal.y).normalized;
                        normals.Add(normal); uv.Add(new Vector2(x + .5f, z + .5f));
                    }
                    remap[j] = index;
                }
                for (int j = 0; j < t.f.Length; j += 3)
                {
                    int a = remap[t.f[j]], b = remap[t.f[j+1]], d = remap[t.f[j+2]];
                    if (a != b && b != d && a != d) { triangles.Add(a); triangles.Add(b); triangles.Add(d); }
                }
            }
            var mesh = new Mesh { name = "CloudV61_Chunk_" + pair.Key.x + "_" + pair.Key.y,
                indexFormat = positions.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(positions); mesh.SetNormals(normals); mesh.SetUVs(0, uv); mesh.SetTriangles(triangles, 0); mesh.RecalculateBounds();
            var go = new GameObject(mesh.name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(root.transform, false); go.transform.localPosition = new Vector3(chunkOrigin.x * size, 0f, chunkOrigin.y * size);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.GetComponent<MeshRenderer>(); renderer.sharedMaterial = cloudMaterial;
            var block = new MaterialPropertyBlock(); block.SetFloat("_TileSize", size);
            // Always use the shader's original world-coordinate pastel colors.
            // Explicit overrides also work with materials saved in the previous palette mode.
            block.SetFloat("_UseCellColors", 0f);
            block.SetFloat("_UseSolidColor", 0f);
            renderer.SetPropertyBlock(block);
        }
        Debug.Log("Cloud V61: " + cells.Count + " tiles, " + chunks.Count + " render chunks.", this);
        return true;
    }

    #endregion

    #region 凹凸・座標変換・バリエーション

    // Same global function as the Blender merged preview. Never changes X/Z or collision.
    private static void CloudHeight(float x, float z, out float h, out float gx, out float gz)
    {
        float a=3.8f*x+2.7f*z+.3f, b=-2.1f*x+4.9f*z+1.7f, d=7f*x-3.6f*z+2f;
        h=.023f*Mathf.Sin(a)+.018f*Mathf.Sin(b)+.009f*Mathf.Sin(d);
        gx=.023f*3.8f*Mathf.Cos(a)-.018f*2.1f*Mathf.Cos(b)+.009f*7f*Mathf.Cos(d);
        gz=.023f*2.7f*Mathf.Cos(a)+.018f*4.9f*Mathf.Cos(b)-.009f*3.6f*Mathf.Cos(d);
    }
    private static Vector3Int GlobalKey(Vector3Int key, Vector2Int p)
    { return new Vector3Int(p.x * Q + key.x, key.y, p.y * Q + key.z); }
    private int Variant(Vector2Int p)
    {
        unchecked { uint h = (uint)(p.x * 73856093 ^ p.y * 19349663 ^ patternSeed * 83492791); h ^= h >> 16; h *= 0x7feb352dU; h ^= h >> 15; return (int)(h & 1U); }
    }
    #endregion

    #region メッシュテンプレートの読み込み

    private Tile[,] ReadData()
    {
        var result = new Tile[16, 2];
        using (var reader = new BinaryReader(new MemoryStream(meshData.bytes, false)))
        {
            if (new string(reader.ReadChars(4)) != "CV61" || reader.ReadInt32() != 32) throw new InvalidDataException("Wrong mesh data version.");
            for (int m = 0; m < 32; m++)
            {
                int mask = reader.ReadInt32(), variant = reader.ReadInt32(), nv = reader.ReadInt32(), nf = reader.ReadInt32();
                if (mask < 0 || mask >= 16 || variant < 0 || variant >= 2 || nv <= 0 || nv > 100000 || nf <= 0 || nf > 200000) throw new InvalidDataException("Invalid tile header.");
                var t = new Tile { v = new Vector3[nv], n = new Vector3[nv], f = new int[nf * 3], key = new Vector3Int[nv], seam = new bool[nv] };
                for (int j = 0; j < nv; j++)
                {
                    float x = reader.ReadSingle(), y = reader.ReadSingle(), z = reader.ReadSingle();
                    // Blender XY/Z-up -> Unity XZ/Y-up. Reflection requires reversed winding.
                    t.v[j] = new Vector3(x, z, y);
                    t.key[j] = new Vector3Int(Mathf.RoundToInt(x*Q), Mathf.RoundToInt(z*Q), Mathf.RoundToInt(y*Q));
                    t.seam[j] = ((mask&1)!=0 && t.key[j].x==Q/2) || ((mask&2)!=0 && t.key[j].z==Q/2) ||
                                ((mask&4)!=0 && t.key[j].x==-Q/2) || ((mask&8)!=0 && t.key[j].z==-Q/2);
                }
                for (int j = 0; j < t.f.Length; j += 3)
                {
                    int a = reader.ReadInt32(), b = reader.ReadInt32(), c = reader.ReadInt32();
                    if (a < 0 || b < 0 || c < 0 || a >= nv || b >= nv || c >= nv) throw new InvalidDataException("Invalid triangle.");
                    t.f[j]=a; t.f[j+1]=c; t.f[j+2]=b;
                }
                for (int j=0; j<nv; j++) { float x=reader.ReadSingle(), y=reader.ReadSingle(), z=reader.ReadSingle(); t.n[j]=new Vector3(x,z,y).normalized; }
                result[mask,variant]=t;
            }
            if (reader.BaseStream.Position != reader.BaseStream.Length) throw new InvalidDataException("Unexpected trailing data.");
        }
        return result;
    }

    #endregion

    #region 生成オブジェクトの解放

    [ContextMenu("Clear preview clouds")]
    public void ClearVisuals()
    {
        // Only delete direct children with our own generated root name.
        for (int i=transform.childCount-1;i>=0;i--)
        {
            var child=transform.GetChild(i); if (child.name != VisualRoot) continue;
            child.gameObject.SetActive(false);
            foreach(var f in child.GetComponentsInChildren<MeshFilter>(true))
                if(f.sharedMesh && f.sharedMesh.name.StartsWith("CloudV61_Chunk_",StringComparison.Ordinal)) DestroySafe(f.sharedMesh);
            DestroySafe(child.gameObject);
        }
    }
    private static void DestroySafe(UnityEngine.Object o) { if (Application.isPlaying) Destroy(o); else DestroyImmediate(o); }
    #endregion

}
