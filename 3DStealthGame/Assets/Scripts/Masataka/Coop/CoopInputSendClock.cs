using System;

/// <summary>入力が変わったら即送信。保持中は余った時間を捨てず20ms間隔を維持する。</summary>
internal sealed class CoopInputSendClock
{
    private readonly double interval;
    private double next;
    private bool sent;
    internal CoopInputSendClock(double interval = 0.02) { this.interval = interval; }
    internal bool ShouldSend(double now, bool changed)
    {
        if (!sent || changed)
        { sent = true; next = now + interval; return true; }
        if (now + 0.0000001 < next) return false;
        // 長時間停止しても過去の入力をまとめて大量送信しない。
        double scheduled = next + interval;
        next = scheduled <= now ? now + interval : scheduled;
        return true;
    }
    internal void Reset() { sent = false; next = 0; }
}
