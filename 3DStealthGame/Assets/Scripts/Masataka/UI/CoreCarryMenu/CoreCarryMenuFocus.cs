using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>選択中の細いシアン線。既存のEventSystem/Submitをそのまま利用する。</summary>
public sealed class CoreCarryMenuFocus : MonoBehaviour, ISelectHandler, IDeselectHandler, IPointerEnterHandler, IPointerExitHandler
{
    public GameObject marker;
    private bool selected, hovered;
    public void OnSelect(BaseEventData e) { selected = true; Apply(); }
    public void OnDeselect(BaseEventData e) { selected = false; Apply(); }
    public void OnPointerEnter(PointerEventData e) { hovered = true; Apply(); }
    public void OnPointerExit(PointerEventData e) { hovered = false; Apply(); }
    private void OnEnable() { selected = EventSystem.current != null && EventSystem.current.currentSelectedGameObject == gameObject; Apply(); }
    private void Apply() { if (marker != null) marker.SetActive(selected || hovered); }
}
