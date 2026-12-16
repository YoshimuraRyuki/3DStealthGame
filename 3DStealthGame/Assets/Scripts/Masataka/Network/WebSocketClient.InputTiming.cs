using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

public partial class WebSocketClient
{
    private readonly Dictionary<int, double> inputSentAt = new Dictionary<int, double>();
    private readonly Queue<int> inputSentOrder = new Queue<int>();
    private string inputTimingSession;
    private int inputTimingEpoch = -1, inputLastReceivedAck, inputLastPresentedAck;
    private int inputTxCount, inputAckCount;
    private double inputRttMs = -1, inputToApplyMs = -1, inputAfterReceiveMs = -1;
    private double inputHostStepMs = -1, inputHostPublishMs = -1, inputOtherMs = -1, inputLastSampleAt;
    private double sendAsyncMaxMs;

    private void ResetInputTiming()
    {
        inputSentAt.Clear(); inputSentOrder.Clear();
        inputTimingSession = null; inputTimingEpoch = -1;
        inputLastReceivedAck = inputLastPresentedAck = 0;
        inputTxCount = inputAckCount = 0;
        inputRttMs = inputToApplyMs = inputAfterReceiveMs = -1;
        inputHostStepMs = inputHostPublishMs = inputOtherMs = -1;
        inputLastSampleAt = 0; sendAsyncMaxMs = 0;
    }
    private void ResetInputTimingWindow() { inputTxCount = inputAckCount = 0; sendAsyncMaxMs = 0; }
    internal void RecordTransportInputSent(int sequence, int epoch)
    {
        if (inputTimingSession != currentSessionId || inputTimingEpoch != epoch)
        { ResetInputTiming(); inputTimingSession = currentSessionId; inputTimingEpoch = epoch; }
        inputSentAt[sequence] = PerfNow; inputSentOrder.Enqueue(sequence); inputTxCount++;
        while (inputSentOrder.Count > 512) inputSentAt.Remove(inputSentOrder.Dequeue());
    }
    private void RecordSendDuration(long started)
    { sendAsyncMaxMs = Math.Max(sendAsyncMaxMs, PerfMilliseconds(started)); }
    internal void RecordHostInputWait(float step, float publish)
    { inputHostStepMs = step; inputHostPublishMs = publish; inputLastSampleAt = PerfNow; }
    private bool TryInputTiming(CoopState state, out CoopTransportPlayerState local, out double sent)
    {
        local = null; sent = 0;
        if (!IsGuestPlayer() || state == null || state.session_id != inputTimingSession ||
            CoopThreadSnapshotInbox.Epoch(state) != inputTimingEpoch || state.transport_players == null) return false;
        foreach (var p in state.transport_players)
        {
            if (p == null || p.id != myId || p.input_diag_protocol != 1 || p.applied_input_ack <= 0) continue;
            if (!inputSentAt.TryGetValue(p.applied_input_ack, out sent)) return false;
            local = p; return true;
        }
        return false;
    }
    internal void RecordCoopInputReceipt(CoopState state)
    {
        state.local_received_at = PerfNow;
        CoopTransportPlayerState p; double sent;
        if (!TryInputTiming(state, out p, out sent) || p.applied_input_ack <= inputLastReceivedAck) return;
        inputLastReceivedAck = p.applied_input_ack;
        inputRttMs = Math.Max(0, (state.local_received_at - sent) * 1000);
        inputHostStepMs = p.input_host_wait_ms; inputHostPublishMs = p.input_publish_wait_ms;
        // これは回線だけのPingではない。送信待ち、中継、回線、受信Dispatch等を含む残り時間。
        inputOtherMs = Math.Max(0, inputRttMs - inputHostStepMs - inputHostPublishMs);
        inputAckCount++; inputLastSampleAt = PerfNow;
    }
    internal void RecordCoopInputPresentation(CoopState state)
    {
        CoopTransportPlayerState p; double sent;
        if (!TryInputTiming(state, out p, out sent) || p.applied_input_ack <= inputLastPresentedAck) return;
        inputLastPresentedAck = p.applied_input_ack;
        double now = PerfNow;
        inputToApplyMs = Math.Max(0, (now - sent) * 1000);
        inputAfterReceiveMs = state.local_received_at > 0 ? Math.Max(0, (now - state.local_received_at) * 1000) : -1;
    }
    private static string Milliseconds(double value) => value >= 0 && !double.IsNaN(value) && !double.IsInfinity(value)
        ? value.ToString("F1", CultureInfo.InvariantCulture) : "n/a";
    private string InputTimingSummary(double duration)
    {
        bool stale = PerfNow - inputLastSampleAt > 3;
        return string.Format(CultureInfo.InvariantCulture,
            "inputTx={0:F1}/s ack={1:F1}/s inputRTT={2}ms inputApply={3}ms afterRX={4}ms " +
            "hostStep={5}ms hostPublish={6}ms other={7}ms sendAsyncMax={8:F2}ms",
            inputTxCount / duration, inputAckCount / duration,
            Milliseconds(stale ? -1 : inputRttMs), Milliseconds(stale ? -1 : inputToApplyMs),
            Milliseconds(stale ? -1 : inputAfterReceiveMs), Milliseconds(stale ? -1 : inputHostStepMs),
            Milliseconds(stale ? -1 : inputHostPublishMs), Milliseconds(stale ? -1 : inputOtherMs), sendAsyncMaxMs);
    }
}
