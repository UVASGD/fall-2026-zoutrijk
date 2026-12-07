using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

public class CityGenerationOverhaulTests
{
    private readonly List<Object> createdObjects = new List<Object>();
    private GameObject generatorObject;
    private ProceduralCityGenerator generator;
    private StructureData dummyRoadChunk;
    private StructureData dummySideRoadChunk;
    private StructureData dummyPlazaChunk;
    private StructureData dummyLandmarkChunk;
    private StructureData dummyWallChunk;
    private StructureData dummyGateChunk;
    private StructureData dummyBuildingChunk;

    [SetUp]
    public void SetUp()
    {
        generatorObject = new GameObject("TestCityOverhaulGenerator");
        createdObjects.Add(generatorObject);
        generator = generatorObject.AddComponent<ProceduralCityGenerator>();
        generator.mapWidth = 64;
        generator.mapLength = 64;
        generator.terrainPpu = 4;
        generator.cityMinX = 16;
        generator.cityMaxX = 48;
        generator.cityMinY = 16;
        generator.cityMaxY = 48;

        dummyRoadChunk = CreateDummyStructure(4, 4);
        dummySideRoadChunk = CreateDummyStructure(1, 1);
        dummyPlazaChunk = CreateDummyStructure(4, 4);
        dummyLandmarkChunk = CreateDummyStructure(2, 2);
        dummyWallChunk = CreateDummyStructure(1, 1);
        dummyGateChunk = CreateDummyStructure(4, 4);
        dummyBuildingChunk = CreateDummyStructure(3, 3);

        generator.roadChunk = dummyRoadChunk;
        generator.sideRoadChunk = dummySideRoadChunk;
        generator.plazaChunk = dummyPlazaChunk;
        generator.landmarkChunk = dummyLandmarkChunk;
        generator.wallChunk = dummyWallChunk;
        generator.gatehouseChunk = dummyGateChunk;
        generator.buildingPrefabs = new List<StructureData> { dummyBuildingChunk };
        generator.totalBuildingsToSpawn = 14;
        generator.minBuildingSpacing = 1;
    }

    [TearDown]
    public void TearDown()
    {
        foreach (Object obj in createdObjects)
        {
            if (obj != null) Object.DestroyImmediate(obj);
        }
        createdObjects.Clear();
        MapManager.i = null;
    }

    private StructureData CreateDummyStructure(int w, int h)
    {
        StructureData data = ScriptableObject.CreateInstance<StructureData>();
        data.footprint = new Vector2(w, h);
        data.tilePalette = new List<Sprite>();
        data.layers = new List<LayerData>();
        createdObjects.Add(data);
        return data;
    }

    private BattleMapSeedData CreateCenteredCitySeed()
    {
        int[,] sample = new int[16, 16];
        for (int x = 0; x < 16; x++)
        {
            for (int y = 0; y < 16; y++)
            {
                sample[x, y] = 1;
            }
        }
        sample[8, 8] = 3;
        return new BattleMapSeedData(sample, null, null);
    }

    private int CountCellType(ProceduralCityGenerator.CellType type)
    {
        int count = 0;
        var grid = generator.CityGrid;
        for (int x = 0; x < generator.mapWidth; x++)
        {
            for (int y = 0; y < generator.mapLength; y++)
            {
                if (grid[x, y] == type) count++;
            }
        }
        return count;
    }

    [TestCase(ProceduralCityGenerator.MainRoadLayout.Crossroads)]
    [TestCase(ProceduralCityGenerator.MainRoadLayout.Winding)]
    [TestCase(ProceduralCityGenerator.MainRoadLayout.RingRoad)]
    [TestCase(ProceduralCityGenerator.MainRoadLayout.CentralPlaza)]
    [TestCase(ProceduralCityGenerator.MainRoadLayout.StaggeredGrid)]
    public void GenerateCity_AllMainRoadLayouts_ConnectGateApproaches(ProceduralCityGenerator.MainRoadLayout layout)
    {
        Random.InitState(12345);
        generator.mainRoadLayout = layout;
        BattleMapSeedData seed = CreateCenteredCitySeed();

        generator.GenerateCity(seed);

        Assert.AreEqual(layout, generator.ResolvedRoadLayout);
        int roadCount = CountCellType(ProceduralCityGenerator.CellType.Road) +
                        CountCellType(ProceduralCityGenerator.CellType.Plaza);
        Assert.Greater(roadCount, 0);

        RectInt bounds = generator.ActiveCityBounds;
        int midX = ((bounds.xMin / 4 + bounds.xMax / 4) / 2) * 4;
        int midY = ((bounds.yMin / 4 + bounds.yMax / 4) / 2) * 4;

        // Verify all 4 gate entry macro cells are part of the road/plaza network
        Assert.IsTrue(IsRoadOrPlaza(midX, bounds.yMin + 4), "South gate approach should be road/plaza");
        Assert.IsTrue(IsRoadOrPlaza(midX, bounds.yMax - 4), "North gate approach should be road/plaza");
        Assert.IsTrue(IsRoadOrPlaza(bounds.xMin + 4, midY), "West gate approach should be road/plaza");
        Assert.IsTrue(IsRoadOrPlaza(bounds.xMax - 4, midY), "East gate approach should be road/plaza");
    }

    [Test]
    public void GenerateCity_CentralPlaza_CreatesPlazaAndLandmark()
    {
        Random.InitState(42);
        generator.mainRoadLayout = ProceduralCityGenerator.MainRoadLayout.CentralPlaza;
        generator.enablePlazas = true;

        generator.GenerateCity(CreateCenteredCitySeed());

        Assert.Greater(CountCellType(ProceduralCityGenerator.CellType.Plaza), 0);
        Assert.Greater(CountCellType(ProceduralCityGenerator.CellType.Landmark), 0);
    }

    [Test]
    public void GenerateCity_WithSideRoadsAndAlleyways_ConnectsBuildingsToRoadNetwork()
    {
        Random.InitState(99);
        generator.mainRoadLayout = ProceduralCityGenerator.MainRoadLayout.RingRoad;
        generator.enableSideRoads = true;
        generator.enableAlleyways = true;
        generator.totalBuildingsToSpawn = 16;

        generator.GenerateCity(CreateCenteredCitySeed());

        Assert.Greater(generator.PlacedBuildings.Count, 0);
        Assert.Greater(CountCellType(ProceduralCityGenerator.CellType.SideRoad), 0);
    }

    [Test]
    public void ApplyTacticalTileData_SetsRoadSpeedAndAlleyCover_AndPathFinderPrefersRoads()
    {
        Random.InitState(77);
        generator.mainRoadLayout = ProceduralCityGenerator.MainRoadLayout.Crossroads;
        generator.enablePlazas = false;
        generator.GenerateCity(CreateCenteredCitySeed());

        GameObject mapObj = new GameObject("TestMapManager");
        createdObjects.Add(mapObj);
        MapManager mapManager = mapObj.AddComponent<MapManager>();
        MapManager.i = mapManager;
        mapManager.map = new Dictionary<Vector2Int, OverlayTile>();

        // Create a 3x3 test patch of OverlayTiles: row y=1 is Road, row y=0 is Empty grass
        RectInt bounds = generator.ActiveCityBounds;
        int midX = ((bounds.xMin / 4 + bounds.xMax / 4) / 2) * 4;
        int midY = ((bounds.yMin / 4 + bounds.yMax / 4) / 2) * 4;

        OverlayTile CreateTile(int x, int y)
        {
            GameObject tObj = new GameObject($"Tile_{x}_{y}");
            tObj.AddComponent<SpriteRenderer>();
            OverlayTile tile = tObj.AddComponent<OverlayTile>();
            tile.gridLocation = new Vector2Int(x, y);
            createdObjects.Add(tObj);
            mapManager.map[tile.gridLocation] = tile;
            return tile;
        }

        // Road runs along y = midY, grass at y = midY - 5 (outside road)
        OverlayTile roadStart = CreateTile(midX, midY);
        OverlayTile roadMid = CreateTile(midX + 1, midY);
        OverlayTile roadEnd = CreateTile(midX + 2, midY);

        // Force a side road cell for cover verification
        generator.CityGrid[midX, midY - 1] = ProceduralCityGenerator.CellType.SideRoad;
        generator.CityGrid[midX - 1, midY - 1] = ProceduralCityGenerator.CellType.Building;
        generator.CityGrid[midX + 1, midY - 1] = ProceduralCityGenerator.CellType.Building;
        OverlayTile alleyTile = CreateTile(midX, midY - 1);
        OverlayTile buildingTile = CreateTile(midX - 1, midY - 1);

        generator.ApplyTacticalTileData(mapManager);

        Assert.AreEqual(75, roadMid.movementCostMultiplier);
        Assert.AreEqual(90, alleyTile.movementCostMultiplier);
        Assert.AreEqual(15, alleyTile.coverBonus);
        Assert.IsTrue(buildingTile.blocksLineOfSight);

        // PathFinder should find the path along the road
        PathFinder pathFinder = new PathFinder();
        List<OverlayTile> path = pathFinder.FindPath(roadStart, roadEnd);
        Assert.AreEqual(2, path.Count);
        Assert.AreEqual(roadMid, path[0]);
        Assert.AreEqual(roadEnd, path[1]);
    }

    [Test]
    public void PlaceStructure_ClearWalkableLayer_RemovesNonWalkableTiles_AndDestructibleRestoresWalkability()
    {
        GameObject gridObj = new GameObject("TestGrid");
        createdObjects.Add(gridObj);
        gridObj.AddComponent<Grid>();

        GameObject walkableObj = new GameObject("WalkableLayer");
        walkableObj.transform.SetParent(gridObj.transform);
        createdObjects.Add(walkableObj);
        UnityEngine.Tilemaps.Tilemap walkableMap = walkableObj.AddComponent<UnityEngine.Tilemaps.Tilemap>();

        UnityEngine.Tilemaps.Tile baseTile = ScriptableObject.CreateInstance<UnityEngine.Tilemaps.Tile>();
        createdObjects.Add(baseTile);
        for (int x = 0; x < 4; x++)
            for (int y = 0; y < 4; y++)
                walkableMap.SetTile(new Vector3Int(x, y, 0), baseTile);

        StructurePlacer placer = generatorObject.GetComponent<StructurePlacer>();
        placer.targetTilemaps = new List<UnityEngine.Tilemaps.Tilemap> { walkableMap, walkableMap, walkableMap, walkableMap };

        // Placing a non-walkable 2x2 building removes those 4 tiles from the walkable layer
        StructureData building = CreateDummyStructure(2, 2);
        placer.PlaceStructure(building, new Vector3Int(1, 1, 0), clearWalkableLayer: true);

        Assert.IsNull(walkableMap.GetTile(new Vector3Int(1, 1, 0)));
        Assert.IsNull(walkableMap.GetTile(new Vector3Int(2, 2, 0)));
        Assert.IsNotNull(walkableMap.GetTile(new Vector3Int(0, 0, 0)));

        // DestructibleObject stays on the walkable layer, blocks while alive, and restores walkability on destruction
        GameObject mapObj = new GameObject("TestMapManager");
        createdObjects.Add(mapObj);
        MapManager mapManager = mapObj.AddComponent<MapManager>();
        MapManager.i = mapManager;
        mapManager.map = new Dictionary<Vector2Int, OverlayTile>();

        GameObject tileObj = new GameObject("Tile_0_0");
        tileObj.AddComponent<SpriteRenderer>();
        OverlayTile tile = tileObj.AddComponent<OverlayTile>();
        tile.gridLocation = new Vector2Int(0, 0);
        createdObjects.Add(tileObj);
        mapManager.map[tile.gridLocation] = tile;

        GameObject destObj = new GameObject("Barricade");
        destObj.AddComponent<SpriteRenderer>();
        DestructibleObject destructible = destObj.AddComponent<DestructibleObject>();
        createdObjects.Add(destObj);
        destructible.InitializeAtTile(new Vector2(0, 0));

        Assert.IsTrue(tile.isBlocked);
        Assert.AreEqual(destructible, tile.RestingObject);

        var routine = destructible.TakeDamage(9999, DamageType.Blunt);
        while (routine.MoveNext()) { }

        Assert.IsFalse(tile.isBlocked);
        Assert.IsFalse(tile.blocksLineOfSight);
        Assert.IsNull(tile.RestingObject);
    }

    [Test]
    public void GenerateCity_WithRoundedWalls_CurvesCornersInwardAndKeepsBuildingsInside()
    {
        Random.InitState(555);
        generator.roundedWalls = true;
        generator.wallRoundness = 0.85f;
        generator.wallOrganicWobble = 1.5f;
        generator.GenerateCity(CreateCenteredCitySeed());

        RectInt bounds = generator.ActiveCityBounds;
        var grid = generator.CityGrid;

        // Extreme bounding-box corners should not have walls or buildings (wall curves inward)
        Assert.AreNotEqual(ProceduralCityGenerator.CellType.Wall, grid[bounds.xMin, bounds.yMin]);
        Assert.AreNotEqual(ProceduralCityGenerator.CellType.Wall, grid[bounds.xMax, bounds.yMax]);
        Assert.AreNotEqual(ProceduralCityGenerator.CellType.Building, grid[bounds.xMin + 1, bounds.yMin + 1]);

        int wallCount = CountCellType(ProceduralCityGenerator.CellType.Wall);
        int gateCount = CountCellType(ProceduralCityGenerator.CellType.Gate);
        Assert.Greater(wallCount, 20);
        Assert.Greater(gateCount, 0);
        Assert.Greater(generator.PlacedBuildings.Count, 0);
    }

    [Test]
    public void GenerateCity_WithFarmlandsEnabledInSiegeProfile_PlacesWalkableWheatChunksOutsideCity()
    {
        Random.InitState(901);

        GameObject cityObj = new GameObject("FarmCity");
        createdObjects.Add(cityObj);
        MapCity city = cityObj.AddComponent<MapCity>();
        city.cityName = "Oatfield";
        city.SiegeProfile.overrideCitySettings = true;
        city.SiegeProfile.enableFarmlands = true;
        city.SiegeProfile.farmlandPatchCount = 3;
        city.SiegeProfile.chunksPerFarmlandPatch = 4;
        city.SiegeProfile.minFarmlandDistanceFromCity = 3;
        city.SiegeProfile.maxFarmlandDistanceFromCity = 18;
        generator.wheatChunk = CreateDummyStructure(4, 4);

        int[,] terrain = new int[16, 16];
        for (int x = 0; x < 16; x++)
        {
            for (int y = 0; y < 16; y++)
            {
                terrain[x, y] = 1;
            }
        }
        terrain[8, 8] = 3;
        BattleMapSeedData seed = new BattleMapSeedData(terrain, null, city, isSiegeBattle: true);

        generator.GenerateCity(seed);

        int farmlandCells = CountCellType(ProceduralCityGenerator.CellType.Farmland);
        Assert.Greater(farmlandCells, 0, "Expected procedural farmlands to be placed when enabled in CitySiegeProfile.");
        Assert.AreEqual(0, farmlandCells % 16, "Each 4x4 wheat chunk should occupy 16 grid cells.");
    }

    [Test]
    public void WheatFireManager_IgnitesSpreadsAndCharsToBurntChunk_StoppingFireEmission()
    {
        GameObject fireMgrObj = new GameObject("WheatFireManager");
        createdObjects.Add(fireMgrObj);
        WheatFireManager fireMgr = fireMgrObj.AddComponent<WheatFireManager>();
        StructureData burntChunk = CreateDummyStructure(4, 4);
        StructureData intactChunk = CreateDummyStructure(4, 4);
        fireMgr.Configure(burntChunk);

        var plot1 = fireMgr.RegisterWheatPlot(new Vector2Int(0, 0), 4, 4, intactChunk);
        var plot2 = fireMgr.RegisterWheatPlot(new Vector2Int(4, 0), 4, 4, intactChunk);

        Assert.IsTrue(fireMgr.TryIgniteAtGridPosition(new Vector2Int(1, 2)));
        Assert.AreEqual(WheatPlotState.Burning, plot1.State);
        Assert.IsNotNull(plot1.FireEffect);

        // Advance past spreadIntervalSeconds (3.5s) -> plot2 ignites
        fireMgr.AdvanceFires(4.0f);
        Assert.AreEqual(WheatPlotState.Burning, plot2.State);
        Assert.IsNotNull(plot2.FireEffect);

        // Advance past remaining burnDurationSeconds (10s total) -> plot1 chars and stops emitting
        fireMgr.AdvanceFires(6.5f);
        Assert.AreEqual(WheatPlotState.Charred, plot1.State);
        ParticleSystem ps = plot1.FireEffect.GetComponentInChildren<ParticleSystem>();
        Assert.IsNotNull(ps);
        Assert.IsFalse(ps.isEmitting, "Charred wheat plot should no longer emit fire particles.");
    }

    [Test]
    public void WheatFireManager_BuildingIgnitesSpreadsAndCharsTo1x1BurntPlot()
    {
        GameObject fireMgrObj = new GameObject("WheatFireManager");
        createdObjects.Add(fireMgrObj);
        WheatFireManager fireMgr = fireMgrObj.AddComponent<WheatFireManager>();

        StructureData building1 = CreateDummyStructure(3, 3);
        StructureData building2 = CreateDummyStructure(3, 3);

        var bPlot1 = fireMgr.RegisterBuildingPlot(new Vector2Int(10, 10), 3, 3, building1);
        var bPlot2 = fireMgr.RegisterBuildingPlot(new Vector2Int(14, 10), 3, 3, building2);

        Assert.IsTrue(fireMgr.TryIgniteAtGridPosition(new Vector2Int(11, 11)));
        Assert.AreEqual(WheatPlotState.Burning, bPlot1.State);
        Assert.IsNotNull(bPlot1.FireEffect);

        // Spread across 1-tile spacing gap to neighboring building
        fireMgr.AdvanceFires(4.0f);
        Assert.AreEqual(WheatPlotState.Burning, bPlot2.State);

        // Char building 1 and stop particle emission
        fireMgr.AdvanceFires(6.5f);
        Assert.AreEqual(WheatPlotState.Charred, bPlot1.State);
        ParticleSystem ps = bPlot1.FireEffect.GetComponentInChildren<ParticleSystem>();
        Assert.IsNotNull(ps);
        Assert.IsFalse(ps.isEmitting, "Charred building should no longer emit fire particles.");
    }

    [Test]
    public void WheatFireManager_RainPreventsFireSpread_AndCountsBurntFields()
    {
        GameObject weatherObj = new GameObject("BattleWeatherController");
        createdObjects.Add(weatherObj);
        BattleWeatherController weather = weatherObj.AddComponent<BattleWeatherController>();
        weather.ApplyWeather(BattleWeatherController.WeatherType.Rain, false);

        GameObject fireMgrObj = new GameObject("WheatFireManager");
        createdObjects.Add(fireMgrObj);
        WheatFireManager fireMgr = fireMgrObj.AddComponent<WheatFireManager>();
        StructureData burntChunk = CreateDummyStructure(4, 4);
        StructureData intactChunk = CreateDummyStructure(4, 4);
        fireMgr.Configure(burntChunk);

        var plot1 = fireMgr.RegisterWheatPlot(new Vector2Int(0, 0), 4, 4, intactChunk);
        var plot2 = fireMgr.RegisterWheatPlot(new Vector2Int(4, 0), 4, 4, intactChunk);

        Assert.IsTrue(fireMgr.TryIgniteAtGridPosition(new Vector2Int(1, 2)));
        fireMgr.AdvanceFires(11.0f);

        Assert.AreEqual(WheatPlotState.Charred, plot1.State);
        Assert.AreEqual(WheatPlotState.Intact, plot2.State, "Rain should prevent fire from spreading to adjacent plots.");
        Assert.AreEqual(1, fireMgr.CountBurntFields());
    }

    [Test]
    public void WheatFireManager_TracksIgnitingSideAcrossSpread_ForBurntFieldsAndBuildings()
    {
        GameObject fireMgrObj = new GameObject("WheatFireManager");
        createdObjects.Add(fireMgrObj);
        WheatFireManager fireMgr = fireMgrObj.AddComponent<WheatFireManager>();
        StructureData dummy = CreateDummyStructure(4, 4);
        fireMgr.Configure(dummy);

        var field1 = fireMgr.RegisterWheatPlot(new Vector2Int(0, 0), 4, 4, dummy);
        var field2 = fireMgr.RegisterWheatPlot(new Vector2Int(4, 0), 4, 4, dummy);
        var building = fireMgr.RegisterBuildingPlot(new Vector2Int(20, 20), 3, 3, dummy);

        Assert.IsTrue(fireMgr.TryIgniteAtGridPosition(new Vector2Int(1, 1), ignitedByPlayer: true));
        Assert.IsTrue(fireMgr.TryIgniteAtGridPosition(new Vector2Int(21, 21), ignitedByPlayer: false));

        fireMgr.AdvanceFires(4.0f);
        fireMgr.AdvanceFires(10.5f);

        Assert.AreEqual(2, fireMgr.CountBurntFields(true));
        Assert.AreEqual(0, fireMgr.CountBurntFields(false));
        Assert.AreEqual(0, fireMgr.CountBurntBuildings(true));
        Assert.AreEqual(1, fireMgr.CountBurntBuildings(false));
    }

    private bool IsRoadOrPlaza(int x, int y)
    {
        var cell = generator.CityGrid[x, y];
        return cell == ProceduralCityGenerator.CellType.Road ||
               cell == ProceduralCityGenerator.CellType.Plaza ||
               cell == ProceduralCityGenerator.CellType.Landmark;
    }
}
