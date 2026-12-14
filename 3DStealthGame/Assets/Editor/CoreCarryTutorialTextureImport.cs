using UnityEditor;
using UnityEngine;

/// <summary>チュートリアル2枚だけの取り込み時の変形を防ぐ。他の画像には触れない。</summary>
[InitializeOnLoad]
public sealed class CoreCarryTutorialTextureImport : AssetPostprocessor
{
    private static readonly string[] TutorialGuids =
    {
        "29ed63db0b4d686439161a8983b89808",
        "8f4e19134e48db646b6f90482f5e27a8"
    };

    static CoreCarryTutorialTextureImport()
    {
        EditorApplication.delayCall += RepairExisting;
    }

    private static bool IsTutorial(string path)
    {
        string guid = AssetDatabase.AssetPathToGUID(path);
        foreach (string target in TutorialGuids)
            if (guid == target) return true;
        // 空欄時のResources読み込み先にも対応。
        string normalized = path;
        string stem = System.IO.Path.ChangeExtension(normalized, null);
        return stem.EndsWith("/Resources/Masataka/Tutorial/IntroHeart", System.StringComparison.Ordinal) ||
               stem.EndsWith("/Resources/Masataka/Tutorial/IntroEnemy", System.StringComparison.Ordinal);
    }

    private void OnPreprocessTexture()
    {
        if (IsTutorial(assetPath)) Configure((TextureImporter)assetImporter);
    }

    private static bool Configure(TextureImporter importer)
    {
        bool changed = importer.npotScale != TextureImporterNPOTScale.None || importer.mipmapEnabled;
        // 各辺を2の累乗へ丸めると元画像の縦横比が変わってしまう。
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.mipmapEnabled = false;
        return changed;
    }

    private static void RepairExisting()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
        {
            EditorApplication.delayCall += RepairExisting;
            return;
        }
        foreach (string guid in TutorialGuids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            Repair(path);
        }
        foreach (string name in new[] { "IntroHeart", "IntroEnemy" })
            foreach (string guid in AssetDatabase.FindAssets(name + " t:Texture2D"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (IsTutorial(path)) Repair(path);
            }
    }

    private static void Repair(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        var importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer == null || !Configure(importer)) return;
        importer.SaveAndReimport();
        Debug.Log("[Intro] チュートリアル画像の縦横比を保持する設定に修正: " + path);
    }
}
