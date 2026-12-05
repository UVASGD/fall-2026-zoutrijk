using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>
/// User Interface for viewing a city's details and buildings
/// </summary>
public class CityPanel : MonoBehaviour
{
    [SerializeField] TMP_Text cityName;
    [SerializeField] TMP_Text cityRecruitablePopulation;
    [Header("Building & Construction")]
    [SerializeField] Transform buildingIconParent;
    [SerializeField] GameObject buildingIconPrefab;
    [SerializeField] GameObject graphicsParent;
    [SerializeField] GameObject optionPrefab;
    [SerializeField] GameObject constructionOptionsParent;
    [SerializeField] Transform activeConstructionQueueParent;

    [Header("Recruitment & Garrison")]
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
        RecruitmentQueuePrefab.onUnitSelected += NotifyRecruitmentSelection;
    }

    void OnDisable()
    {
        BuildingQueuePrefab.onBuidlingSelected -= NotifyConstructionSelection;
        RecruitmentQueuePrefab.onUnitSelected -= NotifyRecruitmentSelection;
    }

    public void ShowCityPanel(bool show)
    {
        graphicsParent.SetActive(show);
    }

    private void NotifyConstructionSelection(BuildingConstruction construction)
    {
        if (currentCity == null || construction == null) return;
        if (currentCity.RequestAdditionToBuildingQueue(construction.buildingToConstruct))
        {
            RefreshPanelData(currentCity);
        }
    }

    private void NotifyRecruitmentSelection(UnitRecruitmentCapability capability)
    {
        if (currentCity == null || capability.UnitBase == null) return;
        int batchSize = Mathf.Max(1, capability.RecruitmentCap);
        if (currentCity.RequestAdditionToRecruitmentQueue(capability.UnitBase, batchSize))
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

        ZUtilities.DestroyAllChildren(buildingIconParent.gameObject);
        
        foreach(var building in mCity.buildings)
        {
            GameObject pref = Instantiate(buildingIconPrefab, buildingIconParent);
            BuildingIcon icon = pref.GetComponent<BuildingIcon>();
            icon.iconImage.sprite = building.BuildingData.icon;
            icon.textHoverTrigger.UpdateTooltipText(building.GetPanelDisplayText());
        }

        RefreshConstructionOptions(mCity);
        RefreshRecruitmentOptions(mCity);
        RefreshActiveQueues(mCity);
        RefreshGarrisonViewer(mCity);
    }

    private void RefreshConstructionOptions(MapCity mCity)
    {
        if (constructionOptionsParent == null || optionPrefab == null) return;
        ZUtilities.DestroyAllChildren(constructionOptionsParent); //destroy all children

        //get a list of buildable buildings
        List<CityBuilding> available = mCity.availableToBuildBuildings;
        if (available == null) return;

        //for each one, instantiate a prefab for the building queue
        foreach(var construction in available)
        {
            BuildingQueuePrefab queuePref = Instantiate(optionPrefab, constructionOptionsParent.transform).GetComponent<BuildingQueuePrefab>();
            queuePref.setupOptionItem(new BuildingConstruction(construction));
        }
    }

    private void RefreshRecruitmentOptions(MapCity mCity)
    {
        if (recruitmentOptionsParent == null) return;
        ZUtilities.DestroyAllChildren(recruitmentOptionsParent);

        GameObject prefabToUse = recruitmentOptionPrefab != null ? recruitmentOptionPrefab : optionPrefab;
        if (prefabToUse == null || mCity.recruitableUnits == null) return;

        foreach (UnitRecruitmentCapability capability in mCity.recruitableUnits)
        {
            if (capability.UnitBase == null) continue;
            int remainingCap = mCity.GetRemainingRecruitmentCap(capability.UnitBase);
            if (remainingCap <= 0) continue;

            GameObject itemObj = Instantiate(prefabToUse, recruitmentOptionsParent.transform);
            RecruitmentQueuePrefab recPref = itemObj.GetComponent<RecruitmentQueuePrefab>();
            if (recPref == null)
            {
                recPref = itemObj.AddComponent<RecruitmentQueuePrefab>();
            }
            recPref.setupOptionItem(new UnitRecruitmentCapability(capability.UnitBase, remainingCap));
        }
    }

    private void RefreshActiveQueues(MapCity mCity)
    {
        if (activeConstructionQueueParent != null && buildingIconPrefab != null)
        {
            ZUtilities.DestroyAllChildren(activeConstructionQueueParent.gameObject);
            if (mCity.ConstructionQueue != null)
            {
                foreach (BuildingConstruction item in mCity.ConstructionQueue)
                {
                    if (item == null || item.buildingToConstruct == null) continue;
                    GameObject iconObj = Instantiate(buildingIconPrefab, activeConstructionQueueParent);
                    BuildingIcon icon = iconObj.GetComponent<BuildingIcon>();
                    if (icon != null)
                    {
                        icon.iconImage.sprite = item.buildingToConstruct.BuildingData != null ? item.buildingToConstruct.BuildingData.icon : null;
                        icon.textHoverTrigger?.UpdateTooltipText($"{item.buildingToConstruct.name} ({item.turnsRemaining} turns remaining)");
                    }
                }
            }
        }

        if (activeRecruitmentQueueParent != null && buildingIconPrefab != null)
        {
            ZUtilities.DestroyAllChildren(activeRecruitmentQueueParent.gameObject);
            if (mCity.RecruitmentQueue != null)
            {
                foreach (UnitRecruiment item in mCity.RecruitmentQueue)
                {
                    if (item == null || item.unitToRecruit == null || item.unitToRecruit._base == null) continue;
                    GameObject iconObj = Instantiate(buildingIconPrefab, activeRecruitmentQueueParent);
                    BuildingIcon icon = iconObj.GetComponent<BuildingIcon>();
                    if (icon != null)
                    {
                        icon.iconImage.sprite = item.unitToRecruit._base.PortraitSprite;
                        icon.textHoverTrigger?.UpdateTooltipText($"{item.unitToRecruit._base.UnitName} x{item.batchSize} ({item.turnsRemaining} turns remaining)");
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
