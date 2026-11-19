using UnityEngine;

public partial class WebSocketClient
{
    // コアの所持者に、敵同期と同じ固定キーを使う。移動中の座標からIDを作らない。
    public string CoopEnemyKey(Transform actor)
    {
        if (actor == null) return "";
        EnsureEnemyObjectsLoaded();
        foreach (var entry in enemySyncEntries)
            if (entry.Object != null && (entry.Object.transform == actor || actor.IsChildOf(entry.Object.transform)))
                return entry.Key;
        return "";
    }

    public EnemyManager CoopEnemy(string key)
    {
        EnsureEnemyObjectsLoaded();
        return !string.IsNullOrEmpty(key) && enemySyncByKey.TryGetValue(key, out var entry) && entry.Object != null
            ? entry.Object.GetComponent<EnemyManager>() : null;
    }
}
