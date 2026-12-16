using System;
using UnityEngine;
using UnityEngine.InputSystem;

public partial class WebSocketClient
{
    #region 通信・フレーム負荷の診断（ゲームの同期内容は変更しない）
    [Header("カクつき調査：F9で診断表示を切替")]
    public bool showNetworkPerformance = false;
    public bool logNetworkPerformance = true;
    private long perfBytes, perfPacketCount, perfCoopCount, perfApplied;
    private double perfApplyMax;
    private int perfFrames, perfMaxBurst, perfDispatchPackets, perfGcStart;
    private double perfStarted, perfLastFrame, perfLastCoop, perfMaxGap;
    private double perfDispatchTotal, perfDispatchMax, perfPacketMax, perfFrameMax;
    private double perfNextLog;
    private bool perfInitialized, perfActiveGame;
    private string perfDisplay = "Network diagnostics: collecting...";
    private string perfLastSummary;
    private GUIStyle perfStyle;
    private static double PerfNow => (double)System.Diagnostics.Stopwatch.GetTimestamp() /
        System.Diagnostics.Stopwatch.Frequency;
    private static double PerfMilliseconds(long start) =>
        (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 /
        System.Diagnostics.Stopwatch.Frequency;

    private void RecordReceivedPacket(long started, int bytes)
    {
        perfBytes += bytes; perfPacketCount++; perfDispatchPackets++;
        perfPacketMax = Math.Max(perfPacketMax, PerfMilliseconds(started));
    }
    private void RecordReceivedType(string type)
    {
        if (type != "coop_state") return;
        double now = PerfNow;
        if (perfLastCoop > 0) perfMaxGap = Math.Max(perfMaxGap, (now - perfLastCoop) * 1000.0);
        perfLastCoop = now; perfCoopCount++;
    }
    internal void RecordSnapshotApplication(long started)
    {
        perfApplied++; perfApplyMax = Math.Max(perfApplyMax, PerfMilliseconds(started));
    }
    private void RecordDispatch(long started)
    {
        double ms = PerfMilliseconds(started);
        perfDispatchTotal += ms; perfDispatchMax = Math.Max(perfDispatchMax, ms);
        perfMaxBurst = Math.Max(perfMaxBurst, perfDispatchPackets);
        perfDispatchPackets = 0;
    }
    private void ResetPerformanceWindow(double now)
    {
        perfStarted = now; perfFrames = 0; perfFrameMax = 0;
        perfBytes = perfPacketCount = perfCoopCount = perfApplied = 0; perfApplyMax = 0;
        perfDispatchTotal = perfDispatchMax = perfPacketMax = perfMaxGap = 0;
        perfMaxBurst = 0; perfGcStart = GC.CollectionCount(0);
        ResetInputTimingWindow();
    }
    private void UpdateNetworkPerformance()
    {
        if (Keyboard.current != null && Keyboard.current.f9Key.wasPressedThisFrame)
            showNetworkPerformance = !showNetworkPerformance;
        if (Keyboard.current != null && Keyboard.current.f10Key.wasPressedThisFrame && perfLastSummary != null)
            Debug.Log("[NetPerf] " + perfLastSummary);
        double now = PerfNow;
        if (!perfInitialized || perfActiveGame != isGameSceneLoaded)
        {
            perfInitialized = true; perfActiveGame = isGameSceneLoaded;
            perfLastFrame = now; perfLastCoop = 0; perfNextLog = now + 5;
            ResetInputTiming();
            ResetPerformanceWindow(now);
            if (logNetworkPerformance)
                Debug.Log("[NetPerf] OS=" + SystemInfo.operatingSystem + " CPU=" + SystemInfo.processorType +
                    " GPU=" + SystemInfo.graphicsDeviceName + " resolution=" + Screen.width + "x" + Screen.height +
                    " vSync=" + QualitySettings.vSyncCount + " targetFPS=" + Application.targetFrameRate);
            return;
        }
        double frameMs = (now - perfLastFrame) * 1000.0;
        perfLastFrame = now; perfFrames++; perfFrameMax = Math.Max(perfFrameMax, frameMs);
        double duration = now - perfStarted;
        if (duration < 1) return;
        string role = IsHostPlayer() ? "HOST" : IsGuestPlayer() ? "GUEST" : "LOBBY";
        perfLastSummary = string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "{0} FPS={1:F1} frameMax={2:F1}ms RX={3:F0}/s {4:F1}KiB/s coop={5:F1}/s " +
            "dispatchAvg={6:F2}ms dispatchMax={7:F2}ms callbackMax={8:F2}ms burstMax={9} " +
            "coopGapMax={10:F0}ms GC0={11} apply={12:F1}/s applyMax={13:F2}ms", role, perfFrames / duration, perfFrameMax,
            perfPacketCount / duration, perfBytes / 1024.0 / duration, perfCoopCount / duration,
            perfDispatchTotal / Math.Max(1, perfFrames), perfDispatchMax, perfPacketMax,
            perfMaxBurst, perfMaxGap, GC.CollectionCount(0) - perfGcStart, perfApplied / duration, perfApplyMax);
        perfLastSummary += " " + InputTimingSummary(duration);
        perfDisplay = perfLastSummary.Replace(" RX=", "\nRX=").Replace(" dispatchAvg=", "\ndispatchAvg=")
            .Replace(" coopGapMax=", "\ncoopGapMax=").Replace(" apply=", "\napply=").Replace(" inputTx=", "\ninputTx=").Replace(" hostStep=", "\nhostStep=") + "\nF9: hide/show | F10: write current sample to Player.log";
        if (logNetworkPerformance && now >= perfNextLog)
        { Debug.Log("[NetPerf] " + perfLastSummary); perfNextLog = now + 5; }
        ResetPerformanceWindow(now);
    }
    private void OnGUI()
    {
        if (!showNetworkPerformance) return;
        if (perfStyle == null)
        {
            perfStyle = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft,
                fontSize = 16, wordWrap = true, padding = new RectOffset(10, 10, 8, 8) };
            perfStyle.normal.textColor = Color.white;
        }
        GUI.Box(new Rect(12, 12, Mathf.Max(200, Mathf.Min(900, Screen.width - 24)), 250), perfDisplay, perfStyle);
    }
    #endregion
}
