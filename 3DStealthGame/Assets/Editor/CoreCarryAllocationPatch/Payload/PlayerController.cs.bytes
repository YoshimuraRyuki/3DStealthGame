using UnityEngine;
using System.Collections;
using UnityEngine.UI;
using UnityEngine.InputSystem;

/// <summary>
/// プレイヤーの移動・動作・足音を管理するクラス。
/// 自分のプレイヤーのときだけ入力を受け付ける。
/// 自分のプレイヤーのときだけ入力を受け付ける。
/// 相手のプレイヤーはサーバーから受け取った位置情報で動く。
/// </summary>
public class PlayerController : MonoBehaviour
{
    #region インスペクター設定

    [Header("操作設定")]
    public bool isLocalPlayer = false;

    [Header("移動速度")]
    public float walkSpeed = 5.0f;
    [HideInInspector]
    public float crouchSpeed = 2.5f;

    [Header("移動の手触り")]
    [SerializeField, Min(0.1f)] private float acceleration = 34f;
    [SerializeField, Min(0.1f)] private float deceleration = 42f;
    [SerializeField, Min(0.1f)] private float turnSharpness = 18f;
    [SerializeField, Range(0f, 0.5f)] private float inputDeadZone = 0.1f;

    [Header("足音設定")]
    public float sneakVolume = 5f;
    public float walkVolume = 15f;
    public delegate void SoundEventHandler(Vector3 position, float volume);
    public event SoundEventHandler OnMakeSound;

    [Header("リスポーン演出")]
    public Image catchFadePanel;
    public Text catchText;

    #endregion

    #region フィールド

    private Rigidbody _rb;
    private PlayerDashController dash;
    public bool IsDashing => dash != null && dash.IsDashing;
    private Vector3 transportVelocity;
    private bool UsesTransport => CoopGameSession.Instance != null && CoopGameSession.Instance.UnifiedTransportActive;
    public Vector3 TransportInput => new Vector3(_moveInput.x, 0f, _moveInput.y);
    public bool TransportCanMove => gameObject.activeInHierarchy && (!isLocalPlayer || enabled) && !IsShotLocked && !isPlayerMoveStop && !isAction && !IsFading;
    public float TransportAcceleration => Mathf.Max(0.1f, acceleration);
    public float TransportDeceleration => Mathf.Max(0.1f, deceleration);
    public void PresentTransport(Vector3 velocity)
    {
        transportVelocity = velocity;
        SetAnimationBool("Run", new Vector2(velocity.x, velocity.z).sqrMagnitude > 0.0225f);
        SetAnimationBool("Sneak", false);
        if (velocity.sqrMagnitude > 0.0225f && CoopGameSession.Instance != null && CoopGameSession.Instance.IsHost && isLocalPlayer)
            MakeSound(transform.position, walkVolume);
    }

    private Vector3 _aimDirection;
    private bool _hasAimDirection;
    private float shotLockUntil;
    private Vector3 shotFacing;
    public bool IsShotLocked => Time.time < shotLockUntil;
    public Vector3 GetMoveDirection() => new Vector3(_moveInput.x, 0f, _moveInput.y);
    public void BeginShotLock(Vector3 direction, float duration)
    {
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.001f) direction = transform.forward;
        shotFacing = direction.normalized;
        shotLockUntil = Time.time + duration;
        Quaternion facing = Quaternion.LookRotation(shotFacing, Vector3.up);
        if (_rb != null && !_rb.isKinematic)
        {
            _rb.velocity = new Vector3(0f, _rb.velocity.y, 0f);
            _rb.rotation = facing;
        }
        else transform.rotation = facing;
    }
    public void CancelShotLock() { shotLockUntil = 0f; }
    public void ExtendShotLock(float seconds)
    {
        shotLockUntil = Mathf.Max(shotLockUntil, Time.time + Mathf.Max(0f, seconds));
    }

    // 入力管理
    private Vector2 _moveInput;
    private PlayerInput playerInput;
    private InputAction moveAction;
    // 旧パンチ処理との互換用。入力自体は後期版では購読しない。
    public System.Action OnPunchInput;

    Animator Am;

    // Prefer the existing root Animator. Ignore inactive models and unconfigured Animators.
    private Animator ResolveAnimator()
    {
        if (CanPresentAnimation(Am)) return Am;
        Am = GetComponent<Animator>();
        if (!CanPresentAnimation(Am))
        {
            Am = null;
            foreach (Animator candidate in GetComponentsInChildren<Animator>())
            {
                if (!CanPresentAnimation(candidate)) continue;
                Am = candidate;
                break;
            }
        }
        if (Am != null) Am.applyRootMotion = false;
        return Am;
    }

    private static bool CanPresentAnimation(Animator animator)
    {
        return animator != null && animator.isActiveAndEnabled && animator.runtimeAnimatorController != null;
    }

    #region アニメーション情報の再利用（移動・入力の計算は変更しない）

    // CORE_CARRY_ANIMATOR_PARAMETER_CACHE_V1
    private Animator parameterCacheAnimator;
    private RuntimeAnimatorController parameterCacheController;
    private AnimatorControllerParameter[] parameterCache;

    private bool HasAnimationParameter(Animator animator, string name, AnimatorControllerParameterType type)
    {
        if (animator == null) return false;
        RuntimeAnimatorController controller = animator.runtimeAnimatorController;
        if (parameterCache == null || parameterCacheAnimator != animator || parameterCacheController != controller)
        {
            parameterCache = animator.parameters;
            parameterCacheAnimator = animator;
            parameterCacheController = controller;
        }
        foreach (AnimatorControllerParameter parameter in parameterCache)
            if (parameter.name == name && parameter.type == type) return true;
        return false;
    }

    #endregion

    private void SetAnimationBool(string name, bool value)
    {
        Animator animator = ResolveAnimator();
        if (HasAnimationParameter(animator, name, AnimatorControllerParameterType.Bool))
            animator.SetBool(name, value);
    }

    private void SetAnimationTrigger(string name)
    {
        Animator animator = ResolveAnimator();
        if (HasAnimationParameter(animator, name, AnimatorControllerParameterType.Trigger))
            animator.SetTrigger(name);
    }

    GlobalCamera Ca;
    public bool isAnimationStart = false;

    public bool isAction = false;
    public bool isPlayerMoveStop = false; // 移動停止フラグ（スイッチ操作中など）
    public bool isSneaking = false;

    public bool _isFading = false; // フェード中フラグ
    public bool IsFading => _isFading;

    public string lastTrigger = ""; // 最後に発火した動作トリガー（同期用）


    #endregion

    #region Unityイベント

    void Awake()
    {
        _rb = GetComponent<Rigidbody>();
        if (_rb != null)
        {
            _rb.constraints = RigidbodyConstraints.FreezeRotation;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
        }
        ResolveAnimator();
        GameObject mainCamera = GameObject.Find("Main Camera");
        if (mainCamera != null)
            Ca = mainCamera.GetComponent<GlobalCamera>();

        // 入力管理の初期化
        playerInput = GetComponent<PlayerInput>();
        if (playerInput != null)
            moveAction = playerInput.actions.FindAction("Move", false);


        dash = GetComponent<PlayerDashController>();
        if (dash == null && playerInput != null) dash = gameObject.AddComponent<PlayerDashController>();

        /*if (playerInput != null && GetComponent<PlayerCombatController>() == null)
            gameObject.AddComponent<PlayerCombatController>();*/

    }

    private void OnEnable()
    {
        // 後期版ではパンチとスニーク入力を使用しない。
        isSneaking = false;
    }

    private void OnDisable()
    {
        if (isLocalPlayer)
            SoundManager.Instance?.StopWalk();
    }

    void Update()
    {
        if (!isLocalPlayer) return;

        if (CoopGameSession.Instance != null && CoopGameSession.Instance.IntroPaused)
        {
            SoundManager.Instance?.StopWalk();
            return;
        }
        CaptureInput();

        bool isActuallyMoving = GetHorizontalSpeed() > 0.15f;

        SetAnimationBool("Run", isActuallyMoving);
        SetAnimationBool("Sneak", false);

        if (isActuallyMoving)
            SoundManager.Instance?.StartWalk();
        else
            SoundManager.Instance?.StopWalk();
    }

    void FixedUpdate()
    {
        if (!isLocalPlayer || UsesTransport) return;
        if (dash != null && dash.TickDash(Time.fixedDeltaTime))
        {
            MakeSound(transform.position, walkVolume);
            return;
        }
        ApplyMovement();
    }

    #endregion

    #region 入力管理

    /// <summary>攻撃ボタンが押されたとき</summary>
    public void OnPunch(InputAction.CallbackContext context)
    {
        if (!context.performed) return;
        OnPunchInput?.Invoke();
    }

    /// <summary>忍び歩きボタンが押されたとき</summary>
    public void OnSneakStart(InputAction.CallbackContext context)
    {
        isSneaking = false;
    }

    /// <summary>忍び歩きボタンが離されたとき</summary>
    public void OnSneakEnd(InputAction.CallbackContext context)
    {
        isSneaking = false;
    }

    #endregion

    #region 入力処理

    /// <summary>
    /// 入力を取得してアニメーションと足音を制御する
    /// </summary>
    private void CaptureInput()
    {
        // 移動停止中
        if (isPlayerMoveStop)
        {
            _moveInput = Vector2.zero;
            if (_rb != null && !_rb.isKinematic) _rb.velocity = Vector3.zero;
            //SetAnimationBool("Run", false);
            //SetAnimationBool("Sneak", false);
            return;
        }

        _moveInput = moveAction != null ? moveAction.ReadValue<Vector2>() : Vector2.zero;

        if (_moveInput.sqrMagnitude < inputDeadZone * inputDeadZone)
            _moveInput = Vector2.zero;
        else
            _moveInput = Vector2.ClampMagnitude(_moveInput, 1f);

        if (Ca != null && Ca.IsTransitioning)
        {
            _moveInput = Vector2.zero;
        }

    }

    #endregion

    #region 移動処理

    /// <summary>
    /// 実際の移動・向き変更・足音発生を行う
    /// </summary>
    private void ApplyMovement()
    {
        CoopPlayerStateController coop = GetComponent<CoopPlayerStateController>();
        if ((coop != null && (coop.IsStunned || (CoopGameSession.Instance != null && (CoopGameSession.Instance.Cleared || CoopGameSession.Instance.IsResetting || !CoopGameSession.Instance.Ready)))) || IsShotLocked || isPlayerMoveStop)
        {
            if (_rb != null && !_rb.isKinematic)
                _rb.velocity = new Vector3(0f, _rb.velocity.y, 0f);
            return;
        }
        Vector3 moveDir = new Vector3(_moveInput.x, 0, _moveInput.y);

        if (_rb != null && !_rb.isKinematic)
        {
            Vector3 currentHorizontalVelocity = new Vector3(_rb.velocity.x, 0f, _rb.velocity.z);
            Vector3 targetHorizontalVelocity = moveDir * walkSpeed;
            float changeRate = moveDir.sqrMagnitude > 0f ? acceleration : deceleration;

            Vector3 nextHorizontalVelocity = Vector3.MoveTowards(
                currentHorizontalVelocity,
                targetHorizontalVelocity,
                changeRate * Time.fixedDeltaTime);

            if (CoopGameSession.Instance != null)
                nextHorizontalVelocity = CoopGameSession.Instance.Chain.LimitVelocity(transform, nextHorizontalVelocity, Time.fixedDeltaTime);
            _rb.velocity = new Vector3(
                nextHorizontalVelocity.x,
                _rb.velocity.y,
                nextHorizontalVelocity.z);
        }

        Vector3 facingDirection = moveDir;

        if (facingDirection.sqrMagnitude > 0f)
        {
            Quaternion targetRotation = Quaternion.LookRotation(facingDirection, Vector3.up);
            float rotationBlend = 1f - Mathf.Exp(-turnSharpness * Time.fixedDeltaTime);

            if (_rb != null)
                _rb.MoveRotation(Quaternion.Slerp(_rb.rotation, targetRotation, rotationBlend));
            else
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, rotationBlend);

        }

        if (moveDir.sqrMagnitude > 0f)
            MakeSound(transform.position, walkVolume);
    }

    private float GetHorizontalSpeed()
    {
        if (UsesTransport) return new Vector2(transportVelocity.x, transportVelocity.z).magnitude;
        if (_rb == null) return 0f;
        return new Vector2(_rb.velocity.x, _rb.velocity.z).magnitude;
    }

    /// <summary>照準中に、移動方向とは別の方向へプレイヤーを向ける。</summary>
    public void SetAimDirection(Vector3 worldDirection)
    {
        worldDirection.y = 0f;
        if (worldDirection.sqrMagnitude < 0.0001f) return;

        _aimDirection = worldDirection.normalized;
        _hasAimDirection = true;
    }

    /// <summary>照準を解除し、再び移動方向を向くようにする。</summary>
    public void ClearAimDirection()
    {
        _hasAimDirection = false;
    }

    public Vector3 GetFacingDirection()
    {
        return _hasAimDirection ? _aimDirection : transform.forward;
    }

    #endregion

    #region アクション処理

    /// <summary>
    /// 敵を攻撃するアニメーションを再生する
    /// </summary>
    public void PunchEnemy()
    {
        if (isAction) return;
        //isAction = true;
        Ca.ActionCameraTrue();
        SetAnimationTrigger("PunchEnemy");
        lastTrigger = "PunchEnemy";
    }

    /// <summary>
    /// 敵への攻撃アニメーションの開始フラグを立てる
    /// </summary>
    public void StartAnimationEnemy()
    {
        isAnimationStart = true;
    }

    /// <summary>
    /// スイッチを操作するアニメーションを再生する
    /// </summary>
    public void PunchSwitch()
    {
        //if (isAction) return;
        print("スイッチアニメーション起動");
        //SetAnimationBool("Run", false);
        //SetAnimationBool("Sneak", false);
        Ca.ActionCameraTrue();
        SetAnimationTrigger("PunchSwitch");
        lastTrigger = "PunchSwitch";
    }

	/// <summary>
	/// 現在の動作状態を文字列で返す（同期用）
	/// </summary>
	public string GetAnimState()
    {
        Animator animator = ResolveAnimator();
        if (HasAnimationParameter(animator, "Run", AnimatorControllerParameterType.Bool) && animator.GetBool("Run")) return "run";
        if (HasAnimationParameter(animator, "Sneak", AnimatorControllerParameterType.Bool) && animator.GetBool("Sneak")) return "sneak";
        return "idle";
    }

	/// <summary>
	/// アクション終了時にアニメーションイベントから呼ばれる
	/// </summary>
	public void EndAction()
    {
        isAction = false;
    }

    /// <summary>
    /// 移動停止フラグを解除する
    /// </summary>
    public void EndMove()
    {
        isPlayerMoveStop = false;
        SetAnimationTrigger("Idle");
        Ca.ActionCameraFalse();
    }

    #endregion

    #region 足音処理

    void MakeSound(Vector3 position, float volume)
    {
        OnMakeSound?.Invoke(position, volume);
    }

    public bool IsSneaking => false;

    #endregion

    #region リスポーン処理

    // Kept for Ryuki-side callers and existing serialized events.
    // RespawnPointの旧プレイヤー接触は無視する。復帰先はコア到達時だけホストが登録する。
    public void SetRespawnPoint(Transform point) { }
    public void Respawn() { CoopGameSession.Instance?.StaggerPlayer(gameObject); }
    public void RespawnWithEffectPublic() { Respawn(); }

    public void BeginStagger()
    {
        if (dash != null) dash.CancelDash();
        CancelShotLock();
        _moveInput = Vector2.zero;
        if (_rb != null && !_rb.isKinematic)
            _rb.velocity = new Vector3(0f, _rb.velocity.y, 0f);
        SetAnimationBool("Run", false);
        SetAnimationBool("Sneak", false);
    }

    private IEnumerator CheckPosition()
    {
        yield return new WaitForSeconds(0.1f);
        Debug.Log("0.1秒後：" + transform.position);

        yield return new WaitForSeconds(0.4f);
        Debug.Log("0.5秒後：" + transform.position);
    }

    #endregion
}
