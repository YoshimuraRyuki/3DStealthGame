using System.Collections.Generic;
using UnityEngine;

public sealed partial class CoopGameSession
{
    private int fallRevision;
    private float fallLockUntil, nextFallAllowedAt;
    private CoopFallResetState latestFallReset, pendingFallReset;
    public int ResetRevision => fallRevision;
    public bool IsResetting => pendingFallReset != null || Time.unscaledTime < fallLockUntil;

    // Only the host's lava callbacks start a reset; ordinary contact with enemies does not.
    public bool TryResetFromLava(Collider touching, float cooldown)
    {
        if (!IsHost || !Ready || Cleared || IsResetting || touching == null ||
            Time.unscaledTime < nextFallAllowedAt || nativeCores == null) return false;
        var actor = touching.GetComponentInParent<PlayerController>();
        var core = touching.GetComponentInParent<Core>();
        bool knownActor = false;
        foreach (var pair in network.CoopPlayers)
            if (pair.Value != null && actor != null && actor.gameObject == pair.Value) knownActor = true;
        if (!knownActor && (core == null || !nativeCores.IsRegisteredCore(core))) return false;

        var targets = new List<CoopFallPlayerSpawn>();
        foreach (var pair in network.CoopPlayers)
        {
            GameObject player = pair.Value;
            if (player == null || !player.activeInHierarchy) continue;
            int number = player.CompareTag("Player1") ? 1 : (player.CompareTag("Player2") ? 2 : 0);
            Vector3 position;
            if (number == 0 || !network.TryGetCoopSpawn(number, out position) || !Finite(position))
            {
                Debug.LogWarning("[LavaReset] プレイヤーの初期位置が未登録のため、全員の復帰を見送りました。");
                return false;
            }
            Quaternion rotation = network.playerPrefab != null ? network.playerPrefab.transform.rotation : Quaternion.identity;
            targets.Add(new CoopFallPlayerSpawn { id = pair.Key, position = position, rotation = rotation });
        }
        var coreTargets = nativeCores.FallSpawnPoints();
        if (targets.Count == 0 || coreTargets == null) return false;
        var reset = new CoopFallResetState { revision = fallRevision + 1, players = targets.ToArray(), cores = coreTargets };
        pendingFallReset = reset;
        if (!TryApplyPendingFallReset()) { pendingFallReset = null; return false; }
        latestFallReset = reset; nextSnapshot = 0f;
        nextFallAllowedAt = Time.unscaledTime + Mathf.Max(0.5f, cooldown);
        Debug.Log("[LavaReset] 全員とコアを初期位置へ復帰 revision=" + fallRevision);
        return true;
    }

    private void ReceiveFallReset(CoopFallResetState reset)
    {
        if (IsHost || reset == null || reset.revision <= fallRevision ||
            reset.players == null || reset.players.Length == 0 || reset.players.Length > 2 || reset.cores == null) return;
        var ids = new HashSet<string>();
        foreach (var player in reset.players)
            if (player == null || string.IsNullOrEmpty(player.id) || !ids.Add(player.id) ||
                !Finite(player.position) || !FiniteRotation(player.rotation)) return;
        var keys = new HashSet<string>();
        foreach (var core in reset.cores)
            if (core == null || string.IsNullOrEmpty(core.key) || !keys.Add(core.key) ||
                !Finite(core.position) || !FiniteRotation(core.rotation)) return;
        if (pendingFallReset != null && reset.revision < pendingFallReset.revision) return;
        pendingFallReset = reset;
        TryApplyPendingFallReset();
    }

    private bool TryApplyPendingFallReset()
    {
        var reset = pendingFallReset;
        if (reset == null || nativeCores == null || !nativeCores.CanApplyFallReset(reset.cores)) return false;
        foreach (var target in reset.players) if (network.CoopPlayer(target.id) == null) return false;
        // All references must exist before moving anything. Guest spawn can finish after the first snapshot.
        nativeCores.ApplyFallReset(reset.cores);
        foreach (var core in deliveryCores) if (core != null) delivery.Leave(core.GetInstanceID());
        foreach (var target in reset.players)
        {
            network.ApplyFallTeleport(target.id, target.position, target.rotation);
            if (players.TryGetValue(target.id, out var state) && state != null) state.ApplyTimers(0f, 0f);
        }
        var path = CoopThreadPath.Active;
        if (path != null) path.ResetPath();
        foreach (var pusher in FindObjectsOfType<CoopThreadCorePusher>()) pusher.ResetHistory();
        fallRevision = reset.revision; pendingFallReset = null;
        fallLockUntil = Time.unscaledTime + 0.2f;
        Physics.SyncTransforms();
        return true;
    }

    // Prevent position packets from before the reset from dragging a remote player back into lava.
    public bool AcceptFallMove(string moveSession, int revision)
    {
        return network != null && moveSession == network.CoopSessionId && revision == fallRevision && pendingFallReset == null;
    }
    private static bool FiniteRotation(Quaternion rotation)
    {
        return Finite(new Vector3(rotation.x, rotation.y, rotation.z)) &&
            !float.IsNaN(rotation.w) && !float.IsInfinity(rotation.w) &&
            rotation.x * rotation.x + rotation.y * rotation.y + rotation.z * rotation.z + rotation.w * rotation.w > 0.001f;
    }
}
