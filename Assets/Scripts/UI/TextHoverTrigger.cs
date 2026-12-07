using System;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// A UI object that triggers a tooltip which displays text.
/// </summary>
public class TextHoverTrigger : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    public static event Action<string> onHoverEnter;
    public static event Action onHoverExit;
    [TextArea(1,3)] [SerializeField] public string tooltipText; //public so it can be assigned upon instantiation of the prefab by whichever viewer.
    private bool isHovered;

    public void UpdateTooltipText(string newText)
    {
        tooltipText = newText;
    }
    public void OnPointerEnter(PointerEventData eventData)
    {
        isHovered = true;
        onHoverEnter?.Invoke(tooltipText);
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (!isHovered)
        {
            return;
        }

        isHovered = false;
        onHoverExit?.Invoke();
    }

    private void OnDisable()
    {
        if (!isHovered)
        {
            return;
        }

        isHovered = false;
        onHoverExit?.Invoke();
    }
}