using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

public class KeyboardGenerator : MonoBehaviour
{
    public enum CharMode
    {
        Hiragana,
        Katakana,
        English
    }

    [Header("参照設定")]
    [SerializeField] private KanaInputManager inputManager;
    [SerializeField] private GameObject keyButtonPrefab;
    [SerializeField] private Transform gridParent;

    [Header("モード切り替えボタン設定")]
    [SerializeField] private Button hiraganaButton; // ★追加：「かな」ボタン
    [SerializeField] private Button katakanaButton; // ★追加：「カタカナ」ボタン
    [SerializeField] private Button englishButton;  // ★追加：「英数」ボタン
    [SerializeField] private Color activeModeColor = Color.yellow; // ★追加：選択中の色
    [SerializeField] private Color normalModeColor = Color.white;  // ★追加：通常時の色

    private GameObject firstButton = null;
    private CharMode currentMode = CharMode.Hiragana;

    private readonly string[] hiraganaChars = new string[]
    {
        "あ", "い", "う", "え", "お",
        "か", "き", "く", "け", "こ",
        "さ", "し", "す", "せ", "そ",
        "た", "ち", "つ", "て", "と",
        "な", "に", "ぬ", "ね", "の",
        "は", "ひ", "ふ", "へ", "ほ",
        "ま", "み", "む", "め", "も",
        "や", " ", "ゆ", " ", "よ",
        "ら", "り", "る", "れ", "ろ",
        "わ", "を", "ん", "ー", " "
    };

    private readonly string[] katakanaChars = new string[]
    {
        "ア", "イ", "ウ", "エ", "オ",
        "カ", "キ", "ク", "ケ", "コ",
        "サ", "シ", "ス", "セ", "ソ",
        "タ", "チ", "ツ", "テ", "ト",
        "ナ", "ニ", "ヌ", "ネ", "ノ",
        "ハ", "ヒ", "フ", "ヘ", "ホ",
        "マ", "ミ", "ム", "メ", "モ",
        "ヤ", " ", "ユ", " ", "ヨ",
        "ラ", "リ", "ル", "レ", "ロ",
        "ワ", "ヲ", "ン", "ー", " "
    };

    private readonly string[] englishChars = new string[]
    {
        "A", "B", "C", "D", "E",
        "F", "G", "H", "I", "J",
        "K", "L", "M", "N", "O",
        "P", "Q", "R", "S", "T",
        "U", "V", "W", "X", "Y",
        "Z", "0", "1", "2", "3",
        "4", "5", "6", "7", "8",
        "9", "-", "_", ".", "!",
        "?", "@", "#", "&", " ",
        " ", " ", " ", " ", " "
    };

    private void Start()
    {
        GenerateKeyboard();
        UpdateModeButtonColors(); // ★初期状態（かな）の色を反映
    }

    public void GenerateKeyboard()
    {
        foreach (Transform child in gridParent)
        {
            Destroy(child.gameObject);
        }

        firstButton = null;
        string[] targetChars = GetCurrentCharArray();

        for (int i = 0; i < targetChars.Length; i++)
        {
            string character = targetChars[i];
            GameObject btnObj = Instantiate(keyButtonPrefab, gridParent);

            Button btn = btnObj.GetComponent<Button>();
            Text btnText = btnObj.GetComponentInChildren<Text>();

            if (character == " ")
            {
                if (btnText != null) btnText.text = "";
                btn.interactable = false;
                btnObj.GetComponent<Image>().color = new Color(0, 0, 0, 0);
                continue;
            }

            if (btnText != null) btnText.text = character;
            btnObj.name = $"Key_{character}";

            string capturedChar = character;
            btn.onClick.AddListener(() => inputManager.AddCharacter(capturedChar));

            if (firstButton == null)
            {
                firstButton = btnObj;
            }
        }
    }

    private string[] GetCurrentCharArray()
    {
        switch (currentMode)
        {
            case CharMode.Katakana: return katakanaChars;
            case CharMode.English: return englishChars;
            default: return hiraganaChars;
        }
    }

    // ★追加：現在のモードに合わせて3つのボタンの色を切り替える
    private void UpdateModeButtonColors()
    {
        SetButtonColor(hiraganaButton, currentMode == CharMode.Hiragana);
        SetButtonColor(katakanaButton, currentMode == CharMode.Katakana);
        SetButtonColor(englishButton, currentMode == CharMode.English);
    }

    private void SetButtonColor(Button targetButton, bool isActive)
    {
        if (targetButton == null) return;
        Image img = targetButton.GetComponent<Image>();
        if (img != null)
        {
            img.color = isActive ? activeModeColor : normalModeColor;
        }
    }

    public void SwitchToHiragana()
    {
        currentMode = CharMode.Hiragana;
        GenerateKeyboard();
        UpdateModeButtonColors();
    }

    public void SwitchToKatakana()
    {
        currentMode = CharMode.Katakana;
        GenerateKeyboard();
        UpdateModeButtonColors();
    }

    public void SwitchToEnglish()
    {
        currentMode = CharMode.English;
        GenerateKeyboard();
        UpdateModeButtonColors();
    }

    public void CycleMode()
    {
        currentMode = (CharMode)(((int)currentMode + 1) % 3);
        GenerateKeyboard();
        UpdateModeButtonColors();
    }

    public void SelectFirstButton()
    {
        if (firstButton != null && EventSystem.current != null)
        {
            EventSystem.current.SetSelectedGameObject(null);
            EventSystem.current.SetSelectedGameObject(firstButton);
        }
    }
}