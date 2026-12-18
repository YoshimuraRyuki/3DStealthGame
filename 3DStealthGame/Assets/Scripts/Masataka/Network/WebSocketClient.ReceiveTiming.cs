using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.InputSystem;

public partial class WebSocketClient
{
    #region 受信区間の診断のみ（移動・同期・入力の待ち時間は変更しない）

    [Header("受信区間の診断：F10でPlayer.logへ記録")]
    [SerializeField] private bool collectNativeReceiveTiming = true;
    private NativeWebSocket.WebSocket rxTimingSocket;
    private MethodInfo rxTimingEnable, rxTimingTake;
    private bool rxTimingActive, rxTimingWarned;
    private double rxTimingNextLog, rxTimingLastFrame, rxTimingFrameMax;

    // The shipped DLL has no existing WebSocketClient.LateUpdate.
    // Reflection keeps the project compilable before the editor installer patches the package.
    private void LateUpdate()
    {
        if (!ReferenceEquals(rxTimingSocket, websocket))
        {
            SwitchReceiveTiming(false);
            rxTimingSocket = websocket;
            rxTimingEnable = rxTimingTake = null;
            rxTimingWarned = false;
            if (rxTimingSocket != null)
            {
                Type type = rxTimingSocket.GetType();
                rxTimingEnable = type.GetMethod("CoreCarrySetReceiveTiming", BindingFlags.Public | BindingFlags.Instance);
                rxTimingTake = type.GetMethod("CoreCarryTakeReceiveTiming", BindingFlags.Public | BindingFlags.Instance);
            }
        }
        bool wanted = collectNativeReceiveTiming && isGameSceneLoaded &&
            rxTimingSocket != null && rxTimingSocket.State == NativeWebSocket.WebSocketState.Open;
        if (rxTimingEnable == null || rxTimingTake == null)
        {
            if (wanted && !rxTimingWarned)
            {
                rxTimingWarned = true;
                Debug.LogWarning("[NativeRx] 受信区間の診断コードは未適用です。UnityのTools > CORE CARRY > 受信区間診断 > 適用を確認してください。");
            }
            return;
        }
        if (wanted != rxTimingActive) SwitchReceiveTiming(wanted);
        if (!rxTimingActive) return;
        double frameNow = PerfNow;
        if (rxTimingLastFrame > 0) rxTimingFrameMax = Math.Max(rxTimingFrameMax, (frameNow - rxTimingLastFrame) * 1000.0);
        rxTimingLastFrame = frameNow;
        bool requested = Keyboard.current != null && Keyboard.current.f10Key.wasPressedThisFrame;
        if (!requested && (!logNetworkPerformance || PerfNow < rxTimingNextLog)) return;
        rxTimingNextLog = PerfNow + 5.0;
        try
        {
            string text = rxTimingTake.Invoke(rxTimingSocket, null) as string;
            string role = IsHostPlayer() ? "HOST" : IsGuestPlayer() ? "GUEST" : "LOBBY";
            Debug.Log("[NativeRx] " + role + " utc=" + DateTime.UtcNow.ToString("O") + " " + text +
                " mainFrameMax=" + rxTimingFrameMax.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + "ms");
            rxTimingFrameMax = 0;
        }
        catch (Exception error)
        {
            if (!rxTimingWarned) { rxTimingWarned = true; Debug.LogWarning("[NativeRx] 診断の読出し失敗: " + error.GetBaseException().Message); }
            SwitchReceiveTiming(false);
        }
    }

    private void SwitchReceiveTiming(bool enabled)
    {
        if (rxTimingSocket == null || rxTimingEnable == null) { rxTimingActive = false; return; }
        try
        {
            rxTimingEnable.Invoke(rxTimingSocket, new object[] { enabled });
            rxTimingActive = enabled;
            rxTimingNextLog = PerfNow + 5.0;
            rxTimingLastFrame = rxTimingFrameMax = 0;
            if (enabled) Debug.Log("[NativeRx] 受信区間の計測開始。F10または5秒ごとのログへ記録します。");
        }
        catch (Exception error)
        {
            rxTimingActive = false;
            if (!rxTimingWarned) { rxTimingWarned = true; Debug.LogWarning("[NativeRx] 診断の切替失敗: " + error.GetBaseException().Message); }
        }
    }
    #endregion
}
