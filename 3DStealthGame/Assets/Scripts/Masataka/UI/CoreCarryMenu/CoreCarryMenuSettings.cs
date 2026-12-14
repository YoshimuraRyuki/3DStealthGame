using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>展示用UIの共通設定。ゲーム中の生成・物理・通信先には介入しない。</summary>
public sealed class CoreCarryMenuSettings : ScriptableObject
{
    [HideInInspector] public bool enablePresentation = true; // v1互換。v2は常に新UIを使用。
    [Header("展示用の固定ルーム。空欄ならIDを並べた先頭（満員でも別室へ移らない）")]
    public string fixedRoomId = "";
    public bool allowDebugRoomSelection = true;
    [Range(1, 8)] public int maxNameLength = 8;
    [Header("マキナスは公式取得後に優先使用。取得前は既存フォント")]
    public Font fallbackJapaneseFont;
    public Font latinFont;
    public InputActionAsset uiActions;
    public Texture2D background;
    public Texture2D blueGuardian;
    public Texture2D pinkGuardian;
}
