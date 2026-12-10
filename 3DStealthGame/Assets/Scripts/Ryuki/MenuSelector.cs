using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.InputSystem;

public class MenuSelector : MonoBehaviour
{
    [Header("既存UI")]
    [SerializeField] private InputField inputField;
    [SerializeField] private GameObject selectionVisual;
    [SerializeField] private GameObject nameInputButton;

    [Header("50音キーボード連携")]
    [SerializeField] private GameObject keyboardPanel;
    [SerializeField] private KeyboardGenerator keyboardGenerator;
    [SerializeField] private KanaInputManager kanaInputManager; // ★追加

    private bool isEditing;

    private IEnumerator Start()
    {
        if (keyboardPanel != null) keyboardPanel.SetActive(false);
        //if (inputField != null) inputField.interactable = false;

        yield return null;

        if (EventSystem.current != null && nameInputButton != null)
        {
            EventSystem.current.SetSelectedGameObject(null);
            EventSystem.current.SetSelectedGameObject(nameInputButton);
        }
    }

    void Update()
    {
        if (!isEditing || Gamepad.current == null) return;

        // ★Bボタン（buttonSouth）で1文字削除
        if (Gamepad.current.buttonSouth.wasPressedThisFrame)
        {
            if (kanaInputManager != null)
            {
                kanaInputManager.Backspace();
            }
        }

        // ★スタートボタン（startButton）で入力完了してキーボードを閉じる
        if (Gamepad.current.startButton.wasPressedThisFrame)
        {
            EndEdit();
        }
    }

    private void BlinkArrow()
    {
        selectionVisual.SetActive(!selectionVisual.activeSelf);
    }

    public void StartEdit()
    {
        if (isEditing) return;
        isEditing = true;

        if (keyboardPanel != null) keyboardPanel.SetActive(true);
        if (keyboardGenerator != null) keyboardGenerator.SelectFirstButton();

        InvokeRepeating(nameof(BlinkArrow), 0.3f, 0.5f);
    }

    //「決定」ボタンのOnClickからも呼べるようにpublicにする
    public void EndEdit()
    {
        if (!isEditing) return;
        isEditing = false;

        if (keyboardPanel != null) keyboardPanel.SetActive(false);

        CancelInvoke(nameof(BlinkArrow));
        selectionVisual.SetActive(true);

        StartCoroutine(ReturnSelect());
    }

    private IEnumerator ReturnSelect()
    {
        yield return null;
        EventSystem.current.SetSelectedGameObject(null);
        EventSystem.current.SetSelectedGameObject(nameInputButton);
    }
}