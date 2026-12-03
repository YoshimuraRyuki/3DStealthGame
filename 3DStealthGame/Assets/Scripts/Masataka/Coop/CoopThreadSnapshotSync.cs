using UnityEngine;

/// <summary>描画と包囲撃破が終わった同じフレームの状態を送る。</summary>
[DisallowMultipleComponent, DefaultExecutionOrder(650)]
public sealed class CoopThreadSnapshotSync : MonoBehaviour
{
    private void LateUpdate()
    {
        var session = GetComponent<CoopGameSession>();
        if (session != null) session.FlushThreadSnapshot();
    }
}
