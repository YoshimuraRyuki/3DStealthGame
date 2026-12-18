using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>シーン開始後に1回だけ取り付ける。既存Scene・Prefab・ソースを上書きしない。</summary>
public sealed class CoreCarryLanTcpBootstrap : MonoBehaviour
{
    private static CoreCarryLanTcpBootstrap pending;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetState() { pending = null; SceneManager.sceneLoaded -= SceneLoaded; }
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Register()
    {
        SceneManager.sceneLoaded -= SceneLoaded;
        SceneManager.sceneLoaded += SceneLoaded;
    }
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void InitialScene() { Schedule(); }
    private static void SceneLoaded(Scene scene, LoadSceneMode mode) { Schedule(); }
    private static void Schedule()
    {
        if (pending != null) return;
        var runner = new GameObject("LanTcp_InstallOnce");
        pending = runner.AddComponent<CoreCarryLanTcpBootstrap>();
    }
    private IEnumerator Start()
    {
        yield return null;
        foreach (var client in FindObjectsOfType<WebSocketClient>(true))
            if (client != null && client.gameObject.scene.IsValid() && client.GetComponent<CoreCarryLanTcpNoDelay>() == null)
                client.gameObject.AddComponent<CoreCarryLanTcpNoDelay>();
        Destroy(gameObject);
    }
    private void OnDestroy() { if (pending == this) pending = null; }
}
