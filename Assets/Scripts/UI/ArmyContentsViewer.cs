using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Displays the unit contents of a FieldArmy or MapCity garrison using the city menu icon framework.
/// </summary>
public class ArmyContentsViewer : MonoBehaviour
{
    [SerializeField] TMP_Text headerText;
    [SerializeField] TMP_Text emptyText;
    [SerializeField] Transform unitIconParent;
    [SerializeField] GameObject unitIconPrefab;
    [SerializeField] GameObject graphicsParent;

    /// <summary>
    /// Populates the viewer with the units belonging to a field army.
    /// </summary>
    public void ViewArmy(FieldArmy army)
    {
        if (army == null)
        {
            ViewUnits(null, "Army Units");
            return;
        }

        string title = army.General != null
            ? $"{army.General.FullName}'s Army ({army.units?.Count ?? 0})"
            : $"Army Units ({army.units?.Count ?? 0})";
        ViewUnits(army.units, title);
    }

    /// <summary>
    /// Populates the viewer with the units stationed in a city's garrison.
    /// </summary>
    public void ViewGarrison(MapCity city)
    {
        if (city == null)
        {
            ViewUnits(null, "Garrison");
            return;
        }

        string title = $"{city.cityName} Garrison ({city.GarrisonUnitCount})";
        ViewUnits(city.Garrison, title);
    }

    /// <summary>
    /// Renders unit icons with hover tooltips into the layout container.
    /// </summary>
    public void ViewUnits(IReadOnlyList<CampaignUnit> units, string title)
    {
        if (headerText != null)
        {
            headerText.text = title;
        }

        if (unitIconParent != null)
        {
            for (int i = unitIconParent.childCount - 1; i >= 0; i--)
            {
                GameObject child = unitIconParent.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(child);
                else DestroyImmediate(child);
            }
        }

        int count = 0;
        if (units != null && unitIconParent != null && unitIconPrefab != null)
        {
            foreach (CampaignUnit unit in units)
            {
                if (unit == null || unit.UnitBase == null) continue;

                GameObject iconObj = Instantiate(unitIconPrefab, unitIconParent);
                BuildingIcon icon = iconObj.GetComponent<BuildingIcon>();
                Image targetImage = icon != null ? icon.iconImage : iconObj.GetComponent<Image>();
                TextHoverTrigger hoverTrigger = icon != null ? icon.textHoverTrigger : iconObj.GetComponent<TextHoverTrigger>();

                if (targetImage != null)
                {
                    targetImage.sprite = unit.UnitBase.PortraitSprite;
                }

                if (hoverTrigger != null)
                {
                    hoverTrigger.UpdateTooltipText(FormatUnitTooltip(unit));
                }

                count++;
            }
        }

        if (emptyText != null)
        {
            emptyText.gameObject.SetActive(count == 0);
        }
    }

    /// <summary>
    /// Shows or hides the army contents viewer panel.
    /// </summary>
    public void OpenMenu(bool open)
    {
        if (graphicsParent != null)
        {
            graphicsParent.SetActive(open);
        }
    }

    private string FormatUnitTooltip(CampaignUnit unit)
    {
        UnitBase uBase = unit.UnitBase;
        int armorWeight = unit.Armor != null ? unit.Armor.weight : 0;
        return $"{uBase.UnitName}\n" +
               $"Strength: {Mathf.RoundToInt(unit.UnitHealth)}\n" +
               $"Type: {uBase.UnitType}\n" +
               $"Armor Weight: {armorWeight}\n" +
               $"Maintenance: {unit.GetUnitMaintenance():0.#}";
    }
}
