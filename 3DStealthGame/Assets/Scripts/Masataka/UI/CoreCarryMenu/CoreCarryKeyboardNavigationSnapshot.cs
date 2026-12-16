using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// シーン上のButton.Navigationを再生開始時に記録。
/// Ryuki側のキー再生成後は、同じ配置番号の新Buttonへ参照を差し替える。
/// 文字名ではなく配置番号で対応するため、かな・英数の切り替えにも対応する。
/// </summary>
internal sealed class CoreCarryKeyboardNavigationSnapshot
{
    private struct Target
    {
        public int keyIndex;
        public Selectable external;
        public Selectable Resolve(Button[] keys)
        {
            return keyIndex >= 0 ? (keyIndex < keys.Length ? keys[keyIndex] : null) : external;
        }
    }
    private sealed class Entry
    {
        public int keyIndex;
        public Selectable external;
        public Navigation navigation;
        public Target up, down, left, right;
    }
    private readonly List<Entry> entries = new List<Entry>();

    public static CoreCarryKeyboardNavigationSnapshot Capture(
        Transform grid, Button[] tabs, Button modifier, Button done)
    {
        if (grid == null || grid.childCount == 0) return null;
        var result = new CoreCarryKeyboardNavigationSnapshot();
        var indices = new Dictionary<Selectable, int>();
        for (int i = 0; i < grid.childCount; i++)
        {
            var key = grid.GetChild(i).GetComponent<Button>();
            if (key != null) indices[key] = i;
        }
        if (indices.Count == 0) return null;
        foreach (var pair in indices) result.Add(pair.Key, pair.Value, indices);
        if (tabs != null)
            foreach (var tab in tabs) result.Add(tab, -1, indices);
        result.Add(modifier, -1, indices);
        result.Add(done, -1, indices);
        return result;
    }

    private static Target Link(Selectable target, Dictionary<Selectable, int> indices)
    {
        int index;
        if (target != null && indices.TryGetValue(target, out index))
            return new Target { keyIndex = index };
        return new Target { keyIndex = -1, external = target };
    }

    private void Add(Selectable source, int index, Dictionary<Selectable, int> indices)
    {
        if (source == null) return;
        var n = source.navigation;
        entries.Add(new Entry {
            keyIndex = index, external = index < 0 ? source : null, navigation = n,
            up = Link(n.selectOnUp, indices), down = Link(n.selectOnDown, indices),
            left = Link(n.selectOnLeft, indices), right = Link(n.selectOnRight, indices)
        });
    }

    public void Apply(Button[] keys)
    {
        foreach (var entry in entries)
        {
            Selectable source = entry.keyIndex >= 0
                ? (entry.keyIndex < keys.Length ? keys[entry.keyIndex] : null) : entry.external;
            if (source == null) continue;
            var n = entry.navigation;
            n.selectOnUp = entry.up.Resolve(keys);
            n.selectOnDown = entry.down.Resolve(keys);
            n.selectOnLeft = entry.left.Resolve(keys);
            n.selectOnRight = entry.right.Resolve(keys);
            source.navigation = n;
        }
    }
}
