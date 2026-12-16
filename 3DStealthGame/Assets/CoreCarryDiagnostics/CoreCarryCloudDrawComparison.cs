using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// F6で雲の描画だけを止め、同じ試合・同じ操作処理で負荷を比較する。
/// 当たり判定、床生成、NavMesh、通信、入力処理は変更しない。
/// </summary>
public sealed class CoreCarryCloudDrawComparison : MonoBehaviour
{
    #region 比較状態と自動起動

    private struct RendererState
    {
        public MeshRenderer Renderer;
        public bool Enabled;
    }

    private static CoreCarryCloudDrawComparison instance;
    private readonly List<RendererState> saved = new List<RendererState>();
    private bool drawingDisabled;
    private float noticeUntil;
    private GUIStyle noticeStyle;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (instance != null) return;
        var go = new GameObject("CoreCarry Cloud Draw Comparison (F6)");
        instance = go.AddComponent<CoreCarryCloudDrawComparison>();
        DontDestroyOnLoad(go);
    }

    private void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        RestoreDrawing();
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        RestoreDrawing();
        noticeUntil = 0f;
    }

    #endregion

    #region F6で雲のMeshRendererのみ切替

    private void Update()
    {
        var keyboard = Keyboard.current;
        if (keyboard == null || !keyboard.f6Key.wasPressedThisFrame) return;
        if (drawingDisabled)
        {
            RestoreDrawing();
            noticeUntil = Time.unscaledTime + 4f;
            Debug.Log("[CloudDrawCompare] 雲の描画を元の状態へ戻しました。");
            return;
        }
        DisableCloudDrawing();
    }

    private void DisableCloudDrawing()
    {
        // 検索・メッシュ集計はF6を押した時だけ行う。
        // Builderの生成したルート配下だけを対象にし、元の床には触らない。
        var builders = FindObjectsOfType<CloudFloorV61Builder>(true);
        var visited = new HashSet<MeshRenderer>();
        long vertices = 0, triangles = 0;
        int enabledCount = 0, shadowCasters = 0;
        foreach (var builder in builders)
        {
            if (!builder.gameObject.scene.IsValid() || !builder.gameObject.scene.isLoaded) continue;
            Transform root = builder.GeneratedVisualRoot;
            if (root == null) continue;
            foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!visited.Add(renderer)) continue;
                saved.Add(new RendererState { Renderer = renderer, Enabled = renderer.enabled });
                if (!renderer.enabled) continue;
                enabledCount++;
                if (renderer.shadowCastingMode != ShadowCastingMode.Off) shadowCasters++;
                var filter = renderer.GetComponent<MeshFilter>();
                Mesh mesh = filter != null ? filter.sharedMesh : null;
                if (mesh != null)
                {
                    vertices += mesh.vertexCount;
                    for (int i = 0; i < mesh.subMeshCount; i++)
                        if (mesh.GetTopology(i) == MeshTopology.Triangles)
                            triangles += mesh.GetIndexCount(i) / 3;
                }
                renderer.enabled = false;
            }
        }
        if (enabledCount == 0)
        {
            RestoreDrawing();
            Debug.LogWarning("[CloudDrawCompare] 表示中の雲が見つかりません。ゲーム開始後にF6を押してください。");
            return;
        }
        drawingDisabled = true;
        Debug.Log("[CloudDrawCompare] 雲の描画のみOFF。床の当たり判定はそのままです。" +
            " renderers=" + enabledCount + " vertices=" + vertices + " triangles=" + triangles +
            " shadowCasters=" + shadowCasters + " resolution=" + Screen.width + "x" + Screen.height +
            " quality=" + QualitySettings.GetQualityLevel() + " vSync=" + QualitySettings.vSyncCount +
            " targetFPS=" + Application.targetFrameRate + " / F6で元へ戻す");
    }

    private void RestoreDrawing()
    {
        foreach (var state in saved)
            if (state.Renderer != null) state.Renderer.enabled = state.Enabled;
        saved.Clear();
        drawingDisabled = false;
    }

    #endregion

    #region 比較中だけ状態を表示

    private void OnGUI()
    {
        if (!drawingDisabled && Time.unscaledTime >= noticeUntil) return;
        if (noticeStyle == null)
            noticeStyle = new GUIStyle(GUI.skin.box) { fontSize = 16, alignment = TextAnchor.MiddleCenter };
        string message = drawingDisabled
            ? "Cloud draw: OFF / Floor collision: ON\nF6: restore clouds | F9: network stats"
            : "Cloud draw: restored";
        float width = Mathf.Max(180f, Mathf.Min(570f, Screen.width - 24f));
        GUI.Box(new Rect(12f, Mathf.Max(12f, Screen.height - 70f), width, 58f), message, noticeStyle);
    }

    #endregion
}
