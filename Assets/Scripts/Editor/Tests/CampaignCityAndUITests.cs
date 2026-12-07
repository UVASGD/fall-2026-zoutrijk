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

    private Region CreateRegion(string code)
    {
        GameObject regionObj = Track(new GameObject($"Region_{code}"));
        regionObj.AddComponent<SpriteRenderer>();
        Region region = regionObj.AddComponent<Region>();
        SetPrivateField(region, "regionCode", code);
        region.InitializeRegion();
        return region;
    }

    [Test]
    public void RegionOwnershipTransfer_UpdatesRuntimeFactionsAndSurvivesCampaignRestore()
    {
        MapFactionBase sourceBase = Track(ScriptableObject.CreateInstance<MapFactionBase>());
        SetPrivateField(sourceBase, "factionTag", "SRC");
        List<string> sourceStartingRegions = new List<string> { "CAP" };
        SetPrivateField(sourceBase, "startingRegions", sourceStartingRegions);

        MapFactionBase playerBase = Track(ScriptableObject.CreateInstance<MapFactionBase>());
        SetPrivateField(playerBase, "factionTag", "PLY");
        List<string> playerStartingRegions = new List<string> { "HOME" };
        SetPrivateField(playerBase, "startingRegions", playerStartingRegions);
        Material mapMaterial = Track(new Material(Shader.Find("Sprites/Default")));
        SetPrivateField(sourceBase, "mapMaterial", mapMaterial);
        SetPrivateField(playerBase, "mapMaterial", mapMaterial);

        MapFaction sourceFaction = new MapFaction(sourceBase);
        MapFaction playerFaction = new MapFaction(playerBase);
        Region capturedRegion = CreateRegion("CAP");
        Region homeRegion = CreateRegion("HOME");
        sourceFaction.OccupyRegion(capturedRegion);
        playerFaction.OccupyRegion(homeRegion);
        playerFaction.OccupyRegion(capturedRegion);

        Assert.AreSame(playerFaction, capturedRegion.owner);
        CollectionAssert.DoesNotContain(sourceFaction.ownedRegions, capturedRegion);
        CollectionAssert.Contains(playerFaction.ownedRegions, capturedRegion);
        CollectionAssert.AreEqual(new[] { "CAP" }, sourceBase.StartingRegions);
        CollectionAssert.AreEqual(new[] { "HOME" }, playerBase.StartingRegions);

        GameObject managerObj = Track(new GameObject("OwnershipPersistenceManager"));
        CampaignMapManager manager = managerObj.AddComponent<CampaignMapManager>();
        SetPrivateField(manager, "playerFaction", playerFaction);
        SetPrivateField(manager, "factions", new List<MapFaction> { sourceFaction, playerFaction });
        SetPrivateField(manager, "regions", new List<Region> { capturedRegion, homeRegion });
        SetPrivateField(manager, "mapRegions", new Dictionary<string, Region>
        {
            { capturedRegion.RegionCode, capturedRegion },
            { homeRegion.RegionCode, homeRegion }
        });
        SetPrivateField(manager, "factionDictionary", new Dictionary<string, MapFaction>
        {
            { sourceBase.FactionTag, sourceFaction },
            { playerBase.FactionTag, playerFaction }
        });
        SetPrivateField(manager, "cities", new List<MapCity>());
        SetPrivateField(manager, "fieldArmies", new List<FieldArmy>());
        CampaignStateCapture snapshot = manager.CaptureCampaignState();
        BattleMapMessenger messenger = Track(new GameObject("BattleMessenger")).AddComponent<BattleMapMessenger>();
        messenger.campaignSnapshot = snapshot;

        MapFaction restoredSourceFaction = new MapFaction(sourceBase);
        MapFaction restoredPlayerFaction = new MapFaction(playerBase);
        Region restoredCapturedRegion = CreateRegion("CAP");
        Region restoredHomeRegion = CreateRegion("HOME");
        restoredSourceFaction.OccupyRegion(restoredCapturedRegion);
        restoredPlayerFaction.OccupyRegion(restoredHomeRegion);
        SetPrivateField(manager, "playerFaction", restoredPlayerFaction);
        SetPrivateField(manager, "factions", new List<MapFaction> { restoredSourceFaction, restoredPlayerFaction });
        SetPrivateField(manager, "regions", new List<Region> { restoredCapturedRegion, restoredHomeRegion });
        SetPrivateField(manager, "mapRegions", new Dictionary<string, Region>
        {
            { restoredCapturedRegion.RegionCode, restoredCapturedRegion },
            { restoredHomeRegion.RegionCode, restoredHomeRegion }
        });
        SetPrivateField(manager, "factionDictionary", new Dictionary<string, MapFaction>
        {
            { sourceBase.FactionTag, restoredSourceFaction },
            { playerBase.FactionTag, restoredPlayerFaction }
        });
        manager.RestoreCampaignState(messenger.campaignSnapshot);

        Assert.AreSame(restoredPlayerFaction, restoredCapturedRegion.owner);
        CollectionAssert.Contains(restoredPlayerFaction.ownedRegions, restoredCapturedRegion);
        CollectionAssert.DoesNotContain(restoredSourceFaction.ownedRegions, restoredCapturedRegion);
        CollectionAssert.AreEqual(new[] { "CAP" }, sourceBase.StartingRegions);
        CollectionAssert.AreEqual(new[] { "HOME" }, playerBase.StartingRegions);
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

    [Test]
    public void VitalInfrastructureBuildings_DoNotSpawnAsStructures_AndConfigureWallsAndRoads()
    {
        GameObject cityObj = new GameObject("InfraTestCity");
        MapCity city = cityObj.AddComponent<MapCity>();
        city.cityName = "InfraTown";
        SetPrivateField(city, "developmentLevel", 1); // normally un-walled unless vital infrastructure adds walls

        StructureData dummyBuildingData = Track(ScriptableObject.CreateInstance<StructureData>());
        dummyBuildingData.footprint = new Vector2(4, 4);
        dummyBuildingData.tilePalette = new List<Sprite>();
        dummyBuildingData.layers = new List<LayerData>();

        CityBuilding woodenWall = Track(ScriptableObject.CreateInstance<CityBuilding>());
        SetPrivateField(woodenWall, "buildingData", dummyBuildingData);
        SetPrivateField(woodenWall, "isVitalInfrastructure", true);
        SetPrivateField(woodenWall, "vitalInfrastructureCategory", VitalInfrastructureCategory.Wall);
        SetPrivateField(woodenWall, "wallInfrastructureType", WallInfrastructureType.Wooden);

        CityBuilding basicRoad = Track(ScriptableObject.CreateInstance<CityBuilding>());
        SetPrivateField(basicRoad, "buildingData", dummyBuildingData);
        SetPrivateField(basicRoad, "isVitalInfrastructure", true);
        SetPrivateField(basicRoad, "vitalInfrastructureCategory", VitalInfrastructureCategory.Road);
        SetPrivateField(basicRoad, "roadInfrastructureType", RoadInfrastructureType.Basic);

        city.buildings = new List<CityBuilding> { woodenWall, basicRoad };

        int[,] uniformLandSample = new int[16, 16];
        for (int x = 0; x < 16; x++)
            for (int y = 0; y < 16; y++)
                uniformLandSample[x, y] = 1;

        BattleMapSeedData seed = new BattleMapSeedData(uniformLandSample, null, city, isSiegeBattle: true);

        // Vital infrastructure must not spawn automatically as regular city buildings
        Assert.AreEqual(0, seed.GetCityBuildingStructures().Count);
        Assert.IsTrue(seed.HasWallInfrastructure);
        Assert.IsTrue(seed.UsesWoodenWalls);
        Assert.IsTrue(seed.UsesBasicRoads);

        Object.DestroyImmediate(cityObj);

        // Snapshot should preserve flags after MapCity destruction
        Assert.AreEqual(0, seed.GetCityBuildingStructures().Count);
        Assert.IsTrue(seed.HasWallInfrastructure);
        Assert.IsTrue(seed.UsesWoodenWalls);
        Assert.IsTrue(seed.UsesBasicRoads);

        GameObject genObj = Track(new GameObject("InfraGenerator"));
        ProceduralCityGenerator generator = genObj.AddComponent<ProceduralCityGenerator>();
        generator.roadChunk = Track(ScriptableObject.CreateInstance<StructureData>());
        generator.wallChunk = Track(ScriptableObject.CreateInstance<StructureData>());
        generator.gatehouseChunk = Track(ScriptableObject.CreateInstance<StructureData>());
        generator.GenerateCity(seed);

        Assert.IsTrue(generator.woodenWalls);
        Assert.IsNotNull(Resources.Load<StructureData>("StructureData/Infrastructure/DirtRoad_Data"));
        Assert.IsNotNull(Resources.Load<StructureData>("StructureData/Infrastructure/DirtSideRoad_Data"));

        int wallCells = 0;
        var grid = generator.CityGrid;
        for (int x = 0; x < generator.mapWidth; x++)
        {
            for (int y = 0; y < generator.mapLength; y++)
            {
                if (grid[x, y] == ProceduralCityGenerator.CellType.Wall) wallCells++;
            }
        }
        Assert.Greater(wallCells, 0);
    }

    [Test]
    public void VitalInfrastructure_StoneWallsAndPavedRoads_TakePrecedenceOverWoodenAndBasic()
    {
        GameObject cityObj = new GameObject("UpgradeInfraCity");
        MapCity city = cityObj.AddComponent<MapCity>();

        CityBuilding woodenWall = Track(ScriptableObject.CreateInstance<CityBuilding>());
        SetPrivateField(woodenWall, "isVitalInfrastructure", true);
        SetPrivateField(woodenWall, "vitalInfrastructureCategory", VitalInfrastructureCategory.Wall);
        SetPrivateField(woodenWall, "wallInfrastructureType", WallInfrastructureType.Wooden);

        CityBuilding stoneWall = Track(ScriptableObject.CreateInstance<CityBuilding>());
        SetPrivateField(stoneWall, "isVitalInfrastructure", true);
        SetPrivateField(stoneWall, "vitalInfrastructureCategory", VitalInfrastructureCategory.Wall);
        SetPrivateField(stoneWall, "wallInfrastructureType", WallInfrastructureType.Stone);

        CityBuilding basicRoad = Track(ScriptableObject.CreateInstance<CityBuilding>());
        SetPrivateField(basicRoad, "isVitalInfrastructure", true);
        SetPrivateField(basicRoad, "vitalInfrastructureCategory", VitalInfrastructureCategory.Road);
        SetPrivateField(basicRoad, "roadInfrastructureType", RoadInfrastructureType.Basic);

        CityBuilding pavedRoad = Track(ScriptableObject.CreateInstance<CityBuilding>());
        SetPrivateField(pavedRoad, "isVitalInfrastructure", true);
        SetPrivateField(pavedRoad, "vitalInfrastructureCategory", VitalInfrastructureCategory.Road);
        SetPrivateField(pavedRoad, "roadInfrastructureType", RoadInfrastructureType.Paved);

        city.buildings = new List<CityBuilding> { woodenWall, stoneWall, basicRoad, pavedRoad };

        BattleMapSeedData seed = new BattleMapSeedData(new int[16, 16], null, city, isSiegeBattle: true);
        Assert.IsTrue(seed.HasWallInfrastructure);
        Assert.IsFalse(seed.UsesWoodenWalls);
        Assert.IsFalse(seed.UsesBasicRoads);

        Object.DestroyImmediate(cityObj);
    }

    [Test]
    public void VitalInfrastructureUpgrades_ReplacePriorVersionsInCity_AndPreventDowngradeQueueing()
    {
        GameObject cityObj = new GameObject("UpgradeReplacementCity");
        MapCity city = cityObj.AddComponent<MapCity>();

        CityBuilding woodenWall = Track(ScriptableObject.CreateInstance<CityBuilding>());
        SetPrivateField(woodenWall, "isVitalInfrastructure", true);
        SetPrivateField(woodenWall, "vitalInfrastructureCategory", VitalInfrastructureCategory.Wall);
        SetPrivateField(woodenWall, "wallInfrastructureType", WallInfrastructureType.Wooden);

        CityBuilding stoneWall = Track(ScriptableObject.CreateInstance<CityBuilding>());
        SetPrivateField(stoneWall, "isVitalInfrastructure", true);
        SetPrivateField(stoneWall, "vitalInfrastructureCategory", VitalInfrastructureCategory.Wall);
        SetPrivateField(stoneWall, "wallInfrastructureType", WallInfrastructureType.Stone);
        SetPrivateField(stoneWall, "constructionTime", 1);

        CityBuilding basicRoad = Track(ScriptableObject.CreateInstance<CityBuilding>());
        SetPrivateField(basicRoad, "isVitalInfrastructure", true);
        SetPrivateField(basicRoad, "vitalInfrastructureCategory", VitalInfrastructureCategory.Road);
        SetPrivateField(basicRoad, "roadInfrastructureType", RoadInfrastructureType.Basic);

        CityBuilding pavedRoad = Track(ScriptableObject.CreateInstance<CityBuilding>());
        SetPrivateField(pavedRoad, "isVitalInfrastructure", true);
        SetPrivateField(pavedRoad, "vitalInfrastructureCategory", VitalInfrastructureCategory.Road);
        SetPrivateField(pavedRoad, "roadInfrastructureType", RoadInfrastructureType.Paved);
        SetPrivateField(pavedRoad, "constructionTime", 1);

        city.buildings = new List<CityBuilding> { woodenWall, basicRoad };
        city.availableToBuildBuildings = new List<CityBuilding> { woodenWall, stoneWall, basicRoad, pavedRoad };

        Assert.IsTrue(city.RequestAdditionToBuildingQueue(stoneWall));
        city.OnEndTurn(); // finishes stoneWall

        Assert.IsFalse(city.buildings.Contains(woodenWall), "Wooden walls should be replaced when stone walls complete.");
        Assert.IsTrue(city.buildings.Contains(stoneWall));
        Assert.IsFalse(city.availableToBuildBuildings.Contains(woodenWall));
        Assert.IsFalse(city.RequestAdditionToBuildingQueue(woodenWall), "Cannot queue wooden walls after stone walls are built.");

        Assert.IsTrue(city.RequestAdditionToBuildingQueue(pavedRoad));
        city.OnEndTurn(); // finishes pavedRoad

        Assert.IsFalse(city.buildings.Contains(basicRoad), "Basic roads should be replaced when paved roads complete.");
        Assert.IsTrue(city.buildings.Contains(pavedRoad));
        Assert.IsFalse(city.availableToBuildBuildings.Contains(basicRoad));
        Assert.IsFalse(city.RequestAdditionToBuildingQueue(basicRoad), "Cannot queue basic roads after paved roads are built.");

        Object.DestroyImmediate(cityObj);
    }

    [Test]
    public void MapCity_OnEndTurn_IgnoresNullBuildingAndNullEffectEntries()
    {
        GameObject cityObj = new GameObject("CityNullBuilding");
        MapCity city = cityObj.AddComponent<MapCity>();

        CityBuilding buildingWithNullEffect = Track(ScriptableObject.CreateInstance<CityBuilding>());
        buildingWithNullEffect.AddOnTurnEndCause(null);

        city.buildings = new List<CityBuilding> { null, buildingWithNullEffect };

        Assert.DoesNotThrow(() => city.OnEndTurn());

        Object.DestroyImmediate(cityObj);
    }

    [Test]
    public void FieldArmy_InitializeSpawnedArmy_AppliesOwnerFactionBanner()
    {
        Texture2D tex = Track(new Texture2D(4, 4));
        Sprite defaultBanner = Track(Sprite.Create(tex, new Rect(0, 0, 4, 4), Vector2.zero));
        Sprite omnianBanner = Track(Sprite.Create(tex, new Rect(0, 0, 4, 4), Vector2.zero));

        MapFactionBase omnianBase = Track(ScriptableObject.CreateInstance<MapFactionBase>());
        SetPrivateField(omnianBase, "factionTag", "OMN");
        SetPrivateField(omnianBase, "factionName", "House Omnia");
        SetPrivateField(omnianBase, "factionBanner", omnianBanner);

        MapFaction omnianFaction = new MapFaction(omnianBase);

        GameObject armyObj = Track(new GameObject("SpawnedOmnianArmy"));
        SpriteRenderer sr = armyObj.AddComponent<SpriteRenderer>();
        sr.sprite = defaultBanner;
        FieldArmy army = armyObj.AddComponent<FieldArmy>();

        army.InitializeSpawnedArmy(omnianFaction, null, "omnian_test_army");

        Assert.AreSame(omnianBanner, sr.sprite, "Spawned army should use its owning faction's banner sprite instead of the prefab default.");
    }

    [Test]
    public void MapCity_BuildingQueue_PreventsDuplicatesAndRefundsOnCancel()
    {
        MapFactionBase factionBase = Track(ScriptableObject.CreateInstance<MapFactionBase>());
        MapFaction faction = new MapFaction(factionBase);
        faction.IncrementMoney(500);

        GameObject cityObj = Track(new GameObject("CityBuildingQueueTest"));
        MapCity city = cityObj.AddComponent<MapCity>();
        city.setOwner(faction);

        CityBuilding market = Track(ScriptableObject.CreateInstance<CityBuilding>());
        SetPrivateField(market, "constructionCost", 150);
        SetPrivateField(market, "constructionTime", 2);

        Assert.IsTrue(city.RequestAdditionToBuildingQueue(market));
        Assert.AreEqual(350, faction.CurrentCurrency);
        Assert.AreEqual(1, city.ConstructionQueue.Count);

        Assert.IsFalse(city.RequestAdditionToBuildingQueue(market), "Should not allow queueing the same building twice.");
        Assert.AreEqual(350, faction.CurrentCurrency);

        Assert.IsTrue(city.CancelBuildingConstructionAt(0));
        Assert.AreEqual(0, city.ConstructionQueue.Count);
        Assert.AreEqual(500, faction.CurrentCurrency, "Cancelling queued construction should refund its cost.");
    }

    [Test]
    public void MapCity_GarrisonArmy_WithGeneral_AssignsGovernorWhenVacant()
    {
        MapFactionBase factionBase = Track(ScriptableObject.CreateInstance<MapFactionBase>());
        MapFaction faction = new MapFaction(factionBase);

        GameObject cityObj = Track(new GameObject("CityGovernorAssign"));
        MapCity city = cityObj.AddComponent<MapCity>();
        city.setOwner(faction);

        UnitBase unitBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        General general = Track(ScriptableObject.CreateInstance<General>());
        SetPrivateField(general, "givenName", "Hendrik");

        GameObject armyObj = Track(new GameObject("ArmyWithGeneral"));
        FieldArmy army = armyObj.AddComponent<FieldArmy>();
        army.units = new List<CampaignUnit> { new CampaignUnit(new UnitArmor(0, 0, 0), unitBase) };
        army.InitializeSpawnedArmy(faction, null, "army_gov_test", general);

        Assert.IsNull(city.Governor);
        Assert.IsTrue(city.GarrisonArmy(army));
        Assert.IsNotNull(city.Governor, "Garrisoning an army with a general into an ungoverned city should assign the general as governor.");
        Assert.AreEqual("Hendrik", city.Governor.AssociatedGeneral.GivenName);

        General deployedGeneral = city.TakeGeneralForDeployment();
        Assert.AreSame(general, deployedGeneral);
        Assert.IsNull(city.Governor, "Deploying the general out of the city should remove them as governor.");
    }

    [Test]
    public void DeploySingleUnitFromGarrison_MovingGeneralUnitOut_WithdrawsThatCitysGovernorEvenWithRemainingGarrison()
    {
        MapFactionBase factionBase = Track(ScriptableObject.CreateInstance<MapFactionBase>());
        MapFaction faction = new MapFaction(factionBase);

        GameObject mgrObj = Track(new GameObject("CampaignManagerSplitGovTest"));
        CampaignMapManager mgr = mgrObj.AddComponent<CampaignMapManager>();
        CampaignMapManager.i = mgr;
        SetPrivateField(mgr, "playerFaction", faction);

        GameObject armyPrefabObj = Track(new GameObject("TestArmyPrefab"));
        FieldArmy armyPrefab = armyPrefabObj.AddComponent<FieldArmy>();
        SetPrivateField(mgr, "fieldArmyPrefab", armyPrefab);

        GameObject cityObj = Track(new GameObject("CityWithGovernorAndGarrison"));
        MapCity city = cityObj.AddComponent<MapCity>();
        city.setOwner(faction);

        UnitBase generalUnitBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        generalUnitBase.name = "General Bodyguard";
        UnitBase infantryBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        infantryBase.name = "Levy Infantry";

        CampaignUnit generalUnit = new CampaignUnit(new UnitArmor(0, 0, 0), generalUnitBase);
        CampaignUnit infantryUnit = new CampaignUnit(new UnitArmor(0, 0, 0), infantryBase);
        city.AddToGarrison(generalUnit);
        city.AddToGarrison(infantryUnit);

        General govGeneral = Track(ScriptableObject.CreateInstance<General>());
        SetPrivateField(govGeneral, "givenName", "Willem");
        SetPrivateField(govGeneral, "associatedNoble", Track(ScriptableObject.CreateInstance<Noble>()));
        city.SetGovernor(Noble.CreateRuntimeGovernor(govGeneral));

        Assert.IsTrue(mgr.DeploySingleUnitFromGarrison(city, generalUnit, new Vector2(5f, 5f)));
        Assert.IsNull(city.Governor, "Moving the general unit out of the city must remove them as governor of that city.");
        Assert.AreEqual(1, city.GarrisonUnitCount, "Other garrison units should remain in the city.");
        Assert.AreEqual(1, mgr.fieldArmies.Count);
        Assert.IsNotNull(mgr.fieldArmies[0].General);
        Assert.IsFalse(mgr.fieldArmies[0].General.IsDummyGeneral);
        Assert.AreEqual("Willem", mgr.fieldArmies[0].General.GivenName);
    }

    [Test]
    public void BattleSurrender_PaysRansomAndRetreatsPlayerArmyOnCampaignMap()
    {
        MapFactionBase playerBase = Track(ScriptableObject.CreateInstance<MapFactionBase>());
        MapFaction playerFaction = new MapFaction(playerBase);
        playerFaction.SetCurrency(500);

        MapFactionBase enemyBase = Track(ScriptableObject.CreateInstance<MapFactionBase>());
        MapFaction enemyFaction = new MapFaction(enemyBase);
        enemyFaction.SetCurrency(100);

        GameObject mgrObj = Track(new GameObject("CampaignManagerSurrenderTest"));
        CampaignMapManager mgr = mgrObj.AddComponent<CampaignMapManager>();
        CampaignMapManager.i = mgr;
        SetPrivateField(mgr, "playerFaction", playerFaction);
        SetPrivateField(mgr, "factions", new List<MapFaction> { playerFaction, enemyFaction });

        UnitBase unitBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        GameObject pArmyObj = Track(new GameObject("PlayerArmy"));
        pArmyObj.transform.position = Vector3.zero;
        FieldArmy pArmy = pArmyObj.AddComponent<FieldArmy>();
        pArmy.units = new List<CampaignUnit>
        {
            new CampaignUnit(new UnitArmor(0, 0, 0), unitBase),
            new CampaignUnit(new UnitArmor(0, 0, 0), unitBase)
        };
        pArmy.InitializeSpawnedArmy(playerFaction, null, "player_surrender_army");

        GameObject eArmyObj = Track(new GameObject("EnemyArmy"));
        eArmyObj.transform.position = new Vector3(1f, 0f, 0f);
        FieldArmy eArmy = eArmyObj.AddComponent<FieldArmy>();
        eArmy.units = new List<CampaignUnit> { new CampaignUnit(new UnitArmor(0, 0, 0), unitBase) };
        eArmy.InitializeSpawnedArmy(enemyFaction, null, "enemy_surrender_army");

        SetPrivateField(mgr, "fieldArmies", new List<FieldArmy> { pArmy, eArmy });

        GameObject messengerObj = Track(new GameObject("Messenger"));
        BattleMapMessenger messenger = messengerObj.AddComponent<BattleMapMessenger>();
        messenger.playerArmyId = pArmy.ArmyId;
        messenger.enemyArmyId = eArmy.ArmyId;
        messenger.battleWorldPosition = new Vector2(1f, 0f);
        messenger.battleOutcome = new BattleOutcomeData
        {
            hasOutcome = true,
            playerVictory = false,
            playerSurrendered = true,
            surrenderRansomCost = 125,
            survivingPlayerUnits = new List<UnitSurvivalData>
            {
                new UnitSurvivalData { unitBaseAssetName = unitBase.name, survivingCount = 2 }
            },
            survivingEnemyUnits = new List<UnitSurvivalData>
            {
                new UnitSurvivalData { unitBaseAssetName = unitBase.name, survivingCount = 1 }
            }
        };

        MethodInfo applyOutcomeMethod = typeof(CampaignMapManager).GetMethod("ApplyBattleOutcome", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(applyOutcomeMethod);
        applyOutcomeMethod.Invoke(mgr, new object[] { messenger });

        Assert.AreEqual(375, playerFaction.CurrentCurrency, "Surrender should deduct the ransom from the player's treasury.");
        Assert.AreEqual(225, enemyFaction.CurrentCurrency, "Surrender ransom should be paid to the enemy faction.");
        Assert.AreEqual(2, pArmy.units.Count, "Player army should survive and retreat after paying the surrender ransom.");
    }

    [Test]
    public void CampaignMapManager_MergeArmies_WithTwoGenerals_HandlesUngovernedAndFullProvinces()
    {
        MapFactionBase factionBase = Track(ScriptableObject.CreateInstance<MapFactionBase>());
        MapFaction faction = new MapFaction(factionBase);

        GameObject mgrObj = Track(new GameObject("CampaignManagerMergeTest"));
        CampaignMapManager mgr = mgrObj.AddComponent<CampaignMapManager>();
        CampaignMapManager.i = mgr;

        GameObject cityNearObj = Track(new GameObject("NearUngovernedCity"));
        cityNearObj.transform.position = new Vector3(2f, 0f, 0f);
        MapCity nearCity = cityNearObj.AddComponent<MapCity>();
        nearCity.setOwner(faction);

        GameObject cityFarObj = Track(new GameObject("FarUngovernedCity"));
        cityFarObj.transform.position = new Vector3(10f, 0f, 0f);
        MapCity farCity = cityFarObj.AddComponent<MapCity>();
        farCity.setOwner(faction);

        SetPrivateField(mgr, "cities", new List<MapCity> { nearCity, farCity });

        UnitBase unitBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        UnitBase generalUnitBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        generalUnitBase.name = "General Bodyguard";

        General targetGen = Track(ScriptableObject.CreateInstance<General>());
        SetPrivateField(targetGen, "givenName", "TargetGen");
        GameObject targetArmyObj = Track(new GameObject("TargetArmy"));
        FieldArmy targetArmy = targetArmyObj.AddComponent<FieldArmy>();
        targetArmy.units = new List<CampaignUnit> { new CampaignUnit(new UnitArmor(0, 0, 0), unitBase) };
        targetArmy.InitializeSpawnedArmy(faction, null, "target_army", targetGen);

        General sourceGen1 = Track(ScriptableObject.CreateInstance<General>());
        SetPrivateField(sourceGen1, "givenName", "SourceGen1");
        GameObject sourceArmy1Obj = Track(new GameObject("SourceArmy1"));
        FieldArmy sourceArmy1 = sourceArmy1Obj.AddComponent<FieldArmy>();
        CampaignUnit sourceGeneralUnit = new CampaignUnit(new UnitArmor(0, 0, 0), generalUnitBase);
        CampaignUnit sourceInfantryUnit = new CampaignUnit(new UnitArmor(0, 0, 0), unitBase);
        sourceArmy1.units = new List<CampaignUnit> { sourceGeneralUnit, sourceInfantryUnit };
        sourceArmy1.InitializeSpawnedArmy(faction, null, "source_army_1", sourceGen1);

        SetPrivateField(mgr, "fieldArmies", new List<FieldArmy> { targetArmy, sourceArmy1 });

        Assert.IsTrue(mgr.MergeArmies(sourceArmy1, targetArmy), "Should merge when an ungoverned friendly city is available.");
        Assert.AreEqual(2, targetArmy.units.Count, "Only non-general units should merge into the target army.");
        Assert.IsNotNull(nearCity.Governor, "Nearest ungoverned city should receive the extra general as governor.");
        Assert.AreEqual("SourceGen1", nearCity.Governor.AssociatedGeneral.GivenName);
        Assert.AreEqual(1, nearCity.GarrisonUnitCount, "The general's unit itself should move to the governed city's garrison.");
        Assert.AreSame(sourceGeneralUnit, nearCity.Garrison[0]);

        // Fill the remaining city's governor slot so all provinces are filled
        farCity.SetGovernor(Noble.CreateRuntimeGovernor(Track(ScriptableObject.CreateInstance<General>())));

        General sourceGen2 = Track(ScriptableObject.CreateInstance<General>());
        SetPrivateField(sourceGen2, "givenName", "SourceGen2");
        GameObject sourceArmy2Obj = Track(new GameObject("SourceArmy2"));
        FieldArmy sourceArmy2 = sourceArmy2Obj.AddComponent<FieldArmy>();
        sourceArmy2.units = new List<CampaignUnit> { new CampaignUnit(new UnitArmor(0, 0, 0), unitBase) };
        sourceArmy2.InitializeSpawnedArmy(faction, null, "source_army_2", sourceGen2);
        mgr.fieldArmies.Add(sourceArmy2);

        Assert.IsFalse(mgr.MergeArmies(sourceArmy2, targetArmy), "Single-unit army with a general should refuse to merge when all provinces already have governors.");
        Assert.AreEqual(1, sourceArmy2.units.Count);
        Assert.IsNotNull(sourceArmy2.General);
        Assert.AreEqual(2, targetArmy.units.Count);
    }

    [Test]
    public void CreateDummyGeneral_CreatesTrueDummyCaptainWithNoTraits()
    {
        General dummy = Track(General.CreateDummyGeneral("Zoutrijk"));
        Assert.IsTrue(dummy.IsDummyGeneral, "Dummy general must be marked as IsDummyGeneral = true.");
        Assert.AreEqual("Captain of Zoutrijk", dummy.FullName);
        Assert.AreEqual(0, dummy.GetAllTraits().Count, "Dummy captain must have no traits.");

        dummy.InitializeInnateTraits(forceRoll: true);
        Assert.AreEqual(0, dummy.GetAllTraits().Count, "Dummy captain must not gain innate traits.");
    }

    [Test]
    public void StartingGeneral_EnteringCityAndDeployingUnits_PreservesStartingGeneral_AndAssignsCaptainDummyToGenerallessArmy()
    {
        MapFactionBase factionBase = Track(ScriptableObject.CreateInstance<MapFactionBase>());
        MapFaction faction = new MapFaction(factionBase);

        GameObject mgrObj = Track(new GameObject("CampaignManagerDummyTest"));
        CampaignMapManager mgr = mgrObj.AddComponent<CampaignMapManager>();
        CampaignMapManager.i = mgr;
        SetPrivateField(mgr, "playerFaction", faction);

        GameObject armyPrefabObj = Track(new GameObject("TestArmyPrefab"));
        FieldArmy armyPrefab = armyPrefabObj.AddComponent<FieldArmy>();
        SetPrivateField(mgr, "fieldArmyPrefab", armyPrefab);

        GameObject regionObj = Track(new GameObject("RegionZoutrijk"));
        Region region = regionObj.AddComponent<Region>();
        SetPrivateField(region, "regionName", "Zoutrijk");

        GameObject cityObj = Track(new GameObject("CityZoutrijk"));
        MapCity city = cityObj.AddComponent<MapCity>();
        city.cityName = "Zoutrijk";
        city.setOwner(faction);
        typeof(MapCity).GetProperty("HomeRegion", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SetValue(city, region);

        UnitBase generalUnitBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        generalUnitBase.name = "General Bodyguard";
        UnitBase infantryBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        infantryBase.name = "Levy Infantry";

        General startingGen = Track(ScriptableObject.CreateInstance<General>());
        SetPrivateField(startingGen, "givenName", "Willem");
        SetPrivateField(startingGen, "associatedNoble", Track(ScriptableObject.CreateInstance<Noble>()));

        GameObject startingArmyObj = Track(new GameObject("StartingArmy"));
        FieldArmy startingArmy = startingArmyObj.AddComponent<FieldArmy>();
        startingArmy.units = new List<CampaignUnit>
        {
            new CampaignUnit(new UnitArmor(0, 0, 0), generalUnitBase),
            new CampaignUnit(new UnitArmor(0, 0, 0), infantryBase)
        };
        startingArmy.InitializeSpawnedArmy(faction, region, "starting_army", startingGen);

        Assert.IsTrue(city.GarrisonArmy(startingArmy));
        Assert.IsNotNull(city.Governor);
        Assert.AreEqual("Willem", city.Governor.AssociatedGeneral.GivenName);
        Assert.AreEqual(2, city.GarrisonUnitCount);

        CampaignUnit garrisonInfantry = city.Garrison[1];
        Assert.IsTrue(mgr.DeploySingleUnitFromGarrison(city, garrisonInfantry, new Vector2(8f, 8f)));

        FieldArmy detachedArmy = mgr.fieldArmies.Find(a => a != null && a != startingArmy);
        Assert.IsNotNull(detachedArmy);
        Assert.AreEqual(1, detachedArmy.units.Count, "Generalless detachment should not spawn a General Bodyguard unit.");
        Assert.IsNotNull(detachedArmy.General);
        Assert.IsTrue(detachedArmy.General.IsDummyGeneral, "Generalless detachment must have a true dummy general.");
        Assert.AreEqual("Captain of Zoutrijk", detachedArmy.General.FullName);
        Assert.AreEqual(0, detachedArmy.General.GetAllTraits().Count);

        Assert.IsNotNull(city.Governor, "Starting general must remain in the city when non-general units deploy.");
        Assert.AreEqual("Willem", city.Governor.AssociatedGeneral.GivenName);

        General startingRuntimeGeneral = city.Governor.AssociatedGeneral;
        CampaignUnit generalBodyguard = city.Garrison[0];
        Assert.IsTrue(mgr.DeploySingleUnitFromGarrison(city, generalBodyguard, new Vector2(9f, 9f)));

        FieldArmy generalArmy = mgr.fieldArmies.Find(a => a != null && a != startingArmy
            && a.General != null && !a.General.IsDummyGeneral);
        Assert.IsNotNull(generalArmy);
        Assert.AreSame(startingRuntimeGeneral, generalArmy.General);
        Assert.AreEqual("Willem", generalArmy.General.GivenName);
        Assert.IsNull(city.Governor, "Moving the last general unit out of the city must withdraw its starting general.");
    }

    [Test]
    public void SplitSingleUnitFromArmy_UpdatesGeneralUI_AndAssignsCaptainDummyWhenGeneralless()
    {
        MapFactionBase factionBase = Track(ScriptableObject.CreateInstance<MapFactionBase>());
        MapFaction faction = new MapFaction(factionBase);

        GameObject mgrObj = Track(new GameObject("CampaignManagerSplitUITest"));
        CampaignMapManager mgr = mgrObj.AddComponent<CampaignMapManager>();
        CampaignMapManager.i = mgr;
        SetPrivateField(mgr, "playerFaction", faction);

        GameObject armyPrefabObj = Track(new GameObject("TestArmyPrefab"));
        FieldArmy armyPrefab = armyPrefabObj.AddComponent<FieldArmy>();
        SetPrivateField(mgr, "fieldArmyPrefab", armyPrefab);

        GameObject uiObj = Track(new GameObject("CampaignUI"));
        CampaignUI ui = uiObj.AddComponent<CampaignUI>();
        GameObject charViewerObj = Track(new GameObject("CharacterViewer"));
        CharacterViewer charViewer = charViewerObj.AddComponent<CharacterViewer>();
        GameObject charGraphics = Track(new GameObject("CharGraphics"));
        charGraphics.SetActive(true);
        TMPro.TextMeshProUGUI nameText = Track(new GameObject("GeneralNameText")).AddComponent<TMPro.TextMeshProUGUI>();
        SetPrivateField(charViewer, "graphicsParent", charGraphics);
        SetPrivateField(charViewer, "nameText", nameText);
        SetPrivateField(ui, "characterViewer", charViewer);
        SetPrivateField(mgr, "campaignUI", ui);

        GameObject regionObj = Track(new GameObject("RegionAlazac"));
        Region region = regionObj.AddComponent<Region>();
        SetPrivateField(region, "regionName", "Alazac");

        UnitBase generalUnitBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        generalUnitBase.name = "General Bodyguard";
        UnitBase infantryBase = Track(ScriptableObject.CreateInstance<UnitBase>());
        infantryBase.name = "Levy Infantry";

        General startingGen = Track(ScriptableObject.CreateInstance<General>());
        SetPrivateField(startingGen, "givenName", "Hendrik");

        CampaignUnit generalUnit = new CampaignUnit(new UnitArmor(0, 0, 0), generalUnitBase);
        CampaignUnit infantryUnit = new CampaignUnit(new UnitArmor(0, 0, 0), infantryBase);

        GameObject sourceArmyObj = Track(new GameObject("SourceArmy"));
        FieldArmy sourceArmy = sourceArmyObj.AddComponent<FieldArmy>();
        sourceArmy.units = new List<CampaignUnit> { generalUnit, infantryUnit };
        sourceArmy.InitializeSpawnedArmy(faction, region, "source_army_ui", startingGen);
        SetPrivateField(mgr, "fieldArmies", new List<FieldArmy> { sourceArmy });

        ui.ShowGeneralDetails(sourceArmy);
        Assert.AreEqual("Hendrik", nameText.text);

        Assert.IsTrue(mgr.SplitSingleUnitFromArmy(sourceArmy, infantryUnit, new Vector2(12f, 12f)));
        FieldArmy detachedArmy = mgr.fieldArmies.Find(a => a != null && a != sourceArmy);
        Assert.IsNotNull(detachedArmy);
        Assert.IsTrue(detachedArmy.General.IsDummyGeneral);
        Assert.AreEqual("Captain of Alazac", detachedArmy.General.FullName);
        Assert.AreEqual("Captain of Alazac", nameText.text, "General UI should update to the newly selected detachment's dummy captain.");

        // Now split the general unit out onto the map -> sourceArmy would become empty and removed, so test with 2 infantry
        CampaignUnit extraInfantry = new CampaignUnit(new UnitArmor(0, 0, 0), infantryBase);
        sourceArmy.units.Add(extraInfantry);
        SetPrivateField(mgr, "selectedArmy", sourceArmy);
        ui.ShowGeneralDetails(sourceArmy);
        Assert.AreEqual("Hendrik", nameText.text);

        Assert.IsTrue(mgr.SplitSingleUnitFromArmy(sourceArmy, generalUnit, new Vector2(20f, 20f)));
        Assert.IsTrue(sourceArmy.General.IsDummyGeneral, "Source army losing its general unit must become generalless with a dummy captain.");
        Assert.AreEqual("Captain of Alazac", sourceArmy.General.FullName);
        Assert.AreEqual(0, sourceArmy.General.GetAllTraits().Count);
        Assert.AreEqual("Hendrik", nameText.text, "General UI should update to the newly detached army's general.");
    }
}
