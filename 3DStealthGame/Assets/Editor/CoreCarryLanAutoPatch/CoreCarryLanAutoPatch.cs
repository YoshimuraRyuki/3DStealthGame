#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>接続処理の必要箇所だけを変更。既存の軽量化・Inspector・移動処理を保持。</summary>
[InitializeOnLoad]
public static class CoreCarryLanAutoPatch
{
    private const string ConnectionPath = "Assets/Scripts/Masataka/Network/WebSocketClient.Connection.cs";
    private const string MenuPath = "Assets/Scripts/Masataka/UI/CoreCarryMenu/CoreCarryMenuUI.cs";
    private const string PlanPath = "Assets/Editor/CoreCarryLanAutoPatch/lan-patches.json.bytes";
    private const string PlanHash = "fa92f8ff5c8dd479fc15a5d5e080ed8b55fbf15387ad48957b071bd92e354de1";
    private static string Root => Directory.GetParent(Application.dataPath).FullName;
    private static string BackupRoot => Path.Combine(Root, "CoreCarryBackups", "LanAutoConnect");
    private static string StatePath => Path.Combine(BackupRoot, "state.json");
    private static string DisabledKey => "CoreCarry.LanAutoPatch.Disabled." + Hash(Root);
    private static bool applying;

    [Serializable] private sealed class Rule { public string before, after; }
    [Serializable] private sealed class FilePlan { public string target, marker; public Rule[] rules; }
    [Serializable] private sealed class Plan { public FilePlan[] files; }
    [Serializable] private sealed class SavedFile { public string target, backup, beforeHash, afterHash; }
    [Serializable] private sealed class State { public SavedFile[] files; }
    private sealed class Change { internal string Text; internal SavedFile Saved; }

    static CoreCarryLanAutoPatch() { EditorApplication.delayCall += AutoApply; }
    private static void AutoApply()
    {
        if (EditorPrefs.GetBool(DisabledKey, false) || EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        { EditorApplication.delayCall += AutoApply; return; }
        ApplyCore();
    }

    [MenuItem("Tools/CORE CARRY/LAN自動接続を適用")]
    public static void Apply()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        { Debug.LogWarning("[LanAutoPatch] Unityの再生を止めてから実行してください。"); return; }
        EditorPrefs.SetBool(DisabledKey, false);
        ApplyCore();
    }

    private static void ApplyCore()
    {
        if (applying) return;
        applying = true;
        bool editing = false, committed = false;
        var writes = new List<Change>();
        try
        {
            CheckProtocol();
            string planText = Normalize(File.ReadAllText(Path.Combine(Root, PlanPath)));
            if (Hash(planText) != PlanHash) throw new InvalidOperationException("同梱された差分データの照合に失敗しました。");
            Plan plan = JsonUtility.FromJson<Plan>(planText);
            if (plan == null || plan.files == null || plan.files.Length != 2) throw new InvalidOperationException("差分データを確認できません。");
            var paths = new HashSet<string>(StringComparer.Ordinal);
            var changes = new List<Change>();
            int already = 0;
            foreach (FilePlan file in plan.files)
            {
                if ((file.target != ConnectionPath && file.target != MenuPath) || !paths.Add(file.target))
                    throw new InvalidOperationException("対象ファイルの指定を確認できません。");
                string target = Path.Combine(Root, file.target);
                if (!File.Exists(target)) throw new InvalidOperationException("対象ファイルがありません: " + target);
                string before = Normalize(File.ReadAllText(target));
                if (before.Contains(file.marker)) { already++; continue; }
                string after = before;
                foreach (Rule rule in file.rules)
                {
                    string oldText = Normalize(rule.before), newText = Normalize(rule.after);
                    int index = after.IndexOf(oldText, StringComparison.Ordinal);
                    if (oldText.Length == 0 || index < 0 || after.IndexOf(oldText, index + oldText.Length, StringComparison.Ordinal) >= 0)
                        throw new InvalidOperationException("想定した変更箇所が一意に見つからないため、上書きを止めました: " + file.target);
                    after = after.Substring(0, index) + newText + after.Substring(index + oldText.Length);
                }
                if (!after.Contains(file.marker)) throw new InvalidOperationException("差分の作成に失敗しました。");
                changes.Add(new Change { Text = after, Saved = new SavedFile {
                    target = target, beforeHash = Hash(before), afterHash = Hash(after) } });
            }
            if (already == 2) { Debug.Log("[LanAutoPatch] 2ファイルとも適用済みです。"); return; }
            if (already != 0) throw new InvalidOperationException("一方のファイルだけ適用済みです。現在の2ファイルを確認するまで上書きを止めました。");
            string backup = Path.Combine(BackupRoot, DateTime.Now.ToString("yyyyMMdd_HHmmss_fff"));
            Directory.CreateDirectory(backup);
            foreach (Change change in changes)
            {
                change.Saved.backup = Path.Combine(backup, Path.GetFileName(change.Saved.target) + ".original");
                File.Copy(change.Saved.target, change.Saved.backup, false);
                if (Hash(Normalize(File.ReadAllText(change.Saved.backup))) != change.Saved.beforeHash)
                    throw new InvalidOperationException("バックアップの照合に失敗しました。");
            }
            AssetDatabase.StartAssetEditing(); editing = true;
            foreach (Change change in changes)
            {
                writes.Add(change);
                Write(change.Saved.target, change.Text);
                if (Hash(Normalize(File.ReadAllText(change.Saved.target))) != change.Saved.afterHash)
                    throw new InvalidOperationException("適用後の照合に失敗しました。");
            }
            File.WriteAllText(StatePath, JsonUtility.ToJson(new State { files = changes.ConvertAll(c => c.Saved).ToArray() }, true), new UTF8Encoding(false));
            committed = true;
            AssetDatabase.StopAssetEditing(); editing = false;
            AssetDatabase.Refresh();
            Debug.Log("[LanAutoPatch] 接続処理2ファイルへ適用しました。\nバックアップ: " + backup +
                "\nWebSocketClientのServer ModeはLocalNetworkを使用してください。");
        }
        catch (Exception e)
        {
            if (!committed)
                foreach (Change change in writes)
                    try { Restore(change.Saved); }
                    catch (Exception error) { Debug.LogError("[LanAutoPatch] 復元に失敗: " + error.Message + " / 元ファイル: " + change.Saved.backup); }
            Debug.LogError("[LanAutoPatch] 適用を完了できませんでした: " + e.Message);
        }
        finally { if (editing) AssetDatabase.StopAssetEditing(); applying = false; }
    }

    [MenuItem("Tools/CORE CARRY/LAN自動接続だけを戻す")]
    public static void Undo()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        { Debug.LogWarning("[LanAutoPatch] Unityの再生を止めてから実行してください。"); return; }
        bool editing = false;
        try
        {
            State state = JsonUtility.FromJson<State>(File.ReadAllText(StatePath));
            if (state == null || state.files == null || state.files.Length != 2) throw new InvalidOperationException("適用記録がありません。");
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (SavedFile file in state.files)
            {
                string target = Path.GetFullPath(file.target);
                if ((!Same(target, Path.Combine(Root, ConnectionPath)) && !Same(target, Path.Combine(Root, MenuPath))) || !seen.Add(target) ||
                    !Path.GetFullPath(file.backup).StartsWith(Path.GetFullPath(BackupRoot) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                    !File.Exists(file.backup) || !File.Exists(target) || Hash(Normalize(File.ReadAllText(file.backup))) != file.beforeHash)
                    throw new InvalidOperationException("復元対象の照合に失敗しました。");
                string current = Hash(Normalize(File.ReadAllText(target)));
                if (current != file.afterHash && current != file.beforeHash)
                    throw new InvalidOperationException("適用後に別の編集があります。変更を失わないよう復元を止めました: " + file.target);
            }
            EditorPrefs.SetBool(DisabledKey, true);
            AssetDatabase.StartAssetEditing(); editing = true;
            foreach (SavedFile file in state.files) Restore(file);
            AssetDatabase.StopAssetEditing(); editing = false;
            AssetDatabase.Refresh();
            Debug.Log("[LanAutoPatch] 接続方法を元へ戻しました。受信修正・メモリ確保の軽量化は維持しています。");
        }
        catch (Exception e) { Debug.LogError("[LanAutoPatch] 復元できませんでした: " + e.Message); }
        finally { if (editing) AssetDatabase.StopAssetEditing(); }
    }

    [MenuItem("Tools/CORE CARRY/LAN自動接続の自己チェック")]
    public static void CheckProtocol()
    {
        const string nonce = "00112233445566778899aabbccddeeff";
        const string first = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", second = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        var sender = new IPEndPoint(IPAddress.Parse("10.22.3.118"), 48081);
        CoreCarryLanDiscovery.Announcement record;
        string reply = "YDA_THREAD_SERVER_V1 " + nonce + " 8080 " + first;
        Require(CoreCarryLanDiscovery.TryParseReply(reply, nonce, sender, out record) && record.Url == "http://10.22.3.118:8080", "従来のGo応答");
        Require(!CoreCarryLanDiscovery.TryParseReply(reply, second, sender, out record), "別の検索への応答を除外");
        Require(!CoreCarryLanDiscovery.TryParseReply(reply, nonce, new IPEndPoint(IPAddress.Parse("8.8.8.8"), 48081), out record), "LAN外の応答を除外");
        Require(!CoreCarryLanDiscovery.TryParseReply(reply, nonce, new IPEndPoint(sender.Address, 8080), out record), "別ポートの応答を除外");
        Require(!CoreCarryLanDiscovery.TryParseReply(reply.Replace("8080", "65536"), nonce, sender, out record), "不正なHTTPポートを除外");
        Require(CoreCarryLanDiscovery.TryParseReply(reply + " YDA-SERVER", nonce, new IPEndPoint(sender.Address, 48082), out record) && record.HostName == "YDA-SERVER", "PC名付きの補助応答");
        var records = new List<CoreCarryLanDiscovery.Announcement> {
            new CoreCarryLanDiscovery.Announcement { Url = "http://10.0.0.1:8080", Instance = first, HostName = "PC-A" },
            new CoreCarryLanDiscovery.Announcement { Url = "http://10.0.0.2:8080", Instance = second, HostName = "PC-B" }
        };
        Require(CoreCarryLanDiscovery.GroupServers(records).Count == 2, "別サーバーを区別");
        records.Add(new CoreCarryLanDiscovery.Announcement { Url = "http://10.0.0.1:8080", Instance = second, HostName = "PC-A" });
        Require(CoreCarryLanDiscovery.GroupServers(records).Count == 1, "同じサーバーの別応答を統合");
        string url, host;
        Require(CoreCarryLanDiscovery.TryServerSetting("YDA-SERVER", 8080, out url, out host) &&
            string.Equals(url, "http://yda-server:8080", StringComparison.OrdinalIgnoreCase), "PC名の既定ポート");
        Require(CoreCarryLanDiscovery.TryServerSetting("10.22.3.118:8080", 8080, out url, out host) && url == "http://10.22.3.118:8080", "明示したIPv4とポート");
        Require(CoreCarryLanDiscovery.TryServerSetting("wss://example.com", 8080, out url, out host) && url == "https://example.com", "HTTPSへの変換");
        Require(!CoreCarryLanDiscovery.TryServerSetting("http://user:pass@example.com", 8080, out url, out host), "認証情報付きの指定を除外");
        Require(!CoreCarryLanDiscovery.TryServerSetting("PC-A/path", 8080, out url, out host), "誤ったURLパスを除外");
        Require(!CoreCarryLanDiscovery.TryServerSetting("PC-A:0", 8080, out url, out host), "不正な接続ポートを除外");
    }

    private static void Require(bool value, string label)
    { if (!value) throw new InvalidOperationException("LAN自動接続の自己チェックに失敗: " + label); }
    private static bool Same(string a, string b) => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
    private static void Write(string path, string text)
    {
        File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
        File.WriteAllText(path, text, new UTF8Encoding(false));
    }
    private static void Restore(SavedFile file)
    {
        File.SetAttributes(file.target, File.GetAttributes(file.target) & ~FileAttributes.ReadOnly);
        File.Copy(file.backup, file.target, true);
    }
    private static string Normalize(string text) => text.TrimStart('\uFEFF').Replace("\r\n", "\n").Replace("\r", "\n");
    private static string Hash(string text)
    { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "").ToLowerInvariant(); }
}
#endif
