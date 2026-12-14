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
    [Header("CSV境界で切り取った雲の角丸（見た目のみ）")]
    [SerializeField, Range(0f, .4f)] private float cutEdgeRadius = .22f;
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

    #region 読み込み最適化：形状計算を変えず探索範囲と重複計算を減らす

    // 生存期間はこの生成1回だけ。シーン変更や床変更の結果を持ち越さない。
    private sealed class CloudShellLookup
    {
        private readonly Dictionary<Vector2Int, Tile> tiles;
        private readonly Dictionary<Vector2Int, CloudVertex[]> vertices;
        private readonly Dictionary<Vector2Int, CloudShellIndex> indices = new Dictionary<Vector2Int, CloudShellIndex>();
        internal CloudShellLookup(Dictionary<Vector2Int, Tile> t, Dictionary<Vector2Int, CloudVertex[]> v)
        { tiles = t; vertices = v; }
        internal CloudShellIndex Get(Vector2Int cell)
        {
            CloudShellIndex index;
            if (!indices.TryGetValue(cell, out index))
            { index = new CloudShellIndex(vertices[cell], tiles[cell].f); indices.Add(cell, index); }
            return index;
        }
    }

    private struct CloudHeightSample
    {
        internal float Low, High;
        internal bool Valid;
    }

    // XZを16×16に区切り、三角形のAABBが触れる区画へ元の三角形番号を登録する。
    // 候補は常に元メッシュの番号順。最終的な交差計算そのものは従来と同じ。
    private sealed class CloudShellIndex
    {
        private const int Width = 16;
        private const float Padding = .00001f;
        private readonly CloudVertex[] vertices;
        private readonly int[] faces;
        private readonly List<int>[] bins = new List<int>[Width * Width];
        private static readonly List<int> Empty = new List<int>(0);
        private readonly Dictionary<Vector2, CloudHeightSample> heightCache = new Dictionary<Vector2, CloudHeightSample>();
        private readonly float minX, minZ, scaleX, scaleZ;

        internal CloudShellIndex(CloudVertex[] source, int[] triangles)
        {
            vertices = source; faces = triangles;
            float loX = float.PositiveInfinity, loZ = float.PositiveInfinity;
            float hiX = float.NegativeInfinity, hiZ = float.NegativeInfinity;
            foreach (var vertex in source)
            {
                loX = Mathf.Min(loX, vertex.Position.x); hiX = Mathf.Max(hiX, vertex.Position.x);
                loZ = Mathf.Min(loZ, vertex.Position.z); hiZ = Mathf.Max(hiZ, vertex.Position.z);
            }
            minX = loX; minZ = loZ;
            scaleX = Width / Mathf.Max(.0001f, hiX - loX);
            scaleZ = Width / Mathf.Max(.0001f, hiZ - loZ);
            for (int i = 0; i < triangles.Length; i += 3)
            {
                Vector3 a = source[triangles[i]].Position, b = source[triangles[i + 1]].Position, c = source[triangles[i + 2]].Position;
                int x0 = BinX(Mathf.Min(a.x, Mathf.Min(b.x, c.x)) - Padding);
                int x1 = BinX(Mathf.Max(a.x, Mathf.Max(b.x, c.x)) + Padding);
                int z0 = BinZ(Mathf.Min(a.z, Mathf.Min(b.z, c.z)) - Padding);
                int z1 = BinZ(Mathf.Max(a.z, Mathf.Max(b.z, c.z)) + Padding);
                for (int z = z0; z <= z1; z++) for (int x = x0; x <= x1; x++)
                {
                    int cell = z * Width + x;
                    if (bins[cell] == null) bins[cell] = new List<int>();
                    bins[cell].Add(i);
                }
            }
        }
        private int BinX(float value) { return Mathf.Clamp(Mathf.FloorToInt((value - minX) * scaleX), 0, Width - 1); }
        private int BinZ(float value) { return Mathf.Clamp(Mathf.FloorToInt((value - minZ) * scaleZ), 0, Width - 1); }

        internal bool Heights(Vector3 point, out float low, out float high)
        {
            // DictionaryのVector2.Equalsは座標の完全一致。座標を丸めて形状を変えない。
            var key = new Vector2(point.x, point.z); CloudHeightSample sample;
            if (!heightCache.TryGetValue(key, out sample))
            {
                List<int> candidates = bins[BinZ(point.z) * Width + BinX(point.x)] ?? Empty;
                sample.Valid = CloudShellHeights(vertices, faces, point, out sample.Low, out sample.High, candidates);
                heightCache.Add(key, sample);
            }
            low = sample.Low; high = sample.High; return sample.Valid;
        }

        internal List<int> SegmentCandidates(Vector3 a, Vector3 b)
        {
            int x0 = BinX(Mathf.Min(a.x, b.x) - Padding), x1 = BinX(Mathf.Max(a.x, b.x) + Padding);
            int z0 = BinZ(Mathf.Min(a.z, b.z) - Padding), z1 = BinZ(Mathf.Max(a.z, b.z) + Padding);
            var unique = new HashSet<int>();
            for (int z = z0; z <= z1; z++) for (int x = x0; x <= x1; x++)
            {
                var list = bins[z * Width + x]; if (list == null) continue;
                foreach (int triangle in list) unique.Add(triangle);
            }
            var result = new List<int>(unique); result.Sort(); return result;
        }
    }

    private struct CloudCutSample { internal float Distance; internal Vector3 Outward; }
    private sealed class CloudCutLookup
    {
        private readonly HashSet<Vector2Int> fine, coarse;
        private readonly int size;
        private readonly float radius;
        private readonly Dictionary<Vector2, CloudCutSample> cache = new Dictionary<Vector2, CloudCutSample>();
        internal CloudCutLookup(HashSet<Vector2Int> f, HashSet<Vector2Int> c, int s, float r)
        { fine = f; coarse = c; size = s; radius = r; }
        internal float Distance(Vector3 point, out Vector3 outward)
        {
            var key = new Vector2(point.x, point.z); CloudCutSample sample;
            if (!cache.TryGetValue(key, out sample))
            {
                sample.Distance = CutEdgeDistance(point, fine, coarse, size, radius, out sample.Outward);
                cache.Add(key, sample);
            }
            outward = sample.Outward; return sample.Distance;
        }
    }

    #endregion

    #region 雲の見た目だけを拡大：CSVの床範囲は維持

    private struct CloudVertex
    {
        internal Vector3 Position, Normal;
        internal CloudVertex(Vector3 p, Vector3 n) { Position = p; Normal = n; }
        internal static CloudVertex Lerp(CloudVertex a, CloudVertex b, float t)
        { return new CloudVertex(Vector3.Lerp(a.Position, b.Position, t), Vector3.Lerp(a.Normal, b.Normal, t).normalized); }
    }
    private sealed class CloudChunk
    {
        internal readonly List<Vector3> Positions = new List<Vector3>();
        internal readonly List<Vector3> Normals = new List<Vector3>();
        internal readonly List<int> Triangles = new List<int>();
        private readonly Dictionary<Vector3Int, int> keys = new Dictionary<Vector3Int, int>();
        private int Add(CloudVertex v)
        {
            var key = new Vector3Int(Mathf.RoundToInt(v.Position.x * Q), Mathf.RoundToInt(v.Position.y * Q), Mathf.RoundToInt(v.Position.z * Q));
            int index;
            if (keys.TryGetValue(key, out index)) return index;
            index = Positions.Count; keys.Add(key, index); Positions.Add(v.Position); Normals.Add(v.Normal.normalized); return index;
        }
        internal void Triangle(CloudVertex a, CloudVertex b, CloudVertex c)
        {
            if (Vector3.Cross(b.Position - a.Position, c.Position - a.Position).sqrMagnitude < 1e-12f) return;
            int ia = Add(a), ib = Add(b), ic = Add(c);
            if (ia == ib || ib == ic || ia == ic) return;
            Triangles.Add(ia); Triangles.Add(ib); Triangles.Add(ic);
        }
    }

    // Scale changes the cloud's shape frequency, NOT CSV/world coordinates.
    // A scale-5 cloud spans original cells 0..4; holes are clipped from this visual mesh.
    public bool TryRebuildStageFootprint(IEnumerable<Vector2Int> floorCells, Vector3 origin, int shapeScale)
    {
        var loadTimer = System.Diagnostics.Stopwatch.StartNew();
        int size = Mathf.Max(1, shapeScale);
        if (size == 1) return TryRebuild(floorCells, origin, 1f);
        if (floorCells == null || !meshData || !cloudMaterial)
        { Debug.LogWarning("Cloud V61: Mesh Data/Cloud Materialが未設定です。", this); return false; }
        Tile[,] templates;
        try { templates = ReadData(); }
        catch (Exception e) { Debug.LogError("Cloud V61 mesh data: " + e.Message, this); return false; }
        var fine = new HashSet<Vector2Int>(floorCells);
        if (fine.Count == 0) return false;
        var coarse = new HashSet<Vector2Int>();
        foreach (var cell in fine)
            coarse.Add(new Vector2Int(Mathf.FloorToInt(cell.x / (float)size), Mathf.FloorToInt(cell.y / (float)size)));
        var tiles = new Dictionary<Vector2Int, Tile>();
        var seamNormals = new Dictionary<Vector3Int, Vector3>();
        foreach (var cell in coarse)
        {
            int mask = 0;
            for (int i = 0; i < 4; i++) if (coarse.Contains(cell + Directions[i])) mask |= 1 << i;
            Tile tile = templates[mask, Variant(cell)]; tiles.Add(cell, tile);
            for (int i = 0; i < tile.key.Length; i++) if (tile.seam[i])
            {
                var key = GlobalKey(tile.key[i], cell); Vector3 sum;
                seamNormals.TryGetValue(key, out sum); seamNormals[key] = sum + tile.n[i];
            }
        }
        var chunks = new Dictionary<Vector2Int, CloudChunk>();
        var sourceVertices = new Dictionary<Vector2Int, CloudVertex[]>();
        var polygon = new List<CloudVertex>(8); var scratch = new List<CloudVertex>(8);
        float offset = (size - 1) * .5f;
        int chunkWidth = Mathf.Clamp(chunkSize, 1, 12);
        foreach (var pair in tiles)
        {
            Vector2Int cell = pair.Key; Tile tile = pair.Value;
            var chunkKey = new Vector2Int(Mathf.FloorToInt(cell.x / (float)chunkWidth), Mathf.FloorToInt(cell.y / (float)chunkWidth));
            CloudChunk chunk;
            if (!chunks.TryGetValue(chunkKey, out chunk)) { chunk = new CloudChunk(); chunks.Add(chunkKey, chunk); }
            int startX = cell.x * size, startZ = cell.y * size;
            bool full = true;
            for (int z = 0; z < size && full; z++) for (int x = 0; x < size; x++)
                if (!fine.Contains(new Vector2Int(startX + x, startZ + z))) { full = false; break; }
            var vertices = new CloudVertex[tile.key.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                var key = GlobalKey(tile.key[i], cell);
                float x = key.x / (float)Q, z = key.z / (float)Q;
                float h, gx, gz; CloudHeight(x, z, out h, out gx, out gz);
                Vector3 normal = tile.n[i], average;
                if (tile.seam[i] && seamNormals.TryGetValue(key, out average) && average.sqrMagnitude > 1e-10f) normal = average.normalized;
                normal = new Vector3(normal.x - gx * normal.y, normal.y, normal.z - gz * normal.y).normalized;
                vertices[i] = new CloudVertex(new Vector3(x * size + offset, (key.y / (float)Q + h) * size, z * size + offset), normal);
            }
            sourceVertices.Add(cell, vertices);
            for (int i = 0; i < tile.f.Length; i += 3)
            {
                CloudVertex a = vertices[tile.f[i]], b = vertices[tile.f[i + 1]], c = vertices[tile.f[i + 2]];
                if (full) { chunk.Triangle(a, b, c); continue; }
                int minX = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.Position.x, Mathf.Min(b.Position.x, c.Position.x)) + .500001f), startX, startX + size - 1);
                int maxX = Mathf.Clamp(Mathf.FloorToInt(Mathf.Max(a.Position.x, Mathf.Max(b.Position.x, c.Position.x)) + .499999f), minX, startX + size - 1);
                int minZ = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.Position.z, Mathf.Min(b.Position.z, c.Position.z)) + .500001f), startZ, startZ + size - 1);
                int maxZ = Mathf.Clamp(Mathf.FloorToInt(Mathf.Max(a.Position.z, Mathf.Max(b.Position.z, c.Position.z)) + .499999f), minZ, startZ + size - 1);
                for (int z = minZ; z <= maxZ; z++) for (int x = minX; x <= maxX; x++)
                {
                    if (!fine.Contains(new Vector2Int(x, z))) continue;
                    polygon.Clear(); polygon.Add(a); polygon.Add(b); polygon.Add(c);
                    ClipCloudPolygon(polygon, scratch, 0, x - .5f, true);
                    ClipCloudPolygon(polygon, scratch, 0, x + .5f, false);
                    ClipCloudPolygon(polygon, scratch, 2, z - .5f, true);
                    ClipCloudPolygon(polygon, scratch, 2, z + .5f, false);
                    for (int j = 1; j + 1 < polygon.Count; j++) chunk.Triangle(polygon[0], polygon[j], polygon[j + 1]);
                }
            }
        }
        long geometryMs = loadTimer.ElapsedMilliseconds;
        var shellLookup = new CloudShellLookup(tiles, sourceVertices);
        AddClippedCloudSides(fine, coarse, tiles, sourceVertices, chunks, size, chunkWidth, shellLookup);
        long sidesMs = loadTimer.ElapsedMilliseconds;
        RoundCutEdges(fine, coarse, tiles, sourceVertices, chunks, size, Mathf.Clamp(cutEdgeRadius, 0f, .4f), shellLookup);
        long roundingMs = loadTimer.ElapsedMilliseconds;
        SmoothCutMeshNormals(chunks);
        long normalsMs = loadTimer.ElapsedMilliseconds;
        int count = 0; foreach (var pair in chunks) count += pair.Value.Triangles.Count;
        if (count == 0) { Debug.LogWarning("Cloud V61: 床範囲内に雲メッシュを作れませんでした。", this); return false; }
        ClearVisuals();
        var root = new GameObject(VisualRoot); root.transform.SetParent(transform, false); root.transform.localPosition = origin;
        foreach (var pair in chunks)
        {
            var chunk = pair.Value; if (chunk.Triangles.Count == 0) continue;
            Vector3 chunkOrigin = new Vector3(pair.Key.x * chunkWidth * size, 0f, pair.Key.y * chunkWidth * size);
            for (int i = 0; i < chunk.Positions.Count; i++) chunk.Positions[i] -= chunkOrigin;
            var mesh = new Mesh { name = "CloudV61_Chunk_" + pair.Key.x + "_" + pair.Key.y,
                indexFormat = chunk.Positions.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(chunk.Positions); mesh.SetNormals(chunk.Normals); mesh.SetTriangles(chunk.Triangles, 0); mesh.RecalculateBounds();
            var go = new GameObject(mesh.name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(root.transform, false); go.transform.localPosition = chunkOrigin;
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.GetComponent<MeshRenderer>(); renderer.sharedMaterial = cloudMaterial;
            var block = new MaterialPropertyBlock(); block.SetFloat("_TileSize", size);
            block.SetFloat("_UseCellColors", 0f); block.SetFloat("_UseSolidColor", 0f); renderer.SetPropertyBlock(block);
        }
        Debug.Log($"Cloud V61: CSV床={fine.Count} 雲形状={coarse.Count} ShapeScale={size}（CSV座標・穴の範囲は維持）", this);
        Debug.Log($"[CloudFloorLoad] 合計={loadTimer.ElapsedMilliseconds}ms / 基本形状={geometryMs}ms / 側面={sidesMs - geometryMs}ms / 角丸={roundingMs - sidesMs}ms / 法線={normalsMs - roundingMs}ms / Mesh反映={loadTimer.ElapsedMilliseconds - normalsMs}ms / 三角形={count / 3}", this);
        return true;
    }

    // Cut boundaries need side faces too. Sample the original scaled shell vertically,
    // then bridge its upper/lower surfaces along exposed CSV edges only.
    private static void AddClippedCloudSides(HashSet<Vector2Int> fine, HashSet<Vector2Int> coarse,
        Dictionary<Vector2Int, Tile> tiles, Dictionary<Vector2Int, CloudVertex[]> source,
        Dictionary<Vector2Int, CloudChunk> chunks, int size, int chunkWidth, CloudShellLookup shellLookup)
    {
        var samples = new List<float>();
        foreach (var cell in fine)
        {
            var big = new Vector2Int(Mathf.FloorToInt(cell.x / (float)size), Mathf.FloorToInt(cell.y / (float)size));
            var ck = new Vector2Int(Mathf.FloorToInt(big.x / (float)chunkWidth), Mathf.FloorToInt(big.y / (float)chunkWidth));
            CloudChunk chunk = chunks[ck];
            for (int direction = 0; direction < 4; direction++)
            {
                Vector2Int step = Directions[direction];
                if (fine.Contains(cell + step)) continue;
                bool outer = direction == 0 ? cell.x == (big.x + 1) * size - 1 :
                    direction == 1 ? cell.y == (big.y + 1) * size - 1 :
                    direction == 2 ? cell.x == big.x * size : cell.y == big.y * size;
                // Original closed outer faces already cover these edges.
                if (outer && !coarse.Contains(big + step)) continue;
                Vector3 normal = new Vector3(step.x, 0f, step.y);
                Vector3 tangent = new Vector3(-normal.z, 0f, normal.x);
                Vector3 middle = new Vector3(cell.x, 0f, cell.y) + normal * .5f;
                Vector3 a = middle - tangent * .5f, b = middle + tangent * .5f;
                var index = shellLookup.Get(big);
                CollectCutSamples(source[big], tiles[big].f, a, b, samples, index);
                float lowA, highA;
                bool validA = index.Heights(a, out lowA, out highA);
                for (int i = 1; i < samples.Count; i++)
                {
                    Vector3 end = Vector3.Lerp(a, b, samples[i]); float lowB, highB;
                    bool validB = index.Heights(end, out lowB, out highB);
                    if (validA && validB)
                    {
                        Vector3 start = Vector3.Lerp(a, b, samples[i - 1]);
                        CloudVertex topA = new CloudVertex(new Vector3(start.x, highA, start.z), normal);
                        CloudVertex topB = new CloudVertex(new Vector3(end.x, highB, end.z), normal);
                        CloudVertex bottomA = new CloudVertex(new Vector3(start.x, lowA, start.z), normal);
                        CloudVertex bottomB = new CloudVertex(new Vector3(end.x, lowB, end.z), normal);
                        chunk.Triangle(topA, topB, bottomB); chunk.Triangle(topA, bottomB, bottomA);
                    }
                    validA = validB; lowA = lowB; highA = highB;
                }
            }
        }
    }

    // Every intersection of the original triangle edges with this cut plane is
    // a breakpoint. Uniform sampling misses these and leaves triangular gaps.
    private static void CollectCutSamples(CloudVertex[] vertices, int[] faces, Vector3 a, Vector3 b, List<float> samples, CloudShellIndex index)
    {
        samples.Clear(); samples.Add(0f); samples.Add(1f);
        bool fixedX = Mathf.Abs(a.x - b.x) < .00001f;
        float plane = fixedX ? a.x : a.z;
        Vector3 tangent = b - a;
        foreach (int i in index.SegmentCandidates(a, b))
        {
            for (int j = 0; j < 3; j++)
            {
                Vector3 p = vertices[faces[i + j]].Position, q = vertices[faces[i + (j + 1) % 3]].Position;
                float dp = (fixedX ? p.x : p.z) - plane, dq = (fixedX ? q.x : q.z) - plane;
                if ((dp > .000001f && dq > .000001f) || (dp < -.000001f && dq < -.000001f)) continue;
                if (Mathf.Abs(dp) < .000001f) AddCutSample(p, a, tangent, samples);
                if (Mathf.Abs(dq) < .000001f) AddCutSample(q, a, tangent, samples);
                if ((dp < 0f && dq > 0f) || (dp > 0f && dq < 0f))
                    AddCutSample(Vector3.Lerp(p, q, dp / (dp - dq)), a, tangent, samples);
            }
        }
        samples.Sort();
        int count = 1;
        for (int i = 1; i < samples.Count; i++)
            if (samples[i] - samples[count - 1] > .000001f) samples[count++] = samples[i];
        if (count < samples.Count) samples.RemoveRange(count, samples.Count - count);
    }

    private static void AddCutSample(Vector3 p, Vector3 origin, Vector3 tangent, List<float> samples)
    {
        float t = Vector3.Dot(p - origin, tangent);
        if (t >= -.000001f && t <= 1.000001f) samples.Add(Mathf.Clamp01(t));
    }

    #region 切り口の角丸：床配置と当たり判定を維持し、見た目の下端だけ内側へ絞る

    // Round both lips of an artificial cut. Natural template borders retain their
    // authored silhouette. Sampling uses the unmodified shell, so chunk order does
    // not affect the result. No collider or CSV/world coordinate is changed.
    private static void RoundCutEdges(HashSet<Vector2Int> fine, HashSet<Vector2Int> coarse,
        Dictionary<Vector2Int, Tile> tiles, Dictionary<Vector2Int, CloudVertex[]> source,
        Dictionary<Vector2Int, CloudChunk> chunks, int size, float radius, CloudShellLookup shellLookup)
    {
        if (radius <= .00001f) return;
        // Add samples near a cut before bending it. Otherwise a large triangle
        // would turn the circular profile into one flat chamfer.
        var cutLookup = new CloudCutLookup(fine, coarse, size, radius);
        RefineCutChunks(chunks, cutLookup, radius);
        var heights = new Dictionary<Vector3Int, Vector2>();
        foreach (var pair in chunks)
        {
            CloudChunk chunk = pair.Value;
            for (int i = 0; i < chunk.Positions.Count; i++)
            {
                Vector3 p = chunk.Positions[i], outward;
                float distance = cutLookup.Distance(p, out outward);
                if (distance >= radius) continue;
                // A boundary belongs to the occupied cell on its inward side.
                Vector3 inside = p - outward * .0001f;
                var big = new Vector2Int(Mathf.FloorToInt((inside.x + .5f) / size),
                    Mathf.FloorToInt((inside.z + .5f) / size));
                CloudVertex[] shell;
                if (!source.TryGetValue(big, out shell)) continue;
                var key = new Vector3Int(Mathf.RoundToInt(p.x * Q), 0, Mathf.RoundToInt(p.z * Q));
                Vector2 bounds;
                if (!heights.TryGetValue(key, out bounds))
                {
                    float low, high;
                    if (!shellLookup.Get(big).Heights(p, out low, out high)) continue;
                    bounds = new Vector2(low, high); heights.Add(key, bounds);
                }
                float thickness = bounds.y - bounds.x;
                float r = Mathf.Min(radius, thickness * .24f);
                if (distance >= r || r < .00001f) continue;
                // Quarter-circle bevel, fully contained in the original XZ footprint.
                float x = r - distance;
                float arc = Mathf.Sqrt(Mathf.Max(0f, r * r - x * x));
                float bevel = r - arc;
                float mid = (bounds.x + bounds.y) * .5f;
                float scale = 1f - 2f * bevel / thickness;
                float height = p.y - mid;
                p.y = mid + height * scale;
                // The lower rim tapers INTO the occupied floor. Unlike an outward
                // bulge, this cannot cover a hole or suggest extra walking space.
                float depth = Mathf.Clamp01((bounds.y - chunk.Positions[i].y) / thickness);
                float inset = .8f * (r - distance) * depth * depth;
                p.x -= outward.x * inset;
                p.z -= outward.z * inset;
                chunk.Positions[i] = p;
                // Normals are rebuilt from the final geometry across all chunks.
            }
        }
    }

    private static Vector3Int CloudPositionKey(Vector3 p)
    { return new Vector3Int(Mathf.RoundToInt(p.x * Q), Mathf.RoundToInt(p.y * Q), Mathf.RoundToInt(p.z * Q)); }

    private static void SmoothCutMeshNormals(Dictionary<Vector2Int, CloudChunk> chunks)
    {
        // All chunks contribute before normals are assigned, so chunk boundaries
        // do not introduce a lighting seam after the curved side is generated.
        var normals = new Dictionary<Vector3Int, Vector3>();
        foreach (var pair in chunks)
        {
            CloudChunk chunk = pair.Value;
            for (int i = 0; i < chunk.Triangles.Count; i += 3)
            {
                Vector3 a = chunk.Positions[chunk.Triangles[i]], b = chunk.Positions[chunk.Triangles[i + 1]],
                    c = chunk.Positions[chunk.Triangles[i + 2]];
                Vector3 face = Vector3.Cross(b - a, c - a);
                if (face.sqrMagnitude < 1e-16f) continue;
                face.Normalize();
                AddCornerNormal(normals, a, b, c, face);
                AddCornerNormal(normals, b, c, a, face);
                AddCornerNormal(normals, c, a, b, face);
            }
        }
        foreach (var pair in chunks)
        {
            CloudChunk chunk = pair.Value;
            for (int i = 0; i < chunk.Positions.Count; i++)
            {
                Vector3 sum;
                if (normals.TryGetValue(CloudPositionKey(chunk.Positions[i]), out sum) && sum.sqrMagnitude > 1e-12f)
                    chunk.Normals[i] = sum.normalized;
            }
        }
    }

    private static void AddCornerNormal(Dictionary<Vector3Int, Vector3> normals, Vector3 p, Vector3 a, Vector3 b, Vector3 face)
    {
        Vector3Int key = CloudPositionKey(p); Vector3 sum;
        normals.TryGetValue(key, out sum);
        normals[key] = sum + face * (Vector3.Angle(a - p, b - p) * Mathf.Deg2Rad);
    }

    private struct CloudEdge : IEquatable<CloudEdge>
    {
        private Vector3Int a, b;
        internal CloudEdge(Vector3 p, Vector3 q)
        {
            a = new Vector3Int(Mathf.RoundToInt(p.x * Q), Mathf.RoundToInt(p.y * Q), Mathf.RoundToInt(p.z * Q));
            b = new Vector3Int(Mathf.RoundToInt(q.x * Q), Mathf.RoundToInt(q.y * Q), Mathf.RoundToInt(q.z * Q));
            if (a.x > b.x || (a.x == b.x && (a.y > b.y || (a.y == b.y && a.z > b.z))))
            { Vector3Int t = a; a = b; b = t; }
        }
        public bool Equals(CloudEdge other) { return a == other.a && b == other.b; }
        public override bool Equals(object value) { return value is CloudEdge && Equals((CloudEdge)value); }
        public override int GetHashCode() { unchecked { return a.GetHashCode() * 397 ^ b.GetHashCode(); } }
    }

    private static void RefineCutChunks(Dictionary<Vector2Int, CloudChunk> chunks,
        CloudCutLookup cutLookup, float radius)
    {
        // Share each edge decision across ALL chunks before modifying any chunk.
        // Both triangles touching an edge therefore receive the same midpoint.
        for (int pass = 0; pass < 3; pass++)
        {
            var split = new HashSet<CloudEdge>();
            foreach (var pair in chunks)
            {
                CloudChunk mesh = pair.Value;
                for (int i = 0; i < mesh.Triangles.Count; i += 3)
                {
                    Vector3 a = mesh.Positions[mesh.Triangles[i]], b = mesh.Positions[mesh.Triangles[i + 1]],
                        c = mesh.Positions[mesh.Triangles[i + 2]], ignored;
                    bool near = cutLookup.Distance(a, out ignored) < radius ||
                        cutLookup.Distance(b, out ignored) < radius ||
                        cutLookup.Distance(c, out ignored) < radius;
                    if (!near) continue;
                    float minLength = radius * radius * .25f;
                    if (XZLengthSquared(a - b) > minLength) split.Add(new CloudEdge(a, b));
                    if (XZLengthSquared(b - c) > minLength) split.Add(new CloudEdge(b, c));
                    if (XZLengthSquared(c - a) > minLength) split.Add(new CloudEdge(c, a));
                }
            }
            if (split.Count == 0) break;
            var ring = new List<CloudVertex>(6);
            foreach (var key in new List<Vector2Int>(chunks.Keys))
            {
                CloudChunk old = chunks[key], result = new CloudChunk();
                for (int i = 0; i < old.Triangles.Count; i += 3)
                {
                    int ia = old.Triangles[i], ib = old.Triangles[i + 1], ic = old.Triangles[i + 2];
                    var a = new CloudVertex(old.Positions[ia], old.Normals[ia]);
                    var b = new CloudVertex(old.Positions[ib], old.Normals[ib]);
                    var c = new CloudVertex(old.Positions[ic], old.Normals[ic]);
                    ring.Clear();
                    AddRefinedEdge(ring, a, b, split); AddRefinedEdge(ring, b, c, split); AddRefinedEdge(ring, c, a, split);
                    if (ring.Count == 3) { result.Triangle(a, b, c); continue; }
                    var center = new CloudVertex((a.Position + b.Position + c.Position) / 3f,
                        (a.Normal + b.Normal + c.Normal).normalized);
                    for (int j = 0; j < ring.Count; j++) result.Triangle(center, ring[j], ring[(j + 1) % ring.Count]);
                }
                chunks[key] = result;
            }
        }
    }

    private static void AddRefinedEdge(List<CloudVertex> ring, CloudVertex a, CloudVertex b, HashSet<CloudEdge> split)
    {
        ring.Add(a);
        if (split.Contains(new CloudEdge(a.Position, b.Position))) ring.Add(CloudVertex.Lerp(a, b, .5f));
    }

    private static float XZLengthSquared(Vector3 p) { return p.x * p.x + p.z * p.z; }

    private static float CutEdgeDistance(Vector3 p, HashSet<Vector2Int> fine,
        HashSet<Vector2Int> coarse, int size, float limit, out Vector3 outward)
    {
        float best = limit * limit; outward = Vector3.zero;
        int cx = Mathf.FloorToInt(p.x + .5f), cz = Mathf.FloorToInt(p.z + .5f);
        // Radius is below half a cell: only this fixed neighbourhood can contribute.
        for (int z = cz - 1; z <= cz + 1; z++) for (int x = cx - 1; x <= cx + 1; x++)
        {
            var cell = new Vector2Int(x, z); if (!fine.Contains(cell)) continue;
            var big = new Vector2Int(Mathf.FloorToInt(x / (float)size), Mathf.FloorToInt(z / (float)size));
            for (int d = 0; d < 4; d++)
            {
                Vector2Int step = Directions[d]; if (fine.Contains(cell + step)) continue;
                bool outer = d == 0 ? x == (big.x + 1) * size - 1 :
                    d == 1 ? z == (big.y + 1) * size - 1 :
                    d == 2 ? x == big.x * size : z == big.y * size;
                if (outer && !coarse.Contains(big + step)) continue;
                Vector3 normal = new Vector3(step.x, 0f, step.y);
                Vector3 center = new Vector3(x, 0f, z) + normal * .5f;
                Vector3 closest = center;
                if (step.x == 0) closest.x = Mathf.Clamp(p.x, x - .5f, x + .5f);
                else closest.z = Mathf.Clamp(p.z, z - .5f, z + .5f);
                Vector3 delta = new Vector3(p.x - closest.x, 0f, p.z - closest.z);
                float sq = delta.sqrMagnitude;
                if (sq >= best) continue;
                best = sq; outward = sq > 1e-10f ? -delta.normalized : normal;
            }
        }
        return Mathf.Sqrt(best);
    }

    #endregion

    private static bool CloudShellHeights(CloudVertex[] vertices, int[] faces, Vector3 point, out float low, out float high, List<int> candidates)
    {
        low = float.PositiveInfinity; high = float.NegativeInfinity;
        foreach (int i in candidates)
        {
            Vector3 a = vertices[faces[i]].Position, b = vertices[faces[i + 1]].Position, c = vertices[faces[i + 2]].Position;
            if (point.x < Mathf.Min(a.x, Mathf.Min(b.x, c.x)) - .00001f || point.x > Mathf.Max(a.x, Mathf.Max(b.x, c.x)) + .00001f ||
                point.z < Mathf.Min(a.z, Mathf.Min(b.z, c.z)) - .00001f || point.z > Mathf.Max(a.z, Mathf.Max(b.z, c.z)) + .00001f) continue;
            Vector3 u = b - a, v = c - a, delta = point - a;
            float area = u.x * v.z - u.z * v.x;
            if (Mathf.Abs(area) < 1e-9f) continue;
            float x = (delta.x * v.z - delta.z * v.x) / area;
            float y = (u.x * delta.z - u.z * delta.x) / area;
            if (x < -.00001f || y < -.00001f || x + y > 1.00001f) continue;
            float height = a.y + x * u.y + y * v.y;
            low = Mathf.Min(low, height); high = Mathf.Max(high, height);
        }
        return !float.IsInfinity(low) && high - low > .00001f;
    }

    private static void ClipCloudPolygon(List<CloudVertex> polygon, List<CloudVertex> scratch, int axis, float boundary, bool minimum)
    {
        scratch.Clear(); if (polygon.Count == 0) return;
        CloudVertex previous = polygon[polygon.Count - 1];
        float prev = axis == 0 ? previous.Position.x : previous.Position.z;
        bool previousInside = minimum ? prev >= boundary : prev <= boundary;
        foreach (var current in polygon)
        {
            float value = axis == 0 ? current.Position.x : current.Position.z;
            bool inside = minimum ? value >= boundary : value <= boundary;
            if (inside != previousInside)
            {
                float t = (boundary - prev) / (value - prev);
                CloudVertex cut = CloudVertex.Lerp(previous, current, Mathf.Clamp01(t));
                Vector3 point = cut.Position;
                if (axis == 0) point.x = boundary; else point.z = boundary;
                cut.Position = point; scratch.Add(cut);
            }
            if (inside) scratch.Add(current);
            previous = current; prev = value; previousInside = inside;
        }
        polygon.Clear(); polygon.AddRange(scratch);
    }

    #endregion

}
