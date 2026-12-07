using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// User Interface for viewing a city's details and buildings
/// </summary>
public class CityPanel : MonoBehaviour
{
    [SerializeField] TMP_Text cityName;
    [SerializeField] TMP_Text cityRecruitablePopulation;
    [SerializeField] TMP_Text governorText;
    [Header("Building & Construction")]
    [SerializeField] Transform buildingIconParent;
    [SerializeField] GameObject buildingIconPrefab;
    [SerializeField] GameObject graphicsParent;
    [SerializeField] GameObject optionPrefab;
    [SerializeField] GameObject constructionOptionsParent;
    [SerializeField] Transform activeConstructionQueueParent;

    [Header("Recruitment & Garrison")]
    [SerializeField] GameObject recruitmentQueuePanel;
    [SerializeField] GameObject recruitmentOptionPrefab;
    [SerializeField] GameObject recruitmentOptionsParent;
    [SerializeField] Transform activeRecruitmentQueueParent;
    [SerializeField] ArmyContentsViewer garrisonViewer;
    [SerializeField] Transform garrisonIconParent;

    private MapCity currentCity;
    public MapCity CurrentCity => currentCity;
    public bool IsOpen => graphicsParent != null && graphicsParent.activeSelf;

    void OnEnable()
    {
        BuildingQueuePrefab.onBuidlingSelected += NotifyConstructionSelection;
        RecruitmentQueuePrefab.onUnitQuantitySelected += NotifyRecruitmentQuantitySelection;
    }

    void OnDisable()
    {
        BuildingQueuePrefab.onBuidlingSelected -= NotifyConstructionSelection;
        RecruitmentQueuePrefab.onUnitQuantitySelected -= NotifyRecruitmentQuantitySelection;
    }

    public void ShowCityPanel(bool show)
    {
        EnsureConstructionUI();
        EnsureRecruitmentUI();
        if (graphicsParent != null)
        {
            graphicsParent.SetActive(show);
        }
        if (recruitmentQueuePanel != null)
        {
            recruitmentQueuePanel.SetActive(show);
        }
    }

    private static bool IsPlayerOwnedCity(MapCity city)
    {
        return city != null
            && (CampaignMapManager.i == null
                || CampaignMapManager.i.PlayerFaction == null
                || city.owner == CampaignMapManager.i.PlayerFaction);
    }

    private void NotifyConstructionSelection(BuildingConstruction construction)
    {
        if (!IsPlayerOwnedCity(currentCity) || construction == null) return;
        if (currentCity.RequestAdditionToBuildingQueue(construction.buildingToConstruct))
        {
            RefreshPanelData(currentCity);
            CampaignMapManager.i?.RefreshCampaignHUD();
        }
    }

    private void OnCancelConstructionClicked(int queueIndex)
    {
        if (!IsPlayerOwnedCity(currentCity)) return;
        if (currentCity.CancelBuildingConstructionAt(queueIndex))
        {
            RefreshPanelData(currentCity);
            CampaignMapManager.i?.RefreshCampaignHUD();
        }
    }

    private void NotifyRecruitmentQuantitySelection(UnitRecruitmentCapability capability, int requestedQuantity)
    {
        if (!IsPlayerOwnedCity(currentCity) || capability.UnitBase == null) return;
        int remainingCap = currentCity.GetRemainingRecruitmentCap(capability.UnitBase);
        int quantity = Mathf.Clamp(requestedQuantity, 1, Mathf.Max(1, remainingCap));
        if (currentCity.RequestAdditionToRecruitmentQueue(capability.UnitBase, quantity))
        {
            RefreshPanelData(currentCity);
        }
    }

    private void OnCancelRecruitmentClicked(int queueIndex)
    {
        if (!IsPlayerOwnedCity(currentCity)) return;
        if (currentCity.CancelRecruitmentAt(queueIndex))
        {
            RefreshPanelData(currentCity);
        }
    }

    public void RefreshPanelData(MapCity mCity)
    {
        if (mCity == null) return;

        currentCity = mCity;
        cityName.text = mCity.cityName;
        cityRecruitablePopulation.text = $"Recruitable Population: {mCity.recruitablePopulation}";
        RefreshGovernorDisplay(mCity);

        ZUtilities.DestroyAllChildren(buildingIconParent.gameObject);
        
        if (mCity.buildings != null)
        {
            foreach (var building in mCity.buildings)
            {
                if (building == null) continue;
                GameObject pref = Instantiate(buildingIconPrefab, buildingIconParent);
                BuildingIcon icon = pref.GetComponent<BuildingIcon>();
                if (icon != null)
                {
                    if (icon.iconImage != null)
                    {
                        icon.iconImage.sprite = building.BuildingData != null ? building.BuildingData.icon : null;
                    }
                    icon.textHoverTrigger?.UpdateTooltipText(building.GetPanelDisplayText());
                }
            }
        }

        EnsureConstructionUI();
        EnsureRecruitmentUI();
        EnsureGovernorText();
        RefreshConstructionOptions(mCity);
        RefreshRecruitmentOptions(mCity);
        RefreshActiveQueues(mCity);
        RefreshGarrisonViewer(mCity);
    }

    private void RefreshGovernorDisplay(MapCity mCity)
    {
        EnsureGovernorText();
        if (governorText == null || mCity == null)
        {
            return;
        }

        if (mCity.Governor == null)
        {
            governorText.text = "Governor: None";
            return;
        }

        General govGeneral = mCity.Governor.AssociatedGeneral;
        string govName = govGeneral != null && !string.IsNullOrWhiteSpace(govGeneral.FullName)
            ? govGeneral.FullName.Trim()
            : (!string.IsNullOrWhiteSpace(mCity.Governor.NobleName) ? mCity.Governor.NobleName : mCity.Governor.name);

        if (govGeneral != null)
        {
            int admin = govGeneral.GetStatType(StatType.Administration);
            governorText.text = $"Governor: {govName} (Admin: {admin})";
        }
        else
        {
            governorText.text = $"Governor: {govName}";
        }
    }

    private void EnsureGovernorText()
    {
        if (governorText != null || graphicsParent == null)
        {
            return;
        }

        Transform existing = graphicsParent.transform.Find("GovernorText");
        if (existing != null)
        {
            governorText = existing.GetComponent<TMP_Text>();
            if (governorText != null)
            {
                return;
            }
        }

        GameObject govObj = new GameObject("GovernorText", typeof(RectTransform), typeof(TextMeshProUGUI));
        govObj.transform.SetParent(graphicsParent.transform, false);
        RectTransform rt = govObj.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.anchoredPosition = new Vector2(0f, -56f);
        rt.sizeDelta = new Vector2(-40f, 24f);

        TextMeshProUGUI tmp = govObj.GetComponent<TextMeshProUGUI>();
        tmp.fontSize = 16f;
        tmp.alignment = TextAlignmentOptions.Left;
        tmp.color = Color.white;
        tmp.raycastTarget = false;
        governorText = tmp;
    }

    private void EnsureConstructionUI()
    {
        if (activeConstructionQueueParent != null)
        {
            return;
        }

        ScrollRect availableScroll = constructionOptionsParent != null
            ? constructionOptionsParent.GetComponentInParent<ScrollRect>()
            : null;
        if (availableScroll != null && availableScroll.transform.parent != null)
        {
            Transform parentTransform = availableScroll.transform.parent;
            Transform existingQueueScroll = parentTransform.Find("ActiveConstructionQueueScrollView");
            if (existingQueueScroll != null)
            {
                ScrollRect existingSr = existingQueueScroll.GetComponent<ScrollRect>();
                if (existingSr != null && existingSr.content != null)
                {
                    activeConstructionQueueParent = existingSr.content;
                    return;
                }
            }

            GameObject clonedObj = Instantiate(availableScroll.gameObject, parentTransform);
            clonedObj.name = "ActiveConstructionQueueScrollView";
            ScrollRect clonedScroll = clonedObj.GetComponent<ScrollRect>();
            if (clonedScroll != null && clonedScroll.content != null)
            {
                ZUtilities.DestroyAllChildren(clonedScroll.content.gameObject);

                RectTransform availRt = availableScroll.GetComponent<RectTransform>();
                RectTransform queueRt = clonedObj.GetComponent<RectTransform>();
                if (availRt != null && queueRt != null)
                {
                    // Fit both the buildable options and active construction queue above the built-buildings list
                    // (which occupies y = [-300, -100] in BackPanel) without overlapping either neighbor.
                    const float rowHeight = 126f;
                    const float gap = 9f;
                    float topEdge = availRt.anchoredPosition.y + (availRt.sizeDelta.y * (1f - availRt.pivot.y));
                    availRt.sizeDelta = new Vector2(availRt.sizeDelta.x, rowHeight);
                    availRt.anchoredPosition = new Vector2(availRt.anchoredPosition.x, topEdge - rowHeight * (1f - availRt.pivot.y));

                    queueRt.sizeDelta = new Vector2(availRt.sizeDelta.x, rowHeight);
                    queueRt.anchoredPosition = availRt.anchoredPosition - new Vector2(0f, rowHeight + gap);
                }

                if (clonedScroll.viewport != null)
                {
                    clonedScroll.viewport.offsetMin = new Vector2(12f, 6f);
                    clonedScroll.viewport.offsetMax = new Vector2(-12f, -6f);
                }

                RectTransform clonedContentRt = clonedScroll.content;
                clonedContentRt.anchorMin = new Vector2(0f, 0f);
                clonedContentRt.anchorMax = new Vector2(0f, 1f);
                clonedContentRt.pivot = new Vector2(0f, 0.5f);
                clonedContentRt.anchoredPosition = Vector2.zero;
                clonedContentRt.sizeDelta = new Vector2(clonedContentRt.sizeDelta.x, 0f);

                HorizontalLayoutGroup clonedHlg = clonedContentRt.GetComponent<HorizontalLayoutGroup>();
                if (clonedHlg != null)
                {
                    clonedHlg.spacing = 12f;
                    clonedHlg.padding = new RectOffset(8, 8, 4, 4);
                    clonedHlg.childAlignment = TextAnchor.MiddleLeft;
                    clonedHlg.childControlWidth = false;
                    clonedHlg.childControlHeight = false;
                    clonedHlg.childForceExpandWidth = false;
                    clonedHlg.childForceExpandHeight = false;
                }

                activeConstructionQueueParent = clonedScroll.content;
                return;
            }
        }

        if (graphicsParent == null)
        {
            return;
        }

        GameObject scrollObj = new GameObject("ActiveConstructionQueueScrollView", typeof(RectTransform), typeof(UnityEngine.UI.Image), typeof(ScrollRect));
        scrollObj.transform.SetParent(graphicsParent.transform, false);
        RectTransform scrollRt = scrollObj.GetComponent<RectTransform>();
        scrollRt.anchorMin = new Vector2(0.5f, 0.5f);
        scrollRt.anchorMax = new Vector2(0.5f, 0.5f);
        scrollRt.pivot = new Vector2(0.5f, 0.5f);
        scrollRt.anchoredPosition = new Vector2(0f, -95f);
        scrollRt.sizeDelta = new Vector2(600f, 110f);
        scrollObj.GetComponent<UnityEngine.UI.Image>().color = new Color(0f, 0f, 0f, 0.25f);

        GameObject viewportObj = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
        viewportObj.transform.SetParent(scrollObj.transform, false);
        RectTransform viewportRt = viewportObj.GetComponent<RectTransform>();
        viewportRt.anchorMin = Vector2.zero;
        viewportRt.anchorMax = Vector2.one;
        viewportRt.offsetMin = new Vector2(6f, 6f);
        viewportRt.offsetMax = new Vector2(-6f, -6f);

        GameObject contentObj = new GameObject("Content", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(ContentSizeFitter));
        contentObj.transform.SetParent(viewportObj.transform, false);
        RectTransform contentRt = contentObj.GetComponent<RectTransform>();
        contentRt.anchorMin = new Vector2(0f, 0f);
        contentRt.anchorMax = new Vector2(0f, 1f);
        contentRt.pivot = new Vector2(0f, 0.5f);
        contentRt.anchoredPosition = Vector2.zero;
        contentRt.sizeDelta = new Vector2(0f, 0f);

        HorizontalLayoutGroup hlg = contentObj.GetComponent<HorizontalLayoutGroup>();
        hlg.spacing = 12f;
        hlg.padding = new RectOffset(6, 6, 4, 4);
        hlg.childAlignment = TextAnchor.MiddleLeft;
        hlg.childControlWidth = false;
        hlg.childControlHeight = false;
        hlg.childForceExpandWidth = false;
        hlg.childForceExpandHeight = false;

        ContentSizeFitter csf = contentObj.GetComponent<ContentSizeFitter>();
        csf.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        csf.verticalFit = ContentSizeFitter.FitMode.Unconstrained;

        ScrollRect sr = scrollObj.GetComponent<ScrollRect>();
        sr.viewport = viewportRt;
        sr.content = contentRt;
        sr.horizontal = true;
        sr.vertical = false;

        activeConstructionQueueParent = contentRt;
    }

    private void EnsureRecruitmentUI()
    {
        if (recruitmentQueuePanel == null)
        {
            Transform recPanelTransform = transform.Find("RecruitmentQueue");
            if (recPanelTransform != null)
            {
                recruitmentQueuePanel = recPanelTransform.gameObject;
            }
        }

        if (recruitmentQueuePanel != null)
        {
            if (recruitmentOptionsParent == null)
            {
                Transform availableTransform = recruitmentQueuePanel.transform.Find("AvailableQueue");
                UnityEngine.UI.ScrollRect availableScroll = availableTransform != null ? availableTransform.GetComponent<UnityEngine.UI.ScrollRect>() : null;
                if (availableScroll != null && availableScroll.content != null)
                {
                    ConfigureScrollContent(availableScroll.content);
                    recruitmentOptionsParent = availableScroll.content.gameObject;
                }
            }

            if (activeRecruitmentQueueParent == null)
            {
                Transform currentTransform = recruitmentQueuePanel.transform.Find("CurrentQueue");
                ScrollRect currentScroll = currentTransform != null ? currentTransform.GetComponent<ScrollRect>() : null;
                if (currentScroll != null && currentScroll.content != null)
                {
                    ConfigureScrollContent(currentScroll.content);
                    activeRecruitmentQueueParent = currentScroll.content;
                }
            }
        }

        if (graphicsParent == null)
        {
            return;
        }

        if (recruitmentOptionsParent == null)
        {
            recruitmentOptionsParent = CreateQueueRow(
                "RecruitmentOptionsRow",
                "Recruitable Units",
                new Vector2(0f, -110f));
        }

        if (activeRecruitmentQueueParent == null)
        {
            GameObject queueRow = CreateQueueRow(
                "ActiveRecruitmentQueueRow",
                "Recruitment Queue",
                new Vector2(0f, -240f));
            activeRecruitmentQueueParent = queueRow != null ? queueRow.transform : null;
        }
    }

    private GameObject CreateQueueRow(string rowName, string headerLabel, Vector2 anchoredPosition)
    {
        GameObject container = new GameObject(rowName, typeof(RectTransform));
        container.transform.SetParent(graphicsParent.transform, false);

        RectTransform containerRt = container.GetComponent<RectTransform>();
        containerRt.anchorMin = new Vector2(0f, 0.5f);
        containerRt.anchorMax = new Vector2(1f, 0.5f);
        containerRt.pivot = new Vector2(0.5f, 1f);
        containerRt.anchoredPosition = anchoredPosition;
        containerRt.sizeDelta = new Vector2(-40f, 120f);

        GameObject labelObj = new GameObject("Header", typeof(RectTransform), typeof(TextMeshProUGUI));
        labelObj.transform.SetParent(container.transform, false);
        RectTransform labelRt = labelObj.GetComponent<RectTransform>();
        labelRt.anchorMin = new Vector2(0f, 1f);
        labelRt.anchorMax = new Vector2(1f, 1f);
        labelRt.pivot = new Vector2(0.5f, 1f);
        labelRt.anchoredPosition = Vector2.zero;
        labelRt.sizeDelta = new Vector2(0f, 24f);

        TextMeshProUGUI labelTmp = labelObj.GetComponent<TextMeshProUGUI>();
        labelTmp.text = headerLabel;
        labelTmp.fontSize = 18f;
        labelTmp.alignment = TextAlignmentOptions.Left;
        labelTmp.color = Color.white;
        labelTmp.raycastTarget = false;

        GameObject itemsRow = new GameObject("Items", typeof(RectTransform), typeof(UnityEngine.UI.HorizontalLayoutGroup), typeof(UnityEngine.UI.ContentSizeFitter));
        itemsRow.transform.SetParent(container.transform, false);
        RectTransform itemsRt = itemsRow.GetComponent<RectTransform>();
        itemsRt.anchorMin = new Vector2(0f, 0f);
        itemsRt.anchorMax = new Vector2(1f, 1f);
        itemsRt.pivot = new Vector2(0f, 0f);
        itemsRt.offsetMin = new Vector2(0f, 0f);
        itemsRt.offsetMax = new Vector2(0f, -26f);

        var layout = itemsRow.GetComponent<UnityEngine.UI.HorizontalLayoutGroup>();
        layout.spacing = 15f;
        layout.padding = new RectOffset(5, 5, 0, 0);
        layout.childAlignment = TextAnchor.MiddleLeft;
        layout.childControlWidth = false;
        layout.childControlHeight = false;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;

        var fitter = itemsRow.GetComponent<UnityEngine.UI.ContentSizeFitter>();
        fitter.horizontalFit = UnityEngine.UI.ContentSizeFitter.FitMode.PreferredSize;
        fitter.verticalFit = UnityEngine.UI.ContentSizeFitter.FitMode.Unconstrained;

        return itemsRow;
    }

    private void RefreshConstructionOptions(MapCity mCity)
    {
        if (constructionOptionsParent == null || optionPrefab == null) return;
        ZUtilities.DestroyAllChildren(constructionOptionsParent); //destroy all children
        if (!IsPlayerOwnedCity(mCity)) return;

        //get a list of buildable buildings
        List<CityBuilding> available = mCity.availableToBuildBuildings;
        if (available == null) return;

        //for each one, instantiate a prefab for the building queue
        foreach(var construction in available)
        {
            if (construction == null) continue;
            if (mCity.buildings != null && (mCity.buildings.Contains(construction) || mCity.buildings.Exists(existing => existing != null && construction.IsSupersededBy(existing))))
            {
                continue;
            }
            if (mCity.ConstructionQueue != null)
            {
                bool alreadyQueued = false;
                foreach (BuildingConstruction queued in mCity.ConstructionQueue)
                {
                    if (queued != null && queued.buildingToConstruct == construction)
                    {
                        alreadyQueued = true;
                        break;
                    }
                }
                if (alreadyQueued) continue;
            }

            BuildingQueuePrefab queuePref = Instantiate(optionPrefab, constructionOptionsParent.transform).GetComponent<BuildingQueuePrefab>();
            queuePref.setupOptionItem(new BuildingConstruction(construction));
        }
    }

    private void RefreshRecruitmentOptions(MapCity mCity)
    {
        if (recruitmentOptionsParent == null) return;
        ZUtilities.DestroyAllChildren(recruitmentOptionsParent);
        if (!IsPlayerOwnedCity(mCity)) return;

        if (mCity.recruitableUnits == null) return;

        foreach (UnitRecruitmentCapability capability in mCity.recruitableUnits)
        {
            if (capability.UnitBase == null) continue;
            int remainingCap = mCity.GetRemainingRecruitmentCap(capability.UnitBase);
            if (remainingCap <= 0) continue;

            RecruitmentQueuePrefab recPref;
            if (recruitmentOptionPrefab != null)
            {
                GameObject itemObj = Instantiate(recruitmentOptionPrefab, recruitmentOptionsParent.transform);
                BuildingQueuePrefab staleBuildingComp = itemObj.GetComponent<BuildingQueuePrefab>();
                if (staleBuildingComp != null)
                {
                    Destroy(staleBuildingComp);
                }

                recPref = itemObj.GetComponent<RecruitmentQueuePrefab>();
                if (recPref == null)
                {
                    recPref = itemObj.AddComponent<RecruitmentQueuePrefab>();
                }
            }
            else
            {
                recPref = CreateRecruitmentRowCard(recruitmentOptionsParent.transform);
            }

            recPref.setupOptionItem(new UnitRecruitmentCapability(capability.UnitBase, remainingCap));
        }
    }

    private static RecruitmentQueuePrefab CreateRecruitmentRowCard(Transform parent)
    {
        GameObject rowObj = CreateQueueCardShell("RecruitmentOptionRow", parent, new Color(0.16f, 0.14f, 0.12f, 0.85f), out Image portrait, out TMP_Text title, out TMP_Text details);
        rowObj.AddComponent<TextHoverTrigger>();
        RecruitmentQueuePrefab recPref = rowObj.AddComponent<RecruitmentQueuePrefab>();
        recPref.BindRowUI(portrait, title, details);
        return recPref;
    }

    private static GameObject CreateQueueCardShell(string objectName, Transform parent, Color backgroundColor, out Image portrait, out TMP_Text title, out TMP_Text details)
    {
        GameObject rowObj = new GameObject(objectName, typeof(RectTransform), typeof(UnityEngine.UI.Image));
        rowObj.transform.SetParent(parent, false);

        RectTransform rowRt = rowObj.GetComponent<RectTransform>();
        rowRt.sizeDelta = new Vector2(360f, 60f);

        UnityEngine.UI.Image bg = rowObj.GetComponent<UnityEngine.UI.Image>();
        bg.color = backgroundColor;

        GameObject portraitObj = new GameObject("Portrait", typeof(RectTransform), typeof(UnityEngine.UI.Image));
        portraitObj.transform.SetParent(rowObj.transform, false);
        RectTransform portraitRt = portraitObj.GetComponent<RectTransform>();
        portraitRt.anchorMin = new Vector2(0f, 0.5f);
        portraitRt.anchorMax = new Vector2(0f, 0.5f);
        portraitRt.pivot = new Vector2(0f, 0.5f);
        portraitRt.anchoredPosition = new Vector2(6f, 0f);
        portraitRt.sizeDelta = new Vector2(50f, 50f);
        portrait = portraitObj.GetComponent<UnityEngine.UI.Image>();
        portrait.preserveAspect = true;
        portrait.raycastTarget = false;

        GameObject titleObj = new GameObject("Title", typeof(RectTransform), typeof(TextMeshProUGUI));
        titleObj.transform.SetParent(rowObj.transform, false);
        RectTransform titleRt = titleObj.GetComponent<RectTransform>();
        titleRt.anchorMin = new Vector2(0f, 0.5f);
        titleRt.anchorMax = new Vector2(1f, 1f);
        titleRt.offsetMin = new Vector2(64f, 0f);
        titleRt.offsetMax = new Vector2(-8f, -4f);
        title = titleObj.GetComponent<TextMeshProUGUI>();
        title.fontSize = 18f;
        title.color = Color.white;
        title.alignment = TextAlignmentOptions.BottomLeft;
        title.raycastTarget = false;

        GameObject detailsObj = new GameObject("Details", typeof(RectTransform), typeof(TextMeshProUGUI));
        detailsObj.transform.SetParent(rowObj.transform, false);
        RectTransform detailsRt = detailsObj.GetComponent<RectTransform>();
        detailsRt.anchorMin = new Vector2(0f, 0f);
        detailsRt.anchorMax = new Vector2(1f, 0.5f);
        detailsRt.offsetMin = new Vector2(64f, 4f);
        detailsRt.offsetMax = new Vector2(-8f, 0f);
        details = detailsObj.GetComponent<TextMeshProUGUI>();
        details.fontSize = 15f;
        details.color = new Color(0.85f, 0.85f, 0.85f, 1f);
        details.alignment = TextAlignmentOptions.TopLeft;
        details.raycastTarget = false;

        return rowObj;
    }

    private static void ConfigureScrollContent(RectTransform contentRt)
    {
        if (contentRt == null) return;

        contentRt.anchorMin = new Vector2(0f, 1f);
        contentRt.anchorMax = new Vector2(1f, 1f);
        contentRt.pivot = new Vector2(0.5f, 1f);
        contentRt.anchoredPosition = Vector2.zero;
        contentRt.sizeDelta = new Vector2(0f, contentRt.sizeDelta.y);

        VerticalLayoutGroup vlg = contentRt.GetComponent<VerticalLayoutGroup>();
        if (vlg != null)
        {
            vlg.childAlignment = TextAnchor.UpperCenter;
            vlg.childControlWidth = false;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = false;
            vlg.childForceExpandHeight = false;
        }
    }

    private void RefreshActiveQueues(MapCity mCity)
    {
        if (!IsPlayerOwnedCity(mCity))
        {
            if (activeConstructionQueueParent != null)
            {
                ZUtilities.DestroyAllChildren(activeConstructionQueueParent.gameObject);
            }
            if (activeRecruitmentQueueParent != null)
            {
                ZUtilities.DestroyAllChildren(activeRecruitmentQueueParent.gameObject);
            }
            return;
        }

        if (activeConstructionQueueParent != null && buildingIconPrefab != null)
        {
            ZUtilities.DestroyAllChildren(activeConstructionQueueParent.gameObject);
            if (mCity.ConstructionQueue != null)
            {
                for (int i = 0; i < mCity.ConstructionQueue.Count; i++)
                {
                    BuildingConstruction item = mCity.ConstructionQueue[i];
                    if (item == null || item.buildingToConstruct == null) continue;
                    GameObject iconObj = Instantiate(buildingIconPrefab, activeConstructionQueueParent);
                    BuildingIcon icon = iconObj.GetComponent<BuildingIcon>();
                    if (icon != null)
                    {
                        if (icon.iconImage != null)
                        {
                            icon.iconImage.sprite = item.buildingToConstruct.BuildingData != null ? item.buildingToConstruct.BuildingData.icon : null;
                        }
                        icon.textHoverTrigger?.UpdateTooltipText($"{item.buildingToConstruct.name} ({item.turnsRemaining} turns remaining)\nClick to cancel & refund");
                    }

                    UnityEngine.UI.Button cancelBtn = iconObj.GetComponent<UnityEngine.UI.Button>();
                    if (cancelBtn == null)
                    {
                        cancelBtn = iconObj.AddComponent<UnityEngine.UI.Button>();
                    }
                    int capturedIndex = i;
                    cancelBtn.onClick.AddListener(() => OnCancelConstructionClicked(capturedIndex));
                }
            }
        }

        if (activeRecruitmentQueueParent != null)
        {
            ZUtilities.DestroyAllChildren(activeRecruitmentQueueParent.gameObject);
            if (mCity.RecruitmentQueue != null)
            {
                bool isVerticalList = activeRecruitmentQueueParent.GetComponent<UnityEngine.UI.VerticalLayoutGroup>() != null;
                for (int i = 0; i < mCity.RecruitmentQueue.Count; i++)
                {
                    UnitRecruiment item = mCity.RecruitmentQueue[i];
                    if (item == null || item.unitToRecruit == null || item.unitToRecruit._base == null) continue;

                    GameObject itemObj;
                    if (isVerticalList || buildingIconPrefab == null)
                    {
                        itemObj = CreateQueueCardShell(
                            "QueuedRecruitmentRow",
                            activeRecruitmentQueueParent,
                            new Color(0.12f, 0.16f, 0.20f, 0.88f),
                            out UnityEngine.UI.Image portrait,
                            out TMP_Text title,
                            out TMP_Text details);

                        portrait.sprite = item.unitToRecruit._base.PortraitSprite;
                        title.text = $"{item.unitToRecruit._base.UnitName} x{item.batchSize}";
                        details.text = $"{item.turnsRemaining} turns left  •  Click to cancel";

                        TextHoverTrigger hover = itemObj.AddComponent<TextHoverTrigger>();
                        hover.UpdateTooltipText(
                            $"{item.unitToRecruit._base.UnitName} x{item.batchSize} ({item.turnsRemaining} turns remaining)\nClick to cancel & refund");

                        ActiveRecruitmentQueueItem queueItem = itemObj.AddComponent<ActiveRecruitmentQueueItem>();
                        queueItem.Initialize(i, item.batchSize, item.turnsRemaining, OnCancelRecruitmentClicked, showCornerBadge: false);
                    }
                    else
                    {
                        itemObj = Instantiate(buildingIconPrefab, activeRecruitmentQueueParent);
                        BuildingIcon icon = itemObj.GetComponent<BuildingIcon>();
                        if (icon != null)
                        {
                            icon.iconImage.sprite = item.unitToRecruit._base.PortraitSprite;
                            icon.textHoverTrigger?.UpdateTooltipText(
                                $"{item.unitToRecruit._base.UnitName} x{item.batchSize} ({item.turnsRemaining} turns remaining)\nClick to cancel & refund");
                        }

                        ActiveRecruitmentQueueItem queueItem = itemObj.GetComponent<ActiveRecruitmentQueueItem>();
                        if (queueItem == null)
                        {
                            queueItem = itemObj.AddComponent<ActiveRecruitmentQueueItem>();
                        }
                        queueItem.Initialize(i, item.batchSize, item.turnsRemaining, OnCancelRecruitmentClicked, showCornerBadge: true);
                    }
                }
            }
        }
    }

    private void RefreshGarrisonViewer(MapCity mCity)
    {
        if (garrisonViewer != null)
        {
            garrisonViewer.OpenMenu(true);
            garrisonViewer.ViewGarrison(mCity);
            return;
        }

        if (garrisonIconParent != null && buildingIconPrefab != null)
        {
            ZUtilities.DestroyAllChildren(garrisonIconParent.gameObject);
            if (mCity.Garrison == null) return;
            foreach (CampaignUnit unit in mCity.Garrison)
            {
                if (unit == null || unit.UnitBase == null) continue;
                GameObject iconObj = Instantiate(buildingIconPrefab, garrisonIconParent);
                BuildingIcon icon = iconObj.GetComponent<BuildingIcon>();
                if (icon != null)
                {
                    icon.iconImage.sprite = unit.UnitBase.PortraitSprite;
                    icon.textHoverTrigger?.UpdateTooltipText($"{unit.UnitBase.UnitName} (Strength: {Mathf.RoundToInt(unit.UnitHealth)})");
                }
            }
        }
    }
}
