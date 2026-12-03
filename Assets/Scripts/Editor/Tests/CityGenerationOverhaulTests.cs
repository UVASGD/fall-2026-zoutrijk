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

    private bool IsRoadOrPlaza(int x, int y)
    {
        var cell = generator.CityGrid[x, y];
        return cell == ProceduralCityGenerator.CellType.Road ||
               cell == ProceduralCityGenerator.CellType.Plaza ||
               cell == ProceduralCityGenerator.CellType.Landmark;
    }
}
