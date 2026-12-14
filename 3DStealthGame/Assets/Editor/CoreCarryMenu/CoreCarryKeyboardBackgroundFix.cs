#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>旧グリッドに付いていた背景Imageを、独立して編集できる兄弟オブジェクトへ移す。</summary>
[InitializeOnLoad]
public static class CoreCarryKeyboardBackgroundFix
{
    private const string PathToTitle = "Assets/Scenes/Masataka/Title.unity";
    private static bool scheduled, busy;
    static CoreCarryKeyboardBackgroundFix()
    {
        EditorSceneManager.sceneSaved += scene => { if (!busy && scene.path == PathToTitle) Schedule(); };
        EditorSceneManager.sceneOpened += (scene, mode) => { if (!busy && scene.path == PathToTitle) Schedule(); };
        Schedule();
    }
    private static void Schedule()
    { if (scheduled || busy) return; scheduled = true; EditorApplication.delayCall += Run; }
    private static void Run()
    {
        scheduled = false;
        if (EditorApplication.isPlayingOrWillChangePlaymode || !File.Exists(PathToTitle)) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating) { Schedule(); return; }
        Scene active = SceneManager.GetActiveScene(), scene = SceneManager.GetSceneByPath(PathToTitle);
        bool opened = !scene.IsValid() || !scene.isLoaded;
        if (!opened && scene.isDirty)
        { Debug.Log("[Menu] キーボード背景を分離する前に、TitleをCtrl+Sで保存してください。"); return; }
        busy = true; bool success = false;
        try
        {
            if (opened) scene = EditorSceneManager.OpenScene(PathToTitle, OpenSceneMode.Additive);
            var ui = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<CoreCarryMenuUI>(true)).FirstOrDefault();
            if (ui != null && ui.keyboardGrid != null && ui.keyboardGrid.IsChildOf(ui.transform))
            {
                RectTransform grid = ui.keyboardGrid;
                Transform parent = grid.parent;
                // 一度移したら、ユーザーが編集したサイズや位置を上書きしない。
                if (parent.Find("KeyboardBackground") == null)
                {
                    string backupDir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.dataPath), "CoreCarryMenu_Backup", "BeforeKeyboardPanelSplit");
                    Directory.CreateDirectory(backupDir);
                    string backup = System.IO.Path.Combine(backupDir, "Title.unity");
                    if (!File.Exists(backup)) File.Copy(PathToTitle, backup);
                    if (File.Exists(PathToTitle + ".meta") && !File.Exists(backup + ".meta")) File.Copy(PathToTitle + ".meta", backup + ".meta");
                    SceneManager.SetActiveScene(scene);
                    var go = new GameObject("KeyboardBackground", typeof(RectTransform), typeof(Image));
                    var rect = go.GetComponent<RectTransform>(); rect.SetParent(parent, false);
                    rect.SetSiblingIndex(grid.GetSiblingIndex());
                    rect.anchorMin = grid.anchorMin; rect.anchorMax = grid.anchorMax; rect.pivot = grid.pivot;
                    rect.localRotation = grid.localRotation; rect.localScale = grid.localScale;
                    // 左右40、上下24。背景だけを拡張し、グリッドには一切触らない。
                    Vector2 padding = new Vector2(40f, 24f);
                    rect.sizeDelta = grid.sizeDelta + padding * 2f;
                    rect.anchoredPosition = grid.anchoredPosition + new Vector2((grid.pivot.x * 2f - 1f) * padding.x, (grid.pivot.y * 2f - 1f) * padding.y);
                    var image = go.GetComponent<Image>(); var original = grid.GetComponent<Image>();
                    if (original != null)
                    {
                        image.sprite = original.sprite; image.type = original.type; image.color = original.color;
                        image.material = original.material; image.preserveAspect = original.preserveAspect;
                        original.enabled = false;
                    }
                    else image.color = new Color(.08f, .1f, .18f, .75f);
                    image.raycastTarget = false;
                    EditorSceneManager.MarkSceneDirty(scene);
                    if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Titleシーンを保存できませんでした。");
                    Debug.Log("[Menu] 背景をKeyboardBackgroundに分離しました。RectTransformで背景だけの位置・幅・高さを編集できます。", go);
                }
            }
            success = true;
        }
        catch (Exception e) { Debug.LogError("[Menu] キーボード背景の分離に失敗しました。\n" + e); }
        finally
        {
            if (active.IsValid() && active.isLoaded) SceneManager.SetActiveScene(active);
            if (opened && success && scene.IsValid()) EditorSceneManager.CloseScene(scene, true);
            busy = false;
        }
    }
}
#endif
