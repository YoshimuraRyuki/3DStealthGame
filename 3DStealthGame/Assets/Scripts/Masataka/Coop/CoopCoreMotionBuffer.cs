using System.Collections.Generic;
using UnityEngine;

/// <summary>受信位置を直接追いかけず、短い履歴の間を補間する。通信停止時の外挿は上限付き。</summary>
internal sealed class CoopCoreMotionBuffer
{
    internal struct Pose
    {
        internal Vector3 Position, Velocity;
        internal Quaternion Rotation;
        internal float Time;
    }
    private readonly List<Pose> samples = new List<Pose>(8);
    internal void Clear() { samples.Clear(); }
    internal void ShiftTime(float delta)
    {
        for (int i = 0; i < samples.Count; i++) { var sample = samples[i]; sample.Time += delta; samples[i] = sample; }
    }
    internal bool Push(Vector3 position, Quaternion rotation, Vector3 velocity, bool hasVelocity, float at, bool reset)
    {
        bool snap = reset || samples.Count == 0 || at < samples[samples.Count - 1].Time ||
            (position - samples[samples.Count - 1].Position).sqrMagnitude > 2.25f;
        if (snap) samples.Clear();
        if (!hasVelocity)
        {
            velocity = Vector3.zero;
            if (samples.Count > 0)
            {
                Pose previous = samples[samples.Count - 1];
                float dt = at - previous.Time;
                if (dt >= 0.005f && dt <= 0.4f) velocity = (position - previous.Position) / dt;
            }
        }
        if (velocity.sqrMagnitude > 400f) velocity = velocity.normalized * 20f;
        var pose = new Pose { Position = position, Rotation = rotation, Velocity = velocity, Time = at };
        if (samples.Count > 0 && at == samples[samples.Count - 1].Time) samples[samples.Count - 1] = pose;
        else samples.Add(pose);
        if (samples.Count > 8) samples.RemoveAt(0);
        return snap;
    }
    internal bool Sample(float now, float backTime, float maxExtrapolation, out Pose result, out bool extrapolated)
    {
        result = new Pose(); extrapolated = false;
        if (samples.Count == 0) return false;
        float at = now - Mathf.Max(0f, backTime);
        result = samples[0];
        if (at <= result.Time) return true;
        for (int i = 1; i < samples.Count; i++)
        {
            Pose next = samples[i];
            if (at > next.Time) continue;
            Pose previous = samples[i - 1];
            float duration = next.Time - previous.Time;
            float t = duration > 0f ? Mathf.Clamp01((at - previous.Time) / duration) : 1f;
            result.Position = Vector3.Lerp(previous.Position, next.Position, t);
            result.Rotation = Quaternion.Slerp(previous.Rotation, next.Rotation, t);
            result.Velocity = Vector3.Lerp(previous.Velocity, next.Velocity, t);
            result.Time = at;
            return true;
        }
        result = samples[samples.Count - 1];
        float extra = Mathf.Clamp(at - result.Time, 0f, Mathf.Max(0f, maxExtrapolation));
        Vector3 step = result.Velocity * extra;
        // 短い外挿でも、壁際・停止直後に先へ進みすぎない。
        if (step.sqrMagnitude > 0.0225f) step = step.normalized * 0.15f;
        result.Position += step; extrapolated = extra > 0f;
        return true;
    }
}
