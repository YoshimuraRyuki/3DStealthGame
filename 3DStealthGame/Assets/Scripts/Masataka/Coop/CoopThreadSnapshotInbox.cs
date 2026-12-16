using System.Collections.Generic;
using UnityEngine;

/// <summary>通常更新は最新だけ。撃破した輪は少なくとも1描画フレーム残す。</summary>
internal sealed class CoopThreadSnapshotInbox
{
    private readonly Queue<CoopState> important = new Queue<CoopState>();
    private CoopState latest;
    private bool offeredClear;
    private int lastOffered = -1, lastTaken = -1;
    internal int LatestEpoch { get; private set; }
    internal static int Epoch(CoopState state) => state.fall_reset != null ? state.fall_reset.revision : 0;
    internal bool Offer(CoopState state) => OfferInternal(state, false);
    // Receive側でValidationErrorを通した同じオブジェクトだけに使用する。
    internal bool OfferValidated(CoopState state) => OfferInternal(state, true);
    private bool OfferInternal(CoopState state, bool alreadyValidated)
    {
        if ((!alreadyValidated && !Valid(state)) || state.sequence <= lastOffered || Epoch(state) < LatestEpoch) return false;
        lastOffered = state.sequence;
        if (Epoch(state) > LatestEpoch) { important.Clear(); latest = null; LatestEpoch = Epoch(state); }
        latest = state;
        if (state.thread_critical || (state.cleared && !offeredClear))
        {
            // 長時間の停止後にも無制限に古い映像を再生しない。
            if (important.Count >= 16) important.Dequeue();
            important.Enqueue(state);
        }
        offeredClear |= state.cleared;
        return true;
    }
    internal CoopState Take()
    {
        while (important.Count > 0)
        {
            var state = important.Dequeue();
            if (state.sequence <= lastTaken) continue;
            lastTaken = state.sequence; return state;
        }
        if (latest == null || latest.sequence <= lastTaken) return null;
        lastTaken = latest.sequence; return latest;
    }
    internal static bool Valid(CoopState state) => ValidationError(state) == null;
    internal static string ValidationError(CoopState state)
    {
        if (state == null) return "coop_state が空";
        if (state.thread_protocol != 1) return "thread_protocol=" + state.thread_protocol;
        if (state.thread == null) return "thread が空";
        if (state.thread.points == null) return "thread.points が未設定";
        if (state.thread.points.Length > 1024) return "thread.points が上限超過: " + state.thread.points.Length;
        if (state.thread.valid ? state.thread.points.Length < 2 : state.thread.points.Length != 0)
            return "thread.valid と頂点数が不一致: valid=" + state.thread.valid + " points=" + state.thread.points.Length;
        foreach (var p in state.thread.points) if (!Finite(p)) return "thread.points に不正な座標";
        if (state.native_core_protocol != 1) return "native_core_protocol=" + state.native_core_protocol;
        var coreError = NativeCoreNetwork.ThreadStateError(state.native_cores);
        if (coreError != null) return coreError;
        if (state.thread_enemies == null) return "thread_enemies が未設定";
        if (state.thread_enemies.Length > 1024) return "thread_enemies が上限超過";
        var keys = new HashSet<string>();
        foreach (var enemy in state.thread_enemies)
        {
            if (enemy == null || string.IsNullOrEmpty(enemy.key)) return "thread_enemies に空の敵ID";
            if (!keys.Add(enemy.key)) return "敵ID重複: " + enemy.key;
            if (!Finite(enemy.position) || !Rotation(enemy.rotation)) return "敵の座標または回転が不正: " + enemy.key;
            if (enemy.max_health <= 0 || enemy.health < 0 || enemy.health > enemy.max_health || (enemy.active && enemy.health == 0))
                return "敵HPが不正: " + enemy.key + " HP=" + enemy.health + "/" + enemy.max_health + " active=" + enemy.active;
        }
        var reset = state.fall_reset;
        if (reset != null)
        {
            // Unityのインラインシリアライズではnullが初期値のオブジェクトになることがある。
            // revision=0で座標がなければ、落下がまだ発生していない正常な状態。
            if (reset.revision == 0)
            {
                if ((reset.players != null && reset.players.Length > 0) || (reset.cores != null && reset.cores.Length > 0))
                    return "fall_reset: revision=0 に復帰座標がある";
                return null;
            }
            if (reset.revision < 0) return "fall_reset: 負のrevision";
            if (reset.players == null || reset.players.Length > 2 || reset.cores == null || reset.cores.Length > 128 ||
                (reset.players.Length == 0 && reset.cores.Length == 0)) return "fall_reset: 復帰対象の配列が不正";
            keys.Clear();
            foreach (var player in reset.players)
                if (player == null || string.IsNullOrEmpty(player.id) || !keys.Add(player.id) || !Finite(player.position) || !Rotation(player.rotation))
                    return "fall_reset: プレイヤーのID/座標/回転が不正";
            keys.Clear();
            foreach (var core in reset.cores)
                if (core == null || string.IsNullOrEmpty(core.key) || !keys.Add(core.key) || !Finite(core.position) || !Rotation(core.rotation))
                    return "fall_reset: コアのID/座標/回転が不正";
        }
        return null;
    }
    private static bool Finite(Vector3 p) => Finite(p.x) && Finite(p.y) && Finite(p.z);
    private static bool Finite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);
    private static bool Rotation(Quaternion q) => Finite(q.x) && Finite(q.y) && Finite(q.z) && Finite(q.w) &&
        q.x*q.x + q.y*q.y + q.z*q.z + q.w*q.w > 0.001f;
}
