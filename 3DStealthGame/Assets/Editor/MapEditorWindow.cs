using UnityEngine;
using UnityEditor;
using System.IO;
using System.Text;
using System.Collections;
using System.Collections.Generic;

public class MapEditorWindow : EditorWindow
{
    #region オブジェクト管理

    public enum MapObjectType
    {
        NormalWall = 0,      // 通常の壁
        Floor = 1,           // 床・空白
        Road = 2,            // 通路
        Enemy = 3,           // 敵
        Goal = 4,            // ゴール
        PatrolPoint = 5,     // 巡回ポイント
        Player1 = 6,         // プレイヤー1
        Player2 = 7,         // プレイヤー2
        Core = 8,            // コア
        Hole = 9,            // ホール
        Respawn = 10,        // リスポーン
    }

    #endregion

    #region マップデータ

    public enum StageDifficulty
    {
        Easy,   // かんたん
        Hard,   // 難しい
    }

    StageDifficulty currentStage = StageDifficulty.Easy;  // 現在編集中のステージ
    readonly string[] stageLabels = { "かんたん (map_easy)", "難しい (map_hard)" };

    int rows = 70;                                        // 縦70マス
    int cols = 70;                                        // 横70マス
    string[,] mapData;                                    // マップデータを保持する2次元配列
    string csvFilePath = "Assets/Resources/map_easy.csv"; // CSVファイルの保存パス
    #endregion

    #region エディタUI関連

    MapObjectType selectedType = MapObjectType.Floor;  // 初期のマップタイル
    int selectedGimmickID = -1;                        // 現在選択されている配置オブジェクトのID
    Vector2 scrollPosition;                            // スクロール位置管理
    float cellSize = 22f;                       // 正方形マスサイズ定義
    const float minCellSize = 6f;                       // 最小サイズ（全体表示用）
    const float maxCellSize = 36f;                      // 最大サイズ

    // 円形ブラシの設定
    int brushRadius = 1;
    const int minBrushRadius = 1;
    const int maxBrushRadius = 10;

    // スタイルのキャッシュ用
    private GUIStyle centerLabelStyleWhite;
    private GUIStyle centerLabelStyleBlack;
    private bool isDragging = false;

    #endregion

    [MenuItem("Tools/ステージ作成エディタ")]
    public static void ShowWindow()
    {
        GetWindow<MapEditorWindow>("ステージエディタ");
    }

    void OnEnable()
    {
        UpdateCsvPath();
        // CSVファイルが存在する場合は自動で読み込む（なければ初期化）
        if (File.Exists(csvFilePath))
        {
            LoadFromCSV(true);
        }
        else
        {
            ResetMap();
        }
    }

    void UpdateCsvPath()
    {
        switch (currentStage)
        {
            case StageDifficulty.Easy:
                csvFilePath = "Assets/Resources/map_easy.csv";
                break;
            case StageDifficulty.Hard:
                csvFilePath = "Assets/Resources/map_hard.csv";
                break;
        }
    }

    void ResetMap()
    {
        rows = 70;
        cols = 70;

        mapData = new string[rows, cols];
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                mapData[r, c] = "1";
            }
        }
    }

    private void InitStyles()
    {
        if (centerLabelStyleWhite == null)
        {
            centerLabelStyleWhite = new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                fontStyle = FontStyle.Bold
            };
            centerLabelStyleWhite.normal.textColor = Color.white;
        }

        if (centerLabelStyleBlack == null)
        {
            centerLabelStyleBlack = new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                fontStyle = FontStyle.Bold
            };
            centerLabelStyleBlack.normal.textColor = Color.black;
        }
    }

    void OnGUI()
    {
        InitStyles();

        GUILayout.Label("ステージ生成", EditorStyles.boldLabel);

        // 設定エリア
        EditorGUILayout.BeginVertical("box");
        EditorGUI.BeginChangeCheck();
        int selectedIndex = GUILayout.Toolbar((int)currentStage, stageLabels, GUILayout.Height(28));
        if (EditorGUI.EndChangeCheck())
        {
            // 未保存の編集を誤って消さないための確認ダイアログ
            if (EditorUtility.DisplayDialog("ステージ切り替え", "編集中のステージを切り替えますか？\n（保存していない変更は失われます）", "はい", "いいえ"))
            {
                currentStage = (StageDifficulty)selectedIndex;
                UpdateCsvPath();
                LoadFromCSV(true); // ファイルがあれば読み込み、なければ白紙でリセット
            }
            EditorGUILayout.EndVertical(); // 先に閉じてから抜ける
            GUIUtility.ExitGUI();          // レイアウト崩れを防ぐ
        }

        EditorGUILayout.Space(4);
        csvFilePath = EditorGUILayout.TextField("CSV保存パス", csvFilePath);
        EditorGUILayout.EndVertical();

        EditorGUILayout.Space();

        // 選択中のオブジェクトに応じた実際のカラーを取得
        Color previewColor = GetColorForType(((int)selectedType).ToString());

        // パレット・ID設定エリア
        EditorGUILayout.BeginVertical("box");
        GUILayout.Label("配置するオブジェクト、IDを選択", EditorStyles.boldLabel);

        // オブジェクト選択 ＋ プレビュー表示エリア
        EditorGUILayout.BeginHorizontal();

        // オブジェクトタイプをドロップダウンで選択
        selectedType = (MapObjectType)EditorGUILayout.EnumPopup("配置するオブジェクト", selectedType);

        // 実際の配置色と同じプレビュー四角を描画
        Rect colorBoxRect = GUILayoutUtility.GetRect(20, 20, GUILayout.Width(20), GUILayout.Height(20));
        EditorGUI.DrawRect(colorBoxRect, previewColor);
        Handles.DrawSolidRectangleWithOutline(colorBoxRect, Color.clear, Color.black); // 黒枠線

        EditorGUILayout.EndHorizontal();

        // ギミックIDの入力枠
        EditorGUILayout.BeginHorizontal();
        selectedGimmickID = EditorGUILayout.IntField("紐付けギミックID (-1で無し)", selectedGimmickID);
        if (GUILayout.Button("IDクリア (-1)", GUILayout.Width(100))) selectedGimmickID = -1;
        EditorGUILayout.EndHorizontal();

        EditorGUILayout.EndVertical();
        EditorGUILayout.Space();

        // 操作ボタン
        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("CSVから読み込み", GUILayout.Height(25))) { LoadFromCSV(); }
        if (GUILayout.Button("CSVへ保存", GUILayout.Height(25))) { SaveToCSV(); }
        if (GUILayout.Button("クリア", GUILayout.Height(25))) { if (EditorUtility.DisplayDialog("確認", "マップを初期化しますか？", "はい", "いいえ")) ResetMap(); }
        EditorGUILayout.EndHorizontal();

        // ズーム機能
        EditorGUILayout.BeginHorizontal();
        cellSize = EditorGUILayout.Slider("ズーム（マスサイズ）", cellSize, minCellSize, maxCellSize);
        if (GUILayout.Button("全体表示", GUILayout.Width(80)))
        {
            // ウィンドウの縦横どちらにも収まるサイズを自動計算
            float fitWidth = (position.width - 40f) / cols;
            float fitHeight = (position.height - 230f) / rows;
            cellSize = Mathf.Clamp(Mathf.Min(fitWidth, fitHeight), minCellSize, maxCellSize);
        }
        if (GUILayout.Button("標準 (22)", GUILayout.Width(80)))
        {
            cellSize = 22f;
        }
        EditorGUILayout.EndHorizontal();

        // ブラシサイズ
        EditorGUILayout.BeginHorizontal();
        brushRadius = EditorGUILayout.IntSlider("ブラシサイズ（半径）", brushRadius, minBrushRadius, maxBrushRadius);
        if (GUILayout.Button("1マス", GUILayout.Width(60)))
        {
            brushRadius = 1;
        }
        EditorGUILayout.EndHorizontal();

        EditorGUILayout.Space();

        // マップ編集グリッドエリア
        GUILayout.Label("マップグリッド(クリックまたはドラッグして配置)", EditorStyles.boldLabel);

        Event currentEvent = Event.current;

        // Ctrl + マウスホイールで拡大縮小
        if (currentEvent.type == EventType.ScrollWheel && currentEvent.control)
        {
            cellSize = Mathf.Clamp(cellSize - currentEvent.delta.y * 1.0f, minCellSize, maxCellSize);
            currentEvent.Use();
            Repaint();
        }
        else if (currentEvent.type == EventType.ScrollWheel && currentEvent.shift)
        {
            int delta = currentEvent.delta.y < 0 ? 1 : -1;
            brushRadius = Mathf.Clamp(brushRadius + delta, minBrushRadius, maxBrushRadius);
            currentEvent.Use();
            Repaint();
        }

        // ドラッグ状態の管理
        if (currentEvent.type == EventType.MouseDown && currentEvent.button == 0)
        {
            isDragging = true;
        }
        else if (currentEvent.type == EventType.MouseUp && currentEvent.button == 0)
        {
            isDragging = false;
        }

        scrollPosition = EditorGUILayout.BeginScrollView(scrollPosition, GUILayout.Width(position.width - 20), GUILayout.Height(position.height - 215));

        // グリッド全体の領域サイズを計算して確保
        float totalWidth = cols * cellSize;
        float totalHeight = rows * cellSize;
        Rect gridAreaRect = GUILayoutUtility.GetRect(totalWidth, totalHeight);

        // スクロール視界領域（カリング計算用）
        Rect viewRect = new Rect(scrollPosition.x, scrollPosition.y, position.width, position.height);

        // マウス位置からカーソル下の行・列を直接算出
        Vector2 mousePos = currentEvent.mousePosition;
        int hoverCol = Mathf.FloorToInt((mousePos.x - gridAreaRect.x) / cellSize);
        int hoverRow = Mathf.FloorToInt((mousePos.y - gridAreaRect.y) / cellSize);

        // ドラッグ中またはクリック時に配置を実行
        if (isDragging && (currentEvent.type == EventType.MouseDown || currentEvent.type == EventType.MouseDrag || currentEvent.type == EventType.MouseMove))
        {
            if (hoverRow >= 0 && hoverRow < rows && hoverCol >= 0 && hoverCol < cols)
            {
                ApplyBrush(hoverRow, hoverCol);
            }
        }

        // 画面に見えている領域だけを描画
        int startRow = Mathf.Max(0, Mathf.FloorToInt(viewRect.y / cellSize));
        int endRow = Mathf.Min(rows, Mathf.CeilToInt((viewRect.y + viewRect.height) / cellSize));
        int startCol = Mathf.Max(0, Mathf.FloorToInt(viewRect.x / cellSize));
        int endCol = Mathf.Min(cols, Mathf.CeilToInt((viewRect.x + viewRect.width) / cellSize));

        for (int r = startRow; r < endRow; r++)
        {
            for (int c = startCol; c < endCol; c++)
            {
                string cellValue = mapData[r, c];
                if (string.IsNullOrEmpty(cellValue)) cellValue = "1";

                string[] data = cellValue.Split('_');
                string typeStr = data[0];
                bool hasID = data.Length > 1;

                Color chipColor = GetColorForType(typeStr);

                Rect drawRect = new Rect(gridAreaRect.x + c * cellSize + 0.5f, gridAreaRect.y + r * cellSize + 0.5f, cellSize - 1f, cellSize - 1f);

                // セルの背景描画
                EditorGUI.DrawRect(drawRect, chipColor);

                if (hasID)
                {
                    Handles.DrawSolidRectangleWithOutline(drawRect, Color.clear, Color.yellow);
                }

                // 文字の描画（キャッスしたスタイルを適用）
                float brightness = (chipColor.r + chipColor.g + chipColor.b) / 3f;
                GUIStyle targetStyle = (brightness > 0.5f && chipColor.a > 0.4f) ? centerLabelStyleBlack : centerLabelStyleWhite;

                if (typeStr == "6")
                {
                    GUI.Label(drawRect, "1", targetStyle);
                }
                else if (typeStr == "7")
                {
                    GUI.Label(drawRect, "2", targetStyle);
                }
                else if (data.Length > 1)
                {
                    GUI.Label(drawRect, data[1], targetStyle);
                }
            }
        }

        // セルを描画し終わった「後」に円形カーソルを描画する
        if (hoverRow >= 0 && hoverRow < rows && hoverCol >= 0 && hoverCol < cols)
        {
            Vector3 centerPos = new Vector3(
                gridAreaRect.x + (hoverCol + 0.5f) * cellSize,
                gridAreaRect.y + (hoverRow + 0.5f) * cellSize,
                0
            );
            float visualRadius = (brushRadius - 0.5f) * cellSize;

            Handles.color = new Color(0f, 1f, 1f, 0.9f); // 見やすいシアン色の枠線
            Handles.DrawWireDisc(centerPos, Vector3.forward, visualRadius);

            if (currentEvent.type == EventType.MouseMove || currentEvent.type == EventType.MouseDrag)
            {
                Repaint();
            }
        }

        EditorGUILayout.EndScrollView();
    }

    private void ApplyBrush(int centerRow, int centerCol)
    {
        if (brushRadius <= 1)
        {
            SetCellData(centerRow, centerCol);
            return;
        }

        int rRange = brushRadius - 1;
        float radiusSq = rRange * rRange;

        for (int dr = -rRange; dr <= rRange; dr++)
        {
            for (int dc = -rRange; dc <= rRange; dc++)
            {
                // 円の内側にあるマスだけを対象にする
                if (dr * dr + dc * dc <= radiusSq)
                {
                    int targetRow = centerRow + dr;
                    int targetCol = centerCol + dc;

                    if (targetRow >= 0 && targetRow < rows && targetCol >= 0 && targetCol < cols)
                    {
                        SetCellData(targetRow, targetCol);
                    }
                }
            }
        }
    }

    private void SetCellData(int r, int c)
    {
        string writeValue = ((int)selectedType).ToString();
        if (selectedGimmickID != -1)
        {
            writeValue += "_" + selectedGimmickID;
        }

        if (mapData[r, c] != writeValue)
        {
            mapData[r, c] = writeValue;
            Repaint();
        }
    }

    private Color GetColorForType(string typeStr)
    {
        switch (typeStr)
        {
            case "0": return new Color(0.15f, 0.15f, 0.15f, 1.0f); // 0: 壁 (ダークグレー)
            case "1": return new Color(1.0f, 1.0f, 1.0f, 1.0f);     // 1: 床 (白)
            case "2": return new Color(0.7f, 0.7f, 0.7f, 1.0f);     // 2: 通路 (ライトグレー)
            case "3": return new Color(1.0f, 0.5f, 0.0f, 1.0f);     // 3: 敵 (オレンジ)
            case "4": return new Color(0.6f, 0.2f, 0.8f, 1.0f);     // 4: ゴール (赤)
            case "5": return new Color(0.0f, 0.8f, 1.0f, 1.0f);     // 5: 巡回ポイント (シアン)
            case "6": return new Color(0.2f, 0.6f, 1.0f, 1.0f);     // 6: プレイヤー1 (青)
            case "7": return new Color(0.2f, 0.9f, 0.3f, 1.0f);     // 7: プレイヤー2 (緑)
            case "8": return new Color(0.9f, 0.8f, 0.2f, 1.0f);     // 8: コア (黄色)
            case "9": return new Color(1.0f, 0.2f, 0.2f, 1.0f);     // 9: 穴
            case "10": return new Color(0.5f, 1.0f, 0.0f, 1.0f);    // 10: リスポーン
            default: return Color.white;
        }
    }

    void SaveToCSV()
    {
        if (!EditorUtility.DisplayDialog("保存確認", "現在の内容でCSVファイルに上書き保存してよろしいですか？\n" + csvFilePath, "はい", "いいえ"))
        {
            return;
        }

        StringBuilder sb = new StringBuilder();
        for (int r = 0; r < rows; r++)
        {
            string[] rowData = new string[cols];
            for (int c = 0; c < cols; c++)
            {
                rowData[c] = mapData[r, c];
            }
            sb.AppendLine(string.Join(",", rowData));
        }

        File.WriteAllText(csvFilePath, sb.ToString());
        AssetDatabase.Refresh();
        EditorUtility.DisplayDialog("成功", "CSVファイルに保存しました。\n" + csvFilePath, "OK");
    }

    void LoadFromCSV(bool isAutoLoad = false)
    {
        if (!File.Exists(csvFilePath))
        {
            if (!isAutoLoad)
            {
                EditorUtility.DisplayDialog("エラー", "CSVファイルが見つかりません。", "OK");
            }
            ResetMap();
            return;
        }

        string[] lines = File.ReadAllLines(csvFilePath);
        // 空行対策（末尾に空行があると行数が増えるのを防ぐ）
        List<string> validLines = new List<string>();
        foreach (string line in lines)
        {
            if (!string.IsNullOrWhiteSpace(line))
            {
                validLines.Add(line);
            }
        }

        if (validLines.Count == 0)
        {
            ResetMap();
            return;
        }

        rows = validLines.Count;
        cols = validLines[0].Split(',').Length;
        mapData = new string[rows, cols];

        for (int r = 0; r < rows; r++)
        {
            string[] values = validLines[r].Split(',');
            for (int c = 0; c < cols; c++)
            {
                mapData[r, c] = (c < values.Length) ? values[c].Trim() : "0";
            }
        }
        Repaint();
    }
}