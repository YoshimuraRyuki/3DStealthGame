public partial class WebSocketClient
{
    // Read-only access to this game's existing connection, used by the TCP option component.
    internal NativeWebSocket.WebSocket CoreCarrySocketForLanTcp => websocket;
}
