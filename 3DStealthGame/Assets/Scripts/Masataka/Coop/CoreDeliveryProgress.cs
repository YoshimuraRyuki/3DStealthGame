using System.Collections.Generic;

/// <summary>開始時に登録したコアだけを、重複せず搬送完了にする。</summary>
internal sealed class CoreDeliveryProgress
{
    private readonly HashSet<int> targets = new HashSet<int>();
    private readonly HashSet<int> delivered = new HashSet<int>();
    internal int Total => targets.Count;
    internal int Delivered => delivered.Count;
    internal bool Complete => Total > 0 && Delivered == Total;
    internal void Register(int id) { targets.Add(id); }
    internal bool Deliver(int id) => targets.Contains(id) && delivered.Add(id);
    internal bool Contains(int id) => delivered.Contains(id);
    internal void Leave(int id) { delivered.Remove(id); }
}
