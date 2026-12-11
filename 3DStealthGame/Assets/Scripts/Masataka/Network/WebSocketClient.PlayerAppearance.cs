using UnityEngine;

public partial class WebSocketClient
{
    [Header("Player2（ゲスト）のPrefab：空欄なら従来のPlayer Prefab")]
    [SerializeField] private GameObject guestPlayerPrefab;
    [Header("モデル本来の色を使う（旧色・アウトラインの上書きを停止）")]
    [SerializeField] private bool preservePlayerModelMaterials = true;

    private GameObject GetPlayerPrefab(int playerNumber)
    {
        return playerNumber == 2 && guestPlayerPrefab != null ? guestPlayerPrefab : playerPrefab;
    }

    private void ApplyPlayerAppearance(GameObject player, int playerNumber)
    {
        if (player == null || preservePlayerModelMaterials) return;
        Renderer renderer = player.GetComponentInChildren<Renderer>();
        Material material = playerNumber == 1 ? localPlayerMaterial : remotePlayerMaterial;
        if (renderer != null && material != null) renderer.material = material;
        AddOutlineMaterial(player, playerNumber == 1 ? localPlayerOutlineMaterial : remotePlayerOutlineMaterial);
    }
}
