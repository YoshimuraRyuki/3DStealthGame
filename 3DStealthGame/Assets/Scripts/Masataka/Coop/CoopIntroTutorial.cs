using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>GameScene開始時の2ページ説明。画像だけを画面中央に表示し、全員の確認まで停止。</summary>
[DisallowMultipleComponent, DefaultExecutionOrder(-1000)]
public sealed class CoopIntroTutorial : MonoBehaviour
{
    public static CoopIntroTutorial Active { get; private set; }
    [Header("表示する一枚絵（空欄なら同梱画像を読み込み）")]
    [SerializeField] private Texture2D heartPage;
    [SerializeField] private Texture2D enemyPage;
    [Header("デバッグ：1人での確認時のみON")]
    [SerializeField] private bool allowSoloDebug;
    [Header("見た目")]
    [Tooltip("空欄ならメニュー用のマキナスを自動使用。別のフォントを指定するとそちらを優先します。")]
    [SerializeField] private Font captionFont;
    [Tooltip("画像が収まる範囲の横幅（画面に対する割合）。縦横比は変わりません。") ]
    [SerializeField, Range(0.5f, 0.95f)] private float imageWidth = 0.84f;
    [Tooltip("画像が収まる範囲の高さ（画面に対する割合）。縦横比は変わりません。") ]
    [SerializeField, Range(0.4f, 0.85f)] private float imageHeight = 0.67f;
    public bool AllowSoloDebug => allowSoloDebug;
    public int Page { get; private set; }
    public bool Confirmed { get; private set; }
    private Canvas canvas;
    private RawImage picture;
    private Text footer, counter;
    private AspectRatioFitter aspect;
    private RectTransform imageArea;
    private bool ownsPause;
    private float previousTimeScale, inputAfter;
    private Texture shown;
    private string previousFooter;
    private void OnEnable()
    {
        if (Active != null && Active != this)
        { Debug.LogError("[Intro] CoopIntroTutorialは1つだけ配置してください。", this); enabled = false; return; }
        Active = this; Page = 0; Confirmed = false;
        inputAfter = Time.unscaledTime + 0.25f;
        if (heartPage == null) heartPage = Resources.Load<Texture2D>("Masataka/Tutorial/IntroHeart");
        if (enemyPage == null) enemyPage = Resources.Load<Texture2D>("Masataka/Tutorial/IntroEnemy");
        if (canvas == null) BuildUI();
        RefreshPause(); Draw();
    }
    private void Update()
    {
        RefreshPause();
        var session = CoopGameSession.Instance;
        if (!ownsPause) return;
        if (session != null && session.IntroCanConfirm)
        {
            if (Time.unscaledTime >= inputAfter)
            {
                bool back = (Keyboard.current != null && Keyboard.current.aKey.wasPressedThisFrame) ||
                    (Gamepad.current != null && Gamepad.current.buttonSouth.wasPressedThisFrame);
                bool next = (Keyboard.current != null && Keyboard.current.bKey.wasPressedThisFrame) ||
                    (Gamepad.current != null && Gamepad.current.buttonEast.wasPressedThisFrame);
                if (back) { Page = 0; Confirmed = false; session.SetIntroReady(false); }
                else if (next)
                {
                    if (Page == 0) Page = 1;
                    else { Confirmed = true; session.SetIntroReady(true); }
                }
            }
            session.RetryIntroReady(Confirmed);
        }
        Draw();
    }
    // ImageAreaの大きさだけを調整し、画像自体はFitInParentで縦横比を維持する。
    // 実行中のInspector変更にも対応。Time.timeScaleが0でも動作する。
    private void LateUpdate()
    {
        if (imageArea == null) return;
        float width = Mathf.Clamp(imageWidth, 0.5f, 0.95f);
        float height = Mathf.Clamp(imageHeight, 0.4f, 0.85f);
        var min = new Vector2((1f - width) * 0.5f, 0.52f - height * 0.5f);
        var max = new Vector2((1f + width) * 0.5f, 0.52f + height * 0.5f);
        if (imageArea.anchorMin != min) imageArea.anchorMin = min;
        if (imageArea.anchorMax != max) imageArea.anchorMax = max;
    }
    public void RefreshPause()
    {
        var session = CoopGameSession.Instance;
        bool blocking = session == null || session.IntroPaused;
        if (blocking)
        {
            if (!ownsPause) { previousTimeScale = Time.timeScale; ownsPause = true; }
            Time.timeScale = 0f;
        }
        else ReleasePause();
        if (canvas != null) canvas.enabled = blocking;
    }
    private void ReleasePause()
    {
        if (!ownsPause) return;
        Time.timeScale = previousTimeScale;
        ownsPause = false;
    }
    private void OnDisable()
    {
        if (Active != this) return;
        Active = null; ReleasePause();
        if (canvas != null) canvas.enabled = false;
    }
    private void Draw()
    {
        if (picture == null) return;
        var texture = Page == 0 ? heartPage : enemyPage;
        if (shown != texture)
        {
            shown = texture; picture.texture = texture;
            aspect.aspectRatio = texture != null ? (float)texture.width / texture.height : 16f / 9f;
        }
        picture.enabled = texture != null;
        counter.text = Page == 0 ? "1 / 2  ハートを運ぶ" : "2 / 2  敵を倒す";
        var s = CoopGameSession.Instance;
        string message;
        if (s == null || !s.IntroCanConfirm) message = "接続・プレイヤー生成を待っています…";
        else if (Confirmed) message = "確認済み：もう1人の確認を待っています…\n戻る：Aボタン";
        else message = (Page == 0 ? "次へ：Bボタン" : "確認して開始：Bボタン") +
            "\n戻る：Aボタン";
        if (texture == null) message = "説明画像が未設定です。InspectorのHeart Page / Enemy Pageを指定してください。\n" + message;
        if (previousFooter != message) { previousFooter = message; footer.text = message; }
    }
    private static RectTransform Rect(GameObject obj, Transform parent, Vector2 min, Vector2 max)
    {
        obj.transform.SetParent(parent, false);
        var r = obj.GetComponent<RectTransform>(); r.anchorMin = min; r.anchorMax = max;
        r.offsetMin = Vector2.zero; r.offsetMax = Vector2.zero;
        return r;
    }
    private Text Label(string name, Transform parent, Vector2 min, Vector2 max, int size)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text));
        Rect(go, parent, min, max);
        var text = go.GetComponent<Text>(); text.font = captionFont;
        text.fontSize = size; text.color = Color.white;
        text.alignment = TextAnchor.MiddleCenter; text.raycastTarget = false;
        return text;
    }
    private void BuildUI()
    {
        if (captionFont == null)
            captionFont = Resources.Load<Font>("CoreCarryMenu/Fonts/Makinas-4-Flat");
        if (captionFont == null) captionFont = Font.CreateDynamicFontFromOSFont(
            new[] { "Yu Gothic", "Meiryo", "Noto Sans CJK JP", "Arial" }, 26);
        var go = new GameObject("IntroTutorialCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        go.transform.SetParent(transform, false);
        canvas = go.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 30000;
        var scaler = go.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1600f, 900f); scaler.matchWidthOrHeight = 0.5f;
        var shade = new GameObject("Shade", typeof(RectTransform), typeof(Image));
        Rect(shade, go.transform, Vector2.zero, Vector2.one);
        var background = shade.GetComponent<Image>(); background.color = new Color(0.01f, 0.02f, 0.05f, 0.8f);
        // No GraphicRaycaster: the overlay never captures UI selection/navigation inputs.
        background.raycastTarget = false;
        var frame = new GameObject("ImageArea", typeof(RectTransform));
        imageArea = Rect(frame, go.transform, new Vector2((1f-imageWidth)*0.5f,0.52f-imageHeight*0.5f),
            new Vector2((1f+imageWidth)*0.5f,0.52f+imageHeight*0.5f));
        var image = new GameObject("TutorialImage", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter));
        Rect(image, frame.transform, Vector2.zero, Vector2.one);
        picture = image.GetComponent<RawImage>(); picture.raycastTarget = false;
        aspect = image.GetComponent<AspectRatioFitter>(); aspect.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
        aspect.aspectRatio = 16f/9f;
        counter = Label("Page", go.transform, new Vector2(0.1f,0.89f),new Vector2(0.9f,0.96f),26);
        footer = Label("Controls", go.transform,new Vector2(0.05f,0.025f),new Vector2(0.95f,0.17f),26);
    }
}
