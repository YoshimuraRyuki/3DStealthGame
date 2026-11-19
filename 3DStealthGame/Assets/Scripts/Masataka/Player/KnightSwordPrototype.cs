using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>攻撃中は全身をFBXの斬撃に置き換える。位置の移動はPlayerControllerに任せる。</summary>
[DefaultExecutionOrder(200)]
[DisallowMultipleComponent]
[RequireComponent(typeof(Animator), typeof(PlayerInput))]
public sealed class KnightSwordPrototype : MonoBehaviour
{
    [SerializeField, Min(0.1f)] private float swordScale = 1f;
    private float rigScale;
    private Transform hand;
    private GameObject gripAnchor;
    private Vector3 gripLocalPosition;
    private Quaternion handBasis;
    private int staggerLayer = -1;
    private float staggerReleaseAt;
    [Header("全身の斬撃・移動は継続")]
    [SerializeField, Min(0.1f)] private float playbackSpeed = 1f;
    [SerializeField] private bool holdToRepeat = true;
    [Header("軌跡")]
    [SerializeField] private bool enableSwordTrail = false;
    [SerializeField] private Color trailColor = new Color(0.55f, 0.85f, 1f, 0.7f);
    private const string LayerName = "SwordFullBody";
    private static readonly int PoseTime = Animator.StringToHash("SwordUpperPoseTime");
    private static readonly int SlashState = Animator.StringToHash("SwordFullBody.Slash");
    private AnimationClip attackClip;
    private Animator animator;
    private PlayerController player;
    private PlayerInput input;
    private InputAction fire;
    private GameObject sword;
    private TrailRenderer trail;
    private Material[] ownedMaterials;
    private int attackLayer = -1;
    private float normalizedTime;
    private bool initialized, playing, wasHeld, warnedCombat;
    public bool IsSwinging => playing;

    private void Start()
    {
        animator = GetComponent<Animator>(); player = GetComponent<PlayerController>();
        input = GetComponent<PlayerInput>();
        fire = input.actions != null ? input.actions.FindAction("Fire", false) : null;
        if (player == null || !animator.isHuman || animator.avatar == null || !animator.avatar.isValid)
        { Debug.LogError("[KnightSwordPrototype] PlayerControllerと有効なHumanoid Animatorが付いている場所に追加してください。", this); enabled = false; return; }
        attackLayer = animator.GetLayerIndex(LayerName);
        foreach (AnimationClip clip in Resources.LoadAll<AnimationClip>("Animations/Masataka/SwordUpperBody/StableSlash"))
            if (clip.name == "StableSlash" && clip.isHumanMotion) { attackClip = clip; break; }
        if (attackLayer < 0 || !animator.HasState(attackLayer, SlashState) || attackClip == null || attackClip.length <= 0f)
        { Debug.LogError("[KnightSwordPrototype] 再生前にInspector下部の「移動できる全身斬撃に切り替え」を押してください。", this); enabled = false; return; }
        staggerLayer = animator.GetLayerIndex("PlayerStagger");
        hand = animator.GetBoneTransform(HumanBodyBones.RightHand);
        Transform arm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
        Transform elbow = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
        if (hand == null || arm == null || elbow == null)
        { Debug.LogError("[KnightSwordPrototype] 右腕のHumanoid設定を確認してください。", this); enabled = false; return; }
        GameObject model = Resources.Load<GameObject>("Masataka/SwordPrototype/KnightSword");
        if (model == null)
        { Debug.LogError("[KnightSwordPrototype] 同梱の剣モデルがありません。", this); enabled = false; return; }
        Transform index = animator.GetBoneTransform(HumanBodyBones.RightIndexProximal);
        Transform little = animator.GetBoneTransform(HumanBodyBones.RightLittleProximal);
        Transform middle = animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
        Vector3 fingers = middle != null ? middle.position - hand.position : hand.forward * 0.06f;
        Vector3 across = index != null && little != null ? index.position - little.position : hand.up;
        if (Vector3.Cross(fingers, across).sqrMagnitude < 0.00000001f) { fingers = hand.forward * 0.06f; across = hand.up; }
        handBasis = Quaternion.Inverse(hand.rotation) * Quaternion.LookRotation(fingers, across);
        gripLocalPosition = hand.InverseTransformVector(fingers * 0.55f);
        TryBindGrip(middle, index, little);
        float size = (Vector3.Distance(arm.position, elbow.position) + Vector3.Distance(elbow.position, hand.position)) / 0.58f;
        rigScale = size;
        gripAnchor = new GameObject("SwordGrip_Auto"); gripAnchor.transform.SetParent(hand, false);
        gripAnchor.transform.localPosition = gripLocalPosition; gripAnchor.transform.localRotation = handBasis;
        sword = Instantiate(model, gripAnchor.transform, false); sword.name = "KnightSword_FullBodyMotion";
        sword.transform.localRotation = Quaternion.AngleAxis(90f, Vector3.up);
        UpdateSwordMount();
        foreach (Collider collider in sword.GetComponentsInChildren<Collider>()) collider.enabled = false;
        SetupMaterials();
        GameObject tip = new GameObject("BladeTrailTip"); tip.transform.SetParent(sword.transform, false);
        tip.transform.localPosition = new Vector3(0f, 0.82f, 0f);
        trail = tip.AddComponent<TrailRenderer>(); trail.sharedMaterial = MakeMaterial("SwordTrail", trailColor, false);
        trail.time = 0.075f; trail.minVertexDistance = 0.025f; trail.widthMultiplier = 0.14f * size * swordScale;
        trail.startColor = trailColor; trail.endColor = new Color(trailColor.r, trailColor.g, trailColor.b, 0f);
        trail.widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f); trail.numCornerVertices = 2; trail.numCapVertices = 2;
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; trail.receiveShadows = false; trail.emitting = false;
        var materials = new System.Collections.Generic.List<Material>(ownedMaterials);
        materials.Add(trail.sharedMaterial); ownedMaterials = materials.ToArray();
        initialized = true;
        sword.SetActive(false);
    }

    private void TryBindGrip(Transform middle, Transform index, Transform little)
    {
        if (middle == null || index == null || little == null) return;
        foreach (SkinnedMeshRenderer skin in GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (skin.sharedMesh == null) continue;
            Transform[] bones = skin.bones;
            Matrix4x4[] bind = skin.sharedMesh.bindposes;
            int h = System.Array.IndexOf(bones, hand), m = System.Array.IndexOf(bones, middle);
            int i = System.Array.IndexOf(bones, index), l = System.Array.IndexOf(bones, little);
            if (h < 0 || m < 0 || i < 0 || l < 0 || h >= bind.Length || m >= bind.Length || i >= bind.Length || l >= bind.Length) continue;
            Vector3 finger = (bind[h] * bind[m].inverse).MultiplyPoint3x4(Vector3.zero);
            Vector3 across = (bind[h] * bind[i].inverse).MultiplyPoint3x4(Vector3.zero) -
                (bind[h] * bind[l].inverse).MultiplyPoint3x4(Vector3.zero);
            if (finger.sqrMagnitude < 0.000001f || Vector3.Cross(finger, across).sqrMagnitude < 0.00000001f) continue;
            gripLocalPosition = finger * 0.55f;
            handBasis = Quaternion.LookRotation(finger, across);
            return;
        }
    }

    private void UpdateSwordMount()
    {
        if (sword == null || hand == null) return;
        Vector3 scale = hand.lossyScale;
        float size = Mathf.Max(0.1f, swordScale) * rigScale;
        Vector3 localSize = new Vector3(size / Mathf.Max(0.0001f, Mathf.Abs(scale.x)),
            size / Mathf.Max(0.0001f, Mathf.Abs(scale.y)), size / Mathf.Max(0.0001f, Mathf.Abs(scale.z)));
        sword.transform.localScale = localSize;
        // 同梱モデルの柄の中心。拡大してもこの点が握り位置から動かない。
        Vector3 modelGrip = new Vector3(0f, -0.04f, 0f);
        sword.transform.localPosition = Vector3.zero - sword.transform.localRotation * Vector3.Scale(localSize, modelGrip);
    }

    private bool StaggerBlocksWeapon()
    {
        var state = GetComponent<CoopPlayerStateController>();
        bool active = state != null && state.IsStunned;
        if (animator != null && staggerLayer >= 0 && staggerLayer < animator.layerCount)
            active |= animator.GetLayerWeight(staggerLayer) > 0.001f;
        if (active) staggerReleaseAt = Time.time + 0.10f;
        return active || Time.time < staggerReleaseAt;
    }

    private bool Held()
    {
        if (fire != null) return fire.IsPressed();
        foreach (var device in input.devices)
        {
            if (device is Gamepad pad && pad.rightTrigger.isPressed) return true;
            if (device is Mouse mouse && mouse.leftButton.isPressed) return true;
        }
        return false;
    }
    private bool CanAttack()
    {
        if (StaggerBlocksWeapon()) return false;
        if (player == null || !player.isLocalPlayer || player.IsDashing || player.IsFading ||
            player.isAction || player.isPlayerMoveStop || player.IsShotLocked) return false;
        var session = CoopGameSession.Instance;
        if (session != null && (!session.Ready || session.Cleared)) return false;
        var state = GetComponent<CoopPlayerStateController>();
        if (state != null && state.AttackBlocked) return false;
        var carrier = GetComponent<PlayerCoreCarrier>();
        if (carrier != null && carrier.HasCore) return false;
        var combat = GetComponent<PlayerCombatController>();
        if (combat != null && combat.enabled)
        {
            if (!warnedCombat) { Debug.LogWarning("[KnightSwordPrototype] 試作中はPlayerCombatControllerをOFFにしてください。", this); warnedCombat = true; }
            return false;
        }
        return true;
    }
    private void Update()
    {
        if (!initialized) return;
        bool held = Held(), pressed = held && !wasHeld; wasHeld = held;
        if (!CanAttack()) { Cancel(); return; }
        if (!playing && (holdToRepeat ? held : pressed))
        {
            normalizedTime = 0f; playing = true;
            animator.SetFloat(PoseTime, 0f);
            animator.Play(SlashState, attackLayer, 0f);
        }
        else if (playing)
        {
            normalizedTime += Time.deltaTime * Mathf.Max(0.1f, playbackSpeed) / attackClip.length;
            if (normalizedTime >= 1f)
            {
                if (holdToRepeat && held)
                {
                    normalizedTime = 0f;
                    animator.Play(SlashState, attackLayer, 0f);
                }
                else { Cancel(); return; }
            }
        }
        if (!playing) return;
        animator.SetFloat(PoseTime, normalizedTime);
        // 攻撃中は足も含めて完全に置き換える。歩行とのブレンドは行わない。
        animator.SetLayerWeight(attackLayer, 1f);
        bool cutting = normalizedTime >= 0.48f && normalizedTime <= 0.72f;
        if (enableSwordTrail && cutting && !trail.emitting) trail.Clear();
        trail.emitting = enableSwordTrail && cutting;
    }
    private void LateUpdate()
    {
        if (!initialized) return;
        bool allowed = CanAttack();
        if (!allowed) Cancel();
        sword.SetActive(playing && allowed);
    }
    private void Cancel()
    {
        playing = false; normalizedTime = 0f;
        if (animator != null && animator.isActiveAndEnabled && attackLayer >= 0 && attackLayer < animator.layerCount)
            animator.SetLayerWeight(attackLayer, 0f);
        if (trail != null) { trail.emitting = false; trail.Clear(); }
        if (sword != null) sword.SetActive(false);
    }
    private void OnEnable() { wasHeld = true; }
    private void OnDisable() { Cancel(); if (sword != null) sword.SetActive(false); }
    private void OnDestroy()
    {
        if (gripAnchor != null) Destroy(gripAnchor);
        else if (sword != null) Destroy(sword);
        if (ownedMaterials != null) foreach (Material material in ownedMaterials) if (material != null) Destroy(material);
    }
    private void SetupMaterials()
    {
        var palette = new System.Collections.Generic.List<Material>();
        foreach (Renderer renderer in sword.GetComponentsInChildren<Renderer>())
        {
            Material[] slots = renderer.sharedMaterials;
            for (int i = 0; i < slots.Length; i++)
            {
                string n = slots[i] != null ? slots[i].name : "Blade";
                Color color = n.Contains("Gold") ? new Color(0.72f, 0.44f, 0.13f) :
                    n.Contains("Leather") ? new Color(0.10f, 0.16f, 0.22f) :
                    n.Contains("Inset") ? new Color(0.05f, 0.55f, 0.85f) :
                    n.Contains("Edge") ? new Color(0.85f, 0.93f, 0.98f) : new Color(0.42f, 0.55f, 0.65f);
                slots[i] = MakeMaterial(n, color, true); palette.Add(slots[i]);
            }
            renderer.sharedMaterials = slots;
        }
        ownedMaterials = palette.ToArray();
    }

    private static Material MakeMaterial(string name, Color color, bool lit)
    {
        Shader shader = Shader.Find(lit ? "Universal Render Pipeline/Lit" : "Universal Render Pipeline/Particles/Unlit");
        if (shader == null) shader = Shader.Find(lit ? "Standard" : "Sprites/Default");
        if (shader == null) shader = Shader.Find("Unlit/Color");
        var material = new Material(shader) { name = name };
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        if (material.HasProperty("_Color")) material.SetColor("_Color", color);
        if (lit)
        {
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", name.Contains("Leather") ? 0f : 0.65f);
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0.5f);
        }
        else if (material.HasProperty("_Surface"))
        {
            material.SetFloat("_Surface", 1f);
            material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            material.SetInt("_ZWrite", 0);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.renderQueue = 3000;
        }
        return material;
    }


}
