using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

public partial class WebSocketClient
{
    private string completedDeliverySession = "";
    public void CompleteCoreDelivery(float elapsed, int delivered, int total, bool approximateTime)
    {
        if (string.IsNullOrEmpty(currentSessionId) || completedDeliverySession == currentSessionId) return;
        completedDeliverySession = currentSessionId;
        ResultData.Reset();
        ResultData.isCoreDelivery = true;
        ResultData.elapsedTime = Mathf.Max(0f, elapsed);
        ResultData.approximateTime = approximateTime;
        ResultData.deliveredCores = Mathf.Max(0, delivered);
        ResultData.totalCores = Mathf.Max(0, total);
        ResultData.playerName = playerName;
        ResultData.roomId = currentRoomId; ResultData.sessionId = currentSessionId;
        foreach (var pair in playerObjects)
        {
            if (pair.Key == myId || pair.Value == null) continue;
            var tag = pair.Value.GetComponentInChildren<NameTag>();
            if (tag != null) { ResultData.remotePlayerName = tag.GetName(); break; }
        }
        SoundManager.Instance?.StopBGM(); SoundManager.Instance?.PlayClear();
        MissionManager.Instance?.StopTimer(); MissionManager.Instance?.ShowClearMessage();
        LogManager.Instance?.StopWaitingLog();
        StartCoroutine(CoreDeliveryResultTransition());
    }
    private IEnumerator CoreDeliveryResultTransition()
    {
        // 通信はこの間継続し、ホストのクリア状態を複数回送る。
        yield return new WaitForSecondsRealtime(2f);
        if (SceneManager.GetActiveScene().name == "GameScene") SceneManager.LoadScene("Result");
    }
}
