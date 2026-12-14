#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>v1の再生時生成UIを、編集可能なシーン内UIへ一度だけ移行する。</summary>
[InitializeOnLoad]
public static class CoreCarryMenuSceneBaker
{
    private static bool queued, busy, refreshFonts;
    private static readonly string[] Paths = {
        "Assets/Scenes/Masataka/Title.unity", "Assets/Scenes/Masataka/Result.unity"
    };
    static CoreCarryMenuSceneBaker()
    {
        EditorSceneManager.sceneSaved += OnSceneSaved;
        EditorSceneManager.sceneOpened += OnSceneOpened;
        Queue();
    }
    private static void OnSceneSaved(Scene scene) { if (!busy && Paths.Contains(scene.path)) Queue(); }
    private static void OnSceneOpened(Scene scene, OpenSceneMode mode) { if (!busy && Paths.Contains(scene.path)) Queue(); }
    public static void Queue(bool fontsChanged = false)
    {
        refreshFonts |= fontsChanged;
        if (queued || busy) return;
        queued = true; EditorApplication.delayCall += Process;
    }
    private static void Process()
    {
        queued = false;
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating) { Queue(refreshFonts); return; }
        busy = true;
        Scene active = SceneManager.GetActiveScene();
        try
        {
            foreach (string path in Paths)
            {
                if (!File.Exists(path)) continue;
                Scene scene = SceneManager.GetSceneByPath(path);
                bool opened = !scene.IsValid() || !scene.isLoaded;
                if (!opened && scene.isDirty)
                {
                    Debug.Log("[Menu] " + path + " は未保存です。Ctrl+Sで保存すると、新UIへの移行を続行します。");
                    continue;
                }
                if (opened) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                bool success = false;
                try
                {
                    SceneManager.SetActiveScene(scene);
                    var ui = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<CoreCarryMenuUI>(true)).FirstOrDefault();
                    if (ui != null && ui.AuthoredUiVersion < 2) Migrate(ui);
                    else if (ui != null && refreshFonts)
                    { ui.RefreshAuthoredFonts(); EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); }
                    success = true;
                }
                catch (Exception e)
                { Debug.LogError("[Menu] UIのシーン保存を完了できませんでした。バックアップはプロジェクト直下のCoreCarryMenu_Backupです。\n" + e); }
                finally
                {
                    if (active.IsValid() && active.isLoaded) SceneManager.SetActiveScene(active);
                    // 失敗時は変更中のシーンを開いたままにし、勝手に破棄しない。
                    if (opened && success) EditorSceneManager.CloseScene(scene, true);
                }
            }
        }
        finally { busy = false; refreshFonts = false; }
    }
    public static void Migrate(CoreCarryMenuUI ui)
    {
        if (ui == null || Application.isPlaying || ui.AuthoredUiVersion >= 2) return;
        Scene scene = ui.gameObject.scene;
        if (!scene.IsValid() || string.IsNullOrEmpty(scene.path)) throw new InvalidOperationException("保存済みのTitle/Resultで実行してください。");
        string backupRoot = Path.Combine(Path.GetDirectoryName(Application.dataPath), "CoreCarryMenu_Backup", "BeforeAuthoredUI");
        Directory.CreateDirectory(backupRoot);
        string backup = Path.Combine(backupRoot, Path.GetFileName(scene.path));
        if (!File.Exists(backup)) File.Copy(scene.path, backup);
        if (File.Exists(scene.path + ".meta") && !File.Exists(backup + ".meta")) File.Copy(scene.path + ".meta", backup + ".meta");
        if (!ui.AuthorSceneUI()) return;
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene)) throw new IOException("シーンを保存できませんでした。");
        Debug.Log("[Menu] " + scene.name + "：新UIをシーンに保存しました。旧タイトル表示を整理しました。", ui);
    }
}

public sealed class CoreCarryMenuFontImportWatcher : AssetPostprocessor
{
    private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
    {
        if (imported.Any(path => path.EndsWith("Makinas-4-Flat.otf", StringComparison.OrdinalIgnoreCase)))
            CoreCarryMenuSceneBaker.Queue(true);
    }
}

[CustomEditor(typeof(CoreCarryMenuUI))]
public sealed class CoreCarryMenuUIEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        var ui = (CoreCarryMenuUI)target;
        EditorGUILayout.Space();
        if (Application.isPlaying) return;
        if (ui.AuthoredUiVersion < 2)
        {
            EditorGUILayout.HelpBox("新UIをシーンに保存します。旧タイトル表示を削除し、F8用のルーム選択だけを内部に残します。移行前のシーンを自動バックアップします。", MessageType.Info);
            if (GUILayout.Button("新UIをシーンに保存")) CoreCarryMenuSceneBaker.Migrate(ui);
        }
        else EditorGUILayout.HelpBox("新UIはシーンに保存済みです。HierarchyのCoreCarryMenuCanvas以下を編集できます。Title / NameEntry / Readyの表示を切り替えて各画面を確認してください。", MessageType.Info);
    }
}
#endif
