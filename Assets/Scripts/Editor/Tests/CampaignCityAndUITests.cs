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
