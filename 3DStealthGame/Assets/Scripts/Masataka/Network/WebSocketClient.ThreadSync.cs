using System.Collections.Generic;
using UnityEngine;

public partial class WebSocketClient
{
    public CoopThreadEnemyState[] CaptureThreadEnemyStates()
    {
        EnsureEnemyObjectsLoaded();
        var result = new List<CoopThreadEnemyState>();
        foreach (var entry in enemySyncEntries)
        {
            var obj = entry.Object;
            bool exists = obj != null && entry.Health != null;
            result.Add(new CoopThreadEnemyState {
                key = entry.Key,
                position = obj != null ? obj.transform.position : entry.LastPosition,
                rotation = obj != null ? obj.transform.rotation : Quaternion.identity,
                health = exists ? entry.Health.CurrentHealth : 0,
                max_health = exists ? entry.Health.MaxHealth : Mathf.Max(1, entry.MaxHealth),
                active = exists && obj.activeInHierarchy && entry.Health.CurrentHealth > 0
            });
        }
        return result.ToArray();
    }
    public bool CanApplyThreadEnemyStates(CoopThreadEnemyState[] states)
    {
        EnsureEnemyObjectsLoaded();
        foreach (var state in states)
            if (!enemySyncByKey.TryGetValue(state.key, out var entry) || entry.Object == null || entry.Health == null) return false;
        return true;
    }
    public void ApplyThreadEnemyStates(CoopThreadEnemyState[] states)
    {
        foreach (var state in states)
        {
            if (!enemySyncByKey.TryGetValue(state.key, out var entry) || entry.Object == null || entry.Health == null) continue;
            // エフェクトを先に出すと古い補間位置に出る。位置を同じ更新へ合わせてから生死を反映。
            entry.Object.transform.SetPositionAndRotation(state.position, state.rotation);
            var body = entry.Object.GetComponent<Rigidbody>();
            if (body != null) { body.position = state.position; body.rotation = state.rotation; }
            enemyTargetPositions.Remove(entry.Index); enemyTargetAngles.Remove(entry.Index);
            entry.Health.ApplyCoopHealth(state.health, state.max_health, state.active);
        }
    }
}
