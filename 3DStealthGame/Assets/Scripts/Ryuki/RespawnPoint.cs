using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class RespawnPoint : MonoBehaviour
{
    [Header("色設定")]
    [SerializeField] private Material activeMaterial;
    private MeshRenderer meshRenderer;

    private void Awake()
    {
        // GetComponentを使うことで、このオブジェクト自身のMeshRendererだけを取得する
        meshRenderer = GetComponent<MeshRenderer>();
    }

    private void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("Core"))
        {
            ChangeColorToPink();
        }
    }

    private void ChangeColorToPink()
    {
        if (meshRenderer == null) return;
        if (activeMaterial != null)
        {
            meshRenderer.material = activeMaterial;
            return;
        }
    }
}
