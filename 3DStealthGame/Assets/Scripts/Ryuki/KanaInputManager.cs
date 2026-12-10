using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class KanaInputManager : MonoBehaviour
{
    [SerializeField] private InputField displayInputField;
    [SerializeField] private Text previewText;
    [SerializeField] private int maxLength = 8;

    private string currentText = "";

    // 1つのボタンで循環させる変換テーブル（ひらがな・カタカナ・英字すべて対応）
    private readonly Dictionary<char, char> cycleMap = new Dictionary<char, char>
    {
        // あ行・や行・わ行（小文字サイクル）
        {'あ','ぁ'}, {'ぁ','あ'},
        {'い','ぃ'}, {'ぃ','い'},
        {'う','ぅ'}, {'ぅ','ゔ'}, {'ゔ','う'},
        {'え','ぇ'}, {'ぇ','え'},
        {'お','ぉ'}, {'ぉ','お'},
        {'や','ゃ'}, {'ゃ','や'},
        {'ゆ','ゅ'}, {'ゅ','ゆ'},
        {'よ','ょ'}, {'ょ','よ'},
        {'わ','ゎ'}, {'ゎ','わ'},

        // か・さ・た行（濁点・小文字サイクル）
        {'か','が'}, {'が','か'},
        {'き','ぎ'}, {'ぎ','き'},
        {'く','ぐ'}, {'ぐ','く'},
        {'け','げ'}, {'げ','け'},
        {'こ','ご'}, {'ご','こ'},
        {'さ','ざ'}, {'ざ','さ'},
        {'し','じ'}, {'じ','し'},
        {'す','ず'}, {'ず','す'},
        {'せ','ぜ'}, {'ぜ','せ'},
        {'そ','ぞ'}, {'ぞ','そ'},
        {'た','だ'}, {'だ','た'},
        {'ち','ぢ'}, {'ぢ','ち'},
        {'つ','っ'}, {'っ','づ'}, {'づ','つ'},
        {'て','で'}, {'で','て'},
        {'と','ど'}, {'ど','と'},

        // は行（濁点 → 半濁点 → 元に戻る）
        {'は','ば'}, {'ば','ぱ'}, {'ぱ','は'},
        {'ひ','び'}, {'び','ぴ'}, {'ぴ','ひ'},
        {'ふ','ぶ'}, {'ぶ','ぷ'}, {'ぷ','ふ'},
        {'へ','べ'}, {'べ','ぺ'}, {'ぺ','へ'},
        {'ほ','ぼ'}, {'ぼ','ぽ'}, {'ぽ','ほ'},

        // カタカナ（小文字・濁点・半濁点サイクル）
        {'ア','ァ'}, {'ァ','ア'},
        {'イ','ィ'}, {'ィ','イ'},
        {'ウ','ゥ'}, {'ゥ','ヴ'}, {'ヴ','ウ'},
        {'エ','ェ'}, {'ェ','エ'},
        {'オ','ォ'}, {'ォ','オ'},
        {'ヤ','ャ'}, {'ャ','ヤ'},
        {'ユ','ュ'}, {'ュ','ユ'},
        {'ヨ','ョ'}, {'ョ','ヨ'},
        {'ワ','ヮ'}, {'ヮ','ワ'},
        {'カ','ガ'}, {'ガ','カ'},
        {'キ','ギ'}, {'ギ','キ'},
        {'ク','グ'}, {'グ','ク'},
        {'ケ','ゲ'}, {'ゲ','ケ'},
        {'コ','ゴ'}, {'ゴ','コ'},
        {'サ','ザ'}, {'ザ','サ'},
        {'シ','ジ'}, {'ジ','シ'},
        {'ス','ズ'}, {'ズ','ス'},
        {'セ','ゼ'}, {'ゼ','セ'},
        {'ソ','ゾ'}, {'ゾ','ソ'},
        {'タ','ダ'}, {'ダ','タ'},
        {'チ','ヂ'}, {'ヂ','チ'},
        {'ツ','ッ'}, {'ッ','ヅ'}, {'ヅ','ツ'},
        {'テ','デ'}, {'デ','テ'},
        {'ト','ド'}, {'ド','ト'},
        {'ハ','バ'}, {'バ','パ'}, {'パ','ハ'},
        {'ヒ','ビ'}, {'ビ','ピ'}, {'ピ','ヒ'},
        {'フ','ブ'}, {'ブ','プ'}, {'プ','フ'},
        {'ヘ','ベ'}, {'ベ','ペ'}, {'ペ','ヘ'},
        {'ホ','ボ'}, {'ボ','ポ'}, {'ポ','ホ'}
    };

    public void AddCharacter(string character)
    {
        if (currentText.Length >= maxLength) return;
        currentText += character;
        UpdateDisplay();
    }

    public void Backspace()
    {
        if (currentText.Length == 0) return;
        currentText = currentText.Substring(0, currentText.Length - 1);
        UpdateDisplay();
    }

    // ★「小゛゜」ボタンの OnClick() にこれを割り当てる
    public void CycleModifier()
    {
        if (currentText.Length == 0) return;
        char lastChar = currentText[currentText.Length - 1];

        // 1. ひらがな・カタカナの変換辞書にある場合
        if (cycleMap.TryGetValue(lastChar, out char converted))
        {
            currentText = currentText.Substring(0, currentText.Length - 1) + converted;
            UpdateDisplay();
            return;
        }

        // 2. 英字（A〜Z / a〜z）の場合は大文字・小文字を切り替え
        if (lastChar >= 'A' && lastChar <= 'Z')
        {
            char lower = char.ToLower(lastChar);
            currentText = currentText.Substring(0, currentText.Length - 1) + lower;
            UpdateDisplay();
        }
        else if (lastChar >= 'a' && lastChar <= 'z')
        {
            char upper = char.ToUpper(lastChar);
            currentText = currentText.Substring(0, currentText.Length - 1) + upper;
            UpdateDisplay();
        }
    }

    private void UpdateDisplay()
    {
        if (displayInputField != null)
        {
            displayInputField.text = currentText;
        }
        if (previewText != null)
        {
            previewText.text = currentText;
        }
    }

    private void Start()
    {
        if (displayInputField != null)
        {
            displayInputField.onValueChanged.AddListener(OnInputFieldChanged);
        }
    }

    private void OnInputFieldChanged(string newText)
    {
        if (newText.Length > maxLength)
        {
            newText = newText.Substring(0, maxLength);
            displayInputField.text = newText;
        }
        currentText = newText;
        if (previewText != null)
        {
            previewText.text = currentText;
        }
    }
}