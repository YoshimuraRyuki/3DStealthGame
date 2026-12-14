using System;
using System.Threading.Tasks;
using UnityEngine;

public partial class WebSocketClient
{
    public enum MenuConnectionState { Disconnected, Connecting, Connected, Failed }
    public MenuConnectionState MenuState { get; private set; }
    public string MenuConnectionMessage { get; private set; } = "";
    public bool MenuLobbyJoined => IsSocketOpen && !string.IsNullOrEmpty(myId);
    public event Action MenuConnectionChanged;
    private int menuConnectVersion;

    private void SetMenuConnectionState(MenuConnectionState state, string message)
    { MenuState = state; MenuConnectionMessage = message; MenuConnectionChanged?.Invoke(); }

    /// <summary>接続・入室完了前の準備通知や多重押下をUIから防ぐためのAPI。</summary>
    public async Task<bool> SendMenuReadyAsync()
    {
        if (!MenuLobbyJoined) return false;
        try
        {
            await SendTextIfConnectedAsync(SendMessageBuilder.Ready(new Vector3(0f, 1f, 0f)));
            return MenuLobbyJoined;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Menu] 準備完了の送信に失敗: " + e.Message);
            SetMenuConnectionState(MenuConnectionState.Failed, "送信できませんでした。再接続してください。");
            return false;
        }
    }
}
