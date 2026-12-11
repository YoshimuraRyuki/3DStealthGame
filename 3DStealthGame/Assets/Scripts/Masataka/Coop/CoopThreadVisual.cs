using UnityEngine;
using UnityEngine.Rendering;

/// <summary>共有経路を手と手の間に描画する糸。壁回避経路はCoopThreadPathが管理する。</summary>
[DisallowMultipleComponent, DefaultExecutionOrder(500)]
public sealed class CoopThreadVisual : MonoBehaviour
{
    [Header("接続点（指定した場合はこちらを優先）")]
    [SerializeField] private Transform firstPoint;
    [SerializeField] private Transform secondPoint;
    [Header("生成されたプレイヤーの手を自動で探す")]
    [SerializeField] private bool autoFindPlayers = true;
    [SerializeField] private string firstPlayerTag = "Player1";
    [SerializeField] private string secondPlayerTag = "Player2";
    [SerializeField] private HumanBodyBones firstHand = HumanBodyBones.LeftHand;
    [SerializeField] private HumanBodyBones secondHand = HumanBodyBones.RightHand;
    [Header("見た目")]
    [SerializeField, Min(0.001f)] private float width = 0.035f;
    [SerializeField] private Color color = new Color(1f, 0.27f, 0.23f, 1f);
    [SerializeField] private Material material;
    [SerializeField, Range(8, 64)] private int segments = 32;
    [Header("描画用のたるみ（移動できる距離とは無関係）")]
    [SerializeField, Min(0f)] private float visualLength = 6f;
    [SerializeField, Min(0f)] private float maxSag = 0.55f;
    [Header("描画用の揺れ")]
    [SerializeField, Min(0f)] private float sway = 0.045f;
    [SerializeField, Min(0f)] private float swaySpeed = 1.5f;
    [SerializeField, Range(0.01f, 0.25f)] private float followSeconds = 0.06f;

    private Transform autoFirst, autoSecond;
    private LineRenderer line;
    private GameObject visualObject;
    private Material ownedMaterial;
    private Vector3[] positions, velocities;
    private Vector3 previousFirst, previousSecond;
    private float nextSearch, phase;
    private bool settled, warnedTags, warnedShader;
    public bool IsDrawing => line != null && line.enabled && isActiveAndEnabled;
    private Object pushPreviewOwner;
    private CoopThreadPath path;
    public bool SuppressLegacyLine => (CoopGameSession.Instance != null && !CoopGameSession.Instance.IsHost) || IsDrawing || (isActiveAndEnabled && path != null && path.HasEndpoints);
    private void Awake()
    {
        path = GetComponent<CoopThreadPath>();
        if (path == null) path = gameObject.AddComponent<CoopThreadPath>();
    }

    public bool TryGetEndpoints(out Transform first, out Transform second)
    {
        ResolvePlayers();
        first = firstPoint != null ? firstPoint : (autoFindPlayers ? autoFirst : null);
        second = secondPoint != null ? secondPoint : (autoFindPlayers ? autoSecond : null);
        return first != null && second != null && first != second &&
            first.gameObject.activeInHierarchy && second.gameObject.activeInHierarchy;
    }
    // 試作中は描画を直線に合わせる。Inspectorに保存した揺れ・たるみ設定は残す。
    public void SetPushPreview(Object owner, bool active)
    {
        if (active) pushPreviewOwner = owner;
        else if (pushPreviewOwner == owner) pushPreviewOwner = null;
        settled = false;
    }

    // 動的生成側から呼ぶ場合用。接続先を渡すだけで、移動や判定は変更しない。
    public void SetEndpoints(Transform first, Transform second)
    {
        firstPoint = first; secondPoint = second;
        autoFindPlayers = false;
        settled = false;
    }

    private void OnEnable() { settled = false; nextSearch = 0f; }

    private void LateUpdate()
    {
        var session = CoopGameSession.Instance;
        if (session != null && session.UnifiedTransportActive)
        {
            if (path == null) path = GetComponent<CoopThreadPath>();
            if (path == null || !path.IsValid || path.Points.Count < 2 || !EnsureRenderer()) { Hide(); return; }
            Transform firstHand, secondHand;
            bool handsFound = TryGetEndpoints(out firstHand, out secondHand);
            // Only short hand connectors are cosmetic. The full committed route is shared by
            // collision, enclosure and both clients; never replace its authoritative anchors.
            bool firstConnector = handsFound && (firstHand.position - path.Points[0]).sqrMagnitude > 0.000001f;
            bool secondConnector = handsFound && (secondHand.position - path.Points[path.Points.Count - 1]).sqrMagnitude > 0.000001f;
            line.positionCount = path.Points.Count + (firstConnector ? 1 : 0) + (secondConnector ? 1 : 0);
            int at = 0;
            if (firstConnector) line.SetPosition(at++, firstHand.position);
            foreach (var point in path.Points) line.SetPosition(at++, point);
            if (secondConnector) line.SetPosition(at, secondHand.position);
            line.widthMultiplier = Mathf.Max(0.001f, width);
            line.startColor = line.endColor = color; line.enabled = true; settled = false; return;
        }
        if (session != null && !session.IsHost)
        {
            if (path == null) path = GetComponent<CoopThreadPath>();
            if (!session.UsesThreadSnapshotPlayback || !session.Ready || session.IsResetting ||
                path == null || !path.IsReplica || !path.IsValid || path.Points.Count < 2)
            { Hide(); return; }
            Transform handFirst, handSecond;
            if (!TryGetEndpoints(out handFirst, out handSecond) ||
                !Finite(handFirst.position) || !Finite(handSecond.position))
            { Hide(); return; }
            if (!EnsureRenderer()) return;
            line.positionCount = path.Points.Count;
            for (int i = 0; i < path.Points.Count; i++)
                line.SetPosition(i, i == 0 ? handFirst.position :
                    (i == path.Points.Count - 1 ? handSecond.position : path.Points[i]));
            line.widthMultiplier = Mathf.Max(0.001f, width);
            line.startColor = line.endColor = color; line.enabled = true;
            // 手元だけ現在の表示へ合わせる。受信経路そのものやホストの包囲判定は変更しない。
            settled = false; return;
        }
        ResolvePlayers();
        Transform a = firstPoint != null ? firstPoint : (autoFindPlayers ? autoFirst : null);
        Transform b = secondPoint != null ? secondPoint : (autoFindPlayers ? autoSecond : null);
        if (a == null || b == null || !a.gameObject.activeInHierarchy || !b.gameObject.activeInHierarchy || a == b)
        { Hide(); return; }
        if (!EnsureRenderer()) return;
        Vector3 start = a.position, end = b.position;
        if (!Finite(start) || !Finite(end)) { Hide(); return; }
        if (path != null && path.isActiveAndEnabled)
        {
            if (!path.Refresh()) { Hide(); return; }
            line.positionCount = path.Points.Count;
            for (int i = 0; i < path.Points.Count; i++) line.SetPosition(i, path.Points[i]);
            line.widthMultiplier = Mathf.Max(0.001f, width);
            line.startColor = line.endColor = color; line.enabled = true;
            settled = false; return;
        }
        int count = Mathf.Clamp(segments, 8, 64) + 1;
        if (positions == null || positions.Length != count)
        {
            positions = new Vector3[count]; velocities = new Vector3[count];
            line.positionCount = count; settled = false;
        }
        line.positionCount = count;
        // 生成直後・ワープ・接続先変更で長い残像を引かない。
        if ((start - previousFirst).sqrMagnitude > 9f || (end - previousSecond).sqrMagnitude > 9f)
            settled = false;
        float dt = Mathf.Max(0f, Time.deltaTime);
        phase = Mathf.Repeat(phase + dt * Mathf.Max(0f, swaySpeed), Mathf.PI * 2f);
        for (int i = 0; i < count; i++)
        {
            float t = i / (float)(count - 1);
            bool pushing = pushPreviewOwner != null;
            Vector3 target = Sample(start, end, t, Mathf.Max(0f, visualLength),
                pushing ? 0f : Mathf.Max(0f, maxSag), pushing ? 0f : Mathf.Max(0f, sway), phase);
            if (pushing || !settled || i == 0 || i == count - 1)
            { positions[i] = target; velocities[i] = Vector3.zero; }
            else if (dt > 0f)
                positions[i] = Vector3.SmoothDamp(positions[i], target, ref velocities[i],
                    Mathf.Max(0.01f, followSeconds), Mathf.Infinity, Mathf.Min(dt, 0.1f));
        }
        // 両端には遅延や揺れを付けない。常に指定した手の位置へ一致させる。
        positions[0] = start; positions[count - 1] = end;
        line.widthMultiplier = Mathf.Max(0.001f, width);
        line.startColor = line.endColor = color;
        line.SetPositions(positions); line.enabled = true;
        previousFirst = start; previousSecond = end; settled = true;
    }

    // 描画形状だけを計算する。ここでの長さは移動制限や当たり判定に使用しない。
    internal static Vector3 Sample(Vector3 start, Vector3 end, float t,
        float length, float sagLimit, float swayAmount, float phase)
    {
        t = Mathf.Clamp01(t);
        if (t <= 0f) return start;
        if (t >= 1f) return end;
        float distance = Vector3.Distance(start, end);
        float slack = Mathf.Clamp01((length - distance) / Mathf.Max(0.01f, length));
        float sag = Mathf.Min(sagLimit, Mathf.Sqrt(Mathf.Max(0f, length * length - distance * distance)) * 0.25f);
        Vector3 sideways = Vector3.Cross(Vector3.up, end - start).normalized;
        if (sideways.sqrMagnitude < 0.001f) sideways = Vector3.right;
        float envelope = 4f * t * (1f - t);
        float wave = Mathf.Sin(phase + t * Mathf.PI * 2f) * swayAmount * slack * envelope;
        return Vector3.Lerp(start, end, t) + Vector3.down * (sag * envelope) + sideways * wave;
    }

    private void ResolvePlayers()
    {
        if (!autoFindPlayers || (firstPoint != null && secondPoint != null) || Time.unscaledTime < nextSearch) return;
        nextSearch = Time.unscaledTime + 0.5f;
        try
        {
            if (firstPoint == null && (autoFirst == null || !autoFirst.gameObject.activeInHierarchy))
                autoFirst = FindHand(firstPlayerTag, firstHand);
            if (secondPoint == null && (autoSecond == null || !autoSecond.gameObject.activeInHierarchy))
                autoSecond = FindHand(secondPlayerTag, secondHand);
        }
        catch (UnityException)
        {
            if (!warnedTags)
            { Debug.LogWarning("[CoopThreadVisual] Player1/Player2タグがありません。タグ名を合わせるか、First PointとSecond Pointを指定してください。", this); warnedTags = true; }
        }
    }

    private static Transform FindHand(string tag, HumanBodyBones bone)
    {
        if (string.IsNullOrEmpty(tag)) return null;
        GameObject actor = GameObject.FindGameObjectWithTag(tag);
        if (actor == null) return null;
        Animator animator = actor.GetComponentInChildren<Animator>();
        if (animator == null || !animator.isHuman || animator.avatar == null || !animator.avatar.isValid) return null;
        // 胴体や原点へのフォールバックはしない。手が見つかるまで非表示で待つ。
        if (bone != HumanBodyBones.LeftHand && bone != HumanBodyBones.RightHand) return null;
        return animator.GetBoneTransform(bone);
    }

    private bool EnsureRenderer()
    {
        if (line == null)
        {
            visualObject = new GameObject("ThreadVisual_Renderer");
            visualObject.transform.SetParent(transform, false);
            line = visualObject.AddComponent<LineRenderer>();
            line.useWorldSpace = true; line.enabled = false;
            line.alignment = LineAlignment.View; line.textureMode = LineTextureMode.Stretch;
            line.numCapVertices = 4; line.numCornerVertices = 4;
            line.shadowCastingMode = ShadowCastingMode.Off; line.receiveShadows = false;
        }
        if (material != null) line.sharedMaterial = material;
        else
        {
            if (ownedMaterial == null)
            {
                Shader shader = Resources.Load<Shader>("Masataka/Thread/ThreadVisual");
                if (shader == null) shader = Shader.Find("Sprites/Default");
                if (shader == null)
                {
                    if (!warnedShader) { Debug.LogError("[CoopThreadVisual] 同梱のResources内のThreadVisual.shaderをコピーしてください。", this); warnedShader = true; }
                    Hide(); return false;
                }
                ownedMaterial = new Material(shader) { name = "ThreadVisual_Runtime" };
            }
            line.sharedMaterial = ownedMaterial;
        }
        return true;
    }

    private static bool Finite(Vector3 v) => !(float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) ||
        float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z));
    private void Hide() { if (line != null) line.enabled = false; settled = false; }
    private void OnDisable() { Hide(); }
    private void OnDestroy()
    {
        if (visualObject != null) Destroy(visualObject);
        if (ownedMaterial != null) Destroy(ownedMaterial);
    }
}
