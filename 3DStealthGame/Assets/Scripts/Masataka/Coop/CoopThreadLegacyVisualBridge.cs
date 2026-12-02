using UnityEngine;

/// <summary>新しい糸が表示できた場合だけ旧CoopChainの線を隠す。距離制限には触れない。</summary>
[DisallowMultipleComponent, DefaultExecutionOrder(10000)]
[RequireComponent(typeof(CoopThreadVisual))]
public sealed class CoopThreadLegacyVisualBridge : MonoBehaviour
{
    private CoopThreadVisual visual;
    private LineRenderer oldLine;
    private bool hidden, wasEnabled;
    private void Awake() { visual = GetComponent<CoopThreadVisual>(); }
    private void LateUpdate()
    {
        var session = CoopGameSession.Instance;
        LineRenderer current = session != null && session.Chain != null ? session.Chain.GetComponent<LineRenderer>() : null;
        if (current != oldLine) { Restore(); oldLine = current; }
        if (oldLine == null) return;
        if (visual != null && visual.SuppressLegacyLine)
        {
            if (!hidden) { wasEnabled = oldLine.enabled; hidden = true; }
            oldLine.enabled = false;
        }
        else Restore();
    }
    private void Restore()
    {
        if (hidden && oldLine != null) oldLine.enabled = wasEnabled;
        hidden = false;
    }
    private void OnDisable() { Restore(); }
    private void OnDestroy() { Restore(); }
}
