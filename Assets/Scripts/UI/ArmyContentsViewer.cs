using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Displays the unit contents of a FieldArmy or MapCity garrison and allows
/// dragging individual units onto the campaign map to deploy or split them.
/// </summary>
public class ArmyContentsViewer : MonoBehaviour
{
    [SerializeField] TMP_Text headerText;
    [SerializeField] TMP_Text emptyText;
    [SerializeField] Transform unitIconParent;
    [SerializeField] GameObject unitIconPrefab;
    [SerializeField] GameObject graphicsParent;

    private MapCity currentCity;
    private FieldArmy currentArmy;

    public MapCity CurrentCity => currentCity;
    public FieldArmy CurrentArmy => currentArmy;

    public void ConfigureRuntimeUI(GameObject graphicsRoot, TMP_Text header, TMP_Text emptyLabel, Transform iconContainer)
    {
        graphicsParent = graphicsRoot;
        headerText = header;
        emptyText = emptyLabel;
        unitIconParent = iconContainer;
    }

    /// <summary>
    /// Populates the viewer with the units belonging to a field army.
    /// </summary>
    public void ViewArmy(FieldArmy army)
    {
        currentArmy = army;
        currentCity = null;

        if (army == null)
        {
            ViewUnits(null, "Army Units", allowDrag: false);
            return;
        }

        string title = army.General != null
            ? $"{army.General.FullName}'s Army ({army.units?.Count ?? 0})"
            : $"Army Units ({army.units?.Count ?? 0})";
        bool canDrag = CampaignMapManager.i == null || army.owner == CampaignMapManager.i.PlayerFaction;
        ViewUnits(army.units, title, allowDrag: canDrag);
    }

    /// <summary>
    /// Populates the viewer with the units stationed in a city's garrison.
    /// </summary>
    public void ViewGarrison(MapCity city)
    {
        currentCity = city;
        currentArmy = null;

        if (city == null)
        {
            ViewUnits(null, "Garrison", allowDrag: false);
            return;
        }

        string title = $"{city.cityName} Garrison ({city.GarrisonUnitCount})";
        bool canDrag = CampaignMapManager.i == null || city.owner == CampaignMapManager.i.PlayerFaction;
        ViewUnits(city.Garrison, title, allowDrag: canDrag);
    }

    public void Refresh()
    {
        if (currentCity != null)
        {
            ViewGarrison(currentCity);
        }
        else if (currentArmy != null)
        {
            ViewArmy(currentArmy);
        }
        else
        {
            OpenMenu(false);
        }
    }

    /// <summary>
    /// Renders unit icons with hover tooltips and optional drag-to-map handlers into the layout container.
    /// </summary>
    public void ViewUnits(IReadOnlyList<CampaignUnit> units, string title, bool allowDrag = false)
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
        if (units != null && unitIconParent != null)
        {
            foreach (CampaignUnit unit in units)
            {
                if (unit == null || unit.UnitBase == null) continue;

                GameObject iconObj = unitIconPrefab != null
                    ? Instantiate(unitIconPrefab, unitIconParent)
                    : CreateFallbackUnitIcon(unitIconParent);

                BuildingIcon icon = iconObj.GetComponent<BuildingIcon>();
                Image targetImage = icon != null ? icon.iconImage : iconObj.GetComponent<Image>();
                TextHoverTrigger hoverTrigger = icon != null ? icon.textHoverTrigger : iconObj.GetComponent<TextHoverTrigger>();

                if (targetImage != null)
                {
                    targetImage.sprite = unit.UnitBase.PortraitSprite;
                    targetImage.preserveAspect = true;
                    targetImage.raycastTarget = true;
                }

                if (hoverTrigger != null)
                {
                    hoverTrigger.UpdateTooltipText(FormatUnitTooltip(unit, allowDrag));
                }

                if (allowDrag)
                {
                    DraggableCampaignUnitIcon dragHandler = iconObj.GetComponent<DraggableCampaignUnitIcon>();
                    if (dragHandler == null)
                    {
                        dragHandler = iconObj.AddComponent<DraggableCampaignUnitIcon>();
                    }
                    dragHandler.Initialize(this, currentCity, currentArmy, unit, targetImage != null ? targetImage.sprite : null);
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

    private static GameObject CreateFallbackUnitIcon(Transform parent)
    {
        GameObject iconObj = new GameObject("UnitIcon", typeof(RectTransform), typeof(Image), typeof(TextHoverTrigger));
        iconObj.transform.SetParent(parent, false);
        RectTransform rt = iconObj.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(64f, 64f);
        return iconObj;
    }

    private string FormatUnitTooltip(CampaignUnit unit, bool allowDrag)
    {
        UnitBase uBase = unit.UnitBase;
        int armorWeight = unit.Armor != null ? unit.Armor.weight : 0;
        string dragHint = allowDrag ? "\nDrag onto map to deploy / merge" : string.Empty;
        string veterancyLine = unit.Veterancy > 0
            ? $"\nVeterancy: {unit.Veterancy} (+{unit.Veterancy * ZUtilities.VETERANCY_MORALE_BONUS_PER_POINT} Morale)"
            : string.Empty;
        return $"{uBase.UnitName}\n" +
               $"Strength: {Mathf.RoundToInt(unit.UnitHealth)}\n" +
               $"Type: {uBase.UnitType}\n" +
               $"Armor Weight: {armorWeight}{veterancyLine}\n" +
               $"Maintenance: {unit.GetUnitMaintenance():0.#}{dragHint}";
    }
}

/// <summary>
/// Allows dragging a unit icon from a Garrison or FieldArmy panel onto the campaign map.
/// </summary>
public class DraggableCampaignUnitIcon : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    private ArmyContentsViewer ownerViewer;
    private MapCity sourceCity;
    private FieldArmy sourceArmy;
    private CampaignUnit unit;
    private Sprite iconSprite;
    private GameObject dragGhost;
    private Canvas rootCanvas;

    public void Initialize(ArmyContentsViewer viewer, MapCity city, FieldArmy army, CampaignUnit targetUnit, Sprite sprite)
    {
        ownerViewer = viewer;
        sourceCity = city;
        sourceArmy = army;
        unit = targetUnit;
        iconSprite = sprite;
    }

    public void OnBeginDrag(PointerEventData eventData)
    {
        if (unit == null || unit.UnitBase == null)
        {
            return;
        }

        rootCanvas = GetComponentInParent<Canvas>();
        if (rootCanvas == null)
        {
            return;
        }

        dragGhost = new GameObject("UnitDragGhost", typeof(RectTransform), typeof(CanvasGroup), typeof(Image));
        dragGhost.transform.SetParent(rootCanvas.transform, false);
        dragGhost.transform.SetAsLastSibling();

        RectTransform rt = dragGhost.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(64f, 64f);
        rt.position = eventData != null ? (Vector3)eventData.position : transform.position;

        CanvasGroup cg = dragGhost.GetComponent<CanvasGroup>();
        cg.blocksRaycasts = false;
        cg.alpha = 0.8f;

        Image img = dragGhost.GetComponent<Image>();
        img.sprite = iconSprite != null ? iconSprite : unit.UnitBase.PortraitSprite;
        img.preserveAspect = true;
        img.raycastTarget = false;
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (dragGhost != null && eventData != null)
        {
            dragGhost.transform.position = eventData.position;
        }
    }

    public void OnEndDrag(PointerEventData eventData)
    {
        if (dragGhost != null)
        {
            Destroy(dragGhost);
            dragGhost = null;
        }

        if (eventData == null || Camera.main == null || CampaignMapManager.i == null || unit == null)
        {
            return;
        }

        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
        {
            return;
        }

        Vector3 worldPos = Camera.main.ScreenToWorldPoint(eventData.position);
        worldPos.z = 0f;

        bool changed = false;
        if (sourceCity != null)
        {
            changed = CampaignMapManager.i.DeploySingleUnitFromGarrison(sourceCity, unit, worldPos);
        }
        else if (sourceArmy != null)
        {
            changed = CampaignMapManager.i.SplitSingleUnitFromArmy(sourceArmy, unit, worldPos);
        }

        if (changed && ownerViewer != null)
        {
            ownerViewer.Refresh();
        }
    }

    private void OnDisable()
    {
        if (dragGhost != null)
        {
            Destroy(dragGhost);
            dragGhost = null;
        }
    }
}
