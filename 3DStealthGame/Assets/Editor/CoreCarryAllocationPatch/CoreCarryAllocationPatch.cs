#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEngine;

/// <summary>送付された版にだけ、受信とアニメーションの不要なメモリ確保削減を適用する。</summary>
[InitializeOnLoad]
public static class CoreCarryAllocationPatch
{
    private const string PackageName = "com.endel.nativewebsocket";
    private const string NativeRelative = "WebSocket/WebSocket.cs";
    private const string PayloadRoot = "Assets/Editor/CoreCarryAllocationPatch/Payload/";
    private const string PlayerRelative = "Assets/Scripts/Masataka/Player/PlayerController.cs";
    private const string NativeBefore = "0929e4aad1eaebda7b3d253ef45b9a914c680adff3d1a52fc94bf7e3cafb4bc2";
    private const string NativeAfter = "07c1a8e794f011b2e01b6a3ee67bf309ba0addc83ba348d15daa4de955b33fcc";
    private const string PlayerBefore = "f8ad38fc6ddc9ec0fd9f0909e6cac66b1c95d34cb909bf45ebd7b8beac828c58";
    private const string PlayerAfter = "42e4cc6eb031cea0d82dc9d319ce7cbbd7fb49276406d78e57393478a62b686b";
    private static bool applying;
    private static string ProjectRoot => Directory.GetParent(Application.dataPath).FullName;
    private static string EmbeddedRoot => Path.Combine(ProjectRoot, "Packages", PackageName);
    private static string BackupRoot => Path.Combine(ProjectRoot, "CoreCarryBackups", "AllocationPatch");
    private static string StateFile => Path.Combine(BackupRoot, "state.json");
    private static string DisabledKey => "CoreCarry.AllocationPatch.Disabled." + Hash(ProjectRoot);

    [Serializable] private sealed class SavedEntry
    {
        public string key, target, backup, beforeHash, afterHash;
    }
    [Serializable] private sealed class SavedState { public SavedEntry[] entries; }

    private sealed class Change
    {
        internal SavedEntry Saved;
        internal string Source, Replacement;
    }

    static CoreCarryAllocationPatch() { EditorApplication.delayCall += AutoApply; }

    private static void AutoApply()
    {
        if (EditorPrefs.GetBool(DisabledKey, false) || EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        { EditorApplication.delayCall += AutoApply; return; }
        ApplyCore();
    }

    [MenuItem("Tools/CORE CARRY/メモリ確保の軽量化を適用")]
    public static void Apply()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        { Debug.LogWarning("[AllocationPatch] Unityの再生を止めてから実行してください。"); return; }
        EditorPrefs.SetBool(DisabledKey, false);
        ApplyCore();
    }

    private static string ResolvePackageRoot()
    {
        if (Directory.Exists(EmbeddedRoot)) return EmbeddedRoot;
        foreach (var package in UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages())
            if (package.name == PackageName) return package.resolvedPath;
        throw new InvalidOperationException("NativeWebSocketが見つかりません。パッケージ読込後にToolsメニューから実行してください。");
    }

    private static Change Prepare(string key, string source, string target, string payload, string before, string after)
    {
        if (!File.Exists(source)) throw new InvalidOperationException("対象ファイルがありません: " + source);
        string current = Hash(Normalize(File.ReadAllText(source)));
        if (current != before && current != after)
            throw new InvalidOperationException("送付された版と内容が違うため、2ファイルとも上書きを中止しました。確認が必要: " + source);
        string payloadPath = Path.Combine(ProjectRoot, PayloadRoot, payload);
        if (!File.Exists(payloadPath)) throw new InvalidOperationException("同梱データがありません: " + payloadPath);
        string replacement = Normalize(File.ReadAllText(payloadPath));
        if (Hash(replacement) != after) throw new InvalidOperationException("同梱データの照合に失敗しました: " + payload);
        return new Change {
            Source = source, Replacement = replacement,
            Saved = new SavedEntry { key = key, target = target, beforeHash = before, afterHash = after }
        };
    }

    private static void ApplyCore()
    {
        if (applying) return;
        applying = true;
        bool editing = false, wroteState = false;
        var changed = new List<Change>();
        try
        {
            string packageRoot = ResolvePackageRoot();
            var native = Prepare("native", Path.Combine(packageRoot, NativeRelative), Path.Combine(EmbeddedRoot, NativeRelative),
                "WebSocket.cs.bytes", NativeBefore, NativeAfter);
            string playerPath = Path.Combine(ProjectRoot, PlayerRelative);
            var player = Prepare("player", playerPath, playerPath, "PlayerController.cs.bytes", PlayerBefore, PlayerAfter);
            bool nativeDone = Hash(Normalize(File.ReadAllText(native.Source))) == NativeAfter;
            bool playerDone = Hash(Normalize(File.ReadAllText(player.Source))) == PlayerAfter;
            if (nativeDone && playerDone)
            { Debug.Log("[AllocationPatch] 2ファイルとも適用済みです。追加の書換はありません。"); return; }
            if (nativeDone != playerDone)
                throw new InvalidOperationException("2ファイルの一方だけが適用済みです。現在のファイルを確認するまで追加の上書きを止めました。");

            string backup = Path.Combine(BackupRoot, DateTime.Now.ToString("yyyyMMdd_HHmmss_fff"));
            Directory.CreateDirectory(backup);
            var entries = new[] { native, player };
            foreach (var entry in entries)
            {
                entry.Saved.backup = Path.Combine(backup, entry.Saved.key + ".cs.original");
                File.Copy(entry.Source, entry.Saved.backup, false);
                if (Hash(Normalize(File.ReadAllText(entry.Saved.backup))) != entry.Saved.beforeHash)
                    throw new InvalidOperationException("バックアップの照合に失敗しました。");
            }

            bool embed = !SamePath(packageRoot, EmbeddedRoot);
            if (embed)
            {
                // PackageCacheの原本は変更しない。コピーを完成させてからプロジェクトへ配置。
                string staging = Path.Combine(backup, "StagedPackage");
                CopyDirectory(packageRoot, staging);
                if (!File.Exists(Path.Combine(staging, "package.json"))) throw new InvalidOperationException("package.jsonがありません。");
                Directory.Move(staging, EmbeddedRoot);
            }
            AssetDatabase.StartAssetEditing(); editing = true;
            foreach (var entry in entries)
            {
                changed.Add(entry);
                Write(entry.Saved.target, entry.Replacement);
                if (Hash(Normalize(File.ReadAllText(entry.Saved.target))) != entry.Saved.afterHash)
                    throw new InvalidOperationException("適用後の照合に失敗しました: " + entry.Saved.target);
            }
            File.WriteAllText(StateFile, JsonUtility.ToJson(new SavedState { entries = new[] { native.Saved, player.Saved } }, true), new UTF8Encoding(false));
            wroteState = true;
            AssetDatabase.StopAssetEditing(); editing = false;
            if (embed) Client.Resolve();
            AssetDatabase.Refresh();
            Debug.Log("[AllocationPatch] 2ファイルに適用しました。受信待ち修正は維持しています。\n" +
                "変更: 受信作業バッファ・受信リスト・Animator情報の再利用\nバックアップ: " + backup);
        }
        catch (Exception e)
        {
            if (!wroteState)
            {
                foreach (var entry in changed)
                {
                    try { Write(entry.Saved.target, File.ReadAllText(entry.Saved.backup)); }
                    catch (Exception restoreError) { Debug.LogError("[AllocationPatch] 復元に失敗: " + restoreError.Message + " / 元ファイル: " + entry.Saved.backup); }
                }
            }
            Debug.LogError("[AllocationPatch] 適用を完了できませんでした: " + e.Message);
        }
        finally
        {
            if (editing) AssetDatabase.StopAssetEditing();
            applying = false;
        }
    }

    [MenuItem("Tools/CORE CARRY/メモリ確保の軽量化だけを戻す")]
    public static void Undo()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        { Debug.LogWarning("[AllocationPatch] Unityの再生を止めてから実行してください。"); return; }
        bool editing = false;
        try
        {
            if (!File.Exists(StateFile)) throw new InvalidOperationException("このプロジェクトの適用記録がありません。");
            var state = JsonUtility.FromJson<SavedState>(File.ReadAllText(StateFile));
            if (state == null || state.entries == null || state.entries.Length != 2)
                throw new InvalidOperationException("適用記録を確認できません。");
            foreach (var entry in state.entries)
            {
                string expected = entry.key == "native" ? Path.Combine(EmbeddedRoot, NativeRelative) :
                    entry.key == "player" ? Path.Combine(ProjectRoot, PlayerRelative) : null;
                string before = entry.key == "native" ? NativeBefore : PlayerBefore;
                string after = entry.key == "native" ? NativeAfter : PlayerAfter;
                if (expected == null || !SamePath(entry.target, expected) || entry.beforeHash != before || entry.afterHash != after ||
                    !Path.GetFullPath(entry.backup).StartsWith(Path.GetFullPath(BackupRoot) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                    !File.Exists(entry.target) || !File.Exists(entry.backup) || Hash(Normalize(File.ReadAllText(entry.backup))) != before)
                    throw new InvalidOperationException("復元するファイルを照合できません。");
                string current = Hash(Normalize(File.ReadAllText(entry.target)));
                if (current != before && current != after)
                    throw new InvalidOperationException("適用後に別の編集があります。変更を失わないよう復元を止めました: " + entry.target);
            }
            EditorPrefs.SetBool(DisabledKey, true);
            AssetDatabase.StartAssetEditing(); editing = true;
            foreach (var entry in state.entries) Write(entry.target, File.ReadAllText(entry.backup));
            AssetDatabase.StopAssetEditing(); editing = false;
            AssetDatabase.Refresh();
            Debug.Log("[AllocationPatch] 今回の軽量化だけ戻しました。以前のConfigureAwait(false)の受信修正は残っています。");
        }
        catch (Exception e) { Debug.LogError("[AllocationPatch] 復元できませんでした: " + e.Message); }
        finally { if (editing) AssetDatabase.StopAssetEditing(); }
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (string file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), false);
        foreach (string directory in Directory.GetDirectories(source)) CopyDirectory(directory, Path.Combine(destination, Path.GetFileName(directory)));
    }
    private static void Write(string path, string text)
    {
        if (File.Exists(path)) File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
        File.WriteAllText(path, text, new UTF8Encoding(false));
    }
    private static bool SamePath(string a, string b) => string.Equals(Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
        Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
    private static string Normalize(string text) => text.TrimStart('\uFEFF').Replace("\r\n", "\n").Replace("\r", "\n");
    private static string Hash(string text)
    {
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "").ToLowerInvariant();
    }
}
#endif
