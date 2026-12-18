using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

public partial class WebSocketClient
{
    #region LANのサーバーを接続時に自動検索（ゲーム中の同期には追加処理なし）

    [Header("LAN自動接続：LocalNetworkモードで使用")]
    [SerializeField] private bool autoDiscoverLanServer = true;
    [SerializeField, Range(.5f, 3f)] private float lanSearchSeconds = 1.25f;
    [SerializeField] private string preferredLanServerName = "";
    private string resolvedLanHttpBase, lanConnectionError = "";
    private bool lanPrepared;
    private int lanSearchGeneration;
    private CancellationTokenSource lanSearchCancellation;
    private Task<bool> lanPreparation;
    public string LanConnectionError => lanConnectionError;
    private bool UsesLanDiscovery => autoDiscoverLanServer && serverMode == ServerMode.LocalNetwork;

    [Serializable] private sealed class LanCache { public string url, hostName; }
    [Serializable] private sealed class LanRooms { public LanRoom[] rooms; }
    [Serializable] private sealed class LanRoom { public string id; public int current, max; }
    private sealed class LanMatch { internal CoreCarryLanDiscovery.Group Group; internal string Url; }

    public Task<bool> PrepareLanConnectionAsync()
    {
        if (!UsesLanDiscovery) return Task.FromResult(true);
        if (lanPrepared && !string.IsNullOrEmpty(resolvedLanHttpBase)) return Task.FromResult(true);
        if (lanPreparation != null && !lanPreparation.IsCompleted) return lanPreparation;
        var cancellation = new CancellationTokenSource();
        lanSearchCancellation = cancellation;
        int generation = ++lanSearchGeneration;
        lanPreparation = ResolveLanServerAsync(generation, cancellation);
        return lanPreparation;
    }

    private void CancelLanDiscovery()
    {
        ++lanSearchGeneration;
        lanPrepared = false;
        if (lanSearchCancellation != null) lanSearchCancellation.Cancel();
        lanPreparation = null;
    }

    private void OnDestroy() { CancelLanDiscovery(); }

    private string GetLanHttpBaseUrl()
    {
        return UsesLanDiscovery && !string.IsNullOrEmpty(resolvedLanHttpBase)
            ? resolvedLanHttpBase : "http://" + localNetworkIp + ":8080";
    }

    private string GetLanWebSocketUrl(string roomId)
    {
        var url = new UriBuilder(GetLanHttpBaseUrl());
        url.Scheme = url.Scheme == "https" ? "wss" : "ws";
        url.Path = "/ws";
        url.Query = "room_id=" + Uri.EscapeDataString(roomId ?? "") + "&name=" + Uri.EscapeDataString(playerName ?? "");
        return url.Uri.AbsoluteUri;
    }

    private string ReadLanSetting()
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith("--cc-server=", StringComparison.Ordinal)) return args[i].Substring(12).Trim();
            if (args[i] == "--cc-server" && i + 1 < args.Length) return args[i + 1].Trim();
        }
        string path = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "corecarry-server.txt");
        if (File.Exists(path))
        {
            foreach (string line in File.ReadAllLines(path))
            {
                string value = line.Trim();
                if (value.Length == 0 || value.StartsWith("#", StringComparison.Ordinal)) continue;
                return value;
            }
        }
        return preferredLanServerName ?? "";
    }

    private string LanCachePath => Path.Combine(Application.persistentDataPath, "CoreCarryLan.last.json");
    private LanCache ReadLanCache()
    {
        try { return File.Exists(LanCachePath) ? JsonUtility.FromJson<LanCache>(File.ReadAllText(LanCachePath)) : null; }
        catch (Exception e) { Debug.LogWarning("[LanAuto] 前回の接続先は使わず検索します: " + e.Message); return null; }
    }

    private async Task<bool> ResolveLanServerAsync(int generation, CancellationTokenSource cancellation)
    {
        CancellationToken token = cancellation.Token;
        try
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            throw new InvalidOperationException("LAN自動検索はWindows向けビルドで使用してください。");
#else
            lanConnectionError = "";
            SetMenuConnectionState(MenuConnectionState.Connecting, "LAN内のサーバーを探しています…");
            string setting = ReadLanSetting();
            if (string.Equals(setting, "auto", StringComparison.OrdinalIgnoreCase)) setting = "";
            string explicitUrl = null, explicitHost = null;
            if (!string.IsNullOrWhiteSpace(setting) && !CoreCarryLanDiscovery.TryServerSetting(setting, 8080, out explicitUrl, out explicitHost))
                throw new InvalidOperationException("corecarry-server.txtの接続先を確認してください。");
            LanCache cache = ReadLanCache();
            int milliseconds = (int)(Mathf.Clamp(lanSearchSeconds, .5f, 3f) * 1000f);
            Task<CoreCarryLanDiscovery.Result> search = Task.Run(() => CoreCarryLanDiscovery.Discover(milliseconds, token), token);
            // The HTTP probe prevents an unrelated program on port 8080 being selected.
            bool explicitReady = explicitUrl != null && await ProbeLanRoomsAsync(explicitUrl, token);
            CoreCarryLanDiscovery.Result replies;
            try { replies = await search; }
            catch (System.Net.Sockets.SocketException e)
            { Debug.LogWarning("[LanAuto] UDP検索を利用できません: " + e.Message); replies = new CoreCarryLanDiscovery.Result(); }
            token.ThrowIfCancellationRequested();
            var groups = CoreCarryLanDiscovery.GroupServers(replies.Servers);
            // Loopback and a NIC address can identify the same server process.
            var local = groups.FirstOrDefault(g => g.Urls.Any(u => new Uri(u).Port == 8080 && replies.LocalAddresses.Contains(new Uri(u).Host)));
            if (local == null) { local = new CoreCarryLanDiscovery.Group(); groups.Add(local); }
            local.Urls.Add("http://127.0.0.1:8080");

            if (explicitUrl != null)
            {
                if (explicitReady) return FinishLanSelection(explicitUrl, explicitHost, generation, token);
                int requestedPort = new Uri(explicitUrl).Port;
                groups = groups.Where(g => g.Urls.Any(u => new Uri(u).Port == requestedPort &&
                    (g.Names.Contains(explicitHost) || string.Equals(new Uri(u).Host, explicitHost, StringComparison.OrdinalIgnoreCase)))).ToList();
                foreach (var group in groups) group.Urls.RemoveWhere(u => new Uri(u).Port != requestedPort);
            }
            var checks = new List<Task<LanMatch>>();
            foreach (var group in groups.Take(9)) checks.Add(ProbeLanGroupAsync(group, token));
            LanMatch[] tested = await Task.WhenAll(checks);
            token.ThrowIfCancellationRequested();
            var matches = tested.Where(m => m != null).ToList();
            if (matches.Count > 1 && explicitUrl == null && cache != null && !string.IsNullOrEmpty(cache.hostName))
            {
                var preferred = matches.Where(m => m.Group.Names.Contains(cache.hostName)).ToList();
                if (preferred.Count == 1) matches = preferred;
            }
            if (matches.Count > 1)
                throw new InvalidOperationException("サーバーが複数あります。接続先PC名を指定してください。");
            if (matches.Count == 1)
            {
                var match = matches[0];
                string name = match.Group.Names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
                return FinishLanSelection(match.Url, name, generation, token);
            }
            if (explicitUrl != null)
                throw new InvalidOperationException("指定したサーバーが見つかりません。");

            // Limited fallbacks only: no subnet scan and no background polling during play.
            var fallbacks = new List<string>();
            string candidate, ignored;
            if (cache != null)
            {
                Uri old;
                if (!string.IsNullOrEmpty(cache.hostName) && Uri.TryCreate(cache.url, UriKind.Absolute, out old))
                    fallbacks.Add(new UriBuilder(old.Scheme, cache.hostName, old.Port).Uri.GetLeftPart(UriPartial.Authority));
                if (CoreCarryLanDiscovery.TryServerSetting(cache.url, 8080, out candidate, out ignored)) fallbacks.Add(candidate);
            }
            if (CoreCarryLanDiscovery.TryServerSetting(localNetworkIp, 8080, out candidate, out ignored)) fallbacks.Add(candidate);
            foreach (string url in fallbacks.Distinct(StringComparer.OrdinalIgnoreCase))
                if (await ProbeLanRoomsAsync(url, token))
                {
                    bool previous = cache != null && (string.Equals(url, cache.url, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(new Uri(url).Host, cache.hostName, StringComparison.OrdinalIgnoreCase));
                    return FinishLanSelection(url, previous ? cache.hostName : "", generation, token);
                }
            throw new InvalidOperationException("サーバー未検出。StartServer.batを確認してください。");
#endif
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception e)
        {
            if (this != null && generation == lanSearchGeneration && !token.IsCancellationRequested)
            {
                lanConnectionError = e.Message;
                SetMenuConnectionState(MenuConnectionState.Failed, lanConnectionError);
                Debug.LogWarning("[LanAuto] " + lanConnectionError);
            }
            return false;
        }
        finally
        {
            cancellation.Cancel();
            if (ReferenceEquals(lanSearchCancellation, cancellation)) lanSearchCancellation = null;
            cancellation.Dispose();
        }
    }

    private async Task<LanMatch> ProbeLanGroupAsync(CoreCarryLanDiscovery.Group group, CancellationToken token)
    {
        foreach (string url in group.Urls.OrderBy(u => new Uri(u).Host == "127.0.0.1" ? 0 : 1).ThenBy(u => u, StringComparer.Ordinal))
            if (await ProbeLanRoomsAsync(url, token)) return new LanMatch { Group = group, Url = url };
        return null;
    }

    private async Task<bool> ProbeLanRoomsAsync(string url, CancellationToken token)
    {
        using (var request = UnityWebRequest.Get(url.TrimEnd('/') + "/rooms"))
        {
            request.timeout = 2;
            request.SetRequestHeader("ngrok-skip-browser-warning", "true");
            UnityWebRequestAsyncOperation operation = request.SendWebRequest();
            while (!operation.isDone)
            {
                if (token.IsCancellationRequested || this == null) { request.Abort(); token.ThrowIfCancellationRequested(); return false; }
                await Task.Yield();
            }
            token.ThrowIfCancellationRequested();
            if (request.result != UnityWebRequest.Result.Success) return false;
            string text = request.downloadHandler.text.Trim();
            if (text.Length < 2 || text.Length > 32768 || text[0] != '[' || text[text.Length - 1] != ']') return false;
            try
            {
                var rooms = JsonUtility.FromJson<LanRooms>("{\"rooms\":" + text + "}");
                return rooms != null && rooms.rooms != null && rooms.rooms.Length > 0 && rooms.rooms.Length <= 64 &&
                    rooms.rooms.All(r => r != null && !string.IsNullOrEmpty(r.id) && r.max > 0 && r.current >= 0 && r.current <= r.max);
            }
            catch (ArgumentException) { return false; }
        }
    }

    private bool FinishLanSelection(string url, string hostName, int generation, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (this == null || generation != lanSearchGeneration || !UsesLanDiscovery) return false;
        resolvedLanHttpBase = url.TrimEnd('/');
        lanPrepared = true;
        if (string.IsNullOrEmpty(hostName) || Uri.CheckHostName(hostName) != UriHostNameType.Dns) hostName = "";
        try
        {
            Directory.CreateDirectory(Application.persistentDataPath);
            File.WriteAllText(LanCachePath, JsonUtility.ToJson(new LanCache { url = resolvedLanHttpBase, hostName = hostName ?? "" }));
        }
        catch (Exception e) { Debug.LogWarning("[LanAuto] 前回接続先を保存できませんでした: " + e.Message); }
        SetMenuConnectionState(MenuConnectionState.Connecting, "サーバーが見つかりました。入室しています…");
        Debug.Log("[LanAuto] 接続先を確定: " + resolvedLanHttpBase + (string.IsNullOrEmpty(hostName) ? "" : " / PC=" + hostName));
        return true;
    }

    #endregion
}
