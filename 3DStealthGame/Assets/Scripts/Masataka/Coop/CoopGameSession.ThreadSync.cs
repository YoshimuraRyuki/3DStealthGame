using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public sealed partial class CoopGameSession
{
    public bool UsesThreadSnapshotPlayback { get; private set; }
    private readonly CoopThreadSnapshotInbox threadInbox = new CoopThreadSnapshotInbox();
    private CoopState waitingThreadFrame;
    private bool pendingThreadDefeat, warnedThreadProtocol;
    private string lastThreadValidationError;
    private float nextThreadValidationWarning;
    private void WarnThreadValidation(string error, int sequence)
    {
        if (error == lastThreadValidationError && Time.unscaledTime < nextThreadValidationWarning) return;
        lastThreadValidationError = error; nextThreadValidationWarning = Time.unscaledTime + 5f;
        Debug.LogWarning("[ThreadSync] 更新を拒否: " + error + " sequence=" + sequence);
    }
    public void NotifyThreadDefeat()
    {
        if (!IsHost) return;
        if (UnifiedTransportActive) Transport.ResetThreadToStraight();
        pendingThreadDefeat = true; nextSnapshot = 0f;
    }

    // Called at order 650, after the exact displayed path (500) and enclosure evaluation (600).
    public void FlushThreadSnapshot()
    {
        if (!IsHost || !Ready || nativeCores == null) return;
        if (Time.unscaledTime >= nextSnapshot)
        {
            // 旧Inspector値0.05でも運搬中は20msを上限にし、送信間隔の積み残しを保つ。
            float interval = fastCoreSync ? 0.02f : Mathf.Max(0.02f, snapshotInterval);
            nextSnapshot = Mathf.Max(Time.unscaledTime, nextSnapshot + interval);
            if (pendingThreadDefeat) Physics.SyncTransforms();
            recentImpacts.RemoveAll(impact => impact.expiresAt < Time.time);
            network.SendCoop(new CoopState {
                session_id = sessionId, sequence = ++sequence, cleared = Cleared,
                fall_reset = latestFallReset ?? new CoopFallResetState {
                    revision = 0, players = new CoopFallPlayerSpawn[0], cores = new CoopFallCoreSpawn[0]
                },
                intro_protocol = 1, intro = CaptureIntroState(),
                delivery_protocol = 1, elapsed = ElapsedSeconds,
                delivered_cores = delivery.Delivered, total_cores = delivery.Total,
                native_core_protocol = 1, native_cores = nativeCores.Capture(),
                transport_protocol = UnifiedTransportActive ? 1 : 0,
                transport_players = UnifiedTransportActive ? Transport.CapturePlayers() : null,
                thread_protocol = 1, thread = CaptureThreadState(),
                thread_enemies = network.CaptureThreadEnemyStates(), thread_critical = pendingThreadDefeat,
                impacts = recentImpacts.ToArray(),
                cores = cores.Values.Select(c => c.Capture()).ToArray(),
                attackConditions = attackConditions.Values.Where(c => c != null).Select(c => c.Capture()).ToArray(),
                players = players.Values.Where(p => p != null).Select(p => new CoopPlayerState { id = p.PlayerId, stun = p.StunRemaining, immune = p.ImmuneRemaining }).ToArray(),
                gimmicks = gimmicks.Values.Select(g => new CoopGimmickState { key = g.Key, activated = g.Activated }).ToArray()
            });
            pendingThreadDefeat = false;
        }
    }
    private CoopThreadState CaptureThreadState()
    {
        var path = CoopThreadPath.Active;
        var visual = path != null ? path.GetComponent<CoopThreadVisual>() : null;
        bool valid = path != null && path.IsValid && visual != null && visual.IsDrawing && !IsResetting;
        var points = new Vector3[valid ? path.Points.Count : 0];
        for (int i = 0; i < points.Length; i++) points[i] = path.Points[i];
        return new CoopThreadState { valid = valid, revision = path != null ? path.Revision : 0, points = points };
    }
    private void PresentThreadSnapshot()
    {
        if (IsHost || !Ready || !UsesThreadSnapshotPlayback || nativeCores == null) return;
        if (waitingThreadFrame != null && CoopThreadSnapshotInbox.Epoch(waitingThreadFrame) < threadInbox.LatestEpoch)
            waitingThreadFrame = null;
        if (waitingThreadFrame == null) waitingThreadFrame = threadInbox.Take();
        var state = waitingThreadFrame;
        if (state == null || CoopThreadPath.Active == null ||
            !nativeCores.CanPresentThreadFrame(state.native_cores) || !network.CanApplyThreadEnemyStates(state.thread_enemies)) return;
        if (UnifiedTransportActive && !Transport.CanPresent(state.transport_players)) return;
        var reset = state.fall_reset;
        if (reset != null && reset.revision > fallRevision)
        {
            if (!nativeCores.CanApplyFallReset(reset.cores)) return;
            foreach (var player in reset.players) if (network.CoopPlayer(player.id) == null) return;
        }
        ApplyThreadSnapshot(state);
        waitingThreadFrame = null;
    }
    private void ApplyThreadSnapshot(CoopState state)
    {
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        try { ApplyThreadSnapshotCore(state); if (network != null) network.RecordCoopInputPresentation(state); }
        finally { if (network != null) network.RecordSnapshotApplication(started); }
    }
    private void ApplyThreadSnapshotCore(CoopState state)
    {
        if (state.delivery_protocol == 1 && !float.IsNaN(state.elapsed) && !float.IsInfinity(state.elapsed) &&
            state.elapsed >= 0f && state.total_cores >= 0 && state.delivered_cores >= 0 && state.delivered_cores <= state.total_cores)
        {
            receivedDeliveryClock = true; receivedElapsed = state.elapsed; elapsedReceivedAt = Time.time;
            guestDelivered = state.delivered_cores; guestTotal = state.total_cores;
        }
        ReceiveFallReset(state.fall_reset);
        if (UnifiedTransportActive) Transport.ApplyPlayers(state.transport_players);
        CoopThreadPath.Active.ApplyReplica(state.thread);
        network.ApplyThreadEnemyStates(state.thread_enemies);
        nativeCores.Receive(state.native_core_protocol, state.native_cores, true);
        ApplyImpacts(state.impacts);
        // Thread, enemies and native cores now share the same presented snapshot.
        if (state.attackConditions != null) foreach (var c in state.attackConditions)
            if (attackConditions.TryGetValue(c.key, out var condition)) condition.Apply(c);
        if (state.cores != null) foreach (var c in state.cores) if (cores.TryGetValue(c.key, out var core)) core.Set(c.mode, c.owner, c.enemy, c.position);
        if (state.players != null) foreach (var p in state.players) if (players.TryGetValue(p.id, out var actor)) actor.ApplyTimers(p.stun, p.immune);
        if (state.gimmicks != null) foreach (var g in state.gimmicks) if (gimmicks.TryGetValue(g.key, out var gimmick)) gimmick.Apply(g.activated);
        if (state.cleared && !Cleared)
        {
            finishElapsed = ElapsedSeconds;
            if (!receivedDeliveryClock)
            {
                guestTotal = delivery.Total; guestDelivered = guestTotal;
                Debug.LogWarning("[Delivery] クリアは受信しましたが時間データがありません。ゲスト時間は概算です。Go側でcoop_stateの追加フィールドを中継しているか確認してください。");
            }
            Cleared = true; AnnounceClear();
        }
        }
}
