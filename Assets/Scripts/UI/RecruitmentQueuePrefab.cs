using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Component container for unit recruitment options within the CityPanel. OnClick invokes the static event to queue recruitment.
/// </summary>
public class RecruitmentQueuePrefab : MonoBehaviour, IPointerClickHandler
{
    public static event Action<UnitRecruitmentCapability> onUnitSelected;
    [HideInInspector] public UnitRecruitmentCapability associatedCapability;
    private TextHoverTrigger hoverTrigger;

    public void OnPointerClick(PointerEventData eventData)
    {
        onUnitSelected?.Invoke(associatedCapability);
    }

    public void setupOptionItem(UnitRecruitmentCapability capability)
    {
        associatedCapability = capability;
        if (capability.UnitBase == null) return;

        Image img = GetComponent<Image>();
        if (img != null)
        {
            img.sprite = capability.UnitBase.PortraitSprite;
        }

        hoverTrigger = GetComponent<TextHoverTrigger>();
        if (hoverTrigger != null)
        {
            int batch = Mathf.Max(1, capability.RecruitmentCap);
            int totalCost = capability.UnitBase.RecruitmentCost * batch;
            hoverTrigger.UpdateTooltipText(
                $"{capability.UnitBase.UnitName} (x{batch})\n" +
                $"{capability.UnitBase.UnitDescription}\n" +
                $"Recruitment cost: {totalCost}\n" +
                $"Turns: {capability.UnitBase.RecruitmentTime}\n");
        }
    }
}
