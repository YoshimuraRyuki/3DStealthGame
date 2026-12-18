using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class CsvMapLoader : MonoBehaviour
{
    [Header("CSVファイル")]
    public string fileName = "map_easy"; // Resources/map.csv

    public static string selectedStageFileName = "";

    // 読み込んだマップを保存する二次元配列
    private string[,] map;

    /// <summary>
    /// int型の二次元配列を返す関数
    /// </summary>
    /// <returns></returns>
    public string[,] Generate()
    {
        // タイトルで指定されていればそちらを優先、なければインスペクターのファイルネームを使う
        string targetFile = string.IsNullOrEmpty(selectedStageFileName) ? fileName : selectedStageFileName;

        // CSVファイルを読み込む
        TextAsset csvFile = Resources.Load<TextAsset>(targetFile);

        if (csvFile == null)
        {
            Debug.LogError("CSVファイルが見つからない: " + targetFile);
            return null;
        }

        // 行ごとに改行
        string[] lines = csvFile.text.Split('\n');

        // マップサイズ決定
        int height = lines.Length;
        int width = lines[0].Split(',').Length;

        // 配列の作成
        map = new string[width, height];

        // CSVを1マスずつ読む
        for (int y = 0; y < height; y++)
        {
            string line = lines[y].Trim();             // 改行や空白を削除
            if (string.IsNullOrEmpty(line)) continue;  // 空白をスキップ
            string[] values = line.Split(',');         // カンマで分割

            // 数値に変換
            for (int x = 0; x < width; x++)
            {
                string value = "0";

                if (x < values.Length)
                {
                    value = values[x].Trim();
                }

                map[x, height - 1 - y] = value;
            }
        }
        return map;
    }
}
