using UnityEngine;
using UnityEngine.UI;

/// <summary>コア搬送のクリア時間と人数を表示する。旧ミッション評価・旧ランキングは送信しない。</summary>
public class ResultManager : MonoBehaviour
{
    public Text playerNameText, clearTimeText, missionCountText, gradeText;
    public Text rank1Text, rank2Text, rank3Text;
    private void Start()
    {
        string names = ResultData.playerName;
        if (!string.IsNullOrEmpty(ResultData.remotePlayerName)) names += " & " + ResultData.remotePlayerName;
        if (playerNameText != null) playerNameText.text = names;
        if (clearTimeText != null) clearTimeText.text = (ResultData.approximateTime ? "約 " : "") + FormatTime(ResultData.elapsedTime);
        if (missionCountText != null) missionCountText.text = ResultData.deliveredCores + " / " + ResultData.totalCores;
        if (gradeText != null)
        {
            gradeText.resizeTextForBestFit = true; gradeText.resizeTextMinSize = 16; gradeText.resizeTextMaxSize = 48;
            gradeText.text = ResultData.isCoreDelivery ? "CLEAR" : "記録なし";
        }
        foreach (Text text in new[] {rank1Text, rank2Text, rank3Text}) if (text != null) text.gameObject.SetActive(false);
    }
    public static string FormatTime(float seconds)
    {
        if (float.IsNaN(seconds) || float.IsInfinity(seconds)) seconds = 0f;
        seconds = Mathf.Max(0f, seconds);
        long hundredths = (long)System.Math.Round(System.Math.Min(seconds, int.MaxValue) * 100d,
            System.MidpointRounding.AwayFromZero);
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
