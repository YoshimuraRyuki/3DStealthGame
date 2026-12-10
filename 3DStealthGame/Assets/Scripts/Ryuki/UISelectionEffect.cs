using UnityEngine;
using UnityEngine.EventSystems;

public class UISelectionEffect : MonoBehaviour, ISelectHandler, IDeselectHandler
{
    // 選択された時に表示したいオブジェクト（矢印や枠線など）
    [SerializeField] private GameObject selectionVisual;

    void OnEnable()
    {
        // すでにEventSystemでこのUIが選択されている場合は、表示したままにする
        if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject == this.gameObject)
        {
            if (selectionVisual != null) selectionVisual.SetActive(true);
        }
        else
        {
            if (selectionVisual != null) selectionVisual.SetActive(false);
        }
    }

    // スティック等でこのUIが選ばれた時に実行される
    public void OnSelect(BaseEventData eventData)
    {
        if (selectionVisual != null)
        {
            selectionVisual.SetActive(true);
        }
    }

    // 別のUIに選択が移った（解除された）時に実行される
    public void OnDeselect(BaseEventData eventData)
    {
        if (selectionVisual != null)
        {
            selectionVisual.SetActive(false);
        }
    }

    // ゲームオブジェクトが非アクティブになった際も非表示にする安全処理
    void OnDisable()
    {
        if (selectionVisual != null)
        {
            selectionVisual.SetActive(false);
        }
    }
}