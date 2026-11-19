using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class LaserManager : MonoBehaviour
{
    #region 宣言

    [Header("レーザー設定")]
    float inactiveTime = 3f; // 完全に消えている時間
    float warningTime = 1f;  // 予備動作の時間
    float activeTime = 3;      // 表示する時間

    [SerializeField] private float warningScaleRatio = 0.2f; // 予備動作の太さ倍率
    [SerializeField] private Material activeMaterial;        // 本照射時のマテリアル（赤など）
    [SerializeField] private Material warningMaterial;       // 予備動作時のマテリアル（半透明の赤や黄色など）

    bool startActive = true;

    MeshRenderer meshRenderer;
    Collider laserCollider;
    private Vector3 defaultScale;

    #endregion

    #region レーザーONOFF切り替え処理

    /// <summary>
    /// 指定秒数おきにレーザーのON/OFFを切り替えるコルーチン
    /// </summary>
    private IEnumerator LaserCycleRoutine()
    {
        while (true)
        {
            // 非表示
            SetState(isVisible: false, isDanger: false, isWarning: false);
            yield return new WaitForSeconds(inactiveTime);

            // 予備動作
            SetState(isVisible: true, isDanger: false, isWarning: true);
            yield return new WaitForSeconds(warningTime);

            // 表示
            SetState(isVisible: true, isDanger: true, isWarning: false);
            yield return new WaitForSeconds(activeTime);
        }
    }

    private void SetState(bool isVisible, bool isDanger, bool isWarning)
    {
        if (meshRenderer != null)
        {
            meshRenderer.enabled = isVisible;
            if (isVisible)
            {
                // マテリアルが設定されていれば切り替え
                if (isWarning && warningMaterial != null)
                    meshRenderer.material = warningMaterial;
                else if (!isWarning && activeMaterial != null)
                    meshRenderer.material = activeMaterial;
            }
        }

        // 当たり判定は本照射中のみ有効
        if (laserCollider != null)
        {
            laserCollider.enabled = isDanger;
        }

        // 太さの調整（一番長い軸＝レーザーの伸びる方向はそのまま維持する）
        if (isWarning)
        {
            Vector3 thinScale = defaultScale;
            if (defaultScale.x > defaultScale.z)
            {
                // 横レーザー（Xが長さ）の場合、YとZの太さだけ細くする
                thinScale.y *= warningScaleRatio;
                thinScale.z *= warningScaleRatio;
            }
            else
            {
                // 縦レーザー（Zが長さ）の場合、XとYの太さだけ細くする
                thinScale.x *= warningScaleRatio;
                thinScale.y *= warningScaleRatio;
            }
            transform.localScale = thinScale;
        }
        else
        {
            transform.localScale = defaultScale;
        }
    }

    #endregion

    #region Unityイベント

    void Awake()
    {
        meshRenderer = GetComponent<MeshRenderer>();
        laserCollider = GetComponent<Collider>();
    }

    // Start is called before the first frame update
    void Start()
    {
        defaultScale = transform.localScale;

        StartCoroutine(LaserCycleRoutine());
    }

    private void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("Player"))
        {

        }
    }
    #endregion
}
