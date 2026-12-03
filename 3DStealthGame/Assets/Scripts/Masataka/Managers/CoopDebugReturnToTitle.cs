using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>Ctrl+Shift+F12、またはStart+Selectを長押しして接続解除後にタイトルへ戻る。</summary>
[DisallowMultipleComponent]
public sealed class CoopDebugReturnToTitle : MonoBehaviour
{
    [SerializeField, Min(0.1f)] private float holdSeconds = 1.5f;
    private float heldSeconds;
    private int heldSource;
    private bool returning;

    private void Update()
    {
        if (returning) return;
        if (SceneManager.GetActiveScene().name != "GameScene") { ResetHold(); return; }
        var keyboard = Keyboard.current;
        var pad = Gamepad.current;
        bool keyCombo = keyboard != null && keyboard.ctrlKey.isPressed && keyboard.shiftKey.isPressed && keyboard.f12Key.isPressed;
        bool padCombo = pad != null && pad.startButton.isPressed && pad.selectButton.isPressed;
        int source = keyCombo ? 1 : (padCombo ? 2 : 0);
        if (source == 0) { ResetHold(); return; }
        if (source != heldSource) { heldSeconds = 0f; heldSource = source; }
        heldSeconds += Mathf.Clamp(Time.unscaledDeltaTime, 0f, 0.1f);
        if (heldSeconds >= Mathf.Max(0.1f, holdSeconds)) ReturnTitle();
    }
    private void ResetHold() { heldSeconds = 0f; heldSource = 0; }
    private void OnDisable() { ResetHold(); }
    private void OnApplicationFocus(bool focused) { if (!focused) ResetHold(); }
    private async void ReturnTitle()
    {
        if (returning) return;
        returning = true; ResetHold();
        try
        {
            var client = FindObjectOfType<WebSocketClient>();
            if (client != null) await client.DisconnectAndReset();
        }
        catch (System.Exception exception)
        {
            Debug.LogWarning("[DebugReturn] 接続解除時のエラー: " + exception.Message);
        }
        finally
        {
            Time.timeScale = 1f;
            ResultData.Reset();
            SceneManager.LoadScene("Title");
        }
    }
}
