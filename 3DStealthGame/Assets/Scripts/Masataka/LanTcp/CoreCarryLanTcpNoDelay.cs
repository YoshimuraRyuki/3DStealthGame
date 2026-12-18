using System;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using UnityEngine;
using UnityEngine.InputSystem;
using TcpSocket = System.Net.Sockets.Socket;

/// <summary>既存LAN接続のTCP_NODELAYだけを変更。入力・位置・通信内容には触れない。</summary>
[DisallowMultipleComponent, RequireComponent(typeof(WebSocketClient))]
public sealed class CoreCarryLanTcpNoDelay : MonoBehaviour
{
    [Header("LANの小さい送信を待たせない")]
    [SerializeField] private bool lowLatencyTcp = true;
    [Tooltip("exeでもF7でON/元の設定を比較できます。")]
    [SerializeField] private bool allowF7Comparison = true;

    private WebSocketClient client;
    private NativeWebSocket.WebSocket observed;
    private TcpSocket tcp;
    private bool attempted, originalNoDelay, changed, lastRequested;
    private string status = "LAN TCP: 接続待ち";
    private GUIStyle style;

    private void OnEnable()
    {
        client = GetComponent<WebSocketClient>();
        observed = null;
        attempted = false;
    }

    private void Update()
    {
        if (client == null || !client.isActiveAndEnabled)
        { Release(); observed = null; attempted = false; return; }
        if (allowF7Comparison && Application.isFocused && Keyboard.current != null && Keyboard.current.f7Key.wasPressedThisFrame)
        {
            lowLatencyTcp = !lowLatencyTcp;
            if (tcp == null) Debug.Log("[LanTcp] 次のLAN接続で " + (lowLatencyTcp ? "ON" : "元の設定") + " を使用します。");
        }
        NativeWebSocket.WebSocket current = client.CoreCarrySocketForLanTcp;
        if (!ReferenceEquals(current, observed))
        {
            Release();
            observed = current;
            attempted = false;
        }
        if (current == null || current.State != NativeWebSocket.WebSocketState.Open)
        { Release(); attempted = false; status = "LAN TCP: 接続待ち"; return; }
        if (!attempted)
        {
            attempted = true;
            if (client.serverMode != WebSocketClient.ServerMode.LocalNetwork && client.serverMode != WebSocketClient.ServerMode.LocalHost)
            { status = "LAN TCP: LAN/LocalHost接続だけに適用"; return; }
            string reason;
            if (!TryResolveSocket(current, out tcp, out reason))
            { Warn("内部Socketを取得できないため設定は変更していません: " + reason); return; }
            try
            {
                var remote = tcp.RemoteEndPoint as IPEndPoint;
                if (remote == null || !IsLanAddress(remote.Address))
                { tcp = null; status = "LAN TCP: LAN以外の接続は変更しません"; return; }
                originalNoDelay = tcp.NoDelay;
                lastRequested = !lowLatencyTcp;
            }
            catch (Exception error) { tcp = null; Warn(error.Message); return; }
        }
        if (tcp != null && lastRequested != lowLatencyTcp) ApplyRequested();
    }

    private void ApplyRequested()
    {
        lastRequested = lowLatencyTcp;
        try
        {
            bool requested = lowLatencyTcp || originalNoDelay;
            if (tcp.NoDelay != requested)
            {
                // Mark ownership before the setter/readback so failure can still restore our change.
                changed = true;
                tcp.NoDelay = requested;
            }
            bool actual = tcp.NoDelay;
            changed = actual != originalNoDelay;
            status = "LAN TCP: " + (lowLatencyTcp ? "ON" : "元の設定") +
                " / NoDelay=" + actual + " / 元=" + originalNoDelay + " / F7で比較";
            Debug.Log("[LanTcp] mode=" + (lowLatencyTcp ? "ON" : "ORIGINAL") +
                " originalNoDelay=" + originalNoDelay + " currentNoDelay=" + actual +
                " remote=" + tcp.RemoteEndPoint +
                (originalNoDelay ? " （元からONのため、この設定では改善差は出ません）" : ""));
        }
        catch (Exception error)
        {
            Restore();
            tcp = null;
            Warn("設定を確認できませんでした: " + error.Message);
        }
    }

    private void Restore()
    {
        if (tcp != null && changed)
            try { tcp.NoDelay = originalNoDelay; }
            catch (Exception error) { Debug.LogWarning("[LanTcp] 元の設定への復元を確認できません（切断済みの可能性があります）: " + error.Message); }
        changed = false;
    }
    private void Release()
    {
        Restore();
        tcp = null;
    }
    private void OnDisable() { Release(); observed = null; attempted = false; }
    private void OnDestroy() { Release(); }
    private void Warn(string message)
    {
        status = "LAN TCP: 未適用（Player.logを確認）";
        Debug.LogWarning("[LanTcp] " + message, this);
    }

    // Exact field route verified in the uploaded Unity 2022.3 Mono assemblies.
    // Reflection is used once per connection; it is never part of Send/Receive.
    public static bool TryResolveSocket(object native, out TcpSocket socket, out string reason)
    {
        socket = null;
        reason = "";
        try
        {
            object clientSocket = ReadField(native, "m_Socket");
            object handle = ReadField(clientSocket, "_innerWebSocket");
            object managed = ReadField(handle, "_webSocket");
            object stream = ReadField(managed, "_stream");
            socket = ReadField(stream, "_streamSocket") as TcpSocket;
            if (socket == null || socket.SocketType != SocketType.Stream || socket.ProtocolType != ProtocolType.Tcp)
            { socket = null; reason = "対象のTCP Socketがありません"; return false; }
            return true;
        }
        catch (Exception error) { socket = null; reason = error.Message; return false; }
    }

    private static object ReadField(object owner, string name)
    {
        if (owner == null) throw new InvalidOperationException(name + " の親オブジェクトがありません");
        for (Type type = owner.GetType(); type != null; type = type.BaseType)
        {
            FieldInfo field = type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
            if (field != null) return field.GetValue(owner);
        }
        throw new NotSupportedException(owner.GetType().FullName + "." + name + " がありません");
    }

    public static bool IsLanAddress(IPAddress address)
    {
        if (address == null) return false;
        if (IPAddress.IsLoopback(address)) return true;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        byte[] b = address.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
            (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
    }

    private void OnGUI()
    {
        if (client == null || !client.showNetworkPerformance) return;
        if (style == null)
        {
            style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleLeft, fontSize = 14,
                padding = new RectOffset(10, 10, 2, 2) };
            style.normal.textColor = Color.white;
        }
        GUI.Box(new Rect(12, 270, Mathf.Min(900, Mathf.Max(200, Screen.width - 24)), 32), status, style);
    }
}
