using System.Collections.Generic;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.Serialization;
#if UNITY_EDITOR
using static UnityEditor.Experimental.GraphView.GraphView;
#endif

public class ElementGenerator : MonoBehaviour
{
    #region 定数

    readonly Color ROOM_COLOR = new Color(0.5f, 0.5f, 0.5f, 0.5f);  // 部屋の色
    readonly Color AISLE_COLOR = new Color(0.5f, 0.5f, 0.5f, 0.5f); // 通路の色
    readonly Color PLAYER1_COLOR = new Color(0, 0.5f, 1, 1);        // 青（ホスト）
    readonly Color PLAYER2_COLOR = new Color(0, 1, 0.3f, 1);        // 緑（ゲスト）
    readonly Color ENEMY_COLOR = new Color(1, 0, 0, 0.5f);          // 敵の色
    readonly Color WALLBLUE_COLOR = new Color(0, 0.5f, 1, 1);       // 青用壁
    readonly Color WALLGREEN_COLOR = new Color(0, 1, 0.3f, 1);      // 緑用壁

    #endregion

    #region リソース格納用

    GameObject goalObjects;                                         // ゴール
    GameObject[] coresList = new GameObject[1];                     // コア
    GameObject[] enemiesList = new GameObject[1];                   // 敵リスト
    GameObject[] strongEnemisList = new GameObject[1];              // 強化敵リスト
    GameObject[] itemsList = new GameObject[1];                     // アイテムリスト
    GameObject[] switchesList = new GameObject[1];                  // スイッチリスト
    GameObject[] patrolPointsList = new GameObject[1];              // 巡回ポイントリスト
    GameObject[] mapTilesList = new GameObject[4];                  // マップタイルリスト
    GameObject[] respawnPointsList = new GameObject[1];             // リスポーン地点リスト
    GameObject wallObjects;                                         // マップ作成用キューブ
    //GameObject floorPrefab;
    GameObject[] floorPrefabs = new GameObject[4];                   // 雲床リスト

    #region 雲床連携

    [Header("雲床連携：未指定なら従来の床を表示")]
    [SerializeField] private CloudFloorV61Builder cloudFloorBuilder;
    private readonly Dictionary<Vector2Int, int> cloudFloorTypes = new Dictionary<Vector2Int, int>();
    private readonly List<Renderer> cloudHiddenFloorRenderers = new List<Renderer>();
    private GameObject generatedFloorRoot;

    #endregion


    // 仮作成用プレイヤースイッチギミックに必要なアイテム
    public GameObject[] powerItemBlue = new GameObject[1];                 // 青用アイテム               
    public GameObject[] powerItemGreen = new GameObject[1];                // 緑用アイテム

    Sprite goalIcon;                                                // ゴールアイコン
    Sprite switchOFFIcon;                                           // スイッチアイコン
    Sprite switchONIcon;                                            // スイッチアイコン
    Sprite itemIcon;                                                // アイテムアイコン
    Sprite greenItemIcon;                                           // 緑用アイテムアイコン
    Sprite blueItemIcon;                                            // 青用アイテムアイコン
    Sprite wallBlueIcon;                                            // 青用壁アイコン
    Sprite wallGreenIcon;                                           // 青用壁アイコン

    #endregion

    #region マップ生成管理

    CsvMapLoader mapGenerate;                                       // ミニマップ生成スクリプト
    string[,] map;                                                  // マップ読み込み
    GameObject objMap2D;                                            // Map2D
    GameObject[,] objMapExist;                                      // 生成したマップチップ
    [SerializeField] private NavMeshSurface navMeshSurface;         // ナビメッシュ

    // CSVデータ数値パラメータ
    public enum MapObjectType
    {
        Enemy = 3,
        Goal = 4,
        PatrolPoint = 5,
        Player1 = 6,
        Player2 = 7,
        Core = 8,
        Respawn = 10,
    }

    // メンバ変数として追加
    public Dictionary<int, List<GameObject>> gimmickWallDic = new Dictionary<int, List<GameObject>>();
    public Dictionary<int, List<Vector2Int>> gimmickWallPosDic = new Dictionary<int, List<Vector2Int>>();
    [SerializeField] private Material transparentRedMaterial;   // 半透明な壁マテリアル
    [SerializeField] private Material transparentBlueMaterial;  // 半透明な壁マテリアル
    [SerializeField] private Material transparentGreenMaterial; // 半透明な壁マテリアル

    [Header("床1枚が覆うCSVマス数（配置間隔は変えない）")]
    [FormerlySerializedAs("floorScale")]
    [SerializeField, Min(1)] private int floorBlockSize = 3;

    #endregion

    #region プレイヤー位置管理

    int playerX = 0;                                                // プレイヤーX座標
    int playerY = 0;                                                // プレイヤーY座標
    int currentPlayerX;                                             // 現在プレイヤーがいるXマス
    int currentPlayerY;                                             // 現在プレイヤーがいるYマス
    int oldPlayerX;                                                 // 前回プレイヤーがいたXマス
    int oldPlayerY;                                                 // 前回プレイヤーがいたYマス

    #endregion

    #region ミニマップUI管理

    [SerializeField] RectTransform miniMapMaskRect;
    [SerializeField] RectTransform map2DRect;
    int mapX = 45;                                                 // ミニマップ位置座標X
    int mapY = 145;                                                // ミニマップ位置座標Y
    float cellSize = 5f;

    #endregion

    #region 敵視野UI管理

    [Header("敵の視野UI")]
    [SerializeField] GameObject enemyViewPrefab;
    [SerializeField] GameObject enemyStrongViewPrefab;
    [SerializeField] GameObject itemViewPrefab;

    List<GameObject> viewList = new List<GameObject>();
    List<GameObject> viewStrongList = new List<GameObject>();

    #endregion

    #region 澤田作:マルチプレイヤー管理/プレイヤー別ミニマップ管理

    /// <summary>
    /// マルチプレイヤー管理
    /// </summary>
    [Header("Player サーバ関連"), SerializeField]
    Transform player;
    Transform remotePlayer;   // 相手のTransform
    int currentRemoteX, currentRemoteY;
    int oldRemoteX, oldRemoteY;

    /// <summary>
    /// プレイヤー別ミニマップ管理
    /// </summary>
    [Header("プレイヤー1のミニマップ")]
    [SerializeField] RectTransform map2DRect_P1;
    [SerializeField] RectTransform miniMapMaskRect_P1;

    [Header("プレイヤー2のミニマップ")]
    [SerializeField] RectTransform map2DRect_P2;
    [SerializeField] RectTransform miniMapMaskRect_P2;

    GameObject[,] objMapExist_P1;
    GameObject[,] objMapExist_P2;

    #endregion

    #region シーン内オブジェクト管理

    GameObject[] objEnemys;                                               // 敵
    GameObject[] objEnemyStrongs;                                         // 強化敵
    List<GameObject> activeItems = new List<GameObject>();                // アイテム
    List<GameObject> activeGoals = new List<GameObject>();                // ゴール
    List<GameObject> activeSwitches = new List<GameObject>();             // スイッチ
    public List<GameObject> activeGreenItems = new List<GameObject>();    // 緑用アイテム
    public List<GameObject> activeBlueItems = new List<GameObject>();     // 青用アイテム
    public List<GameObject> activeGreenWalls = new List<GameObject>();    // 緑壁
    public List<GameObject> activeBlueWalls = new List<GameObject>();     // 青壁

    #endregion

    #region ミニマップ更新管理

    List<Vector2Int> oldEnemyPositions = new List<Vector2Int>();                                         // 敵のマス                                                                     
    Dictionary<GameObject, Vector2Int> oldGreenItemPositions = new Dictionary<GameObject, Vector2Int>(); // 緑アイテムのマス
    Dictionary<GameObject, Vector2Int> oldBlueItemPositions = new Dictionary<GameObject, Vector2Int>(); // 緑アイテムのマス
    #endregion

    #region デバック設定

    [Header("壁のコライダーを有効化")]
    [SerializeField] bool enableWallCollider = true;                // Debug用

    #endregion

    #region 初期化処理
    void Awake()
    {
        // リソース読み込み
        ReadResources();

        // 壁を生成
        GenerateWall();

        GenerateFloor();

        // 敵・アイテム・ゴール・プレイヤー初期配置決め
        GenerateObjectsCSV();

        // 生成が完了したらNavMeshをリアルタイム構築
        RebakeNavMesh();
        // 雲床連携：元の床でNavMeshを構築してから、雲の見た目を生成する。
        BuildCloudFloorVisuals();

        // WebSocketClientからプレイヤーを取得
        var wsClient = FindObjectOfType<WebSocketClient>();
        if (wsClient != null && wsClient.myPlayer != null)
        {
            player = wsClient.myPlayer.transform;
        }

        //GenerateMap2D(map, map2DRect_P1, out objMapExist_P1);  // P1用
        //GenerateMap2D(map, map2DRect_P2, out objMapExist_P2);  // P2用
    }

    /// <summary>
    /// リソース読み込み
    /// </summary>
    void ReadResources()
    {
        // マップ作成用キューブ
        wallObjects = (GameObject)Resources.Load("Prefabs/Ryuki/WallPrefab");

        //floorPrefab = (GameObject)Resources.Load("Prefabs/Ryuki/FloorPrefab");

        floorPrefabs[0] = (GameObject)Resources.Load("Prefabs/Ryuki/FloorPrefab_1");
        floorPrefabs[1] = (GameObject)Resources.Load("Prefabs/Ryuki/FloorPrefab_2");
        floorPrefabs[2] = (GameObject)Resources.Load("Prefabs/Ryuki/FloorPrefab_3");
        floorPrefabs[3] = (GameObject)Resources.Load("Prefabs/Ryuki/FloorPrefab_4");


        // コア生成
        coresList[0] = (GameObject)Resources.Load("Prefabs/Ryuki/Heart");

        // ゴール
        goalObjects = (GameObject)Resources.Load("Prefabs/Ryuki/Goal");
        goalIcon = Resources.Load<Sprite>("Images/Ryuki/IconGoal");

        // 敵リスト
        enemiesList[0] = (GameObject)Resources.Load("Prefabs/Ryuki/Enemy");

        // アイテムリスト
        itemsList[0] = (GameObject)Resources.Load("Prefabs/Ryuki/Item");
        itemIcon = Resources.Load<Sprite>("Images/Ryuki/IconItem");
        greenItemIcon = Resources.Load<Sprite>("Images/Ryuki/GreenItem");
        blueItemIcon = Resources.Load<Sprite>("Images/Ryuki/BlueItem");
        wallBlueIcon = Resources.Load<Sprite>("Images/Ryuki/青壁");
        wallGreenIcon = Resources.Load<Sprite>("Images/Ryuki/緑壁");
        
        // スイッチ
        switchesList[0] = (GameObject)Resources.Load("Prefabs/Ryuki/Switch");
        switchOFFIcon = Resources.Load<Sprite>("Images/Ryuki/SwitchOFF");
        switchONIcon = Resources.Load<Sprite>("Images/Ryuki/SwitchON");

        // 巡回ポイント
        patrolPointsList[0] = (GameObject)Resources.Load("Prefabs/Ryuki/PatrolPoint");

        // 2Dのマップチップ読み込み
        //mapTilesList[0] = Resources.Load<GameObject>("Prefabs/Ryuki/Map2D/MapUI_0");
        //mapTilesList[1] = Resources.Load<GameObject>("Prefabs/Ryuki/Map2D/MapUI_1");
        //mapTilesList[2] = Resources.Load<GameObject>("Prefabs/Ryuki/Map2D/MapUI_2");
        //mapTilesList[3] = Resources.Load<GameObject>("Prefabs/Ryuki/Map2D/MapUI_3");

        // リスポーン地点
        respawnPointsList[0] = (GameObject)Resources.Load("Prefabs/Ryuki/Respawn");
    }

    /// <summary>
    /// 壁生成
    /// </summary>
    void GenerateWall()
    {
        // CSVマップデータ取得
        mapGenerate = GetComponent<CsvMapLoader>();
        // 2Dマップ読み込み
        map = mapGenerate.Generate();

        // 生成する壁の親となるGameObject
        GameObject objWall = GameObject.Find("Wall");

        // マップサイズ取得
        int width = map.GetLength(0);
        int height = map.GetLength(1);

        // 古いデータが残らないように初期化
        gimmickWallDic.Clear();

        // CSVデータを横一列で見る
        for (int y = 0; y < height; y++)
        {
            int startX = -1; // 開始位置
            string currentWallType = "";
            int currentWallID = -1;

            for (int x = 0; x < width; x++)
            {
                string cell = map[x, y];

                // 空白セルの場合はスキップ
                if (string.IsNullOrEmpty(cell))
                {
                    // 壁が途切れたら生成
                    if (startX != -1)
                    {
                        CreateWallBlock(startX, x - 1, y, objWall, currentWallType, currentWallID);
                        startX = -1;
                        currentWallType = "";
                        currentWallID = -1;
                    }
                    continue;
                }
                // セルのデータを分割
                string[] data = cell.Split('_');
                string type = data[0];
                int id = data.Length > 1 ? int.Parse(data[1]) : -1;

                bool isWall = (type == "0" || type == "12" || type == "17" || type == "18");

                if (isWall)
                {
                    if (startX == -1)
                    {
                        startX = x;
                        currentWallType = type;
                        currentWallID = id;
                    }
                    // 壁の種類かIDが変わったら、それまでの壁を生成して区切る
                    else if (currentWallType != type || currentWallID != id)
                    {
                        CreateWallBlock(startX, x - 1, y, objWall, currentWallType, currentWallID);
                        startX = x;
                        currentWallType = type;
                        currentWallID = id;
                    }
                }
                else // 壁以外のマス（敵やアイテムなど）
                {
                    if (startX != -1)
                    {
                        CreateWallBlock(startX, x - 1, y, objWall, currentWallType, currentWallID);
                        startX = -1;
                        currentWallType = "";
                        currentWallID = -1;
                    }
                }
            }
            if (startX != -1)
            {
                CreateWallBlock(startX, width - 1, y, objWall, currentWallType, currentWallID);
            }
        }
    }

    /// <summary>
    /// 連立するキューブを一つのオブジェクトとして生成させる処理
    /// </summary>
    /// <param name="startX"></param>
    /// <param name="endX"></param>
    /// <param name="y"></param>
    /// <param name="parent"></param>
    void CreateWallBlock(int startX, int endX, int y, GameObject parent, string wallType, int wallID)
    {
        // 青壁・緑壁だけ1マスずつ生成
        if (wallType == "17" || wallType == "18")
        {
            for (int x = startX; x <= endX; x++)
            {
                GameObject cube = Instantiate(wallObjects);

                cube.transform.parent = parent.transform;
                cube.transform.localScale = new Vector3(3f, 4f, 1);
                cube.transform.position = new Vector3(x, 2f, y);

                MeshRenderer renderer = cube.GetComponent<MeshRenderer>();
                if (renderer != null)
                {
                    if (wallType == "17")
                    {
                        renderer.material = transparentBlueMaterial;
                        activeBlueWalls.Add(cube);
                    }
                    else if (wallType == "18")
                    {
                        renderer.material = transparentGreenMaterial;
                        activeGreenWalls.Add(cube);

                    }
                }

                cube.AddComponent<WallCollision>();

                if (wallID != -1)
                {
                    if (!gimmickWallDic.ContainsKey(wallID))
                        gimmickWallDic[wallID] = new List<GameObject>();

                    if (!gimmickWallPosDic.ContainsKey(wallID))
                        gimmickWallPosDic[wallID] = new List<Vector2Int>();

                    gimmickWallDic[wallID].Add(cube);
                    gimmickWallPosDic[wallID].Add(new Vector2Int(x, y));
                }

                var col = cube.GetComponent<Collider>();
                if (col != null)
                    col.enabled = enableWallCollider;
            }

            return;
        }

        int length = endX - startX + 1;

        GameObject cube2 = Instantiate(wallObjects);

        cube2.transform.parent = parent.transform;
        cube2.transform.localScale = new Vector3(length, 4f, 1);

        float centerX = startX + (length / 2f) - 0.5f;
        cube2.transform.position = new Vector3(centerX, 2f, y);

        if (wallType == "12")
        {
            MeshRenderer renderer = cube2.GetComponent<MeshRenderer>();
            if (renderer != null)
            {
               renderer.material = transparentRedMaterial;
            }
            // 透明壁の通知用スクリプト
            cube2.AddComponent<WallCollision>();

            // IDが設定されている場合のみ辞書に登録
            if (wallID != -1)
            {
                if (!gimmickWallDic.ContainsKey(wallID))
                {
                    gimmickWallDic[wallID] = new List<GameObject>();
                }

                if (!gimmickWallPosDic.ContainsKey(wallID))
                {
                    gimmickWallPosDic[wallID] = new List<Vector2Int>();
                }

                gimmickWallDic[wallID].Add(cube2);

                for (int x = startX; x <= endX; x++)
                {
                    gimmickWallPosDic[wallID].Add(new Vector2Int(x, y));
                }
            }
        }

        // デバック用：コライダーON/OFF切り替え
        var col2 = cube2.GetComponent<Collider>();
        if (col2 != null)
        {
            col2.enabled = enableWallCollider;
        }
    }

    /// <summary>
    /// 床生成
    /// </summary>
    void GenerateFloor()
    {
        if (floorPrefabs == null || floorPrefabs.Length == 0) return;

        // 雲床連携：この生成で使用する床番号を記録する準備。
        cloudFloorTypes.Clear();
        cloudHiddenFloorRenderers.Clear();
        GameObject floorParent = new GameObject("Floors");
        generatedFloorRoot = floorParent;
        int width = map.GetLength(0);
        int height = map.GetLength(1);
        int size = Mathf.Max(1, floorBlockSize);

        bool[,] placed = new bool[width, height];

        // 指定した size × size の正方形単位で4パターンからランダム配置
        for (int y = 0; y < height; y += size)
        {
            for (int x = 0; x < width; x += size)
            {
                if (CanPlaceSquareFloor(x, y, size, width, height))
                {
                    float offset = (size - 1) * 0.5f;
                    Vector3 centerPos = new Vector3(x + offset, -0.5f, y + offset);

                    // 座標ベースのシードでマルチプレイでも全プレイヤー同じパターンにする
                    Random.InitState(x * 1000 + y);
                    // 雲床連携：従来の乱数選択結果を、雲の色番号にも使う。
                    int floorType = Random.Range(0, floorPrefabs.Length);
                    GameObject selectedPrefab = floorPrefabs[floorType];
                    Quaternion rot = Quaternion.Euler(0, Random.Range(0, 4) * 90f, 0);

                    GameObject bigFloor = Instantiate(selectedPrefab, centerPos, rot, floorParent.transform);
                    bigFloor.transform.localScale = new Vector3(size, 1f, size);

                    for (int dy = 0; dy < size; dy++)
                    {
                        for (int dx = 0; dx < size; dx++)
                        {
                            placed[x + dx, y + dy] = true;
                            RegisterCloudFloorCell(x + dx, y + dy, floorType); // 雲床連携
                        }
                    }
                }
            }
        }

        // 端数を1×1で埋める
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (!placed[x, y] && IsFloorCell(x, y, width, height))
                {
                    Vector3 pos = new Vector3(x, -0.5f, y);

                    Random.InitState(x * 1000 + y);
                    // 雲床連携：従来の乱数選択結果を、雲の色番号にも使う。
                    int floorType = Random.Range(0, floorPrefabs.Length);
                    GameObject selectedPrefab = floorPrefabs[floorType];
                    Quaternion rot = Quaternion.Euler(0, Random.Range(0, 4) * 90f, 0);

                    GameObject smallFloor = Instantiate(selectedPrefab, pos, rot, floorParent.transform);
                    smallFloor.transform.localScale = Vector3.one;
                    RegisterCloudFloorCell(x, y, floorType); // 雲床連携
                }
            }
        }
    }

    #region 雲床連携：CSV座標のまま生成・NavMesh保護

    private void RegisterCloudFloorCell(int x, int z, int floorType)
    {
        cloudFloorTypes[new Vector2Int(x, z)] = floorType;
    }

    private void BuildCloudFloorVisuals()
    {
        Debug.Log($"[CloudFloor] 生成確認開始: object={name} 登録マス={cloudFloorTypes.Count}", this);
        if (cloudFloorBuilder == null) cloudFloorBuilder = GetComponent<CloudFloorV61Builder>();
        if (cloudFloorBuilder == null)
        {
            Debug.LogWarning("[CloudFloor] 生成中止：Cloud Floor Builderが未設定です。GameSceneのStageMakeにBuilderがあるか確認してください。", this);
            return;
        }
        // ElementGenerator.Awake runs before the Builder's normal lifecycle registration.
        // Check the explicit settings, not isActiveAndEnabled, at this initialization stage.
        if (!cloudFloorBuilder.enabled || !cloudFloorBuilder.gameObject.activeInHierarchy)
        {
            Debug.LogWarning($"[CloudFloor] 生成中止：Builder設定 enabled={cloudFloorBuilder.enabled} active={cloudFloorBuilder.gameObject.activeInHierarchy}", cloudFloorBuilder);
            return;
        }
        if (generatedFloorRoot == null || cloudFloorTypes.Count == 0)
        {
            Debug.LogWarning($"[CloudFloor] 生成中止：元の床={generatedFloorRoot != null} 登録マス={cloudFloorTypes.Count}", this);
            return;
        }
        if (Quaternion.Angle(cloudFloorBuilder.transform.rotation, Quaternion.identity) > .01f ||
            (cloudFloorBuilder.transform.lossyScale - Vector3.one).sqrMagnitude > .000001f)
        {
            Debug.LogWarning("[CloudFloor] 雲Builderはワールド回転0・スケール1のオブジェクトへ配置してください。", this);
            return;
        }
        // CSVの1マスは常に1単位。floorBlockSizeを配置座標や雲の間隔へ掛けない。
        // 雲の形状サイズだけを指定し、実際のCSV床範囲からはみ出す部分はBuilderで切り取る。
        Vector3 origin = cloudFloorBuilder.transform.InverseTransformPoint(Vector3.zero);
        if (!cloudFloorBuilder.TryRebuildStageFootprint(cloudFloorTypes.Keys, origin, Mathf.Max(1, floorBlockSize)))
        {
            Debug.LogWarning("[CloudFloor] 生成失敗：直前のCloud V61警告を確認してください。", cloudFloorBuilder);
            return;
        }
        Transform visualRoot = cloudFloorBuilder.GeneratedVisualRoot;
        if (visualRoot != null)
        {
            var modifier = visualRoot.GetComponent<NavMeshModifier>();
            if (modifier == null) modifier = visualRoot.gameObject.AddComponent<NavMeshModifier>();
            modifier.ignoreFromBuild = true;
        }
        // Keep the original floor objects and Colliders. Replace only their visible meshes.
        foreach (var renderer in generatedFloorRoot.GetComponentsInChildren<MeshRenderer>())
        {
            if (!renderer.enabled) continue;
            cloudHiddenFloorRenderers.Add(renderer);
            renderer.enabled = false;
        }
        Debug.Log($"[CloudFloor] 生成完了：登録マス={cloudFloorTypes.Count} 隠した元床={cloudHiddenFloorRenderers.Count}", this);
    }

    private void BakeNavMeshUsingOriginalFloors()
    {
        // The generated clouds are cosmetic and have Ignore From Build.
        // Rebakes must temporarily restore the original floor mesh renderers.
        foreach (var renderer in cloudHiddenFloorRenderers)
            if (renderer != null) renderer.enabled = true;
        try { navMeshSurface.BuildNavMesh(); }
        finally
        {
            foreach (var renderer in cloudHiddenFloorRenderers)
                if (renderer != null) renderer.enabled = false;
        }
    }

    #endregion

    bool CanPlaceSquareFloor(int startX, int startY, int size, int width, int height)
    {
        for (int dy = 0; dy < size; dy++)
        {
            for (int dx = 0; dx < size; dx++)
            {
                if (!IsFloorCell(startX + dx, startY + dy, width, height))
                {
                    return false;
                }
            }
        }
        return true;
    }

    bool IsFloorCell(int x, int y, int width, int height)
    {
        if (x < 0 || x >= width || y < 0 || y >= height) return false;
        string cell = map[x, y];
        string type = string.IsNullOrEmpty(cell) ? "0" : cell.Split('_')[0].Trim();
        return type != "9";
    }

    public void RebakeNavMesh()
    {
        if (navMeshSurface != null)
        {
            // 古いNavMeshデータを一度クリア
            navMeshSurface.RemoveData();

            // NavMeshを再構築
            // 雲床連携：再構築時も、元の床をNavMeshの構築元にする。
            BakeNavMeshUsingOriginalFloors();

            //Debug.Log("[ElementGenerator] NavMeshの再構築（Rebake）が完了しました。");
        }
    }

    /// <summary>
    /// CSVに敵やアイテムなども調整できるように
    /// </summary>
    void GenerateObjectsCSV()
    {
        for (int x = 0; x < map.GetLength(0); x++)
        {
            for (int y = 0; y < map.GetLength(1); y++)
            {
                Vector3 pos = new Vector3(x, 0, y);

                string cell = map[x, y];

                if (string.IsNullOrEmpty(cell))
                {
                    continue;
                }

                string[] data = cell.Split('_');

                if (!int.TryParse(data[0].Trim(), out int typeInt))
                {
                    continue;
                }

                int id = -1;
                if (data.Length > 1)
                {
                    int.TryParse(data[1].Trim(), out id);
                }

                MapObjectType type = (MapObjectType)typeInt;

                switch (type)
                {
                    case MapObjectType.Enemy: // 敵
                        GameObject normalEnemyObj = Instantiate(enemiesList[0], pos + Vector3.up * 3f, Quaternion.identity);
                        GameObject view = Instantiate(enemyViewPrefab, map2DRect);
                        viewList.Add(view);
                        objEnemys = GameObject.FindGameObjectsWithTag("Enemy");
                        EnemyManager normalEm = normalEnemyObj.GetComponent<EnemyManager>();
                        if (normalEm != null) normalEm.enemyID = id;
                        map[x, y] = "1";
                        break;		

					case MapObjectType.Player1: // プレイヤー1
                        var wsClient = FindObjectOfType<WebSocketClient>();
						if (wsClient != null) wsClient.SetSpawnPosition(1, pos + Vector3.up * 2f);
						map[x, y] = "1";
                        break;

                    case MapObjectType.PatrolPoint: // 敵の巡回ポイント
                        GameObject pointObj = Instantiate(patrolPointsList[0], pos, Quaternion.identity);

                        // グループIDとその順番を指定
                        if (id != -1)
                        {
                            pointObj.name = $"PatrolPoint_{id}";
                        }

                        map[x, y] = "1";
                        break;

                    case MapObjectType.Player2: // プレイヤー2
                        var wsClient2 = FindObjectOfType<WebSocketClient>();
                        if (wsClient2 != null)
							wsClient2.SetSpawnPosition(2, pos + Vector3.up * 2f);
						map[x, y] = "1";
                        break;

                    case MapObjectType.Core: // コア
                        Instantiate(coresList[0], pos + Vector3.up * 0.5f, Quaternion.identity);
                        map[x, y] = "1";
                        break;

					case MapObjectType.Goal: // ゴール
						Instantiate(goalObjects, pos + Vector3.up * 0.5f, Quaternion.identity);
						map[x, y] = "1";
						break;

                    case MapObjectType.Respawn: // リスポーン
                        Instantiate(respawnPointsList[0], pos, Quaternion.identity);
                        map[x, y] = "1";
                        break;
                }
            }
        }
    }

    #region 澤田作：サーバ関連処理

    /// <summary>
    /// ただしAwake時点ではmyPlayerがまだ生成されていない（init受信後に生成される）ので、コールバックで後から渡す方式にします。
    /// </summary>
    /// <param name="t"></param>
    public void SetPlayerTransform(Transform t)
    {
        player = t;
        // ミニマップの初期中心も更新
        currentPlayerX = Mathf.RoundToInt(t.position.x);
        currentPlayerY = Mathf.RoundToInt(t.position.z);
        oldPlayerX = currentPlayerX;
        oldPlayerY = currentPlayerY;
    }

    public void SetRemotePlayerTransform(Transform t)
    {
        remotePlayer = t;
    }

    #endregion

    #endregion
}