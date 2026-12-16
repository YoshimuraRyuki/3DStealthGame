#if UNITY_EDITOR
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEngine;

/// <summary>受け取った版のNativeWebSocketだけに適用。キャッシュは編集せず、プロジェクト内に埋め込む。</summary>
[InitializeOnLoad]
public static class CoreCarryNativeReceivePatch
{
    private const string PackageName = "com.endel.nativewebsocket";
    private const string SourceRelative = "WebSocket/WebSocket.cs";
    private const string Marker = "CORE_CARRY_RECEIVE_NO_CONTEXT_WAIT_V1";
    private const string BeforeHash = "78425ba9cf25e1d62e9b30285d416e148680a2a6d722eb75a94531f23e3709b8";
    private const string AfterHash = "0929e4aad1eaebda7b3d253ef45b9a914c680adff3d1a52fc94bf7e3cafb4bc2";
    private static string ProjectRoot => Directory.GetParent(Application.dataPath).FullName;
    private static string BackupsRoot => Path.Combine(ProjectRoot, "CoreCarryBackups", "NativeReceivePatch");
    private static string StateFile => Path.Combine(BackupsRoot, "state.json");
    private static string DisabledKey => "CoreCarry.NativeReceivePatch.Disabled." + Hash(ProjectRoot);
    private static bool applying;

    [Serializable] private sealed class PatchState
    {
        public string originalFile, targetFile, originalHash, patchedHash;
    }
    static CoreCarryNativeReceivePatch() { EditorApplication.delayCall += AutoApply; }
    private static void AutoApply()
    {
        if (EditorPrefs.GetBool(DisabledKey, false) || EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        { EditorApplication.delayCall += AutoApply; return; }
        ApplyCore();
    }
    [MenuItem("Tools/CORE CARRY/通信受信の待ちを修正")]
    public static void Apply()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        { Debug.LogWarning("[NativeReceive] 再生を止めてから適用してください。"); return; }
        EditorPrefs.SetBool(DisabledKey, false); ApplyCore();
    }
    private static void ApplyCore()
    {
        if (applying) return;
        applying = true;
        try
        {
            string embeddedRoot = Path.Combine(ProjectRoot, "Packages", PackageName);
            string packageRoot = null;
            if (Directory.Exists(embeddedRoot)) packageRoot = embeddedRoot;
            else
            {
                var packages = UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages();
                if (packages != null)
                    foreach (var package in packages)
                        if (package.name == PackageName) { packageRoot = package.resolvedPath; break; }
            }
            if (string.IsNullOrEmpty(packageRoot))
            { Debug.LogWarning("[NativeReceive] NativeWebSocketが見つかりません。パッケージ読込後、Toolsメニューから再実行してください。"); return; }
            string source = Path.Combine(packageRoot, SourceRelative);
            if (!File.Exists(source)) throw new InvalidOperationException("対象ファイルが見つかりません: " + source);
            string original = Normalize(File.ReadAllText(source));
            if (Hash(original) == AfterHash) return;
            if (original.Contains(Marker))
            { Debug.Log("[NativeReceive] 受信修正は適用済みです。追加の編集は行いません。"); return; }
            if (Hash(original) != BeforeHash)
                throw new InvalidOperationException("送付されたWebSocket.csと内容が違うため、上書きを停止しました。" + source);
            string patched = Transform(original);
            if (Hash(patched) != AfterHash) throw new InvalidOperationException("変換結果の確認に失敗しました。");

            string backup = Path.Combine(BackupsRoot, DateTime.Now.ToString("yyyyMMdd_HHmmss_fff"));
            Directory.CreateDirectory(backup);
            string backupSource = Path.Combine(backup, "WebSocket.cs.original");
            File.Copy(source, backupSource, false);
            bool needsEmbedding = !SamePath(packageRoot, embeddedRoot);
            if (needsEmbedding)
            {
                // 完成したコピーを一度に配置し、コピー途中のパッケージをUnityへ読み込ませない。
                string stage = Path.Combine(backup, "StagedPackage");
                CopyDirectory(packageRoot, stage);
                WriteSource(Path.Combine(stage, SourceRelative), patched);
                if (!File.Exists(Path.Combine(stage, "package.json")))
                    throw new InvalidOperationException("コピー先にpackage.jsonがありません。");
                Directory.Move(stage, embeddedRoot);
            }
            else WriteSource(source, patched);

            string target = Path.Combine(embeddedRoot, SourceRelative);
            var state = new PatchState { originalFile = backupSource, targetFile = target,
                originalHash = BeforeHash, patchedHash = AfterHash };
            File.WriteAllText(StateFile, JsonUtility.ToJson(state, true), new UTF8Encoding(false));
            Debug.Log("[NativeReceive] 適用しました。ゲームの移動・物理・糸・コアは変更していません。\n" +
                "対象: " + target + "\n元ファイル: " + backupSource);
            RefreshPackages();
        }
        catch (Exception e) { Debug.LogError("[NativeReceive] 適用できませんでした: " + e.Message); }
        finally { applying = false; }
    }
    [MenuItem("Tools/CORE CARRY/通信受信修正を戻す")]
    public static void Undo()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        { Debug.LogWarning("[NativeReceive] 再生を止めてから戻してください。"); return; }
        try
        {
            if (!File.Exists(StateFile)) throw new InvalidOperationException("このプロジェクトの適用記録がありません。");
            var state = JsonUtility.FromJson<PatchState>(File.ReadAllText(StateFile));
            string expected = Path.Combine(ProjectRoot, "Packages", PackageName, SourceRelative);
            if (state == null || !SamePath(state.targetFile, expected) || !File.Exists(state.originalFile) || !File.Exists(expected))
                throw new InvalidOperationException("元ファイルまたは適用先を確認できません。");
            if (Hash(Normalize(File.ReadAllText(state.originalFile))) != BeforeHash)
                throw new InvalidOperationException("バックアップ内容が一致しません。");
            string current = Normalize(File.ReadAllText(expected));
            if (Hash(current) != AfterHash && Hash(current) != BeforeHash)
                throw new InvalidOperationException("適用後に別の編集があります。変更を失わないよう復元を停止しました。");
            EditorPrefs.SetBool(DisabledKey, true);
            SetWritable(expected);
            File.Copy(state.originalFile, expected, true);
            SetWritable(expected);
            Debug.Log("[NativeReceive] 受信コードを元に戻しました。自動再適用は停止しています。\n" +
                "ほかの編集を消さないため、埋め込みパッケージのフォルダは残します。");
            RefreshPackages();
        }
        catch (Exception e) { Debug.LogError("[NativeReceive] 復元できませんでした: " + e.Message); }
    }
    private static void RefreshPackages()
    {
        // 埋め込みパッケージを登録。manifest.jsonの接続先や他パッケージの指定は編集しない。
        UnityEditor.PackageManager.Client.Resolve();
        AssetDatabase.Refresh();
    }
    private static string Normalize(string text) => text.TrimStart('\uFEFF').Replace("\r\n", "\n");
    private static bool SamePath(string a, string b) => !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) &&
        string.Equals(Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar),
            Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
    private static string Hash(string text)
    {
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "").ToLowerInvariant();
    }
    private static void SetWritable(string file)
    { File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly); }
    private static void WriteSource(string file, string text)
    {
        SetWritable(file); File.WriteAllText(file, text, new UTF8Encoding(false));
    }
    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (string file in Directory.GetFiles(source))
        {
            string destination = Path.Combine(target, Path.GetFileName(file));
            File.Copy(file, destination, false); SetWritable(destination);
        }
        foreach (string directory in Directory.GetDirectories(source))
        {
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("リンク先を含むパッケージは自動コピーしません: " + directory);
            CopyDirectory(directory, Path.Combine(target, Path.GetFileName(directory)));
        }
    }
    internal static string Transform(string text)
    {
        const string oldAwait = "result = await m_Socket.ReceiveAsync(buffer, m_CancellationToken);";
        const string newAwait = "// CORE_CARRY_RECEIVE_NO_CONTEXT_WAIT_V1\n                            result = await m_Socket.ReceiveAsync(buffer, m_CancellationToken).ConfigureAwait(false);";
        const string oldDispatch = @"        public void DispatchMessageQueue()
        {
            if (m_MessageList.Count == 0)
            {
                return;
            }

            List<byte[]> messageListCopy;

            lock (IncomingMessageLock)
            {
                messageListCopy = new List<byte[]>(m_MessageList);";
        const string newDispatch = @"        public void DispatchMessageQueue()
        {
            List<byte[]> messageListCopy;

            lock (IncomingMessageLock)
            {
                if (m_MessageList.Count == 0)
                {
                    return;
                }
                messageListCopy = new List<byte[]>(m_MessageList);";
        text = Normalize(text);
        string beforeDispatch = Normalize(oldDispatch), afterDispatch = Normalize(newDispatch);
        if (text.Split(new[] { oldAwait }, StringSplitOptions.None).Length != 2 ||
            text.Split(new[] { beforeDispatch }, StringSplitOptions.None).Length != 2)
            throw new InvalidOperationException("対象の受信処理が一致しません。");
        return text.Replace(oldAwait, newAwait).Replace(beforeDispatch, afterDispatch);
    }
}
#endif
