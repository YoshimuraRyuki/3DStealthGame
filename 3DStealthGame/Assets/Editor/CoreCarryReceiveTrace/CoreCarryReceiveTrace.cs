#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>前回の軽量化済み受信コードへ、計測だけを追加。異なる版は上書きしない。</summary>
[InitializeOnLoad]
public static class CoreCarryReceiveTrace
{
    private const string PackageName = "com.endel.nativewebsocket";
    private const string Relative = "WebSocket/WebSocket.cs";
    private const string Payload = "Assets/Editor/CoreCarryReceiveTrace/Payload/WebSocket.cs.bytes";
    private const string Before = "07c1a8e794f011b2e01b6a3ee67bf309ba0addc83ba348d15daa4de955b33fcc";
    private const string After = "8ae573f12989b3fe5891241ab98dd84a09183976fbb489fbc73747046a00bf5d";
    private static string Root => Directory.GetParent(Application.dataPath).FullName;
    private static string Embedded => Path.Combine(Root, "Packages", PackageName);
    private static string Backups => Path.Combine(Root, "CoreCarryBackups", "ReceiveTrace");
    private static string StateFile => Path.Combine(Backups, "state.json");
    private static string DisabledKey => "CoreCarry.ReceiveTrace.Disabled." + Hash(Root);
    private static string AllocationDisabledKey => "CoreCarry.AllocationPatch.Disabled." + Hash(Root);
    private static bool applying;
    [Serializable] private sealed class State
    {
        public string target, backup, beforeHash, afterHash;
        public bool allocationToolPresent, previousAllocationDisabled;
    }

    static CoreCarryReceiveTrace()
    {
        // Also handle a project reopened or copied after this diagnostic was installed.
        // All InitializeOnLoad constructors run before the delayed old installer callbacks.
        try
        {
            string native = Path.Combine(Embedded, Relative);
            if (File.Exists(native) && Hash(Normalize(File.ReadAllText(native))) == After &&
                File.Exists(Path.Combine(Root, "Assets/Editor/CoreCarryAllocationPatch/CoreCarryAllocationPatch.cs")))
                EditorPrefs.SetBool(AllocationDisabledKey, true);
        }
        catch (Exception error) { Debug.LogWarning("[ReceiveTrace] 旧自動適用の確認を保留: " + error.Message); }
        EditorApplication.delayCall += AutoApply;
    }
    private static void AutoApply()
    {
        if (EditorPrefs.GetBool(DisabledKey, false) || EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        { EditorApplication.delayCall += AutoApply; return; }
        ApplyCore();
    }

    [MenuItem("Tools/CORE CARRY/受信区間診断/適用")]
    public static void Apply()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("[ReceiveTrace] Unityの再生を止めてください。"); return; }
        EditorPrefs.SetBool(DisabledKey, false);
        ApplyCore();
    }

    private static string ResolvePackage()
    {
        if (Directory.Exists(Embedded)) return Embedded;
        foreach (var p in UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages())
            if (p.name == PackageName) return p.resolvedPath;
        throw new InvalidOperationException("NativeWebSocketがありません。パッケージ読込後にToolsから再実行してください。");
    }

    private static void ApplyCore()
    {
        if (applying) return;
        applying = true;
        State state = null;
        bool changed = false, preferenceChanged = false, committed = false;
        try
        {
            string package = ResolvePackage();
            string source = Path.Combine(package, Relative);
            string current = Normalize(File.ReadAllText(source));
            string currentHash = Hash(current);
            if (currentHash == After) { Debug.Log("[ReceiveTrace] 受信区間の計測は適用済みです。"); return; }
            if (currentHash != Before)
                throw new InvalidOperationException("受信コードが想定した軽量化済みの版と違うため、上書きを停止しました: " + source);
            string payload = Normalize(File.ReadAllText(Path.Combine(Root, Payload)));
            if (Hash(payload) != After) throw new InvalidOperationException("同梱コードの照合に失敗しました。");
            string folder = Path.Combine(Backups, DateTime.Now.ToString("yyyyMMdd_HHmmss_fff"));
            Directory.CreateDirectory(folder);
            state = new State {
                target = Path.Combine(Embedded, Relative), backup = Path.Combine(folder, "WebSocket.cs.original"),
                beforeHash = Before, afterHash = After,
                allocationToolPresent = File.Exists(Path.Combine(Root, "Assets/Editor/CoreCarryAllocationPatch/CoreCarryAllocationPatch.cs")),
                previousAllocationDisabled = EditorPrefs.GetBool(AllocationDisabledKey, false)
            };
            File.Copy(source, state.backup, false);
            if (Hash(Normalize(File.ReadAllText(state.backup))) != Before) throw new InvalidOperationException("元コードのバックアップ照合に失敗しました。");
            // The old installer knows its original two hashes only. Suspend its reapplication,
            // while keeping every allocation reduction in the actual runtime source intact.
            if (state.allocationToolPresent)
            { EditorPrefs.SetBool(AllocationDisabledKey, true); preferenceChanged = true; }
            if (!Same(package, Embedded))
            {
                string stage = Path.Combine(folder, "StagedPackage");
                CopyDirectory(package, stage);
                Write(Path.Combine(stage, Relative), payload);
                if (!File.Exists(Path.Combine(stage, "package.json"))) throw new InvalidOperationException("パッケージのコピーを確認できません。");
                Directory.Move(stage, Embedded);
                changed = true;
            }
            else { changed = true; Write(state.target, payload); }
            if (Hash(Normalize(File.ReadAllText(state.target))) != After) throw new InvalidOperationException("適用後の照合に失敗しました。");
            File.WriteAllText(StateFile, JsonUtility.ToJson(state, true), new UTF8Encoding(false));
            committed = true;
            Debug.Log("[ReceiveTrace] 受信区間の計測を適用しました。移動・物理・補間・同期周期は変更していません。\nバックアップ: " + state.backup);
            AssetDatabase.Refresh();
            UnityEditor.PackageManager.Client.Resolve();
        }
        catch (Exception error)
        {
            if (!committed && state != null)
            {
                if (changed)
                    try { RestoreFile(state.backup, state.target); }
                    catch (Exception restore) { Debug.LogError("[ReceiveTrace] 元コードの復元を確認してください: " + state.backup + " / " + restore.Message); }
                if (preferenceChanged) EditorPrefs.SetBool(AllocationDisabledKey, state.previousAllocationDisabled);
            }
            Debug.LogError("[ReceiveTrace] 適用できませんでした: " + error.Message);
        }
        finally { applying = false; }
    }

    [MenuItem("Tools/CORE CARRY/受信区間診断/診断追加だけ戻す")]
    public static void Undo()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("[ReceiveTrace] Unityの再生を止めてください。"); return; }
        try
        {
            State state = JsonUtility.FromJson<State>(File.ReadAllText(StateFile));
            if (state == null || !Same(state.target, Path.Combine(Embedded, Relative)) ||
                !Path.GetFullPath(state.backup).StartsWith(Path.GetFullPath(Backups) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                state.beforeHash != Before || state.afterHash != After || Hash(Normalize(File.ReadAllText(state.backup))) != Before)
                throw new InvalidOperationException("バックアップの場所または内容を確認できません。");
            string current = Hash(Normalize(File.ReadAllText(state.target)));
            if (current != Before && current != After)
                throw new InvalidOperationException("適用後に別の編集があるため、変更を失わないよう復元を止めました。");
            EditorPrefs.SetBool(DisabledKey, true);
            RestoreFile(state.backup, state.target);
            if (Hash(Normalize(File.ReadAllText(state.target))) != Before) throw new InvalidOperationException("復元後の照合に失敗しました。");
            if (state.allocationToolPresent) EditorPrefs.SetBool(AllocationDisabledKey, state.previousAllocationDisabled);
            Debug.Log("[ReceiveTrace] 診断追加だけ戻しました。前の受信修正とメモリ軽量化は残っています。");
            AssetDatabase.Refresh();
        }
        catch (Exception error) { Debug.LogError("[ReceiveTrace] 復元できませんでした: " + error.Message); }
    }

    [MenuItem("Tools/CORE CARRY/受信区間診断/計測と配送の自己チェック")]
    public static void Check()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("[ReceiveTrace] Unityの再生を止めてください。"); return; }
        try
        {
            Type type = typeof(NativeWebSocket.WebSocket);
            var enable = type.GetMethod("CoreCarrySetReceiveTiming");
            var take = type.GetMethod("CoreCarryTakeReceiveTiming");
            var note = type.GetMethod("CoreCarryRecordEnqueueInsideLock", BindingFlags.NonPublic | BindingFlags.Instance);
            var queue = type.GetField("m_MessageList", BindingFlags.NonPublic | BindingFlags.Instance);
            if (enable == null || take == null || note == null || queue == null)
                throw new InvalidOperationException("計測コードのコンパイル完了後に実行してください。");
            // Constructor only: never Connect(), never a real game socket.
            var socket = new NativeWebSocket.WebSocket("ws://127.0.0.1:1");
            enable.Invoke(socket, new object[] { true });
            var packet = new byte[] { 7, 11, 19 };
            var pending = (List<byte[]>)queue.GetValue(socket);
            pending.Add(packet); note.Invoke(socket, new object[] { (long)packet.Length, 0L });
            int received = 0;
            socket.OnMessage += data => { if (!ReferenceEquals(data, packet)) throw new InvalidOperationException("配送内容または所有権が変化しました。"); received++; };
            socket.DispatchMessageQueue();
            string report = (string)take.Invoke(socket, null);
            if (received != 1 || !report.Contains("messages=1 ") || !report.Contains("batchMax=1 ") || !report.Contains("pending=0 "))
                throw new InvalidOperationException("配送または計測値の確認に失敗しました: " + report);
            enable.Invoke(socket, new object[] { false });
            if ((string)take.Invoke(socket, null) != "enabled=0") throw new InvalidOperationException("計測OFFの確認に失敗しました。");
            Debug.Log("[ReceiveTrace] 配送・元データの参照保持・計測・OFF切替の自己チェック OK（ネット接続なし）。");
        }
        catch (Exception error) { Debug.LogError("[ReceiveTrace] 自己チェック失敗: " + error.GetBaseException().Message); }
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (string file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), false);
        foreach (string folder in Directory.GetDirectories(source)) CopyDirectory(folder, Path.Combine(destination, Path.GetFileName(folder)));
    }
    private static void RestoreFile(string backup, string target)
    {
        if (File.Exists(target)) File.SetAttributes(target, File.GetAttributes(target) & ~FileAttributes.ReadOnly);
        File.Copy(backup, target, true);
    }
    private static void Write(string path, string text)
    {
        if (File.Exists(path)) File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
        File.WriteAllText(path, text, new UTF8Encoding(false));
    }
    private static bool Same(string a, string b) => string.Equals(Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
        Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
    private static string Normalize(string s) => s.TrimStart('\uFEFF').Replace("\r\n", "\n").Replace("\r", "\n");
    private static string Hash(string text)
    {
        using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "").ToLowerInvariant();
    }
}
#endif
