using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class CampaignCityAndUITests
{
    private readonly List<Object> createdObjects = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        foreach (Object obj in createdObjects)
        {
            if (obj != null) Object.DestroyImmediate(obj);
        }
        createdObjects.Clear();
        CampaignMapManager.i = null;
    }

    private T Track<T>(T obj) where T : Object
    {
        createdObjects.Add(obj);
        return obj;
    }

    private void SetPrivateField(object target, string fieldName, object value)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(field, $"Field '{fieldName}' not found on {target.GetType().Name}");
        field.SetValue(target, value);
    }

    [Test]
    public void BattleMapSeedData_PreservesCitySnapshotAfterMapCityDestroyed_AndGeneratesSiegeCity()
    {
        GameObject cityObj = new GameObject("TempCampaignCity");
        MapCity city = cityObj.AddComponent<MapCity>();
        city.cityName = "Pobin";
        SetPrivateField(city, "developmentLevel", 4);

        StructureData civicBuildingData = Track(ScriptableObject.CreateInstance<StructureData>());
        civicBuildingData.footprint = new Vector2(4, 4);
        civicBuildingData.tilePalette = new List<Sprite>();
        civicBuildingData.layers = new List<LayerData>();

        CityBuilding civicBuilding = Track(ScriptableObject.CreateInstance<CityBuilding>());
        SetPrivateField(civicBuilding, "buildingData", civicBuildingData);
        city.buildings = new List<CityBuilding> { civicBuilding };

        int[,] uniformLandSample = new int[16, 16];
        for (int x = 0; x < 16; x++)
            for (int y = 0; y < 16; y++)
                uniformLandSample[x, y] = 1;

        BattleMapSeedData seedData = new BattleMapSeedData(uniformLandSample, null, city, isSiegeBattle: true);

        // Simulate scene transition destroying the campaign MapCity MonoBehaviour
        Object.DestroyImmediate(cityObj);

        Assert.IsTrue(seedData.HasCityData);
        Assert.AreEqual(4, seedData.CityDevelopmentLevel);
        Assert.AreEqual(1, seedData.GetCityBuildingStructures().Count);

        GameObject genObj = Track(new GameObject("TestGenerator"));
        ProceduralCityGenerator generator = genObj.AddComponent<ProceduralCityGenerator>();
        generator.roadChunk = Track(ScriptableObject.CreateInstance<StructureData>());
        generator.wallChunk = Track(ScriptableObject.CreateInstance<StructureData>());
        generator.gatehouseChunk = Track(ScriptableObject.CreateInstance<StructureData>());

        generator.GenerateCity(seedData);

        // Development level 4 -> 16 + 4*4 = 32x32 city bounds, even without terrainType == 3
        Assert.AreEqual(32, generator.ActiveCityBounds.width);
        Assert.AreEqual(32, generator.ActiveCityBounds.height);
        Assert.Greater(generator.PlacedBuildings.Count, 0);
    }

    [Test]
    public void ArmyContentsViewer_DisplaysFieldArmyAndCityGarrisonIcons()
    {
        UnitBase unitBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        SetPrivateField(unitBase, "unitName", "Greathelm Swordsmen");
        SetPrivateField(unitBase, "vitality", 10);

        GameObject iconPrefab = Track(new GameObject("UnitIconPrefab"));
        Image img = iconPrefab.AddComponent<Image>();
        TextHoverTrigger hover = iconPrefab.AddComponent<TextHoverTrigger>();
        BuildingIcon bIcon = iconPrefab.AddComponent<BuildingIcon>();
        bIcon.iconImage = img;
        bIcon.textHoverTrigger = hover;

        GameObject viewerObj = Track(new GameObject("ArmyViewer"));
        ArmyContentsViewer viewer = viewerObj.AddComponent<ArmyContentsViewer>();
        GameObject iconParent = Track(new GameObject("IconParent"));
        GameObject headerObj = Track(new GameObject("Header"));
        TextMeshProUGUI headerText = headerObj.AddComponent<TextMeshProUGUI>();

        SetPrivateField(viewer, "unitIconParent", iconParent.transform);
        SetPrivateField(viewer, "unitIconPrefab", iconPrefab);
        SetPrivateField(viewer, "headerText", headerText);

        GameObject armyObj = Track(new GameObject("TestArmy"));
        FieldArmy army = armyObj.AddComponent<FieldArmy>();
        army.units = new List<CampaignUnit>
        {
            new CampaignUnit(new UnitArmor(1, 1, 1), unitBase),
            new CampaignUnit(new UnitArmor(2, 0, 1), unitBase)
        };

        viewer.ViewArmy(army);
        Assert.AreEqual(2, iconParent.transform.childCount);
        Assert.IsTrue(headerText.text.Contains("2"));

        GameObject cityObj = Track(new GameObject("TestCity"));
        MapCity city = cityObj.AddComponent<MapCity>();
        city.cityName = "Valken";
        city.AddToGarrison(new CampaignUnit(new UnitArmor(0, 0, 0), unitBase));

        viewer.ViewGarrison(city);
        Assert.AreEqual(1, iconParent.transform.childCount);
        Assert.IsTrue(headerText.text.Contains("Valken"));
    }

    [Test]
    public void MapCity_RequestAdditionToRecruitmentQueue_RecruitsIntoGarrisonOnEndTurn()
    {
        UnitBase levyBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        SetPrivateField(levyBase, "unitName", "Levy Infantry");
        SetPrivateField(levyBase, "recruitmentCost", 10);
        SetPrivateField(levyBase, "recruitmentTime", 1);

        GameObject cityObj = Track(new GameObject("RecruitCity"));
        MapCity city = cityObj.AddComponent<MapCity>();
        city.buildings = new List<CityBuilding>();
        city.SetRecruitablePopulation(10);

        bool queued = city.RequestAdditionToRecruitmentQueue(levyBase, 3);
        Assert.IsTrue(queued);
        Assert.AreEqual(7, city.recruitablePopulation);
        Assert.AreEqual(1, city.RecruitmentQueue.Count);

        city.OnEndTurn();
        Assert.AreEqual(0, city.RecruitmentQueue.Count);
        Assert.AreEqual(3, city.GarrisonUnitCount);
    }

    [Test]
    public void MapCity_RecruitmentCapResetsAtEndOfTurn()
    {
        UnitBase levyBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        SetPrivateField(levyBase, "unitName", "Levy Infantry");
        SetPrivateField(levyBase, "recruitmentTime", 1);

        GameObject cityObj = Track(new GameObject("RecruitCity"));
        MapCity city = cityObj.AddComponent<MapCity>();
        city.buildings = new List<CityBuilding>();
        city.recruitableUnits = new List<UnitRecruitmentCapability>
        {
            new UnitRecruitmentCapability(levyBase, 2)
        };
        city.SetRecruitablePopulation(10);

        Assert.IsTrue(city.RequestAdditionToRecruitmentQueue(levyBase, 2));
        Assert.IsFalse(city.RequestAdditionToRecruitmentQueue(levyBase, 1));
        Assert.AreEqual(0, city.GetRemainingRecruitmentCap(levyBase));

        city.OnEndTurn();

        Assert.AreEqual(2, city.GetRemainingRecruitmentCap(levyBase));
        Assert.IsTrue(city.RequestAdditionToRecruitmentQueue(levyBase, 2));
    }

    [Test]
    public void MapCity_CancelRecruitmentAt_RefundsPopulationAndCap()
    {
        UnitBase levyBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        SetPrivateField(levyBase, "unitName", "Levy Infantry");
        SetPrivateField(levyBase, "recruitmentTime", 2);

        GameObject cityObj = Track(new GameObject("CancelRecruitCity"));
        MapCity city = cityObj.AddComponent<MapCity>();
        city.buildings = new List<CityBuilding>();
        city.recruitableUnits = new List<UnitRecruitmentCapability>
        {
            new UnitRecruitmentCapability(levyBase, 3)
        };
        city.SetRecruitablePopulation(10);

        Assert.IsTrue(city.RequestAdditionToRecruitmentQueue(levyBase, 2));
        Assert.AreEqual(8, city.recruitablePopulation);
        Assert.AreEqual(1, city.GetRemainingRecruitmentCap(levyBase));
        Assert.AreEqual(1, city.RecruitmentQueue.Count);

        Assert.IsTrue(city.CancelRecruitmentAt(0));
        Assert.AreEqual(10, city.recruitablePopulation);
        Assert.AreEqual(3, city.GetRemainingRecruitmentCap(levyBase));
        Assert.AreEqual(0, city.RecruitmentQueue.Count);
        Assert.IsFalse(city.CancelRecruitmentAt(0));
    }

    [Test]
    public void CityPanel_RefreshPanelData_CreatesAndPopulatesRecruitmentUIAndCancelsOnClick()
    {
        UnitBase levyBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        SetPrivateField(levyBase, "unitName", "Levy Infantry");
        SetPrivateField(levyBase, "recruitmentCost", 10);
        SetPrivateField(levyBase, "recruitmentTime", 2);

        GameObject cityObj = Track(new GameObject("UIRecruitCity"));
        MapCity city = cityObj.AddComponent<MapCity>();
        city.cityName = "Omnia";
        city.buildings = new List<CityBuilding>();
        city.recruitableUnits = new List<UnitRecruitmentCapability>
        {
            new UnitRecruitmentCapability(levyBase, 3)
        };
        city.SetRecruitablePopulation(10);
        Assert.IsTrue(city.RequestAdditionToRecruitmentQueue(levyBase, 2));

        GameObject panelObj = Track(new GameObject("CityPanelObj"));
        CityPanel panel = panelObj.AddComponent<CityPanel>();

        GameObject graphicsParent = Track(new GameObject("Graphics", typeof(RectTransform)));
        graphicsParent.transform.SetParent(panelObj.transform, false);

        GameObject nameObj = Track(new GameObject("CityName", typeof(RectTransform), typeof(TMP_Text)));
        GameObject popObj = Track(new GameObject("PopText", typeof(RectTransform), typeof(TMP_Text)));
        GameObject buildingParent = Track(new GameObject("Buildings", typeof(RectTransform)));

        GameObject iconPrefab = Track(new GameObject("IconPrefab", typeof(RectTransform), typeof(Image), typeof(BuildingIcon), typeof(TextHoverTrigger)));
        BuildingIcon iconComp = iconPrefab.GetComponent<BuildingIcon>();
        iconComp.iconImage = iconPrefab.GetComponent<Image>();
        iconComp.textHoverTrigger = iconPrefab.GetComponent<TextHoverTrigger>();

        GameObject optionPrefab = Track(new GameObject("OptionPrefab", typeof(RectTransform), typeof(Image), typeof(BuildingQueuePrefab), typeof(TextHoverTrigger)));

        SetPrivateField(panel, "cityName", nameObj.GetComponent<TMP_Text>());
        SetPrivateField(panel, "cityRecruitablePopulation", popObj.GetComponent<TMP_Text>());
        SetPrivateField(panel, "buildingIconParent", buildingParent.transform);
        SetPrivateField(panel, "buildingIconPrefab", iconPrefab);
        SetPrivateField(panel, "graphicsParent", graphicsParent);
        SetPrivateField(panel, "optionPrefab", optionPrefab);

        panel.RefreshPanelData(city);

        GameObject recOptionsParent = (GameObject)typeof(CityPanel).GetField("recruitmentOptionsParent", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(panel);
        Transform activeQueueParent = (Transform)typeof(CityPanel).GetField("activeRecruitmentQueueParent", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(panel);

        Assert.IsNotNull(recOptionsParent);
        Assert.IsNotNull(activeQueueParent);
        Assert.AreEqual(1, recOptionsParent.transform.childCount);
        Assert.AreEqual(1, activeQueueParent.childCount);

        ActiveRecruitmentQueueItem queueItem = activeQueueParent.GetChild(0).GetComponent<ActiveRecruitmentQueueItem>();
        Assert.IsNotNull(queueItem);
        queueItem.OnPointerClick(null);

        Assert.AreEqual(0, city.RecruitmentQueue.Count);
        Assert.AreEqual(0, activeQueueParent.childCount);
        Assert.AreEqual(10, city.recruitablePopulation);
    }

    [Test]
    public void CityPanel_BindsSceneRecruitmentQueueTemplateScrollRectsAndTogglesVisibility()
    {
        UnitBase levyBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        SetPrivateField(levyBase, "unitName", "Levy Infantry");
        SetPrivateField(levyBase, "recruitmentCost", 10);
        SetPrivateField(levyBase, "recruitmentTime", 2);

        GameObject cityObj = Track(new GameObject("TemplateCity"));
        MapCity city = cityObj.AddComponent<MapCity>();
        city.cityName = "Omnia";
        city.buildings = new List<CityBuilding>();
        city.recruitableUnits = new List<UnitRecruitmentCapability>
        {
            new UnitRecruitmentCapability(levyBase, 2)
        };
        city.SetRecruitablePopulation(10);
        Assert.IsTrue(city.RequestAdditionToRecruitmentQueue(levyBase, 1));

        GameObject panelObj = Track(new GameObject("CityViewer"));
        CityPanel panel = panelObj.AddComponent<CityPanel>();

        GameObject graphicsParent = Track(new GameObject("Graphics", typeof(RectTransform)));
        graphicsParent.transform.SetParent(panelObj.transform, false);

        GameObject recQueueObj = Track(new GameObject("RecruitmentQueue", typeof(RectTransform)));
        recQueueObj.transform.SetParent(panelObj.transform, false);

        GameObject availableObj = Track(new GameObject("AvailableQueue", typeof(RectTransform), typeof(ScrollRect)));
        availableObj.transform.SetParent(recQueueObj.transform, false);
        GameObject availableContent = Track(new GameObject("TextParent", typeof(RectTransform), typeof(VerticalLayoutGroup)));
        availableContent.transform.SetParent(availableObj.transform, false);
        availableObj.GetComponent<ScrollRect>().content = availableContent.GetComponent<RectTransform>();

        GameObject currentObj = Track(new GameObject("CurrentQueue", typeof(RectTransform), typeof(ScrollRect)));
        currentObj.transform.SetParent(recQueueObj.transform, false);
        GameObject currentContent = Track(new GameObject("TextParent", typeof(RectTransform), typeof(VerticalLayoutGroup)));
        currentContent.transform.SetParent(currentObj.transform, false);
        currentObj.GetComponent<ScrollRect>().content = currentContent.GetComponent<RectTransform>();

        GameObject nameObj = Track(new GameObject("CityName", typeof(RectTransform), typeof(TMP_Text)));
        GameObject popObj = Track(new GameObject("PopText", typeof(RectTransform), typeof(TMP_Text)));
        GameObject buildingParent = Track(new GameObject("Buildings", typeof(RectTransform)));

        SetPrivateField(panel, "cityName", nameObj.GetComponent<TMP_Text>());
        SetPrivateField(panel, "cityRecruitablePopulation", popObj.GetComponent<TMP_Text>());
        SetPrivateField(panel, "buildingIconParent", buildingParent.transform);
        SetPrivateField(panel, "graphicsParent", graphicsParent);

        panel.ShowCityPanel(false);
        Assert.IsFalse(recQueueObj.activeSelf);

        panel.ShowCityPanel(true);
        Assert.IsTrue(recQueueObj.activeSelf);

        panel.RefreshPanelData(city);

        Assert.AreEqual(1, availableContent.transform.childCount);
        Assert.AreEqual(1, currentContent.transform.childCount);

        ActiveRecruitmentQueueItem activeItem = currentContent.transform.GetChild(0).GetComponent<ActiveRecruitmentQueueItem>();
        Assert.IsNotNull(activeItem);
        activeItem.OnPointerClick(null);
        Assert.AreEqual(0, city.RecruitmentQueue.Count);
        Assert.AreEqual(0, currentContent.transform.childCount);
    }

    [Test]
    public void CampaignMapManager_DeploySplitAndMergeArmies_TransfersUnitsCorrectly()
    {
        MapFactionBase fBase = Track(ScriptableObject.CreateInstance<MapFactionBase>());
        SetPrivateField(fBase, "factionTag", "BRE");
        MapFaction playerFaction = new MapFaction(fBase);

        GameObject regionObj = Track(new GameObject("Region_VAL"));
        regionObj.AddComponent<SpriteRenderer>();
        Region region = regionObj.AddComponent<Region>();
        SetPrivateField(region, "regionCode", "VAL");
        SetPrivateField(region, "regionName", "Valken");
        region.InitializeRegion();

        GameObject mgrObj = Track(new GameObject("CampaignMapManager"));
        CampaignMapManager mgr = mgrObj.AddComponent<CampaignMapManager>();
        CampaignMapManager.i = mgr;
        SetPrivateField(mgr, "playerFaction", playerFaction);
        typeof(CampaignMapManager).GetProperty("fieldArmies", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(mgr, new List<FieldArmy>());

        GameObject prefabObj = Track(new GameObject("ArmyPrefab"));
        FieldArmy armyPrefab = prefabObj.AddComponent<FieldArmy>();
        SetPrivateField(mgr, "fieldArmyPrefab", armyPrefab);

        GameObject cityObj = Track(new GameObject("ValkenCity"));
        MapCity city = cityObj.AddComponent<MapCity>();
        city.cityName = "Valken";
        typeof(MapCity).GetProperty("owner", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(city, playerFaction);
        typeof(MapCity).GetProperty("HomeRegion", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(city, region);

        UnitBase unitBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        SetPrivateField(unitBase, "unitName", "Spearmen");
        CampaignUnit u1 = new CampaignUnit(new UnitArmor(0, 0, 0), unitBase);
        CampaignUnit u2 = new CampaignUnit(new UnitArmor(0, 0, 0), unitBase);
        city.AddToGarrison(u1);
        city.AddToGarrison(u2);

        Assert.IsTrue(mgr.DeploySingleUnitFromGarrison(city, u1, new Vector2(3f, 4f)));
        Assert.AreEqual(1, city.GarrisonUnitCount);
        Assert.AreEqual(1, mgr.fieldArmies.Count);
        FieldArmy army1 = mgr.fieldArmies[0];
        Assert.AreEqual(1, army1.units.Count);
        Assert.AreEqual(3f, army1.transform.position.x, 0.01f);

        Assert.IsTrue(mgr.DeploySingleUnitFromGarrison(city, u2, new Vector2(5f, 6f)));
        Assert.AreEqual(0, city.GarrisonUnitCount);
        Assert.AreEqual(2, mgr.fieldArmies.Count);
        FieldArmy army2 = mgr.fieldArmies[1];

        Assert.IsTrue(mgr.MergeArmies(army2, army1));
        Assert.AreEqual(2, army1.units.Count);
        Assert.AreEqual(1, mgr.fieldArmies.Count);

        Assert.IsTrue(mgr.SplitSingleUnitFromArmy(army1, u2, new Vector2(8f, 9f)));
        Assert.AreEqual(1, army1.units.Count);
        Assert.AreEqual(2, mgr.fieldArmies.Count);
    }

    [Test]
    public void BlankCombatSceneScale_AlazacSiege_GeneratesWallsBuildingsMainRoadsAndSideRoads()
    {
        Random.InitState(2026);
        GameObject cityObj = new GameObject("Alazac");
        MapCity alazac = cityObj.AddComponent<MapCity>();
        alazac.cityName = "Alazac";
        SetPrivateField(alazac, "developmentLevel", 3);

        int[,] sample = new int[32, 32];
        for (int x = 0; x < 32; x++)
            for (int y = 0; y < 32; y++)
                sample[x, y] = 1;
        sample[14, 16] = 3;

        BattleMapSeedData seed = new BattleMapSeedData(sample, null, alazac, isSiegeBattle: true);
        Object.DestroyImmediate(cityObj);

        GameObject genObj = Track(new GameObject("BlankSceneGenerator"));
        ProceduralCityGenerator generator = genObj.AddComponent<ProceduralCityGenerator>();
        generator.mapWidth = 128;
        generator.mapLength = 128;
        generator.terrainPpu = 1;
        generator.roadChunk = Track(ScriptableObject.CreateInstance<StructureData>());
        generator.sideRoadChunk = Track(ScriptableObject.CreateInstance<StructureData>());
        generator.wallChunk = Track(ScriptableObject.CreateInstance<StructureData>());
        generator.gatehouseChunk = Track(ScriptableObject.CreateInstance<StructureData>());
        generator.placementAttemptsPerBuilding = 0; // verify fallback
        generator.totalBuildingsToSpawn = 0;        // verify fallback

        generator.GenerateCity(seed);

        Assert.AreEqual(56, generator.ActiveCityBounds.width);
        Assert.GreaterOrEqual(generator.PlacedBuildings.Count, 5);

        int walls = 0, roads = 0, sideRoads = 0;
        var grid = generator.CityGrid;
        for (int x = 0; x < 128; x++)
        {
            for (int y = 0; y < 128; y++)
            {
                if (grid[x, y] == ProceduralCityGenerator.CellType.Wall) walls++;
                else if (grid[x, y] == ProceduralCityGenerator.CellType.Road || grid[x, y] == ProceduralCityGenerator.CellType.Plaza) roads++;
                else if (grid[x, y] == ProceduralCityGenerator.CellType.SideRoad) sideRoads++;
            }
        }

        Assert.Greater(walls, 0);
        Assert.Greater(roads, 0);
        Assert.Greater(sideRoads, 0);
    }
}
