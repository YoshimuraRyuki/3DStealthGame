#if UNITY_EDITOR
using System;
using System.Net;
using System.Net.Sockets;
using UnityEditor;
using UnityEngine;

public static class CoreCarryLanTcpChecks
{
    private sealed class Native { public object m_Socket; }
    private sealed class Client { public object _innerWebSocket; }
    private sealed class Handle { public object _webSocket; }
    private sealed class Managed { public object _stream; }
    private sealed class Stream { public object _streamSocket; }

    [MenuItem("Tools/CORE CARRY/LAN TCPの自己チェック（外部接続なし）")]
    public static void Check()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("[LanTcp] Unityの再生を止めてください。"); return; }
        try
        {
            foreach (string ip in new[] { "127.0.0.1", "10.22.3.118", "172.16.0.1", "172.31.255.254", "192.168.137.1", "169.254.0.2", "::1" })
                Require(CoreCarryLanTcpNoDelay.IsLanAddress(IPAddress.Parse(ip)), "LAN判定: " + ip);
            foreach (string ip in new[] { "172.15.0.1", "172.32.0.1", "8.8.8.8", "0.0.0.0" })
                Require(!CoreCarryLanTcpNoDelay.IsLanAddress(IPAddress.Parse(ip)), "LAN外判定: " + ip);
            Socket resolved; string reason;
            Require(!CoreCarryLanTcpNoDelay.TryResolveSocket(null, out resolved, out reason), "空の接続を受け入れています。");
            // Create an unconnected OS socket only. No Bind, Listen, Connect, Send or Receive.
            using (var tcp = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
            {
                var graph = new Native { m_Socket = new Client { _innerWebSocket = new Handle {
                    _webSocket = new Managed { _stream = new Stream { _streamSocket = tcp } } } } };
                Require(CoreCarryLanTcpNoDelay.TryResolveSocket(graph, out resolved, out reason) && ReferenceEquals(resolved, tcp), reason);
                bool original = tcp.NoDelay;
                tcp.NoDelay = true;
                Require(tcp.NoDelay, "NoDelay=ONを確認できません。");
                tcp.NoDelay = original;
                Require(tcp.NoDelay == original, "元の設定へ復元できません。");
            }
            Debug.Log("[LanTcp] Socketの取得・LAN範囲・NoDelay切替と復元の自己チェック OK（外部接続なし）。");
        }
        catch (Exception error) { Debug.LogError("[LanTcp] 自己チェック失敗: " + error.Message); }
    }
    private static void Require(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }
}
#endif
