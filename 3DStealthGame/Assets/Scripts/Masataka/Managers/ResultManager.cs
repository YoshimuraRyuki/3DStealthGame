using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Networking;

/// <summary>コア搬送結果とチームのクリアタイムランキング。</summary>
public class ResultManager : MonoBehaviour
{
    public event Action<RankingItem[]> RankingChanged;
    public event Action<string> RankingStatusChanged;
    public Text playerNameText, clearTimeText, missionCountText, gradeText;
    public Text rank1Text, rank2Text, rank3Text;
    [Header("通信クライアントがない場合の接続先")]
    public string serverBaseUrl = "http://localhost:8080";

    // Resultシーンを再度開いても同じプレイを重複送信しない。
    private static readonly HashSet<string> attemptedSessions = new HashSet<string>();
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void ResetSubmissionHistory() { attemptedSessions.Clear(); }

    private void Start()
    {
        if (playerNameText != null) playerNameText.text = RankingDisplayName(ResultData.playerName, ResultData.remotePlayerName);
        if (clearTimeText != null) clearTimeText.text = (ResultData.approximateTime ? "約 " : "") + FormatTime(ResultData.elapsedTime);
        if (missionCountText != null) missionCountText.text = ResultData.deliveredCores + " / " + ResultData.totalCores;
        if (gradeText != null)
        {
            gradeText.resizeTextForBestFit = true; gradeText.resizeTextMinSize = 16; gradeText.resizeTextMaxSize = 48;
            gradeText.text = ResultData.isCoreDelivery ? "CLEAR" : "記録なし";
        }
        foreach (Text text in RankingTexts()) if (text != null)
        {
            text.gameObject.SetActive(true);
            text.text = "読み込み中…";
        }
        var client = FindObjectOfType<WebSocketClient>();
        if (client != null) serverBaseUrl = client.GetHttpBaseUrl();
        serverBaseUrl = (serverBaseUrl ?? "").TrimEnd('/');
        bool host = client != null && client.IsHostPlayer();
        bool submit = CanSubmit(host, ResultData.isCoreDelivery, ResultData.approximateTime,
            ResultData.elapsedTime, ResultData.deliveredCores, ResultData.totalCores, ResultData.sessionId);
        // 通信中にResultDataがリセットされても、確定時のチーム名と時間を送る。
        var packet = new RankingPostRequest {
            name = RankingDisplayName(ResultData.playerName, ResultData.remotePlayerName),
            clear_time = ResultData.elapsedTime,
            session_id = ResultData.sessionId,
            mission_count = 0 // 旧API互換。旧ミッション数を搬送数として流用しない。
        };
        StartCoroutine(LoadRanking(submit, ResultData.sessionId, packet, host));
    }

    internal static bool CanSubmit(bool host, bool cleared, bool approximate, float elapsed,
        int delivered, int total, string sessionId)
    {
        return host && cleared && !approximate && !string.IsNullOrEmpty(sessionId) &&
            !float.IsNaN(elapsed) && !float.IsInfinity(elapsed) && elapsed >= 0f && total > 0 && delivered == total;
    }

    internal static string RankingDisplayName(string local, string remote)
    {
        string first = string.IsNullOrWhiteSpace(local) ? "Player" : local.Trim();
        return string.IsNullOrWhiteSpace(remote) ? first : first + " & " + remote.Trim();
    }

    private IEnumerator LoadRanking(bool submit, string sessionId, RankingPostRequest packet, bool host)
    {
        var client = FindObjectOfType<WebSocketClient>();
        if (client != null)
        {

            serverBaseUrl = client.GetHttpBaseUrl().TrimEnd('/');
        }
        if (submit && attemptedSessions.Add(sessionId))
        {
            using (var request = new UnityWebRequest(serverBaseUrl + "/ranking?mode=core_delivery", "POST"))
            {
                request.uploadHandler = new UploadHandlerRaw(System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(packet)));
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");
                Configure(request);
                yield return request.SendWebRequest();
                if (request.result != UnityWebRequest.Result.Success)
                    Debug.LogWarning("[Ranking] 記録の送信に失敗しました: " + request.responseCode + " / " + request.error);
                // タイムアウトでもサーバー側では保存済みの場合があるため、自動POST再送はしない。
            }
        }
        else if (!host) yield return new WaitForSecondsRealtime(1f);

        // ゲストがホストの保存より先にGETする場合に備えて、表示だけ数回更新する。
        int reads = host ? 1 : 4;
        for (int attempt = 0; attempt < reads; attempt++)
        {
            if (attempt > 0) yield return new WaitForSecondsRealtime(2f);
            using (var request = UnityWebRequest.Get(serverBaseUrl + "/ranking?mode=core_delivery"))
            {
                Configure(request);
                yield return request.SendWebRequest();
                if (request.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogWarning("[Ranking] 一覧の取得に失敗しました: " + request.responseCode + " / " + request.error);
                    if (attempt == 0) ShowRankingMessage("取得できません");
                    continue;
                }
                RankingResponse response = null;
                try { response = JsonUtility.FromJson<RankingResponse>(request.downloadHandler.text); }
                catch (Exception e) { Debug.LogWarning("[Ranking] JSONの読み取りに失敗しました: " + e.Message); }
                if (response == null)
                {
                    if (attempt == 0) ShowRankingMessage("取得できません");
                    continue;
                }
                UpdateRankingUI(response.rankings);
            }
        }
    }

    private static void Configure(UnityWebRequest request)
    {
        request.timeout = 10;
        request.SetRequestHeader("ngrok-skip-browser-warning", "true");
    }

    // サーバーから返ってきた候補内で、クリア時間が短い順に表示する。
    // サーバー側で上位件数を絞る場合は、そちらもclear_time ASCにすること。
    internal static RankingItem[] SortRanking(RankingItem[] records)
    {
        return (records ?? new RankingItem[0]).Where(r => r != null && !double.IsNaN(r.clear_time) &&
            !double.IsInfinity(r.clear_time) && r.clear_time >= 0d && r.clear_time <= float.MaxValue)
            .OrderBy(r => r.clear_time).ToArray();
    }

    private Text[] RankingTexts() { return new[] {rank1Text, rank2Text, rank3Text}; }
    private void ShowRankingMessage(string message)
    {
        RankingStatusChanged?.Invoke(message);
        foreach (Text text in RankingTexts()) if (text != null) text.text = message;
    }
    private void UpdateRankingUI(RankingItem[] records)
    {
        var ranking = SortRanking(records); var texts = RankingTexts();
        RankingChanged?.Invoke(ranking);
        for (int i = 0; i < texts.Length; i++)
        {
            if (texts[i] == null) continue;
            texts[i].text = i < ranking.Length ?
                (string.IsNullOrWhiteSpace(ranking[i].name) ? "Player" : ranking[i].name) + "  " + FormatTime((float)ranking[i].clear_time) : "---";
        }
    }

    public static string FormatTime(float seconds)
    {
        if (float.IsNaN(seconds) || float.IsInfinity(seconds)) seconds = 0f;
        seconds = Mathf.Max(0f, seconds);
        long hundredths = (long)Math.Round(Math.Min(seconds, int.MaxValue) * 100d, MidpointRounding.AwayFromZero);
        return (hundredths / 6000).ToString("00") + ":" + ((hundredths / 100) % 60).ToString("00") +
            "." + (hundredths % 100).ToString("00");
    }
    public void OnTitleButton()
    {
        var returning = FindObjectOfType<ReturnToTitle>();
        if (returning == null) returning = gameObject.AddComponent<ReturnToTitle>();
        returning.ReturnTitle();
    }
    public void OnRetryButton() { OnTitleButton(); }
}

[System.Serializable]
public class RankingPostRequest
{
    public string session_id;
	public string name;
	public float clear_time;
	public int mission_count;
}

/// <summary>
/// ランキングの1件分のデータ。
/// </summary>
[System.Serializable]
public class RankingItem
{
	public string name;
	public double clear_time;
	public int mission_count;
}

/// <summary>
/// ランキング取得時のデータ形式。
/// </summary>
[System.Serializable]
public class RankingResponse
{
	public RankingItem[] rankings;
}

[System.Serializable]
public class PlayResultRequest
{
	public string session_id;
	public string name;
	public float clear_time;
	public int mission_count;

	public bool mission1_done;
	public bool mission2_done;
	public bool mission3_done;

	public int death_count;
	public int punch_count;
	public int chat_count;
	public int stamina_item_count;
	public float sneak_time;

	public string room_id;
}

[System.Serializable]
public class PlayLogPayload
{
	public string session_id;
	public string name;
	public float clear_time;
	public int mission_count;

	public bool mission1_done;
	public bool mission2_done;
	public bool mission3_done;

	public int death_count;
	public int punch_count;
	public int chat_count;
	public int stamina_item_count;
	public float sneak_time;

	public string room_id;
}
