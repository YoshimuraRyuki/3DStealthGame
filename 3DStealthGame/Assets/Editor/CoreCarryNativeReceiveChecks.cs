#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

/// <summary>未完了の受信Taskが、Unity相当のContextへ戻る場合と戻らない場合を比較する。</summary>
public static class CoreCarryNativeReceiveChecks
{
    private sealed class HeldContext : SynchronizationContext
    {
        private readonly Queue<Action> pending = new Queue<Action>();
        public override void Post(SendOrPostCallback callback, object state)
        { lock (pending) pending.Enqueue(() => callback(state)); }
        internal void Drain()
        {
            while (true)
            {
                Action next;
                lock (pending) { if (pending.Count == 0) return; next = pending.Dequeue(); }
                next();
            }
        }
    }
    private static async Task<int> Captured(Task<int> task) { return await task; }
    private static async Task<int> Uncaptured(Task<int> task) { return await task.ConfigureAwait(false); }

    [MenuItem("Tools/CORE CARRY/通信受信の待ちを自己テスト")]
    public static async void Run()
    {
        try
        {
            var original = SynchronizationContext.Current;
            var held = new HeldContext();
            var input = new TaskCompletionSource<int>();
            Task<int> captured, uncaptured;
            try
            {
                SynchronizationContext.SetSynchronizationContext(held);
                captured = Captured(input.Task); uncaptured = Uncaptured(input.Task);
            }
            finally { SynchronizationContext.SetSynchronizationContext(original); }
            ThreadPool.QueueUserWorkItem(_ => input.SetResult(7));
            var completed = await Task.WhenAny(uncaptured, Task.Delay(2000));
            if (!ReferenceEquals(completed, uncaptured) || uncaptured.Result != 7)
                throw new Exception("Contextを待たない継続処理が完了しませんでした。");
            if (captured.IsCompleted) throw new Exception("Context待ちの再現条件が一致しません。");
            held.Drain();
            if (await captured != 7) throw new Exception("受信データが一致しません。");
            Debug.Log("[NativeReceive] 自己テスト完了: 未完了Taskの継続をContextの次回処理まで待たずに実行でき、データも一致しました。");
        }
        catch (Exception e) { Debug.LogException(e); }
    }
}
#endif
