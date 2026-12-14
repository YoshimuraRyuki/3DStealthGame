using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>シーン別BGMとSE。全体音量×個別音量で調整し、シーンをまたいで保持する。</summary>
public class SoundManager : MonoBehaviour
{
    public static SoundManager Instance;

    #region インスペクター設定
    [Header("全体音量（各音の個別音量に掛ける）")]
    [Range(0f, 1f)] public float bgmVolume = 0.5f;
    [Range(0f, 1f)] public float seVolume = 1.0f;

    [Header("タイトルBGM")]
    public AudioClip titleBgm;
    [Range(0f, 1f)] public float titleBgmVolume = 1f;
    [Header("ゲームBGM")]
    public AudioClip gameBgm;
    [Range(0f, 1f)] public float gameBgmVolume = 1f;
    [Header("リザルトBGM")]
    public AudioClip resultBgm;
    [Range(0f, 1f)] public float resultBgmVolume = 1f;
    [Header("未設定時に使うBGM（既存設定）")]
    public AudioClip bgm;
    [Range(0f, 1f)] public float fallbackBgmVolume = 1f;

    [Header("SE：ギミック達成")]
    public AudioClip seGimmickClear;
    [Range(0f, 1f)] public float seGimmickClearVolume = 1f;
    [Header("SE：クリア")]
    public AudioClip seClear;
    [Range(0f, 1f)] public float seClearVolume = 1f;
    [Header("SE：攻撃")]
    public AudioClip sePunch;
    [Range(0f, 1f)] public float sePunchVolume = 1f;
    [Header("SE：復帰")]
    public AudioClip seRespawn;
    [Range(0f, 1f)] public float seRespawnVolume = 1f;
    [Header("SE：ボタン")]
    public AudioClip seButton;
    [Range(0f, 1f)] public float seButtonVolume = 1f;
    [Header("SE：取得")]
    public AudioClip sePickup;
    [Range(0f, 1f)] public float sePickupVolume = 1f;
    [Header("SE：移動ループ")]
    public AudioClip seWalk;
    [Range(0f, 1f)] public float seWalkVolume = 0.6f;
    [Header("SE：発見された")]
    public AudioClip seDetected;
    [Range(0f, 1f)] public float seDetectedVolume = 1f;
    [Header("SE：通知")]
    public AudioClip seNotification;
    [Range(0f, 1f)] public float seNotificationVolume = 1f;
    [Header("SE：見失った")]
    public AudioClip seLostSight;
    [Range(0f, 1f)] public float seLostSightVolume = 1f;
    [Header("SE：敵撃破")]
    [Tooltip("糸による包囲撃破・通常攻撃による撃破で再生。ゲストは撃破同期で再生。")]
    public AudioClip seEnemyDefeat;
    [Range(0f, 1f)] public float seEnemyDefeatVolume = 1f;
    #endregion

    #region 内部状態
    private AudioSource _bgmSource;
    private AudioSource _seSource;
    private AudioSource _walkSource;
    private enum BgmTrack { Fallback, Title, Game, Result }
    private BgmTrack _currentTrack;
    #endregion

    #region Unityイベント
    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
        InitializeAudioSources();
        SceneManager.sceneLoaded += OnSceneLoaded;
    }
    private void Start() { PlayBGM(); }
    private void Update() { ApplyVolumes(); }
    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (Instance == this) Instance = null;
    }
    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode != LoadSceneMode.Single) return;
        StopWalk(); PlayBGM();
    }
    #endregion

    #region 初期化・音量反映
    private void InitializeAudioSources()
    {
        if (_bgmSource != null) return;
        _bgmSource = gameObject.AddComponent<AudioSource>();
        _bgmSource.playOnAwake = false; _bgmSource.loop = true;
        _seSource = gameObject.AddComponent<AudioSource>();
        _seSource.playOnAwake = false;
        _walkSource = gameObject.AddComponent<AudioSource>();
        _walkSource.playOnAwake = false; _walkSource.loop = true; _walkSource.clip = seWalk;
        ApplyVolumes();
    }
    private void ApplyVolumes()
    {
        if (_bgmSource != null) _bgmSource.volume = Mathf.Clamp01(bgmVolume) * GetBgmGain();
        // SE全体の倍率はAudioSourceで一度だけ掛ける。
        if (_seSource != null) _seSource.volume = Mathf.Clamp01(seVolume);
        if (_walkSource != null) _walkSource.volume = Mathf.Clamp01(seVolume) * Mathf.Clamp01(seWalkVolume);
    }
    private float GetBgmGain()
    {
        switch (_currentTrack)
        {
            case BgmTrack.Title: return Mathf.Clamp01(titleBgmVolume);
            case BgmTrack.Game: return Mathf.Clamp01(gameBgmVolume);
            case BgmTrack.Result: return Mathf.Clamp01(resultBgmVolume);
            default: return Mathf.Clamp01(fallbackBgmVolume);
        }
    }
    #endregion

    #region BGM
    public void PlayBGM()
    {
        if (_bgmSource == null) return;
        AudioClip clip = GetSceneBGM(SceneManager.GetActiveScene().name);
        ApplyVolumes();
        if (clip == null) { StopBGM(); _bgmSource.clip = null; return; }
        if (_bgmSource.clip == clip && _bgmSource.isPlaying) return;
        _bgmSource.Stop(); _bgmSource.clip = clip; _bgmSource.loop = true; _bgmSource.Play();
    }
    private AudioClip GetSceneBGM(string sceneName)
    {
        if (sceneName == "Title" && titleBgm != null) { _currentTrack = BgmTrack.Title; return titleBgm; }
        if (sceneName == "GameScene" && gameBgm != null) { _currentTrack = BgmTrack.Game; return gameBgm; }
        if (sceneName == "Result" && resultBgm != null) { _currentTrack = BgmTrack.Result; return resultBgm; }
        _currentTrack = BgmTrack.Fallback; return bgm;
    }
    public void StopBGM() { if (_bgmSource != null) _bgmSource.Stop(); }
    #endregion

    #region SE
    public void PlayGimmickClear() => PlaySE(seGimmickClear, seGimmickClearVolume);
    public void PlayClear() => PlaySE(seClear, seClearVolume);
    public void PlayPunch() => PlaySE(sePunch, sePunchVolume);
    public void PlayRespawn() => PlaySE(seRespawn, seRespawnVolume);
    public void PlayButton() => PlaySE(seButton, seButtonVolume);
    public void PlayPickup() => PlaySE(sePickup, sePickupVolume);
    public void PlayDetected() => PlaySE(seDetected, seDetectedVolume);
    public void PlayNotification() => PlaySE(seNotification, seNotificationVolume);
    public void PlayLostSight() => PlaySE(seLostSight, seLostSightVolume);
    public void PlayEnemyDefeat() => PlaySE(seEnemyDefeat, seEnemyDefeatVolume);
    private void PlaySE(AudioClip clip, float individualVolume)
    {
        if (clip == null || _seSource == null) return;
        ApplyVolumes();
        _seSource.PlayOneShot(clip, Mathf.Clamp01(individualVolume));
    }
    #endregion

    #region 移動音
    public void StartWalk()
    {
        if (seWalk == null || _walkSource == null || _walkSource.isPlaying) return;
        _walkSource.clip = seWalk; _walkSource.loop = true;
        ApplyVolumes(); _walkSource.Play();
    }
    public void StopWalk()
    { if (_walkSource != null && _walkSource.isPlaying) _walkSource.Stop(); }
    #endregion
}
