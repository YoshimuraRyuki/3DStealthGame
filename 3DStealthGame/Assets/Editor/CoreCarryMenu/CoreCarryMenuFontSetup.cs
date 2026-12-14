#if UNITY_EDITOR
using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// フォントデータをZIPで二次配布しないため、ユーザーのUnity上で公式から直接取得する。
/// 既にあるフォントには触れず、今回の専用Resourcesフォルダにだけ保存する。
/// </summary>
[InitializeOnLoad]
public static class CoreCarryMenuFontSetup
{
    private const string Destination = "Assets/Resources/CoreCarryMenu/Fonts/Makinas-4-Flat.otf";
    private const string Address = "https://moji-waku.com/download/makinas4.zip";
    private const string SettingsPath = "Assets/Resources/CoreCarryMenu/MenuSettings.asset";
    private static UnityWebRequest request;
    private static UnityWebRequestAsyncOperation operation;
    private static string status = "";
    public static string Status => status;

    static CoreCarryMenuFontSetup() { EditorApplication.delayCall += AutoInstall; AssemblyReloadEvents.beforeAssemblyReload += Stop; }
    private static void AutoInstall()
    {
        if (Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode || !File.Exists(SettingsPath)) return;
        if (File.Exists(Destination) || SessionState.GetBool("CoreCarryMenu.FontAttempted", false)) return;
        Begin();
    }
    public static void Begin()
    {
        if (request != null || File.Exists(Destination)) return;
        SessionState.SetBool("CoreCarryMenu.FontAttempted", true);
        status = "マキナス4を公式配布元から取得しています…";
        request = UnityWebRequest.Get(Address); request.timeout = 25;
        operation = request.SendWebRequest(); EditorApplication.update += Poll;
    }
    private static void Poll()
    {
        if (operation == null || !operation.isDone) return;
        EditorApplication.update -= Poll;
        try
        {
            if (request.result != UnityWebRequest.Result.Success) throw new IOException(request.error);
            byte[] bytes = request.downloadHandler.data;
            if (bytes == null || bytes.Length > 20000000) throw new IOException("配布ファイルのサイズを確認できません");
            using (var stream = new MemoryStream(bytes))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                ZipArchiveEntry font = null;
                foreach (var entry in zip.Entries)
                    if (Path.GetFileName(entry.FullName).Equals("Makinas-4-Flat.otf", StringComparison.OrdinalIgnoreCase)) { font = entry; break; }
                if (font == null || font.Length > 12000000) throw new IOException("配布ZIP内に対象フォントがありません");
                Directory.CreateDirectory(Path.GetDirectoryName(Destination));
                string temporary = Destination + ".download";
                using (var input = font.Open()) using (var output = File.Create(temporary)) input.CopyTo(output);
                if (!File.Exists(Destination)) File.Move(temporary, Destination); else File.Delete(temporary);
            }
            File.WriteAllText("Assets/Resources/CoreCarryMenu/Fonts/OfficialSource.txt",
                "マキナス4 Flat / もじワク研究\n公式配布: https://moji-waku.com/makinas/\n使用許諾: https://moji-waku.com/mj_work_license/\nフォントデータの単体での再配布は禁止されています。\n");
            AssetDatabase.ImportAsset(Destination, ImportAssetOptions.ForceSynchronousImport);
            AssetDatabase.Refresh();
            status = "マキナス4 Flatの取得が完了しました。";
            Debug.Log("[Menu] " + status);
        }
        catch (Exception e)
        {
            status = "フォントの自動取得に失敗しました。公式サイトからMakinas-4-Flat.otfを取得し、" + Destination + " に配置してください。";
            Debug.LogWarning("[Menu] " + status + " 詳細: " + e.Message);
        }
        finally { Stop(); }
    }
    private static void Stop()
    {
        EditorApplication.update -= Poll;
        if (request != null) { request.Abort(); request.Dispose(); request = null; }
        operation = null;
    }
}

[CustomEditor(typeof(CoreCarryMenuSettings))]
public sealed class CoreCarryMenuSettingsEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        EditorGUILayout.Space();
        EditorGUILayout.HelpBox("マキナスはユーザーのUnity上で公式から取得します。未取得の場合のみ既存DotGothic16で表示します。", MessageType.Info);
        if (!string.IsNullOrEmpty(CoreCarryMenuFontSetup.Status)) EditorGUILayout.LabelField(CoreCarryMenuFontSetup.Status, EditorStyles.wordWrappedLabel);
        if (GUILayout.Button("公式からマキナス4を取得")) CoreCarryMenuFontSetup.Begin();
    }
}
#endif
