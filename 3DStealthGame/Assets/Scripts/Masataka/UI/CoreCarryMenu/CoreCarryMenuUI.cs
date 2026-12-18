using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.Networking;
using UnityEngine.UI;

/// <summary>
/// Title / Resultだけの表示と操作。既存の画面内キーボード・ロビー・ランキングを利用する。
/// 新UIをシーンに保存し、その参照を再生時に使用。F8のルーム選択だけ内部に保持。
/// </summary>
[DefaultExecutionOrder(-5000)]
public sealed class CoreCarryMenuUI : MonoBehaviour
{
    #region シーンに保存する参照
    public CoreCarryMenuSettings settings;
    public bool resultScene;
    public Canvas legacyCanvas;
    public NameInputManager legacyName;
    public MenuSelector legacySelector;
    public RoomSelectManager legacyRooms;
    public RoomMemberPanel members;
    public KeyboardGenerator keyboard;
    public KanaInputManager kana;
    public RectTransform keyboardGrid;
    public ResultManager results;
    #endregion

    [SerializeField, HideInInspector] private int authoredUiVersion;
    [SerializeField, HideInInspector] private Button nameBackButton, resultBackButton;
    public int AuthoredUiVersion => authoredUiVersion;

    private enum Page { Title, Name, Connecting, Ready, Result, DebugRooms }
    private Page page;
    private Font jp, latin;
    private WebSocketClient network;
    [SerializeField, HideInInspector] private Canvas canvas;
    [SerializeField, HideInInspector] private RectTransform content, titlePage, namePage, readyPage;
    [SerializeField, HideInInspector] private InputField nameField;
    [SerializeField, HideInInspector] private Transform oldMemberParent;
    [SerializeField, HideInInspector] private Text nameCount, nameWarning, connectionText, localName, remoteName, localState, remoteState;
    [SerializeField, HideInInspector] private Text[] rankNames, rankTimes;
    [SerializeField, HideInInspector] private Button startButton, doneButton, readyButton, retryButton, modifierButton, lobbyBackButton;
    [SerializeField, HideInInspector] private Button[] tabs;
    [SerializeField, HideInInspector] private Text readyLabel;
    private Button[] keys;
    private CoreCarryKeyboardNavigationSnapshot keyboardNavigation;
    private int currentMode, revision;
    private bool sendingReady, sentReady, leaving, debugActive;
    private float connectDeadline, readyDeadline;
    private UnityWebRequest roomRequest;
    private InputActionAsset resultActions;
    private readonly List<InputActionReference> resultActionReferences = new List<InputActionReference>();
    private Coroutine joining;
    private readonly Color ink = new Color(.075f, .095f, .16f, .88f);
    private readonly Color white = new Color(.95f, .93f, .9f);
    private readonly Color muted = new Color(.66f, .7f, .78f);
    private readonly Color cyan = new Color(.48f, .9f, .94f);
    private readonly Color pink = new Color(.96f, .39f, .62f);

    private void Awake()
    {
        if (settings == null) { enabled = false; return; }
        if ((!resultScene && ((legacyName == null && nameField == null) || keyboard == null || keyboardGrid == null || members == null)) ||
            (resultScene && results == null))
        { Debug.LogError("[Menu] シーン参照が不足しています。UIの初期化を停止します。", this); enabled = false; return; }
        jp = Resources.Load<Font>("CoreCarryMenu/Fonts/Makinas-4-Flat");
        if (jp == null) jp = settings.fallbackJapaneseFont;
        latin = settings.latinFont != null ? settings.latinFont : jp;
        if (jp == null) { Debug.LogError("[Menu] 日本語フォントが未設定です。UIの初期化を停止します。", this); enabled = false; return; }
        network = FindNetwork();
        if (legacyName != null) legacyName.enabled = false;
        if (legacySelector != null) legacySelector.enabled = false;
        // シーンに残っていた参照未設定の2つ目も、誤って起動させない。
        foreach (var controller in FindObjectsOfType<RoomSelectManager>(true)) controller.enabled = false;
        if (legacyCanvas != null)
        {
            legacyCanvas.enabled = false;
            var raycaster = legacyCanvas.GetComponent<GraphicRaycaster>();
            if (raycaster != null) raycaster.enabled = false;
            // Canvas.enabledだけでは古いButtonがナビゲーション候補に残る。
            // キーボードのグリッドと入力欄は後で新Canvasへ移し、残りを非アクティブ化。
            legacyCanvas.gameObject.SetActive(false);
        }
        bool authored = authoredUiVersion >= 2 && canvas != null;
        if (!authored) BuildCanvas();
        else { canvas.gameObject.SetActive(true); RefreshAuthoredFonts(); }
        if (resultScene)
        {
            if (!authored) BuildResult();
            else
            {
                page = Page.Result;
                var heading = content.GetComponentsInChildren<Text>(true).FirstOrDefault(t => t.name.StartsWith("Text_CLEAR") || t.name.StartsWith("Text_RESULT"));
                if (heading != null) heading.text = ResultData.isCoreDelivery ? "CLEAR" : "RESULT";
                if (results.clearTimeText != null) results.clearTimeText.font = ResultData.approximateTime ? jp : latin;
                foreach (var returning in FindObjectsOfType<ReturnToTitle>(true))
                    if (returning.gameObject.scene == gameObject.scene) returning.enabled = false;
                BindAction(resultBackButton, () => results.OnTitleButton());
                results.RankingChanged += ShowRanking; results.RankingStatusChanged += ShowRankingStatus;
                ShowRankingStatus("読み込み中…");
                StartCoroutine(FocusNextFrame(resultBackButton));
            }
        }
        else
        {
            if (nameField == null) nameField = legacyName.nameInputField;
            if (oldMemberParent == null) oldMemberParent = members.memberListParent;
            members.memberListParent = null;
            members.ClearAll();
            if (network != null) network.roomMemberPanel = members;
            members.MembersChanged += RefreshReady;
            if (network != null) network.MenuConnectionChanged += RefreshReady;
            if (!authored) { BuildTitle(); BuildName(); BuildReady(); }
            else BindAuthoredTitle();
            // KeyboardGenerator.Startで破棄される前に、シーン上の個別Navigationを記録。
            if (authored)
                keyboardNavigation = CoreCarryKeyboardNavigationSnapshot.Capture(
                    keyboardGrid, tabs, modifierButton, doneButton);
            ShowTitle();
        }
    }

    private IEnumerator Start()
    {
        if (settings == null || !enabled) yield break;
        // EventSystemのOnEnableより早いAwakeではcurrentがまだないため、Startで設定。
        if (resultScene) ConfigureResultInput();
        if (!resultScene) SoundManager.Instance?.PlayBGM();
        // KeyboardGeneratorの既存Startと文字キー生成が終わってからフォーカスを確定する。
        yield return null;
        if (resultScene) yield break;
        var currentNetwork = FindNetwork();
        if (currentNetwork != network)
        {
            if (network != null) network.MenuConnectionChanged -= RefreshReady;
            network = currentNetwork;
            if (network != null) { network.roomMemberPanel = members; network.MenuConnectionChanged += RefreshReady; }
        }
        StyleKeyboard(); Focus(startButton);
    }

    private void BuildCanvas()
    {
        var root = new GameObject("CoreCarryMenuCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        root.transform.SetParent(transform, false); canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 300;
        var scaler = root.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        var background = new GameObject("CloudBackground", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter));
        background.transform.SetParent(root.transform, false);
        var rt = background.GetComponent<RectTransform>(); rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.sizeDelta = Vector2.zero;
        var raw = background.GetComponent<RawImage>(); raw.texture = settings.background; raw.color = Color.white; raw.raycastTarget = false;
        var ratio = background.GetComponent<AspectRatioFitter>(); ratio.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
        ratio.aspectRatio = settings.background != null ? settings.background.width / (float)settings.background.height : 16f / 9f;
        content = new GameObject("Content_1920x1080", typeof(RectTransform)).GetComponent<RectTransform>();
        content.SetParent(root.transform, false); content.anchorMin = content.anchorMax = new Vector2(.5f, .5f);
        content.sizeDelta = new Vector2(1920f, 1080f);
    }

    #region 4画面のレイアウト
    private void BuildTitle()
    {
        titlePage = Panel("Title", content);
        Label(titlePage, "CORE CARRY", 210, 195, 1500, 150, 112, true);
        Graphic(titlePage, false, 520, 355, 880, 60, pink);
        startButton = ActionButton(titlePage, "スタート", 720, 470, 480, 90, OpenName);
        CharacterPair(titlePage, 330, 660, 330, 400, 1260, 660, 330, 400, 590, 865, 740, 100, 895, 795, 130);
        Label(titlePage, "右ボタン：決定", 710, 1010, 500, 40, 25);
    }

    private void BuildName()
    {
        namePage = Panel("NameEntry", content);
        Label(namePage, "PLAYER NAME", 330, 65, 1260, 44, 26, true, TextAnchor.MiddleLeft, muted);
        Label(namePage, "名前を入力してください", 330, 110, 1260, 64, 46, false, TextAnchor.MiddleLeft);
        nameField.transform.SetParent(namePage, false); Place(nameField.GetComponent<RectTransform>(), 330, 200, 1260, 85);
        nameField.gameObject.SetActive(true); nameField.characterLimit = settings.maxNameLength;
        nameField.navigation = new Navigation { mode = Navigation.Mode.None };
        if (nameField.targetGraphic != null) nameField.targetGraphic.color = Color.clear;
        if (nameField.textComponent != null)
        {
            var text = nameField.textComponent; text.font = jp; text.fontSize = 50; text.color = white;
            text.alignment = TextAnchor.MiddleLeft; text.resizeTextForBestFit = false;
            Stretch(text.rectTransform, 15, 10, 180, 10);
        }
        if (nameField.placeholder is Text placeholder)
        { placeholder.font = jp; placeholder.fontSize = 34; placeholder.text = "名前"; placeholder.color = muted; Stretch(placeholder.rectTransform, 15, 10, 180, 10); }
        nameField.onValueChanged.AddListener(NameChanged);
        Line(namePage, 330, 288, 1260);
        nameCount = Label(namePage, "0 / " + settings.maxNameLength, 1390, 215, 180, 45, 26, false, TextAnchor.MiddleRight, muted);
        nameWarning = Label(namePage, "", 330, 905, 1260, 50, 27, false, TextAnchor.MiddleCenter, pink);
        tabs = new Button[3]; string[] labels = { "ひらがな", "カタカナ", "英数" };
        for (int i = 0; i < tabs.Length; i++)
        { int mode = i; tabs[i] = ActionButton(namePage, labels[i], 350 + i * 300, 320, 280, 60, () => ChangeMode(mode)); }
        keyboardGrid.SetParent(namePage, false); Place(keyboardGrid, 350, 415, 1220, 350);
        var grid = keyboardGrid.GetComponent<GridLayoutGroup>();
        if (grid != null)
        {
            grid.enabled = true; grid.startCorner = GridLayoutGroup.Corner.UpperLeft; grid.startAxis = GridLayoutGroup.Axis.Vertical;
            grid.constraint = GridLayoutGroup.Constraint.FixedRowCount; grid.constraintCount = 5;
            grid.cellSize = new Vector2(112, 62); grid.spacing = new Vector2(10, 10); grid.padding = new RectOffset();
        }
        var fitter = keyboardGrid.GetComponent<ContentSizeFitter>(); if (fitter != null) fitter.enabled = false;
        modifierButton = ActionButton(namePage, "小゛゜", 350, 810, 180, 68, () => kana.CycleModifier());
        doneButton = ActionButton(namePage, "入力完了", 1250, 810, 320, 68, ConfirmName);
        nameBackButton = ActionButton(namePage, "戻る", 90, 970, 210, 60, ShowTitle);
        Label(namePage, "左スティック・十字キー：移動　　右ボタン：決定　　下ボタン：1文字削除　　Start：入力完了", 280, 1015, 1530, 40, 22);
        NameChanged(nameField.text);
    }

    private void BuildReady()
    {
        readyPage = Panel("Ready", content);
        Label(readyPage, "READY", 500, 65, 920, 105, 76, true);
        connectionText = Label(readyPage, "接続しています…", 400, 170, 1120, 55, 29, false, TextAnchor.MiddleCenter, muted);
        CharacterPair(readyPage, 475, 250, 330, 380, 1115, 250, 330, 380, 755, 470, 410, 100, 915, 440, 90);
        Surface(readyPage, "LocalCard", 400, 660, 440, 180);
        Surface(readyPage, "RemoteCard", 1080, 660, 440, 180);
        localName = Label(readyPage, "", 415, 680, 410, 55, 43);
        Label(readyPage, "あなた", 415, 735, 410, 34, 23, false, TextAnchor.MiddleCenter, muted);
        localState = Label(readyPage, "準備中", 415, 778, 410, 48, 31);
        remoteName = Label(readyPage, "", 1095, 680, 410, 55, 43);
        remoteState = Label(readyPage, "参加を待っています", 1095, 772, 410, 48, 29, false, TextAnchor.MiddleCenter, muted);
        readyButton = ActionButton(readyPage, "準備完了", 690, 880, 540, 80, ReadyClicked);
        readyLabel = readyButton.GetComponentInChildren<Text>();
        retryButton = ActionButton(readyPage, "再接続", 1350, 895, 230, 65, BeginConnect);
        retryButton.gameObject.SetActive(false);
        lobbyBackButton = ActionButton(readyPage, "タイトルへ戻る", 65, 980, 300, 60, ReturnFromLobby);
        Label(readyPage, "ふたりの準備ができたら、自動でスタート", 410, 975, 1100, 46, 25, false, TextAnchor.MiddleCenter, muted);
        Label(readyPage, "右ボタン：決定", 1500, 1020, 350, 35, 24);
    }

    private void BuildResult()
    {
        page = Page.Result;
        foreach (var returning in FindObjectsOfType<ReturnToTitle>(true))
            if (returning.gameObject.scene == gameObject.scene) returning.enabled = false;
        var panel = Panel("Result", content);
        Label(panel, ResultData.isCoreDelivery ? "CLEAR" : "RESULT", 520, 70, 880, 120, 92, true);
        Picture(panel, settings.blueGuardian, 275, 105, 210, 260);
        Picture(panel, settings.pinkGuardian, 1435, 105, 210, 260);
        results.playerNameText = Label(panel, "", 400, 205, 1120, 65, 37);
        Label(panel, "クリアタイム", 520, 320, 880, 46, 29);
        results.clearTimeText = Label(panel, "", 390, 365, 1140, 150, 115, !ResultData.approximateTime);
        results.gradeText = null; results.missionCountText = null;
        results.rank1Text = results.rank2Text = results.rank3Text = null;
        Label(panel, "ランキング", 400, 555, 1120, 50, 32, false, TextAnchor.MiddleLeft);
        rankNames = new Text[3]; rankTimes = new Text[3];
        for (int i = 0; i < 3; i++)
        {
            float y = 620 + i * 80; Line(panel, 400, y - 8, 1120);
            Label(panel, (i + 1).ToString(), 420, y, 85, 60, 38, true);
            rankNames[i] = Label(panel, "読み込み中…", 530, y, 680, 60, 32, false, TextAnchor.MiddleLeft);
            rankTimes[i] = Label(panel, "", 1230, y, 270, 60, 38, true, TextAnchor.MiddleRight);
        }
        Line(panel, 400, 860, 1120);
        resultBackButton = ActionButton(panel, "タイトルへ", 735, 930, 450, 80, () => results.OnTitleButton());
        Label(panel, "右ボタン：決定", 1490, 1010, 350, 40, 25);
        if (Application.isPlaying)
        {
            results.RankingChanged += ShowRanking;
            results.RankingStatusChanged += ShowRankingStatus;
            StartCoroutine(FocusNextFrame(resultBackButton));
        }
    }

    private void ConfigureResultInput()
    {
        // 元のResultはStandaloneInputModuleだった。Titleと同じ右ボタン決定へ揃える。
        var eventSystem = EventSystem.current;
        if (eventSystem == null || settings.uiActions == null) return;
        foreach (var old in eventSystem.GetComponents<BaseInputModule>()) old.enabled = false;
        var module = eventSystem.GetComponent<InputSystemUIInputModule>();
        if (module == null) module = eventSystem.gameObject.AddComponent<InputSystemUIInputModule>();
        module.enabled = false;
        resultActions = Instantiate(settings.uiActions);
        module.actionsAsset = resultActions;
        module.move = ResultAction("UI/Navigate"); module.submit = ResultAction("UI/Submit");
        module.cancel = ResultAction("UI/Cancel"); module.point = ResultAction("UI/Point"); module.leftClick = ResultAction("UI/Click");
        module.deselectOnBackgroundClick = false; module.enabled = true;
    }
    private InputActionReference ResultAction(string path)
    {
        var reference = InputActionReference.Create(resultActions.FindAction(path, true));
        resultActionReferences.Add(reference); return reference;
    }
    #endregion

    #region 名前入力・既存キーボードの再利用
    private void OpenName()
    {
        page = Page.Name; titlePage.gameObject.SetActive(false); readyPage.gameObject.SetActive(false); namePage.gameObject.SetActive(true);
        nameWarning.text = ""; StartCoroutine(PrepareKeyboard());
    }
    private IEnumerator PrepareKeyboard()
    { yield return null; StyleKeyboard(); Focus(keys != null ? keys.FirstOrDefault(k => k != null && k.interactable) : doneButton); }
    private void ChangeMode(int mode)
    {
        currentMode = mode;
        if (mode == 0) keyboard.SwitchToHiragana(); else if (mode == 1) keyboard.SwitchToKatakana(); else keyboard.SwitchToEnglish();
        StartCoroutine(PrepareKeyboard());
    }
    private void NameChanged(string value)
    {
        if (value != null && value.Length > settings.maxNameLength)
        { nameField.text = value.Substring(0, settings.maxNameLength); return; }
        if (nameCount != null) nameCount.text = (value ?? "").Length + " / " + settings.maxNameLength;
        if (nameWarning != null) nameWarning.text = "";
    }
    private void ConfirmName()
    {
        if (page != Page.Name || leaving) return;
        string value = (nameField.text ?? "").Trim();
        if (value.Length == 0) { nameWarning.text = "名前を入力してください"; return; }
        if (value.Length > settings.maxNameLength) value = value.Substring(0, settings.maxNameLength);
        nameField.text = value;
        if (network == null) { nameWarning.text = "通信クライアントが見つかりません"; return; }
        network.SetPlayerName(value); BeginConnect();
    }
    private void StyleKeyboard()
    {
        if (keyboardGrid == null) return;
        keys = new Button[keyboardGrid.childCount];
        for (int i = 0; i < keys.Length; i++)
        {
            var key = keyboardGrid.GetChild(i).GetComponent<Button>(); keys[i] = key;
            if (key == null) continue;
            foreach (var oldEffect in key.GetComponents<UISelectionEffect>()) oldEffect.enabled = false;
            var text = key.GetComponentInChildren<Text>(true);
            if (text != null) { text.font = jp; text.fontSize = 37; text.color = white; text.resizeTextForBestFit = false; text.alignment = TextAnchor.MiddleCenter; }
            if (!key.interactable) continue;
            Decorate(key);
            key.onClick.RemoveListener(PlayClick);
            key.onClick.AddListener(PlayClick);
        }
        // 配列は「あいうえお、かきくけこ…」。縦5行に配置し、空欄キーを飛ばす。
        if (keyboardNavigation == null)
        for (int i = 0; i < keys.Length; i++)
        {
            if (keys[i] == null || !keys[i].interactable) continue;
            int column = i / 5, row = i % 5;
            keys[i].navigation = new Navigation {
                mode = Navigation.Mode.Explicit,
                selectOnLeft = FindKey(column, row, -1, 0) ?? modifierButton,
                selectOnRight = FindKey(column, row, 1, 0) ?? doneButton,
                selectOnUp = FindKey(column, row, 0, -1) ?? tabs[currentMode],
                selectOnDown = FindKey(column, row, 0, 1) ?? doneButton
            };
        }
        var first = keys.FirstOrDefault(k => k != null && k.interactable);
        for (int i = 0; i < tabs.Length; i++)
        {
            var image = tabs[i].GetComponent<Image>(); if (image != null) image.color = i == currentMode ? new Color(.14f, .25f, .34f, .9f) : ink;
            if (keyboardNavigation != null) continue;
            var n = tabs[i].navigation; n.mode = Navigation.Mode.Explicit; n.selectOnDown = first;
            n.selectOnLeft = tabs[Mathf.Max(0, i - 1)]; n.selectOnRight = tabs[Mathf.Min(2, i + 1)]; tabs[i].navigation = n;
        }
        if (keyboardNavigation != null) keyboardNavigation.Apply(keys);
        else { SetVertical(modifierButton, first, doneButton); SetVertical(doneButton, first, modifierButton); }
    }
    private Button FindKey(int column, int row, int dx, int dy)
    {
        for (int x = column + dx, y = row + dy; x >= 0 && x < 10 && y >= 0 && y < 5; x += dx, y += dy)
        { int i = x * 5 + y; if (i < keys.Length && keys[i] != null && keys[i].interactable) return keys[i]; }
        return null;
    }
    private static void SetVertical(Button button, Selectable up, Selectable side)
    { var n = button.navigation; n.mode = Navigation.Mode.Explicit; n.selectOnUp = up; n.selectOnLeft = side; n.selectOnRight = side; button.navigation = n; }
    #endregion

    #region 固定ルーム接続・準備・キャンセル
    private async void BeginConnect()
    {
        if (leaving || network == null) return;
        if (joining != null) StopCoroutine(joining);
        if (roomRequest != null) { roomRequest.Abort(); roomRequest.Dispose(); roomRequest = null; }
        page = Page.Connecting; sentReady = sendingReady = false;
        connectDeadline = readyDeadline = 0f;
        int generation = ++revision;
        titlePage.gameObject.SetActive(false); namePage.gameObject.SetActive(false); readyPage.gameObject.SetActive(true);
        readyButton.interactable = false; retryButton.gameObject.SetActive(false);
        Focus(lobbyBackButton);
        string playerName = network.GetPlayerName();
        connectionText.text = "接続先を確認しています…";
        // 再試行時も古い接続枠を先に返す。名前はこの画面で確定した値を保持。
        await network.DisconnectAndReset();
        if (this == null || generation != revision) return;
        network.SetPlayerName(playerName);
        members.ClearAll();
        retryButton.gameObject.SetActive(false);
        connectionText.text = "接続先を確認しています…";
        localName.text = network.GetPlayerName(); remoteName.text = "パートナー";
        remoteState.text = "参加を待っています"; localState.text = "接続中";
        joining = StartCoroutine(JoinFixedRoom(generation));
    }
    private IEnumerator JoinFixedRoom(int generation)
    {
        // CORE_CARRY_LAN_AUTO_MENU_V1
        Task<bool> preparation = network.PrepareLanConnectionAsync();
        while (!preparation.IsCompleted)
        {
            if (generation != revision) yield break;
            yield return null;
        }
        if (generation != revision) yield break;
        if (preparation.IsCanceled || preparation.IsFaulted || !preparation.Result)
        {
            if (preparation.IsFaulted) Debug.LogWarning("[LanAuto] " + preparation.Exception);
            joining = null;
            ConnectionFailed(string.IsNullOrEmpty(network.LanConnectionError) ? "サーバーを確認できませんでした" : network.LanConnectionError);
            yield break;
        }
        // 一覧の表示はしない。固定ID、またはID順の先頭を両端末で共有する。
        // 満員でも次のルームへ流さない。
        roomRequest = UnityWebRequest.Get(network.GetHttpBaseUrl().TrimEnd('/') + "/rooms");
        roomRequest.timeout = 8; roomRequest.SetRequestHeader("ngrok-skip-browser-warning", "true");
        yield return roomRequest.SendWebRequest();
        if (generation != revision) yield break;
        string error = roomRequest.result != UnityWebRequest.Result.Success ? "サーバーに接続できませんでした" : null;
        RoomSelectManager.RoomInfo chosen = null;
        if (error == null)
        {
            try
            {
                var wrapper = JsonUtility.FromJson<RoomSelectManager.RoomListWrapper>("{\"rooms\":" + roomRequest.downloadHandler.text + "}");
                var list = (wrapper != null ? wrapper.rooms : null) ?? new RoomSelectManager.RoomInfo[0];
                chosen = string.IsNullOrWhiteSpace(settings.fixedRoomId)
                    ? list.Where(r => r != null && !string.IsNullOrEmpty(r.id)).OrderBy(r => r.id, StringComparer.Ordinal).FirstOrDefault()
                    : list.FirstOrDefault(r => r != null && r.id == settings.fixedRoomId);
                if (chosen == null) error = "展示用ルームが見つかりません";
                else if (chosen.current >= chosen.max) error = "このルームは使用中です。空いてから再接続してください";
            }
            catch (Exception e) { Debug.LogWarning("[Menu] ルーム情報: " + e.Message); error = "ルーム情報を読み取れませんでした"; }
        }
        roomRequest.Dispose(); roomRequest = null; joining = null;
        if (error != null) { ConnectionFailed(error); yield break; }
        connectDeadline = Time.unscaledTime + 12f;
        network.ConnectToRoom(chosen.id);
        Focus(lobbyBackButton);
    }
    private async void ReadyClicked()
    {
        if (network == null || !network.MenuLobbyJoined || members.Members.Count < 2 || sendingReady || sentReady || leaving) return;
        sendingReady = true; readyButton.interactable = false; Focus(lobbyBackButton);
        int generation = revision;
        bool sent = await network.SendMenuReadyAsync();
        if (this == null || generation != revision) return;
        sendingReady = false; sentReady = sent;
        if (sent) readyDeadline = Time.unscaledTime + 8f;
        else ConnectionFailed("準備完了を送信できませんでした");
        RefreshReady();
    }
    private void RefreshReady()
    {
        if (resultScene || debugActive || connectionText == null || network == null || leaving) return;
        if (page != Page.Ready && page != Page.Connecting) return;
        if (network.MenuState == WebSocketClient.MenuConnectionState.Failed)
        { ConnectionFailed(network.MenuConnectionMessage); return; }
        bool joined = network.MenuLobbyJoined;
        if (joined)
        {
            page = Page.Ready; connectDeadline = 0f;
            connectionText.text = "接続済み"; connectionText.color = cyan;
            if (readyDeadline <= 0f) retryButton.gameObject.SetActive(false);
        }
        else { connectionText.text = string.IsNullOrEmpty(network.MenuConnectionMessage) ? "接続しています…" : network.MenuConnectionMessage; connectionText.color = muted; }
        bool localReady = false; string partner = ""; bool partnerReady = false;
        foreach (var pair in members.Members)
        {
            if (pair.Key == network.myId) localReady = pair.Value.isReady;
            else if (pair.Key != "self") { partner = pair.Value.name; partnerReady = pair.Value.isReady; }
        }
        localName.text = network.GetPlayerName(); remoteName.text = string.IsNullOrEmpty(partner) ? "パートナー" : partner;
        localState.text = localReady ? "準備完了" : (sentReady || sendingReady ? "確認中…" : "準備中");
        localState.color = localReady ? cyan : white;
        remoteState.text = string.IsNullOrEmpty(partner) ? "参加を待っています" : (partnerReady ? "準備完了" : "準備中");
        remoteState.color = partnerReady ? cyan : muted;
        readyLabel.text = localReady ? "準備完了済み" : (sentReady || sendingReady ? "確認中…" : "準備完了");
        bool wasInteractable = readyButton.interactable;
        readyButton.interactable = joined && members.Members.Count >= 2 && !localReady && !sendingReady && !sentReady;
        if (readyButton.interactable && !wasInteractable) Focus(readyButton);
        else if (!readyButton.interactable && EventSystem.current != null && EventSystem.current.currentSelectedGameObject == readyButton.gameObject) Focus(lobbyBackButton);
        if (localReady) readyDeadline = 0f;
    }
    private void ConnectionFailed(string message)
    {
        connectDeadline = 0f; readyDeadline = 0f;
        connectionText.text = message; connectionText.color = pink;
        readyButton.interactable = false; retryButton.gameObject.SetActive(true); Focus(retryButton);
    }
    private async void ReturnFromLobby()
    {
        if (leaving) return;
        leaving = true; ++revision;
        if (joining != null) StopCoroutine(joining); joining = null;
        if (roomRequest != null) { roomRequest.Abort(); roomRequest.Dispose(); roomRequest = null; }
        if (network != null) await network.DisconnectAndReset();
        if (this == null) return;
        members.ClearAll(); leaving = false; ShowTitle();
    }
    private void ShowTitle()
    {
        page = Page.Title; sentReady = sendingReady = false; connectDeadline = readyDeadline = 0f;
        titlePage.gameObject.SetActive(true); namePage.gameObject.SetActive(false); readyPage.gameObject.SetActive(false);
        Focus(startButton);
    }
    private void Update()
    {
        if (settings == null || canvas == null) return;
        if (resultScene)
        {
            // 既存のデバッグ用キーボード復帰も維持する。
            if (Keyboard.current != null && (Keyboard.current.enterKey.wasPressedThisFrame || Keyboard.current.aKey.wasPressedThisFrame)) results.OnTitleButton();
            return;
        }
        var pad = Gamepad.current;
        if (page == Page.Name)
        {
            if (pad != null && pad.buttonSouth.wasPressedThisFrame) kana.Backspace();
            if (pad != null && pad.startButton.wasPressedThisFrame) ConfirmName();
            if (pad != null && pad.buttonNorth.wasPressedThisFrame) ShowTitle();
        }
        if (Keyboard.current != null && Keyboard.current.f8Key.wasPressedThisFrame && settings.allowDebugRoomSelection) ToggleDebugRooms();
        if (debugActive || network == null) return;
        if (page == Page.Connecting && connectDeadline > 0f && Time.unscaledTime > connectDeadline)
            ConnectionFailed("入室を確認できませんでした。再接続してください");
        if (readyDeadline > 0f && Time.unscaledTime > readyDeadline)
            ConnectionFailed("準備完了を確認できませんでした。再接続してください");
    }
    private async void ToggleDebugRooms()
    {
        if (legacyRooms == null || network == null) return;
        if (joining != null || leaving || sendingReady) return;
        if (!debugActive && string.IsNullOrEmpty(network.GetPlayerName()))
            network.SetPlayerName(string.IsNullOrWhiteSpace(nameField.text) ? "Debug" : nameField.text.Trim());
        if (!debugActive && !network.MenuLobbyJoined)
        {
            int generation = ++revision;
            bool prepared = await network.PrepareLanConnectionAsync();
            if (this == null || generation != revision) return;
            if (!prepared) { Debug.LogWarning("[LanAuto] " + network.LanConnectionError); return; }
        }
        debugActive = !debugActive; canvas.enabled = !debugActive;
        content.gameObject.SetActive(!debugActive);
        canvas.GetComponent<GraphicRaycaster>().enabled = !debugActive;
        if (legacyCanvas != null)
        {
            legacyCanvas.enabled = debugActive;
            legacyCanvas.gameObject.SetActive(debugActive);
            var raycaster = legacyCanvas.GetComponent<GraphicRaycaster>(); if (raycaster != null) raycaster.enabled = debugActive;
        }
        legacyRooms.enabled = debugActive;
        members.memberListParent = debugActive ? oldMemberParent : null;
        foreach (var member in members.Members.ToArray()) members.SetReady(member.Key, member.Value.isReady);
        if (debugActive)
        {
            page = Page.DebugRooms;
            if (legacyRooms.titlePanel != null) legacyRooms.titlePanel.SetActive(false);
            if (legacyRooms.readyPanel != null) legacyRooms.readyPanel.SetActive(false);
            legacyRooms.ShowRoomSelect();
        }
        else
        {
            legacyRooms.CancelInvoke();
            if (network.MenuLobbyJoined) { page = Page.Ready; titlePage.gameObject.SetActive(false); namePage.gameObject.SetActive(false); readyPage.gameObject.SetActive(true); RefreshReady(); Focus(readyButton.interactable ? readyButton : lobbyBackButton); }
            else OpenName();
        }
    }
    #endregion

    #region リザルト表示（送信処理は既存ResultManager）
    private void ShowRanking(RankingItem[] ranking)
    {
        for (int i = 0; i < rankNames.Length; i++)
        {
            rankNames[i].text = i < ranking.Length ? ranking[i].name : "---";
            rankTimes[i].text = i < ranking.Length ? ResultManager.FormatTime((float)ranking[i].clear_time) : "";
        }
    }
    private void ShowRankingStatus(string message)
    { for (int i = 0; i < rankNames.Length; i++) { rankNames[i].text = i == 0 ? message : "---"; rankTimes[i].text = ""; } }
    #endregion

    #region シーン保存された新UIの初期化
    private static void BindAction(Button button, Action action)
    {
        if (button == null) return;
        button.onClick.RemoveAllListeners();
        button.onClick.AddListener(() => { PlayClick(); action(); });
    }
    private void BindAuthoredTitle()
    {
        nameField.characterLimit = settings.maxNameLength;
        nameField.onValueChanged.RemoveListener(NameChanged);
        nameField.onValueChanged.AddListener(NameChanged);
        BindAction(startButton, OpenName); BindAction(doneButton, ConfirmName);
        BindAction(nameBackButton, ShowTitle); BindAction(readyButton, ReadyClicked);
        BindAction(retryButton, BeginConnect); BindAction(lobbyBackButton, ReturnFromLobby);
        BindAction(modifierButton, () => kana.CycleModifier());
        for (int i = 0; i < tabs.Length; i++) { int mode = i; BindAction(tabs[i], () => ChangeMode(mode)); }
        NameChanged(nameField.text);
    }

    public void RefreshAuthoredFonts()
    {
        if (settings == null) return;
        jp = Resources.Load<Font>("CoreCarryMenu/Fonts/Makinas-4-Flat");
        if (jp == null) jp = settings.fallbackJapaneseFont;
        latin = settings.latinFont != null ? settings.latinFont : jp;
        if (canvas == null || jp == null) return;
        foreach (var text in canvas.GetComponentsInChildren<Text>(true))
            text.font = text.font == settings.latinFont ? latin : jp;
    }

#if UNITY_EDITOR
    /// <summary>Editor移行処理。新しいCanvasと操作部品を実際のシーンへ保存する。</summary>
    public bool AuthorSceneUI()
    {
        if (Application.isPlaying || authoredUiVersion >= 2 || settings == null) return false;
        jp = Resources.Load<Font>("CoreCarryMenu/Fonts/Makinas-4-Flat");
        if (jp == null) jp = settings.fallbackJapaneseFont;
        latin = settings.latinFont != null ? settings.latinFont : jp;
        if (jp == null || (!resultScene && (legacyName == null || keyboardGrid == null || keyboard == null || members == null)) ||
            (resultScene && results == null)) throw new InvalidOperationException("新UIをシーン保存するための参照が不足しています。");
        BuildCanvas();
        if (resultScene)
        {
            BuildResult();
            if (results.playerNameText != null) results.playerNameText.text = "PLAYER 1 & PLAYER 2";
            if (results.clearTimeText != null) results.clearTimeText.text = "00:00.00";
            for (int i = 0; i < rankNames.Length; i++) { rankNames[i].text = "---"; rankTimes[i].text = ""; }
            var heading = content.GetComponentsInChildren<Text>(true).FirstOrDefault(t => t.text == "RESULT");
            if (heading != null) heading.text = "CLEAR";
            if (legacyCanvas != null) { DestroyImmediate(legacyCanvas.gameObject); legacyCanvas = null; }
        }
        else
        {
            nameField = legacyName.nameInputField;
            oldMemberParent = members.memberListParent;
            BuildTitle(); BuildName(); BuildReady();
            // RyukiのGenerateKeyboardは変更しない。Editorでの再生成前だけ安全に空にする。
            for (int i = keyboardGrid.childCount - 1; i >= 0; i--) DestroyImmediate(keyboardGrid.GetChild(i).gameObject);
            keyboard.GenerateKeyboard(); StyleKeyboard();
            titlePage.gameObject.SetActive(true); namePage.gameObject.SetActive(false); readyPage.gameObject.SetActive(false);
            if (legacyCanvas != null)
            {
                // 元のタイトル/名前入力/装飾は削除。F8用のルーム選択と待機だけ裏側に残す。
                PruneLegacyChildren(legacyCanvas.transform);
                legacyCanvas.name = "DebugRoomSelection_内部用";
                legacyCanvas.gameObject.SetActive(false);
            }
            if (legacyRooms != null) { legacyRooms.titlePanel = null; legacyRooms.enabled = false; }
            foreach (var room in GetSceneComponents<RoomSelectManager>())
                if (room != legacyRooms) DestroyImmediate(room);
            if (legacyName != null) { RemoveLegacyController(legacyName); legacyName = null; }
            if (legacySelector != null) { RemoveLegacyController(legacySelector); legacySelector = null; }
            members.memberListParent = null;
        }
        authoredUiVersion = 2;
        var eventSystem = GetSceneComponents<EventSystem>().FirstOrDefault();
        if (eventSystem != null) eventSystem.firstSelectedGameObject = resultScene ? resultBackButton.gameObject : startButton.gameObject;
        Canvas.ForceUpdateCanvases();
        return true;
    }
    private T[] GetSceneComponents<T>() where T : Component
    { return gameObject.scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true)).ToArray(); }
    private void PruneLegacyChildren(Transform parent)
    {
        Transform rooms = legacyRooms != null && legacyRooms.roomSelectPanel != null ? legacyRooms.roomSelectPanel.transform : null;
        Transform waiting = legacyRooms != null && legacyRooms.readyPanel != null ? legacyRooms.readyPanel.transform : null;
        for (int i = parent.childCount - 1; i >= 0; i--)
        {
            Transform child = parent.GetChild(i);
            if (child == rooms || child == waiting) continue;
            bool ancestor = (rooms != null && rooms.IsChildOf(child)) || (waiting != null && waiting.IsChildOf(child));
            if (ancestor) PruneLegacyChildren(child); else DestroyImmediate(child.gameObject);
        }
    }
    private static void RemoveLegacyController(MonoBehaviour component)
    {
        var go = component.gameObject;
        if (go.GetComponents<Component>().Length == 2) DestroyImmediate(go); else DestroyImmediate(component);
    }
#endif
    #endregion

    #region UI生成ヘルパー
    private RectTransform Panel(string name, Transform parent)
    { var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>(); rect.SetParent(parent, false); Place(rect, 0, 0, 1920, 1080); return rect; }
    private static void Place(RectTransform r, float x, float y, float w, float h)
    { r.anchorMin = r.anchorMax = new Vector2(0, 1); r.pivot = new Vector2(0, 1); r.anchoredPosition = new Vector2(x, -y); r.sizeDelta = new Vector2(w, h); r.localScale = Vector3.one; }
    private static void Stretch(RectTransform r, float left, float top, float right, float bottom)
    { r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = new Vector2(left, bottom); r.offsetMax = new Vector2(-right, -top); }
    private Text Label(Transform parent, string text, float x, float y, float w, float h, int size, bool english = false,
        TextAnchor align = TextAnchor.MiddleCenter, Color? color = null)
    {
        var go = new GameObject("Text_" + text, typeof(RectTransform), typeof(Text)); go.transform.SetParent(parent, false);
        var label = go.GetComponent<Text>(); label.text = text; label.font = english ? latin : jp;
        label.fontSize = size; label.alignment = align; label.color = color ?? white; label.raycastTarget = false;
        label.horizontalOverflow = HorizontalWrapMode.Wrap; label.verticalOverflow = VerticalWrapMode.Truncate;
        label.resizeTextForBestFit = true; label.resizeTextMinSize = Mathf.Max(16, size / 2); label.resizeTextMaxSize = size;
        Place(label.rectTransform, x, y, w, h); return label;
    }
    private void Surface(Transform parent, string name, float x, float y, float w, float h)
    { var go = new GameObject(name, typeof(RectTransform), typeof(Image)); go.transform.SetParent(parent, false); Place(go.GetComponent<RectTransform>(), x, y, w, h); go.GetComponent<Image>().color = new Color(.09f, .12f, .2f, .45f); go.GetComponent<Image>().raycastTarget = false; }
    private void Line(Transform parent, float x, float y, float width)
    { Surface(parent, "Rule", x, y, width, 1); var image = parent.GetChild(parent.childCount - 1).GetComponent<Image>(); image.color = new Color(.7f, .73f, .8f, .4f); }
    private Button ActionButton(Transform parent, string text, float x, float y, float w, float h, Action action)
    {
        var go = new GameObject("Button_" + text, typeof(RectTransform), typeof(Image), typeof(Button)); go.transform.SetParent(parent, false);
        Place(go.GetComponent<RectTransform>(), x, y, w, h);
        var button = go.GetComponent<Button>(); Decorate(button);
        Label(go.transform, text, 12, 0, w - 24, h, h >= 75 ? 40 : 29);
        button.onClick.AddListener(() => { PlayClick(); action(); }); return button;
    }
    private void Decorate(Button button)
    {
        var image = button.GetComponent<Image>(); if (image == null) image = button.gameObject.AddComponent<Image>();
        image.sprite = null; image.type = Image.Type.Simple; image.raycastTarget = true;
        image.color = ink; button.targetGraphic = image;
        var colors = button.colors; colors.normalColor = Color.white; colors.highlightedColor = new Color(1.35f, 1.35f, 1.4f);
        colors.selectedColor = new Color(1.2f, 1.25f, 1.35f); colors.pressedColor = new Color(.6f, .8f, .85f); colors.disabledColor = new Color(.6f, .6f, .6f, .6f); button.colors = colors;
        var outline = button.GetComponent<Outline>(); if (outline == null) outline = button.gameObject.AddComponent<Outline>();
        outline.effectColor = new Color(.7f, .73f, .81f, .5f); outline.effectDistance = new Vector2(1, -1);
        var effect = button.GetComponent<CoreCarryMenuFocus>();
        if (effect == null)
        {
            effect = button.gameObject.AddComponent<CoreCarryMenuFocus>();
            var marker = new GameObject("FocusLine", typeof(RectTransform), typeof(Image)); marker.transform.SetParent(button.transform, false);
            var rt = marker.GetComponent<RectTransform>(); rt.anchorMin = Vector2.zero; rt.anchorMax = new Vector2(0, 1); rt.pivot = new Vector2(0, .5f); rt.sizeDelta = new Vector2(5, 0); rt.anchoredPosition = Vector2.zero;
            marker.GetComponent<Image>().color = cyan; marker.GetComponent<Image>().raycastTarget = false; marker.SetActive(false); effect.marker = marker;
        }
    }
    private void Picture(Transform parent, Texture2D texture, float x, float y, float w, float h)
    {
        if (texture == null) return;
        var holder = new GameObject("Character", typeof(RectTransform)); holder.transform.SetParent(parent, false); Place(holder.GetComponent<RectTransform>(), x, y, w, h);
        var go = new GameObject("Artwork", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter)); go.transform.SetParent(holder.transform, false);
        var raw = go.GetComponent<RawImage>(); raw.texture = texture; raw.raycastTarget = false;
        var fit = go.GetComponent<AspectRatioFitter>(); fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent; fit.aspectRatio = texture.width / (float)texture.height;
    }
    private void Graphic(Transform parent, bool heart, float x, float y, float w, float h, Color color)
    {
        var go = new GameObject(heart ? "CoreHeart" : "Thread", typeof(RectTransform), typeof(CoreCarryMenuGraphic)); go.transform.SetParent(parent, false);
        Place(go.GetComponent<RectTransform>(), x, y, w, h); var graphic = go.GetComponent<CoreCarryMenuGraphic>(); graphic.heart = heart; graphic.color = color; graphic.raycastTarget = false; graphic.SetVerticesDirty();
    }
    private void CharacterPair(Transform parent, float bx, float by, float bw, float bh, float px, float py, float pw, float ph,
        float tx, float ty, float tw, float th, float hx, float hy, float hs)
    {
        Graphic(parent, false, tx, ty, tw, th, pink);
        Picture(parent, settings.blueGuardian, bx, by, bw, bh); Picture(parent, settings.pinkGuardian, px, py, pw, ph);
        Graphic(parent, true, hx, hy, hs, hs, pink);
    }
    private static void Focus(Selectable selectable)
    { if (EventSystem.current == null || selectable == null || !selectable.gameObject.activeInHierarchy) return; EventSystem.current.SetSelectedGameObject(null); EventSystem.current.SetSelectedGameObject(selectable.gameObject); }
    private IEnumerator FocusNextFrame(Selectable target) { yield return null; Focus(target); }
    private static void PlayClick() { SoundManager.Instance?.PlayButton(); }
    private static WebSocketClient FindNetwork()
    {
        var clients = FindObjectsOfType<WebSocketClient>();
        return clients.FirstOrDefault(c => c.gameObject.scene.name == "DontDestroyOnLoad") ?? clients.FirstOrDefault();
    }
    private void OnDestroy()
    {
        ++revision;
        if (roomRequest != null) { roomRequest.Abort(); roomRequest.Dispose(); roomRequest = null; }
        if (members != null) members.MembersChanged -= RefreshReady;
        if (network != null) network.MenuConnectionChanged -= RefreshReady;
        if (nameField != null) nameField.onValueChanged.RemoveListener(NameChanged);
        if (results != null) { results.RankingChanged -= ShowRanking; results.RankingStatusChanged -= ShowRankingStatus; }
        foreach (var reference in resultActionReferences) if (reference != null) Destroy(reference);
        if (resultActions != null) Destroy(resultActions);
    }
    #endregion
}
