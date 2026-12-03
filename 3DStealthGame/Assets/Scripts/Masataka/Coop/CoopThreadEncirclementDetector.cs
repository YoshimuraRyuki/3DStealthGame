using System.Collections.Generic;
using UnityEngine;

/// <summary>ホストで包囲を判定し、既存のHP・撃破同期につなぐ。</summary>
[DisallowMultipleComponent, DefaultExecutionOrder(600)]
public sealed class CoopThreadEncirclementDetector : MonoBehaviour
{
    [Min(0f)] public float crossingHeightTolerance = 0.2f;
    [Min(0f)] public float minimumLoopArea = 0.05f;
    public bool logOnEnclosed = true;
    [Tooltip("OFFで前回のログ確認だけに戻す。ONなら包囲成立時に敵を撃破する。")]
    public bool defeatOnEnclosed = true;
    [Header("実行中の診断")]
    [SerializeField] private string debugStatus = "糸の経路待ち";
    [SerializeField] private int loopCount, enclosedCount;
    public string DebugStatus => debugStatus;
    public int LoopCount => loopCount;
    public int EnclosedCount => enclosedCount;
    public event System.Action<CoopThreadWrapTarget> Enclosed;
    private CoopThreadPath path;
    private CoopThreadVisual visual;
    private readonly List<CoopThreadLoopMath.Loop> loops = new List<CoopThreadLoopMath.Loop>();
    private readonly HashSet<CoopThreadWrapTarget> previous = new HashSet<CoopThreadWrapTarget>();
    private readonly HashSet<CoopThreadWrapTarget> current = new HashSet<CoopThreadWrapTarget>();
    public bool IsEnclosed(CoopThreadWrapTarget target) => current.Contains(target);

    private void LateUpdate()
    {
        var session = CoopGameSession.Instance;
        if (session != null && (!session.IsHost || !session.Ready || session.IntroPaused || session.Cleared || session.IsResetting))
        { Clear(); debugStatus = !session.IsHost ? "ゲスト：判定はホスト側のみ" : "開始待ち・終了中"; return; }
        if (path == null) path = GetComponent<CoopThreadPath>();
        if (visual == null) visual = GetComponent<CoopThreadVisual>();
        // 描画後に同じ経路を読む。ここで再計算して見た目と判定を食い違わせない。
        if (path == null || !path.isActiveAndEnabled || !path.IsValid || visual == null || !visual.IsDrawing)
        { Clear(); debugStatus = "有効な糸の経路待ち"; return; }
        Evaluate(path.Points, CoopThreadWrapTarget.Active);
    }
    internal void Evaluate(IReadOnlyList<Vector3> points, IList<CoopThreadWrapTarget> targets)
    {
        CoopThreadLoopMath.FindLoops(points, crossingHeightTolerance, minimumLoopArea, loops);
        loopCount = loops.Count; current.Clear();
        foreach (var target in targets)
        {
            if (target == null || !target.isActiveAndEnabled || !target.gameObject.activeInHierarchy) continue;
            Vector3 center = target.WorldCenter;
            foreach (var loop in loops)
            {
                if (Mathf.Abs(center.y - loop.Height) > Mathf.Max(0.05f, target.halfHeight)) continue;
                if (CoopThreadLoopMath.Contains(loop, center)) { current.Add(target); break; }
            }
        }
        enclosedCount = current.Count;
        debugStatus = loopCount == 0 ? "糸の交差による輪なし" : "輪=" + loopCount + " 包囲中=" + enclosedCount;
        foreach (var target in current)
        {
            if (previous.Contains(target)) continue;
            if (logOnEnclosed) Debug.Log("[Thread] 包囲成立：" + target.gameObject.name, target);
            Enclosed?.Invoke(target);
            if (!defeatOnEnclosed || target == null || !target.gameObject.activeInHierarchy) continue;
            EnemyHealth health = target.GetComponentInParent<EnemyHealth>();
            if (health == null) health = target.GetComponentInChildren<EnemyHealth>();
            if (health == null)
            {
                Debug.LogWarning("[Thread] 包囲した敵にEnemyHealthがありません：" + target.gameObject.name, target);
                continue;
            }
            if (health.TryDefeatByThread()) CoopGameSession.Instance?.NotifyThreadDefeat();
        }
        previous.Clear(); foreach (var target in current) previous.Add(target);
    }
    private void Clear() { loops.Clear(); current.Clear(); previous.Clear(); loopCount = enclosedCount = 0; }
    private void OnDisable() { Clear(); }
}
