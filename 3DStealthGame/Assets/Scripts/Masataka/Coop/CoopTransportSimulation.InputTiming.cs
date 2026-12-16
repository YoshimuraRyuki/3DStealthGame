using System.Collections.Generic;

public sealed partial class CoopTransportSimulation
{
    private sealed class HostAppliedInput
    {
        internal int Sequence;
        internal double ReceivedAt, AppliedAt;
    }
    private readonly Dictionary<string, HostAppliedInput> appliedInputs = new Dictionary<string, HostAppliedInput>();
    private static double InputClock => (double)System.Diagnostics.Stopwatch.GetTimestamp() /
        System.Diagnostics.Stopwatch.Frequency;
    private void RecordHostInputApplied(Controlled actor)
    {
        Input input;
        if (!inputs.TryGetValue(actor.Id, out input) || UnityEngine.Time.unscaledTime - input.At > inputTimeout) return;
        HostAppliedInput old;
        if (appliedInputs.TryGetValue(actor.Id, out old) && old.Sequence == input.Sequence) return;
        appliedInputs[actor.Id] = new HostAppliedInput {
            Sequence = input.Sequence, ReceivedAt = input.ReceivedRealtime, AppliedAt = InputClock
        };
    }
    private void AddInputTiming(CoopTransportPlayerState snapshot, string id)
    {
        snapshot.input_diag_protocol = 1;
        HostAppliedInput applied;
        if (!appliedInputs.TryGetValue(id, out applied)) return;
        snapshot.applied_input_ack = applied.Sequence;
        snapshot.input_host_wait_ms = (float)System.Math.Max(0, (applied.AppliedAt - applied.ReceivedAt) * 1000);
        snapshot.input_publish_wait_ms = (float)System.Math.Max(0, (InputClock - applied.AppliedAt) * 1000);
        if (network != null) network.RecordHostInputWait(snapshot.input_host_wait_ms, snapshot.input_publish_wait_ms);
    }
}
