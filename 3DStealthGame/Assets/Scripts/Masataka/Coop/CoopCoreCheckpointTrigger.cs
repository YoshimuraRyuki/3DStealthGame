using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>既存RespawnPointに自動追加。ホストで運搬中のコアが入った場合だけ復帰先を更新する。</summary>
[DisallowMultipleComponent]
public sealed class CoopCoreCheckpointTrigger : MonoBehaviour
{
    internal static void InstallExistingPoints()
    {
        var session = CoopGameSession.Instance;
        if (session == null || !session.IsHost) return;
        foreach (var point in FindObjectsOfType<RespawnPoint>(true))
        {
            if (point == null || point.gameObject.scene != SceneManager.GetActiveScene()) continue;
            if (point.GetComponent<CoopCoreCheckpointTrigger>() == null)
                point.gameObject.AddComponent<CoopCoreCheckpointTrigger>();
        }
    }
    private void OnTriggerEnter(Collider other) { Touch(other); }
    private void OnTriggerStay(Collider other) { Touch(other); }
    private void Touch(Collider other)
    {
        if (isActiveAndEnabled && CoopGameSession.Instance != null)
            CoopGameSession.Instance.TryRegisterCoreCheckpoint(transform, other);
    }
}
