using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.Serialization;
using UnityEngine.Tilemaps;

/// <summary>
/// Generates a procedural city layout on a virtual grid, then uses StructurePlacer to build it.
/// </summary>
[DefaultExecutionOrder(-10)]
[RequireComponent(typeof(StructurePlacer))]
public class ProceduralCityGenerator : MonoBehaviour
{
    public enum CellType { Empty, River, Wall, Gate, Road, SideRoad, Building, Tower, Plaza, Barricade, Landmark, Tree, Farmland }

    /// <summary>
    /// Controls the macro-level shape of the city's main arterial road network.
    /// </summary>
    public enum MainRoadLayout
    {
        Auto,
        Crossroads,
        Winding,
        RingRoad,
        CentralPlaza,
        StaggeredGrid
    }

    [Header("Map Dimensions (Must be multiples of 4)")]
    [FormerlySerializedAs("cityWidth")] public int mapWidth = 64;
    [FormerlySerializedAs("cityLength")] public int mapLength = 64;

    [Header("City Bounds (Must be multiples of 4)")]
    public int cityMinX = 16;
    public int cityMaxX = 48;
    public int cityMinY = 16;
    public int cityMaxY = 48;

    [Header("Terrain Settings")]
    [Tooltip("Drag a MapSeedObject here to test a saved terrain sample.")]
    public MapSeedObject mapSeedObject;
    [Tooltip("Number of tilemap tiles represented by one terrain-sample pixel.")]
    [Min(1)] public int terrainPpu = 4;
    [Tooltip("Terrain variants are selected with smooth Perlin noise within each sampled value.")]
    [Min(0.001f)] public float terrainNoiseScale = 0.15f;
    public int terrainNoiseSeed;
    public List<StructureData> waterTerrainChunks = new List<StructureData>();
    public List<StructureData> coastlineTerrainChunks = new List<StructureData>();
    public List<StructureData> landTerrainChunks = new List<StructureData>();
    public List<StructureData> farmTerrainChunks = new List<StructureData>();
    public List<StructureData> mountainTerrainChunks = new List<StructureData>();
    public List<StructureData> cityOriginTerrainChunks = new List<StructureData>();
    [Tooltip("Fallback used when the seed has no biome and landTerrainChunks is empty.")]
    public StructureData defaultLandChunk;

    [Header("4x4 Chunk Data")]
    public StructureData riverChunk; //4x4 water chunk for the river
    public StructureData wallChunk; //1x1 chunk for wall segments
    [Tooltip("Optional wooden palisade wall StructureData (auto-loads StructureData/pallisadewall_Data when woodenWalls is enabled).")]
    public StructureData woodenWallChunk;
    public StructureData towerChunk; //4x4 chunk used for wall towers
    public StructureData gatehouseChunk; //chunk used for the gatehouse structure
    public StructureData invertedGatehouseChunk; //chunk used on the left/right gatehouses.
    [Tooltip("Grid offset applied to top/bottom gatehouseChunk placement (isometric +Y = up-left).")]
    public Vector2Int gatehouseOffset = Vector2Int.zero;
    [Tooltip("Grid offset applied to left/right invertedGatehouseChunk placement (isometric +X = up-right).")]
    public Vector2Int invertedGatehouseOffset = Vector2Int.zero;
    [Tooltip("4x4 chunk used for regular road tiles.")]
    public StructureData roadChunk;
    [Tooltip("Road variants indexed by neighbor mask: left=1, right=2, down=4, up=8. Assign straight, corner, endpoint, T-junction, and cross variants as needed.")]
    public StructureData[] roadChunksByMask = new StructureData[16];
    public StructureData sideRoadChunk; //1x1 chunk that connects the main roads to placed structures.
    [Tooltip("4x4 chunk used for basic/dirt road tiles (auto-loads StructureData/Infrastructure/DirtRoad_Data when basic roads are active).")]
    public StructureData dirtRoadChunk;
    [Tooltip("1x1 chunk used for basic/dirt side roads (auto-loads StructureData/Infrastructure/DirtSideRoad_Data when basic roads are active).")]
    public StructureData dirtSideRoadChunk;
    [Tooltip("4x4 chunk used where roads cross rivers.")]
    public StructureData bridgeChunk;
    [Tooltip("Optional 4x4 or 1x1 paved chunk for central plazas and market squares. Falls back to roadChunk if null.")]
    public StructureData plazaChunk;
    [Tooltip("Optional centerpiece structure placed in the middle of a central plaza (e.g. fountain or monument).")]
    public StructureData landmarkChunk;
    [Tooltip("Optional 1x1 structure chunk for defensive street barricades.")]
    public StructureData barricadeChunk;
    [Tooltip("Optional DestructibleObject prefab spawned at barricade positions for combat interaction.")]
    public DestructibleObject destructibleBarricadePrefab;
    [Tooltip("Optional tree/park StructureData variants scattered in open pockets.")]
    public List<StructureData> treeChunks = new List<StructureData>();
    [Tooltip("Optional single tree/park StructureData fallback when treeChunks is empty.")]
    public StructureData treeChunk;

    [Header("Road & Alleyway Generation")]
    [Tooltip("Shape of the main 4x4 arterial road network. Auto chooses based on city development level.")]
    public MainRoadLayout mainRoadLayout = MainRoadLayout.Auto;
    [Tooltip("Maximum lateral macro-cell deviation for Winding roads.")]
    [Range(1, 4)] public int windingDeviation = 2;
    [Tooltip("Generates 1x1 side roads connecting buildings to the main road network.")]
    public bool enableSideRoads = true;
    [Tooltip("Connects dead-end side roads and threads 1-tile alleyways between buildings.")]
    public bool enableAlleyways = true;
    [Tooltip("Maximum BFS search length for an alleyway connection.")]
    [Range(4, 32)] public int maxAlleyLength = 16;

    [Header("City Tactical Features")]
    [Tooltip("Carves a paved plaza/market square at the city center or road hub.")]
    public bool enablePlazas = true;
    [Tooltip("Places destructible barricades at strategic alleyway/side-road chokepoints in fortified cities.")]
    public bool enableBarricades = true;
    [Range(0, 12)] public int maxBarricades = 5;
    [Tooltip("Scatters trees in open pockets inside/around the city for line-of-sight breaks.")]
    public bool enableCityTrees = true;
    [Range(0, 24)] public int maxCityTrees = 10;

    [Header("Forests")]
    [Tooltip("Generates clustered forests outside the city at a minimum distance from the walls/bounds.")]
    public bool enableForests = true;
    [Min(2)] public int minForestDistanceFromCity = 10;
    [Min(0)] public int minForestDistanceFromSea = 8;
    [Min(4)] public int maxForestDistanceFromCity = 128;
    [Range(1, 20)] public int forestClusterCount = 12;
    [Range(3, 128)] public int treesPerForestCluster = 18;
    [Range(3, 24)] public int forestClusterRadius = 11;

    [Header("Farmlands")]
    [Tooltip("Generates clustered 4x4 wheat farmland patches outside the city.")]
    public bool enableFarmlands = false;
    [Range(1, 32)] public int farmlandPatchCount = 6;
    [Range(1, 128)] public int chunksPerFarmlandPatch = 16;
    [Min(1)] public int minFarmlandDistanceFromCity = 4;
    [Min(4)] public int maxFarmlandDistanceFromCity = 36;
    public StructureData wheatChunk;
    public StructureData burntWheatChunk;
    public UnityEngine.Tilemaps.TileBase burntPlotTile;
    public StructureData burntPlotStructure;

    [Header("Coastal Docks")]
    [Tooltip("Generates a road-chunk dock into adjacent major oceans (ignoring rivers) when a city overlaps the coastline.")]
    public bool enableCoastalDocks = true;
    [Tooltip("Minimum connected water macro-cells (4x4) required to classify water as a major ocean instead of a river.")]
    [Min(8)] public int minOceanMacroCells = 24;
    [Range(1, 5)] public int dockLengthMacroCells = 3;
    public bool dockHasTHead = true;

    [Header("Shadows")]
    [Tooltip("Projects height-based isometric shadows onto FloorDecal from +1..+10 structure layers.")]
    public bool enableShadows = true;
    [Tooltip("Adds subtle ambient-occlusion grounding shadows along the front base edges of buildings, walls, and trees.")]
    public bool enableAmbientOcclusion = true;
    public Color shadowColor = new Color(0.06f, 0.07f, 0.16f, 0.38f);
    [Tooltip("Isometric grid direction per unit of height (e.g. (0.55, -0.45) casts down-right).")]
    public Vector2 shadowDirection = new Vector2(0.55f, -0.45f);
    [Tooltip("Spawns warm brazier Point Light2Ds at city gatehouses and central landmarks.")]
    public bool enableGatehouseLights = true;
    public Color brazierLightColor = new Color(1f, 0.68f, 0.34f, 1f);
    public float brazierLightIntensity = 0.9f;
    public float brazierLightRadius = 6.5f;
    [Tooltip("Spawns small drifting clouds with ground shadows across the battlemap.")]
    public bool enableDynamicClouds = true;
    [Tooltip("Spawns battle weather particle systems (Sunny, Rain, winter-exclusive Snow, Foggy) and syncs lighting.")]
    public bool enableBattleWeather = true;

    [Header("Mud & Weather Ground Effects")]
    [Tooltip("Optional 1x1 mud StructureData variants (auto-loads StructureData/mud1_Data..mud3_Data if empty).")]
    public List<StructureData> mudTerrainStructures = new List<StructureData>();
    [Tooltip("Intersperse Perlin-noise mud chunks across open fields during rainy weather.")]
    public bool enableRainMudPatches = true;
    [Range(0.05f, 0.35f)] public float rainMudNoiseScale = 0.10f;
    [Range(0.40f, 0.85f)] public float rainMudThreshold = 0.52f;

    [Tooltip("How many tiles to skip between wall tower placements. Values are snapped to the 4x4 grid.")]
    [Min(4)] public int towerSpacing = 16;

    [Tooltip("If enabled, places additional towers at regular intervals along the walls.")]
    public bool enableIncrementalTowers = true;

    [Header("Wall Outcroppings")]
    public bool roundedWalls = true;
    [Tooltip("0 = rectangular, 1 = full oval/circle. ~0.75 gives an organic medieval perimeter.")]
    [Range(0f, 1f)] public float wallRoundness = 0.78f;
    [Tooltip("Subtle radial Perlin wobble along the curved wall between gates.")]
    [Range(0f, 4f)] public float wallOrganicWobble = 2.0f;
    public bool enableOutcroppings = true;
    [Tooltip("How many outcroppings to attempt to place across all walls.")]
    [Range(0, 10)] public int numOutcroppings = 8;
    [Range(0, 32)] public int minOutcroppingLength = 6;
    [Range(0, 32)] public int maxOutcroppingLength = 14;
    [Range(0, 16)] public int minOutcroppingDepth = 3;
    [Range(0, 16)] public int maxOutcroppingDepth = 6;

    [Header("Buildings")]
    [SerializeField] bool walledCity = true;
    [Tooltip("Use wooden palisade walls (pallisadewall_Data) instead of stone walls.")]
    public bool woodenWalls = false;
    [Tooltip("If enabled, generates a city at the inspector bounds even when no city origin pixel (terrainType == 3) is sampled.")]
    [SerializeField] bool forceCityWithoutOrigin = false;
    public List<StructureData> buildingPrefabs;
    [Tooltip("How many times to attempt placing a building before giving up.")]
    public int placementAttemptsPerBuilding = 50;
    public int totalBuildingsToSpawn = 30;
    [Tooltip("Minimum 1-tile gap between buildings so alleyways can thread between them.")]
    [Range(0, 2)] public int minBuildingSpacing = 1;

    private StructurePlacer placer;
    private CellType[,] cityGrid;
    private BiomePalette seedBiome;
    private bool hasCityOrigin; //true when terrainType == 3 is present in the sampled terrain
    private bool rainMudApplied;
    private BattleMapSeedData lastSeedData;
    private Vector2Int detectedCityOriginMacro; //centroid of sampled city origin macro cells (4x4)
    private int activeCityMinX;
    private int activeCityMaxX;
    private int activeCityMinY;
    private int activeCityMaxY;
    private readonly List<RectInt> placedBuildings = new List<RectInt>();
    private readonly List<Vector2Int> barricadePositions = new List<Vector2Int>();
    private readonly List<DestructibleObject> spawnedBarricades = new List<DestructibleObject>();
    private readonly List<GameObject> spawnedCityLights = new List<GameObject>();
    private MainRoadLayout resolvedRoadLayout;
    private bool useBasicDirtRoads;
    private float wallNoiseSeedX;
    private float wallNoiseSeedY;
    private bool[,] oceanChunkGrid;
    private bool[,] oceanCoastlineChunkGrid;

    public bool HasCityOrigin => hasCityOrigin;
    public Vector2Int DetectedCityOriginMacro => detectedCityOriginMacro;
    public CellType[,] CityGrid => cityGrid;
    public RectInt ActiveCityBounds => new RectInt(activeCityMinX, activeCityMinY, activeCityMaxX - activeCityMinX, activeCityMaxY - activeCityMinY);
    public MainRoadLayout ResolvedRoadLayout => resolvedRoadLayout;
    public IReadOnlyList<RectInt> PlacedBuildings => placedBuildings;
    public IReadOnlyList<Vector2Int> BarricadePositions => barricadePositions;

    [SerializeField] private MapSeedObject testSeed;

    void Start()
    {
        BattleMapMessenger bMessenger = FindAnyObjectByType<BattleMapMessenger>();
        if (bMessenger != null)
        {
            //if there is a battle map messenger at all
            if (Fader.i != null)
            {
                StartCoroutine(Fader.i.FadeImage(1f, false, Color.black));
            }
            GenerateCity(bMessenger.seedData);
        }
    }

    // A queue of instructions to hand to the Placer once the math is done
    private struct PlacementJob
    {
        public StructureData data;
        public Vector3Int position;
        public bool clearWalkableLayer;
        public bool populateWalkableLayer;
    }
    private List<PlacementJob> placementQueue = new List<PlacementJob>();

    private void Awake()
    {
        placer = GetComponent<StructurePlacer>();
    }
    public void GenerateCity(BattleMapSeedData seedData)
    {
        if (placer == null) placer = GetComponent<StructurePlacer>();

        if (seedData == null || seedData.terrainSample == null)
        {
            Debug.LogWarning("Cannot generate a city without BattleMapSeedData.terrainSample.");
            return;
        }

        seedBiome = seedData.biome;
        ApplyCitySiegeProfile(seedData.citySiegeProfile);
        ApplyVitalInfrastructure(seedData);

        lastSeedData = seedData;
        rainMudApplied = false;

        // Initialize empty grid
        cityGrid = new CellType[mapWidth, mapLength];
        placementQueue.Clear();
        placedBuildings.Clear();
        barricadePositions.Clear();
        ClearSpawnedBarricades();
        ClearSpawnedCityLights();
        wallNoiseSeedX = Random.Range(0f, 1000f);
        wallNoiseSeedY = Random.Range(0f, 1000f);

        // Clear existing tilemaps before generating
        if (placer != null && placer.targetTilemaps != null)
        {
            foreach (var tm in placer.targetTilemaps)
            {
                if (tm != null) tm.ClearAllTiles();
            }
        }

        // Terrain must claim water and detect any city origin before walls, roads, and buildings are generated.
        EnsureWheatFireManager()?.ClearPlots();
        GenerateTerrain(seedData);

        if (hasCityOrigin || forceCityWithoutOrigin || (seedData != null && seedData.isSiegeBattle))
        {
            ComputeActiveCityBounds(seedData);

            // Generate Layout Math
            if (ShouldBuildWalls(seedData)) GenerateWallsAndGates();

            GenerateMainRoads(seedData);
            if (enableCoastalDocks) GenerateCoastalDocks();
            GenerateBuildings(seedData);
            if (enableSideRoads) GenerateSmallRoads(placedBuildings);
            if (enableBarricades && ShouldBuildWalls(seedData)) GenerateBarricades();
            if (enableCityTrees) GenerateCityTrees();
            if (enableFarmlands) GenerateFarmlands();
            if (enableForests) GenerateForests();
        }
        else
        {
            activeCityMinX = 0;
            activeCityMaxX = 0;
            activeCityMinY = 0;
            activeCityMaxY = 0;
            if (enableFarmlands) GenerateFarmlands();
            if (enableForests) GenerateForests();
        }

        // Ensure lighting mood & shadow settings are applied before baking projected FloorDecal shadows.
        EnsureBattleLightingController();
        if (enableDynamicClouds)
        {
            EnsureDynamicCloudOverlay();
        }
        if (enableBattleWeather)
        {
            EnsureBattleWeatherController();
        }

        BattlefieldMudManager mudManager = EnsureBattlefieldMudManager();
        if (enableRainMudPatches
            && mudManager != null
            && BattleWeatherController.i != null
            && BattleWeatherController.i.ActiveWeather == BattleWeatherController.WeatherType.Rain)
        {
            GenerateRainMudPatches(seedData, mudManager);
            rainMudApplied = true;
        }

        // Execute Placements visually in batched Tilemap.SetTiles calls
        if (placer != null && placer.targetTilemaps != null && placer.targetTilemaps.Count > 0)
        {
            placer.BeginBatch();
            foreach (PlacementJob job in placementQueue)
            {
                placer.PlaceStructure(job.data, job.position, job.clearWalkableLayer, job.populateWalkableLayer);
            }
            if (enableShadows)
            {
                GenerateProjectedShadows();
            }
            placer.EndBatch();
        }

        SpawnBarricadeObjects();
        if (enableGatehouseLights)
        {
            SpawnCityBrazierLights();
        }
        if (MapManager.i != null && MapManager.i.map != null && MapManager.i.map.Count > 0)
        {
            ApplyTacticalTileData(MapManager.i);
        }

        Debug.Log($"Map generated with {placementQueue.Count} total structures (hasCityOrigin={hasCityOrigin}).");
    }

    [ContextMenu("Test Current Map Seed Object")]
    private void GenerateCityFromInspector()
    {
        MapSeedObject seedToTest = mapSeedObject != null ? mapSeedObject : testSeed;
        if (seedToTest == null)
        {
            Debug.LogWarning("Assign a MapSeedObject to either mapSeedObject or testSeed before testing the current map seed.");
            return;
        }

        Debug.Log($"Testing map seed object '{seedToTest.name}'.");
        BattleMapSeedData seedData = seedToTest.CreateSeedData();
        if (seedData == null)
        {
            Debug.LogWarning($"Map seed object '{seedToTest.name}' does not contain a valid terrain sample.");
            return;
        }

        GenerateCity(seedData);
    }

    private void GenerateTerrain(BattleMapSeedData seedData)
    {
        int[,] terrainSample = seedData.terrainSample;
        int sampleScale = Mathf.Max(1, terrainPpu);
        int sampleRegionCountX = Mathf.Max(1, Mathf.CeilToInt(mapWidth / (float)sampleScale));
        int sampleRegionCountY = Mathf.Max(1, Mathf.CeilToInt(mapLength / (float)sampleScale));
        List<StructureData> waterChunks = GetWaterTerrainChunks();
        List<StructureData> coastlineChunks = GetCoastlineTerrainChunks();
        List<StructureData> landChunks = GetLandTerrainChunks();
        int chunkCountX = Mathf.CeilToInt(mapWidth / 4f);
        int chunkCountY = Mathf.CeilToInt(mapLength / 4f);
        int[,] terrainTypeGrid = new int[chunkCountX, chunkCountY];
        bool[,] waterChunkGrid = new bool[chunkCountX, chunkCountY];
        hasCityOrigin = false;
        detectedCityOriginMacro = Vector2Int.zero;
        int cityOriginSumX = 0;
        int cityOriginSumY = 0;
        int cityOriginCount = 0;

        for (int chunkX = 0; chunkX < chunkCountX; chunkX++)
        {
            for (int chunkY = 0; chunkY < chunkCountY; chunkY++)
            {
                int sampleX = GetTerrainSampleX(
                    chunkX * 4, sampleScale, terrainSample.GetLength(0), sampleRegionCountX);
                int sampleY = GetTerrainSampleY(
                    chunkY * 4, sampleScale, terrainSample.GetLength(1), sampleRegionCountY);
                terrainTypeGrid[chunkX, chunkY] = terrainSample[sampleX, sampleY];
                waterChunkGrid[chunkX, chunkY] = terrainTypeGrid[chunkX, chunkY] == 0;

                if (terrainTypeGrid[chunkX, chunkY] == 3)
                {
                    cityOriginSumX += chunkX;
                    cityOriginSumY += chunkY;
                    cityOriginCount++;
                }
            }
        }

        if (cityOriginCount > 0)
        {
            hasCityOrigin = true;
            detectedCityOriginMacro = new Vector2Int(
                Mathf.RoundToInt(cityOriginSumX / (float)cityOriginCount),
                Mathf.RoundToInt(cityOriginSumY / (float)cityOriginCount));
        }

        BuildOceanMask(waterChunkGrid, chunkCountX, chunkCountY);

        if (waterChunks.Count == 0)
        {
            Debug.LogWarning("No water terrain chunks are assigned. Assign waterTerrainChunks or riverChunk.");
        }
        if (landChunks.Count == 0)
        {
            Debug.LogWarning("No land terrain chunks are assigned. Assign landTerrainChunks, a biome on the seed, or defaultLandChunk.");
        }

        // The city dimensions are independent from the sample dimensions. Each
        // sample value covers terrainPpu tiles, split into adjacent 4x4 chunks.
        for (int x = 0; x < mapWidth; x += 4)
        {
            for (int y = 0; y < mapLength; y += 4)
            {
                int sampleX = GetTerrainSampleX(
                    x, sampleScale, terrainSample.GetLength(0), sampleRegionCountX);
                int sampleY = GetTerrainSampleY(
                    y, sampleScale, terrainSample.GetLength(1), sampleRegionCountY);
                int terrainType = terrainTypeGrid[x / 4, y / 4];
                bool isWater = waterChunkGrid[x / 4, y / 4];
                bool isCoastline = !isWater && IsCoastline(waterChunkGrid, x / 4, y / 4);
                StructureData terrainChunk;

                if (terrainType == 2)
                {
                    int roadMask = GetTerrainRoadMask(terrainTypeGrid, x / 4, y / 4);
                    terrainChunk = GetRoadChunkForMask(roadMask);
                }
                else if (terrainType == 6)
                {
                    terrainChunk = bridgeChunk;
                }
                else
                {
                    terrainChunk = SelectTerrainChunk(
                        terrainType,
                        isWater,
                        isCoastline,
                        sampleX,
                        sampleY,
                        waterChunks,
                        coastlineChunks,
                        landChunks);
                }

                if (isWater)
                {
                    ClaimGrid(x, y, 4, 4, CellType.River);
                    if (terrainChunk != null)
                    {
                        placementQueue.Add(new PlacementJob
                        {
                            data = terrainChunk,
                            position = new Vector3Int(x, y, 0),
                            clearWalkableLayer = true,
                            populateWalkableLayer = false
                        });
                    }
                }
                else if (terrainType == 2 || terrainType == 6)
                {
                    ClaimGrid(x, y, 4, 4, CellType.Road);
                    if (terrainChunk != null)
                    {
                        placementQueue.Add(new PlacementJob
                        {
                            data = terrainChunk,
                            position = new Vector3Int(x, y, 0),
                            clearWalkableLayer = false,
                            populateWalkableLayer = true
                        });
                    }
                }
                else if (terrainChunk != null)
                {
                    bool isMountain = terrainType == 5;
                    placementQueue.Add(new PlacementJob
                    {
                        data = terrainChunk,
                        position = new Vector3Int(x, y, 0),
                        clearWalkableLayer = isMountain,
                        populateWalkableLayer = !isMountain
                    });
                }
            }
        }
    }

    private int GetTerrainRoadMask(int[,] terrainTypeGrid, int chunkX, int chunkY)
    {
        int mask = 0;
        if (chunkX > 0 && IsRoadTerrainType(terrainTypeGrid[chunkX - 1, chunkY])) mask |= 1;
        if (chunkX + 1 < terrainTypeGrid.GetLength(0) && IsRoadTerrainType(terrainTypeGrid[chunkX + 1, chunkY])) mask |= 2;
        if (chunkY > 0 && IsRoadTerrainType(terrainTypeGrid[chunkX, chunkY - 1])) mask |= 4;
        if (chunkY + 1 < terrainTypeGrid.GetLength(1) && IsRoadTerrainType(terrainTypeGrid[chunkX, chunkY + 1])) mask |= 8;
        return mask;
    }

    private bool IsRoadTerrainType(int terrainType)
    {
        return terrainType == 2 || terrainType == 6;
    }

    private int GetTerrainSampleX(int tilePosition, int sampleScale, int sampleWidth, int sampleRegionCount)
    {
        int region = tilePosition / sampleScale;
        return Mathf.Min(
            Mathf.FloorToInt(region * sampleWidth / (float)sampleRegionCount),
            sampleWidth - 1);
    }

    private int GetTerrainSampleY(int tilePosition, int sampleScale, int sampleHeight, int sampleRegionCount)
    {
        int region = tilePosition / sampleScale;
        return Mathf.Min(
            Mathf.FloorToInt(region * sampleHeight / (float)sampleRegionCount),
            sampleHeight - 1);
    }

    private List<StructureData> GetLandTerrainChunks()
    {
        if (landTerrainChunks != null && landTerrainChunks.Count > 0)
        {
            return landTerrainChunks;
        }

        if (seedBiome != null && seedBiome.GroundComposition != null &&
            seedBiome.GroundComposition.tilePatterns != null &&
            seedBiome.GroundComposition.tilePatterns.Count > 0)
        {
            return seedBiome.GroundComposition.tilePatterns;
        }

        List<StructureData> fallback = new List<StructureData>();
        if (defaultLandChunk != null) fallback.Add(defaultLandChunk);

        if (fallback.Count == 0)
        {
            StructureData[] resourceChunks = Resources.LoadAll<StructureData>("StructureData/TerrainElements");
            foreach (StructureData resourceChunk in resourceChunks)
            {
                if (resourceChunk != null &&
                    resourceChunk.name.IndexOf("water", System.StringComparison.OrdinalIgnoreCase) < 0)
                {
                    fallback.Add(resourceChunk);
                }
            }
        }

        return fallback;
    }

    private List<StructureData> GetWaterTerrainChunks()
    {
        if (waterTerrainChunks != null && waterTerrainChunks.Count > 0)
        {
            return waterTerrainChunks;
        }

        List<StructureData> fallback = new List<StructureData>();
        if (riverChunk != null) fallback.Add(riverChunk);

        if (fallback.Count == 0)
        {
            StructureData resourceChunk = Resources.Load<StructureData>(
                "StructureData/TerrainElements/WaterChunk_Data");
            if (resourceChunk != null) fallback.Add(resourceChunk);
        }

        return fallback;
    }

    private List<StructureData> GetCoastlineTerrainChunks()
    {
        if (coastlineTerrainChunks != null && coastlineTerrainChunks.Count > 0)
        {
            return coastlineTerrainChunks;
        }

        List<StructureData> fallback = new List<StructureData>();
        StructureData resourceChunk = Resources.Load<StructureData>(
            "StructureData/TerrainElements/SandChunk_Data");
        if (resourceChunk != null) fallback.Add(resourceChunk);

        return fallback;
    }

    private StructureData SelectTerrainChunk(
        int terrainType,
        bool isWater,
        bool isCoastline,
        int sampleX,
        int sampleY,
        List<StructureData> waterChunks,
        List<StructureData> coastlineChunks,
        List<StructureData> landChunks)
    {
        List<StructureData> chunks;
        if (isWater)
        {
            chunks = waterChunks;
        }
        else if (isCoastline)
        {
            chunks = coastlineChunks;
        }
        else if (terrainType == 4 && farmTerrainChunks != null && farmTerrainChunks.Count > 0)
        {
            chunks = farmTerrainChunks;
        }
        else if (terrainType == 5 && mountainTerrainChunks != null && mountainTerrainChunks.Count > 0)
        {
            chunks = mountainTerrainChunks;
        }
        else if (terrainType == 3 && cityOriginTerrainChunks != null && cityOriginTerrainChunks.Count > 0)
        {
            chunks = cityOriginTerrainChunks;
        }
        else
        {
            chunks = landChunks;
        }

        if (chunks == null || chunks.Count == 0) return null;

        float noise = Mathf.PerlinNoise(
            (sampleX + terrainNoiseSeed) * terrainNoiseScale,
            (sampleY + terrainNoiseSeed) * terrainNoiseScale);
        int index = Mathf.Clamp(Mathf.FloorToInt(noise * chunks.Count), 0, chunks.Count - 1);
        return chunks[index];
    }

    private bool IsCoastline(bool[,] waterChunkGrid, int chunkX, int chunkY)
    {
        for (int offsetX = -1; offsetX <= 1; offsetX++)
        {
            for (int offsetY = -1; offsetY <= 1; offsetY++)
            {
                if (offsetX == 0 && offsetY == 0) continue;

                int neighborX = chunkX + offsetX;
                int neighborY = chunkY + offsetY;
                if (neighborX >= 0 && neighborX < waterChunkGrid.GetLength(0) &&
                    neighborY >= 0 && neighborY < waterChunkGrid.GetLength(1) &&
                    waterChunkGrid[neighborX, neighborY])
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Classifies large, non-river water bodies as major oceans and marks their adjacent coastline macro cells.
    /// </summary>
    private void BuildOceanMask(bool[,] waterChunkGrid, int chunkCountX, int chunkCountY)
    {
        oceanChunkGrid = new bool[chunkCountX, chunkCountY];
        oceanCoastlineChunkGrid = new bool[chunkCountX, chunkCountY];
        bool[,] visited = new bool[chunkCountX, chunkCountY];

        for (int sx = 0; sx < chunkCountX; sx++)
        {
            for (int sy = 0; sy < chunkCountY; sy++)
            {
                if (!waterChunkGrid[sx, sy] || visited[sx, sy]) continue;

                List<Vector2Int> component = new List<Vector2Int>();
                Queue<Vector2Int> queue = new Queue<Vector2Int>();
                visited[sx, sy] = true;
                queue.Enqueue(new Vector2Int(sx, sy));

                bool touchesBorder = false;
                bool has2x2Core = false;

                while (queue.Count > 0)
                {
                    Vector2Int cell = queue.Dequeue();
                    component.Add(cell);

                    if (cell.x == 0 || cell.y == 0 || cell.x == chunkCountX - 1 || cell.y == chunkCountY - 1)
                    {
                        touchesBorder = true;
                    }

                    if (!has2x2Core &&
                        cell.x + 1 < chunkCountX && cell.y + 1 < chunkCountY &&
                        waterChunkGrid[cell.x + 1, cell.y] &&
                        waterChunkGrid[cell.x, cell.y + 1] &&
                        waterChunkGrid[cell.x + 1, cell.y + 1])
                    {
                        has2x2Core = true;
                    }

                    foreach (Vector2Int dir in CardinalDirs)
                    {
                        int nx = cell.x + dir.x;
                        int ny = cell.y + dir.y;
                        if (nx < 0 || ny < 0 || nx >= chunkCountX || ny >= chunkCountY) continue;
                        if (!waterChunkGrid[nx, ny] || visited[nx, ny]) continue;

                        visited[nx, ny] = true;
                        queue.Enqueue(new Vector2Int(nx, ny));
                    }
                }

                // A major ocean must be large enough and either reach the map edge or have deep 2x2 water.
                if (component.Count >= minOceanMacroCells && (touchesBorder || has2x2Core))
                {
                    foreach (Vector2Int cell in component)
                    {
                        oceanChunkGrid[cell.x, cell.y] = true;
                    }
                }
            }
        }

        for (int x = 0; x < chunkCountX; x++)
        {
            for (int y = 0; y < chunkCountY; y++)
            {
                if (waterChunkGrid[x, y]) continue;
                foreach (Vector2Int dir in CardinalDirs)
                {
                    int nx = x + dir.x;
                    int ny = y + dir.y;
                    if (nx >= 0 && ny >= 0 && nx < chunkCountX && ny < chunkCountY && oceanChunkGrid[nx, ny])
                    {
                        oceanCoastlineChunkGrid[x, y] = true;
                        break;
                    }
                }
            }
        }
    }

    /// <summary>
    /// If the city overlaps a major ocean coastline, connects the city road network to the shore
    /// and extends a walkable dock made of road chunks out into the ocean.
    /// </summary>
    private void GenerateCoastalDocks()
    {
        if (oceanChunkGrid == null || oceanCoastlineChunkGrid == null) return;
        if (roadChunk == null && (roadChunksByMask == null || roadChunksByMask.Length == 0)) return;

        int macroWidth = oceanChunkGrid.GetLength(0);
        int macroHeight = oceanChunkGrid.GetLength(1);
        GetCityBounds(out int minX, out int maxX, out int minY, out int maxY);

        int cityMacroMinX = Mathf.Max(0, minX / 4 - 1);
        int cityMacroMaxX = Mathf.Min(macroWidth - 1, maxX / 4 + 1);
        int cityMacroMinY = Mathf.Max(0, minY / 4 - 1);
        int cityMacroMaxY = Mathf.Min(macroHeight - 1, maxY / 4 + 1);

        // Collect all road/plaza macro cells in the city so we can connect the dock to the nearest one.
        List<Vector2Int> cityRoads = new List<Vector2Int>();
        for (int mx = 0; mx < macroWidth; mx++)
        {
            for (int my = 0; my < macroHeight; my++)
            {
                int tx = mx * 4;
                int ty = my * 4;
                if (IsInBounds(tx, ty) && (cityGrid[tx, ty] == CellType.Road || cityGrid[tx, ty] == CellType.Plaza))
                {
                    cityRoads.Add(new Vector2Int(mx, my));
                }
            }
        }

        // Find the best coastal macro cell overlapping the city that faces an ocean macro cell.
        Vector2Int? bestShore = null;
        Vector2Int bestSeaDir = Vector2Int.zero;
        int bestDistToRoad = int.MaxValue;

        for (int mx = cityMacroMinX; mx <= cityMacroMaxX; mx++)
        {
            for (int my = cityMacroMinY; my <= cityMacroMaxY; my++)
            {
                if (!oceanCoastlineChunkGrid[mx, my]) continue;

                foreach (Vector2Int dir in CardinalDirs)
                {
                    int seaX = mx + dir.x;
                    int seaY = my + dir.y;
                    if (seaX < 0 || seaY < 0 || seaX >= macroWidth || seaY >= macroHeight) continue;
                    if (!oceanChunkGrid[seaX, seaY]) continue;

                    int dist = int.MaxValue;
                    foreach (Vector2Int road in cityRoads)
                    {
                        int d = Mathf.Abs(road.x - mx) + Mathf.Abs(road.y - my);
                        if (d < dist) dist = d;
                    }
                    if (cityRoads.Count == 0) dist = 0;

                    if (dist < bestDistToRoad)
                    {
                        bestDistToRoad = dist;
                        bestShore = new Vector2Int(mx, my);
                        bestSeaDir = dir;
                    }
                }
            }
        }

        if (!bestShore.HasValue) return;

        Vector2Int shore = bestShore.Value;
        bool[,] dockMaskGrid = new bool[macroWidth, macroHeight];
        List<Vector2Int> dockCells = new List<Vector2Int>();

        // Connect shore cell to nearest city road macro cell
        if (cityRoads.Count > 0)
        {
            Vector2Int nearestRoad = cityRoads[0];
            int minDist = int.MaxValue;
            foreach (Vector2Int road in cityRoads)
            {
                int d = Mathf.Abs(road.x - shore.x) + Mathf.Abs(road.y - shore.y);
                if (d < minDist)
                {
                    minDist = d;
                    nearestRoad = road;
                }
            }

            int cx = nearestRoad.x;
            int cy = nearestRoad.y;
            while (cx != shore.x || cy != shore.y)
            {
                if (cx != shore.x) cx += shore.x > cx ? 1 : -1;
                else if (cy != shore.y) cy += shore.y > cy ? 1 : -1;

                dockMaskGrid[cx, cy] = true;
                dockCells.Add(new Vector2Int(cx, cy));
            }
        }
        else
        {
            dockMaskGrid[shore.x, shore.y] = true;
            dockCells.Add(shore);
        }

        // Extend the dock pier out into the ocean
        Vector2Int pierTip = shore;
        for (int step = 1; step <= dockLengthMacroCells; step++)
        {
            int px = shore.x + bestSeaDir.x * step;
            int py = shore.y + bestSeaDir.y * step;
            if (px < 0 || py < 0 || px >= macroWidth || py >= macroHeight) break;
            if (!oceanChunkGrid[px, py]) break;

            dockMaskGrid[px, py] = true;
            dockCells.Add(new Vector2Int(px, py));
            pierTip = new Vector2Int(px, py);
        }

        // Optional T-head at the end of the dock pier
        if (dockHasTHead && pierTip != shore)
        {
            Vector2Int perp = new Vector2Int(-bestSeaDir.y, bestSeaDir.x);
            foreach (int sign in new[] { -1, 1 })
            {
                int hx = pierTip.x + perp.x * sign;
                int hy = pierTip.y + perp.y * sign;
                if (hx >= 0 && hy >= 0 && hx < macroWidth && hy < macroHeight && oceanChunkGrid[hx, hy])
                {
                    dockMaskGrid[hx, hy] = true;
                    dockCells.Add(new Vector2Int(hx, hy));
                }
            }
        }

        foreach (Vector2Int cell in dockCells)
        {
            int tileX = cell.x * 4;
            int tileY = cell.y * 4;
            if (!IsInBounds(tileX, tileY)) continue;

            int mask = GetRoadNeighborMask(dockMaskGrid, dockMaskGrid, cell.x, cell.y);
            StructureData dockRoad = GetRoadChunkForMask(mask);
            if (dockRoad == null) dockRoad = roadChunk;
            MarkGridAndQueue(tileX, tileY, 4, 4, CellType.Road, dockRoad);
        }
    }

    private void ClaimGrid(int startX, int startY, int width, int height, CellType type)
    {
        if (startX < 0 || startY < 0 || startX + width > mapWidth || startY + height > mapLength) return;

        for (int x = startX; x < startX + width; x++)
        {
            for (int y = startY; y < startY + height; y++)
            {
                cityGrid[x, y] = type;
            }
        }
    }

    /// <summary>
    /// Computes the active city bounds for this generation pass, centered on the detected city origin when present.
    /// </summary>
    private void ComputeActiveCityBounds(BattleMapSeedData seedData)
    {
        int maximumX = Mathf.Max(8, mapWidth - (mapWidth % 4));
        int maximumY = Mathf.Max(8, mapLength - (mapLength % 4));

        int targetWidth;
        int targetHeight;
        int mapScale = Mathf.Max(1, mapWidth / 64);
        if (seedData != null && seedData.HasCityData)
        {
            // Scale footprint from developmentLevel: 0=16, 1=20, 2=24, 3=28, 4=32, 5=36 (scaled by map size)
            int baseSize = 16 + Mathf.Clamp(seedData.CityDevelopmentLevel, 0, 5) * 4;
            int scaledSize = baseSize * mapScale;
            targetWidth = Mathf.Clamp(scaledSize, 12, maximumX);
            targetHeight = Mathf.Clamp(scaledSize, 12, maximumY);
        }
        else
        {
            int rawWidth = Mathf.Max(12, cityMaxX - cityMinX);
            int rawHeight = Mathf.Max(12, cityMaxY - cityMinY);
            if (rawWidth < 16 * mapScale) rawWidth = 24 * mapScale;
            if (rawHeight < 16 * mapScale) rawHeight = 24 * mapScale;
            targetWidth = Mathf.Clamp(rawWidth - (rawWidth % 4), 12, maximumX);
            targetHeight = Mathf.Clamp(rawHeight - (rawHeight % 4), 12, maximumY);
        }

        if (hasCityOrigin)
        {
            int originTileX = detectedCityOriginMacro.x * 4 + 2;
            int originTileY = detectedCityOriginMacro.y * 4 + 2;
            int halfW = ((targetWidth / 2) / 4) * 4;
            int halfH = ((targetHeight / 2) / 4) * 4;

            int rawMinX = ((originTileX - halfW) / 4) * 4;
            int rawMinY = ((originTileY - halfH) / 4) * 4;

            activeCityMinX = Mathf.Clamp(rawMinX, 0, Mathf.Max(0, maximumX - targetWidth));
            activeCityMaxX = activeCityMinX + targetWidth;
            activeCityMinY = Mathf.Clamp(rawMinY, 0, Mathf.Max(0, maximumY - targetHeight));
            activeCityMaxY = activeCityMinY + targetHeight;
        }
        else
        {
            int clampedMinX = Mathf.Clamp(cityMinX - cityMinX % 4, 0, Mathf.Max(0, maximumX - 4));
            int clampedMaxX = Mathf.Clamp(cityMaxX - cityMaxX % 4, clampedMinX + 4, maximumX);
            int clampedMinY = Mathf.Clamp(cityMinY - cityMinY % 4, 0, Mathf.Max(0, maximumY - 4));
            int clampedMaxY = Mathf.Clamp(cityMaxY - cityMaxY % 4, clampedMinY + 4, maximumY);

            activeCityMinX = clampedMinX;
            activeCityMaxX = clampedMaxX;
            activeCityMinY = clampedMinY;
            activeCityMaxY = clampedMaxY;
        }
    }

    private bool ShouldBuildWalls(BattleMapSeedData seedData)
    {
        if (!walledCity) return false;
        if (seedData != null && seedData.HasWallInfrastructure) return true;
        if (seedData != null && seedData.HasCityData)
        {
            return seedData.CityDevelopmentLevel >= 2;
        }
        return true;
    }

    private void GetCityBounds(out int minX, out int maxX, out int minY, out int maxY)
    {
        minX = activeCityMinX;
        maxX = activeCityMaxX;
        minY = activeCityMinY;
        maxY = activeCityMaxY;
    }

    private void GenerateWallsAndGates()
    {
        GetCityBounds(out int minX, out int maxX, out int minY, out int maxY);

        int minMacroX = minX / 4;
        int maxMacroX = maxX / 4;
        int minMacroY = minY / 4;
        int maxMacroY = maxY / 4;

        //Find the midpoints for the gates (must remain snapped to 4x4)
        int midX = ((minMacroX + maxMacroX) / 2) * 4;
        int midY = ((minMacroY + maxMacroY) / 2) * 4;

        if (roundedWalls && (maxX - minX) >= 16 && (maxY - minY) >= 16)
        {
            GenerateRoundedWallsAndGates(minX, maxX, minY, maxY, midX, midY);
            return;
        }

        //Generate the Offset Arrays for the dynamic bastions/outcroppings
        int[] topOffsets = new int[maxX - minX + 1];
        int[] bottomOffsets = new int[maxX - minX + 1];
        int[] leftOffsets = new int[maxY - minY + 1];
        int[] rightOffsets = new int[maxY - minY + 1];

        if (enableOutcroppings)
        {
            for (int i = 0; i < numOutcroppings; i++)
            {
                int side = Random.Range(0, 4); // 0=Bottom, 1=Top, 2=Left, 3=Right
                int availableMargin = side == 0 ? minY : side == 1 ? (mapLength - 1 - maxY) : side == 2 ? minX : (mapWidth - 1 - maxX);
                if (availableMargin < minOutcroppingDepth) continue;

                int clampedMaxDepth = Mathf.Min(maxOutcroppingDepth, availableMargin);
                int length = Random.Range(minOutcroppingLength, maxOutcroppingLength + 1);
                int depth = Random.Range(minOutcroppingDepth, clampedMaxDepth + 1);

                int arrayLen = (side == 0 || side == 1) ? bottomOffsets.Length : leftOffsets.Length;

                // Keep 4 tiles clear from the corners to prevent weird overlaps
                if (arrayLen - length - 4 <= 4) continue; // Array too small for this feature
                int startIdx = Random.Range(4, arrayLen - length - 4);

                // Protect the gatehouses! (Give them a 2 tile buffer)
                int gateStart = (side == 0 || side == 1) ? midX - minX : midY - minY;
                int gateEnd = gateStart + 4;
                if (startIdx < gateEnd + 2 && startIdx + length > gateStart - 2) continue;

                // Apply the depth offset to the array
                int[] targetArray = side == 0 ? bottomOffsets : side == 1 ? topOffsets : side == 2 ? leftOffsets : rightOffsets;
                for (int j = startIdx; j < startIdx + length; j++)
                {
                    targetArray[j] = Mathf.Max(targetArray[j], depth);
                }
            }
        }

        // bottom wall
        int southGateStartX = midX + gatehouseOffset.x;
        int southGateEndX = southGateStartX + 4;
        int southGateY = minY + gatehouseOffset.y;
        int prevY_Bottom = minY - bottomOffsets[0];
        for (int x = minX; x <= maxX; x++)
        {
            int currentY = minY - bottomOffsets[x - minX];

            if (x >= southGateStartX && x <= southGateEndX)
            {
                if (x == southGateStartX) PlaceGatehouse(midX, minY, gatehouseChunk, gatehouseOffset);
                prevY_Bottom = southGateY;
                continue;
            }

            if (x == southGateStartX - 1 || x == southGateEndX + 1)
            {
                currentY = southGateY;
            }

            // Draw vertical 90-degree connecting walls if the offset changed
            if (currentY < prevY_Bottom)
            {
                // Stepped outward (down)
                for (int stepY = prevY_Bottom - 1; stepY >= currentY; stepY--)
                    TryPlaceWallSegment(x - 1, stepY);
            }
            else if (currentY > prevY_Bottom)
            {
                // Stepped inward (up)
                for (int stepY = prevY_Bottom; stepY < currentY; stepY++)
                    TryPlaceWallSegment(x, stepY);
            }

            // Draw horizontal wall segment
            TryPlaceWallSegment(x, currentY);
            prevY_Bottom = currentY;
        }

        // top wall
        int northGateStartX = midX + gatehouseOffset.x;
        int northGateEndX = northGateStartX + 4;
        int northGateY = maxY + gatehouseOffset.y;
        int prevY_Top = maxY + topOffsets[0];
        for (int x = minX; x <= maxX; x++)
        {
            int currentY = maxY + topOffsets[x - minX];

            if (x >= northGateStartX && x <= northGateEndX)
            {
                if (x == northGateStartX) PlaceGatehouse(midX, maxY, gatehouseChunk, gatehouseOffset);
                prevY_Top = northGateY;
                continue;
            }

            if (x == northGateStartX - 1 || x == northGateEndX + 1)
            {
                currentY = northGateY;
            }

            if (currentY > prevY_Top)
            {
                for (int stepY = prevY_Top + 1; stepY <= currentY; stepY++)
                    TryPlaceWallSegment(x - 1, stepY);
            }
            else if (currentY < prevY_Top)
            {
                for (int stepY = prevY_Top; stepY > currentY; stepY--)
                    TryPlaceWallSegment(x, stepY);
            }

            TryPlaceWallSegment(x, currentY);
            prevY_Top = currentY;
        }

        //left wall
        StructureData sideGate = invertedGatehouseChunk != null ? invertedGatehouseChunk : gatehouseChunk;
        int westGateStartY = midY + invertedGatehouseOffset.y;
        int westGateEndY = westGateStartY + 4;
        int westGateX = minX + invertedGatehouseOffset.x;
        int prevX_Left = minX; // Safe to start at minX because corners are protected from offsets
        for (int y = minY + 1; y < maxY; y++) // Start at +1 to avoid corner overlap
        {
            int currentX = minX - leftOffsets[y - minY];

            if (y >= westGateStartY && y <= westGateEndY)
            {
                if (y == westGateStartY) PlaceGatehouse(minX, midY, sideGate, invertedGatehouseOffset);
                prevX_Left = westGateX;
                continue;
            }

            if (y == westGateStartY - 1 || y == westGateEndY + 1)
            {
                currentX = westGateX;
            }

            if (currentX < prevX_Left)
            {
                for (int stepX = prevX_Left - 1; stepX >= currentX; stepX--)
                    TryPlaceWallSegment(stepX, y - 1);
            }
            else if (currentX > prevX_Left)
            {
                for (int stepX = prevX_Left; stepX < currentX; stepX++)
                    TryPlaceWallSegment(stepX, y);
            }

            TryPlaceWallSegment(currentX, y);
            prevX_Left = currentX;
        }

        //right wall
        int eastGateStartY = midY + invertedGatehouseOffset.y;
        int eastGateEndY = eastGateStartY + 4;
        int eastGateX = maxX + invertedGatehouseOffset.x;
        int prevX_Right = maxX;
        for (int y = minY + 1; y < maxY; y++)
        {
            int currentX = maxX + rightOffsets[y - minY];

            if (y >= eastGateStartY && y <= eastGateEndY)
            {
                if (y == eastGateStartY) PlaceGatehouse(maxX, midY, sideGate, invertedGatehouseOffset);
                prevX_Right = eastGateX;
                continue;
            }

            if (y == eastGateStartY - 1 || y == eastGateEndY + 1)
            {
                currentX = eastGateX;
            }

            if (currentX > prevX_Right)
            {
                for (int stepX = prevX_Right + 1; stepX <= currentX; stepX++)
                    TryPlaceWallSegment(stepX, y - 1);
            }
            else if (currentX < prevX_Right)
            {
                for (int stepX = prevX_Right; stepX > currentX; stepX--)
                    TryPlaceWallSegment(stepX, y);
            }

            TryPlaceWallSegment(currentX, y);
            prevX_Right = currentX;
        }

        GenerateWallTowers(minX, maxX, minY, maxY, midX, midY);
    }

    private StructureData ResolveWallChunk()
    {
        if (!woodenWalls)
        {
            return wallChunk;
        }

        if (woodenWallChunk == null)
        {
            woodenWallChunk = Resources.Load<StructureData>("StructureData/pallisadewall_Data");
        }

        return woodenWallChunk != null ? woodenWallChunk : wallChunk;
    }

    private void TryPlaceWallSegment(int x, int y)
    {
        if (!IsInBounds(x, y)) return;
        if (cityGrid[x, y] != CellType.River)
        {
            StructureData activeWall = ResolveWallChunk();
            MarkGridAndQueue(x, y, 1, 1, CellType.Wall, activeWall);
            if (woodenWalls)
            {
                EnsureWheatFireManager()?.RegisterWoodenWallPlot(new Vector2Int(x, y), activeWall);
            }
        }
    }

    private void PlaceGatehouse(int gridX, int gridY, StructureData gateData, Vector2Int offset)
    {
        if (gateData == null) return;
        if (!IsInBounds(gridX, gridY) || !IsInBounds(gridX + 3, gridY + 3)) return;
        if (IsAreaOnSea(gridX, gridY, 4, 4)) return;

        ClaimGrid(gridX, gridY, 4, 4, CellType.Gate);
        int placeX = Mathf.Clamp(gridX + offset.x, 0, Mathf.Max(0, mapWidth - 1));
        int placeY = Mathf.Clamp(gridY + offset.y, 0, Mathf.Max(0, mapLength - 1));
        placementQueue.Add(new PlacementJob
        {
            data = gateData,
            position = new Vector3Int(placeX, placeY, 0),
            clearWalkableLayer = false,
            populateWalkableLayer = false
        });
    }

    private bool IsMacroCellSea(int macroX, int macroY)
    {
        if (oceanChunkGrid == null) return false;
        if (macroX < 0 || macroY < 0 || macroX >= oceanChunkGrid.GetLength(0) || macroY >= oceanChunkGrid.GetLength(1))
        {
            return false;
        }
        return oceanChunkGrid[macroX, macroY];
    }

    private bool IsAreaOnSea(int startX, int startY, int width, int height)
    {
        if (oceanChunkGrid == null) return false;

        int minMacroX = Mathf.Max(0, startX / 4);
        int maxMacroX = Mathf.Min(oceanChunkGrid.GetLength(0) - 1, (startX + width - 1) / 4);
        int minMacroY = Mathf.Max(0, startY / 4);
        int maxMacroY = Mathf.Min(oceanChunkGrid.GetLength(1) - 1, (startY + height - 1) / 4);

        for (int mx = minMacroX; mx <= maxMacroX; mx++)
        {
            for (int my = minMacroY; my <= maxMacroY; my++)
            {
                if (oceanChunkGrid[mx, my]) return true;
            }
        }
        return false;
    }

    private void GenerateRoundedWallsAndGates(int minX, int maxX, int minY, int maxY, int midX, int midY)
    {
        // Place the 4 cardinal gatehouses at the exact midpoints where main roads enter.
        PlaceGatehouse(midX, minY, gatehouseChunk, gatehouseOffset);
        PlaceGatehouse(midX, maxY, gatehouseChunk, gatehouseOffset);
        StructureData sideGate = invertedGatehouseChunk != null ? invertedGatehouseChunk : gatehouseChunk;
        PlaceGatehouse(minX, midY, sideGate, invertedGatehouseOffset);
        PlaceGatehouse(maxX, midY, sideGate, invertedGatehouseOffset);

        float centerX = (minX + maxX) * 0.5f + 1.5f;
        float centerY = (minY + maxY) * 0.5f + 1.5f;
        float radiusX = (maxX - minX) * 0.5f;
        float radiusY = (maxY - minY) * 0.5f;

        int perimeterSteps = Mathf.Max(360, ((maxX - minX) + (maxY - minY)) * 4);
        Vector2Int? prevPoint = null;
        List<Vector2Int> towerCandidates = new List<Vector2Int>();

        for (int i = 0; i <= perimeterSteps; i++)
        {
            float theta = (i / (float)perimeterSteps) * Mathf.PI * 2f;
            Vector2 dir = EvaluateRoundedWallPoint(theta, radiusX, radiusY);
            int wx = Mathf.Clamp(Mathf.RoundToInt(centerX + dir.x), 0, mapWidth - 1);
            int wy = Mathf.Clamp(Mathf.RoundToInt(centerY + dir.y), 0, mapLength - 1);
            Vector2Int pt = new Vector2Int(wx, wy);

            if (prevPoint.HasValue)
            {
                DrawConnectedWallLine(prevPoint.Value, pt, minX, maxX, minY, maxY, midX, midY);
            }

            if (!IsNearGatehouse(wx, wy, minX, maxX, minY, maxY, midX, midY, 4))
            {
                towerCandidates.Add(pt);
            }

            prevPoint = pt;
        }

        ConnectRoundedWallsToGatehouses(minX, maxX, minY, maxY, midX, midY);

        if (towerChunk != null && towerCandidates.Count > 0)
        {
            int spacing = Mathf.Max(8, towerSpacing);
            List<Vector2Int> placedTowers = new List<Vector2Int>();
            foreach (Vector2Int candidate in towerCandidates)
            {
                int tx = candidate.x - 1;
                int ty = candidate.y - 1;
                if (!IsInBounds(tx, ty) || !IsInBounds(tx + 3, ty + 3)) continue;

                bool tooClose = false;
                foreach (Vector2Int existing in placedTowers)
                {
                    if (Vector2Int.Distance(existing, candidate) < spacing)
                    {
                        tooClose = true;
                        break;
                    }
                }
                if (tooClose) continue;

                if (CanPlaceTowerOnRoundedWall(tx, ty))
                {
                    MarkGridAndQueue(tx, ty, 4, 4, CellType.Tower, towerChunk);
                    placedTowers.Add(candidate);
                }
            }
        }
    }

    private Vector2 EvaluateRoundedWallPoint(float theta, float radiusX, float radiusY)
    {
        float cos = Mathf.Cos(theta);
        float sin = Mathf.Sin(theta);

        // Superellipse exponent: p=2 is a pure ellipse, higher p approaches a rectangle.
        float p = Mathf.Lerp(10f, 2.0f, wallRoundness);
        float absCos = Mathf.Abs(cos);
        float absSin = Mathf.Abs(sin);
        float superDenom = Mathf.Pow(Mathf.Pow(absCos, p) + Mathf.Pow(absSin, p), 1f / p);
        float rNorm = superDenom > 0.0001f ? 1f / superDenom : 1f;

        // Smooth Perlin wobble that fades to 0 at the 4 cardinal gates (sin^2(2*theta) == 0 at 0, 90, 180, 270 deg).
        float gateMask = Mathf.Sin(2f * theta);
        gateMask *= gateMask;
        float noise = Mathf.PerlinNoise(cos * 1.8f + wallNoiseSeedX, sin * 1.8f + wallNoiseSeedY) - 0.5f;
        float wobble = noise * 2f * wallOrganicWobble * gateMask;

        return new Vector2(
            cos * (radiusX * rNorm + wobble),
            sin * (radiusY * rNorm + wobble));
    }

    private void DrawConnectedWallLine(Vector2Int a, Vector2Int b, int minX, int maxX, int minY, int maxY, int midX, int midY)
    {
        int x = a.x;
        int y = a.y;
        int dx = Mathf.Abs(b.x - a.x);
        int dy = Mathf.Abs(b.y - a.y);
        int sx = a.x < b.x ? 1 : -1;
        int sy = a.y < b.y ? 1 : -1;
        int err = dx - dy;

        while (true)
        {
            if (!IsNearGatehouse(x, y, minX, maxX, minY, maxY, midX, midY, 0))
            {
                TryPlaceWallSegment(x, y);
            }

            if (x == b.x && y == b.y) break;
            int e2 = 2 * err;
            if (e2 > -dy)
            {
                err -= dy;
                x += sx;
                // Add orthogonal step to prevent diagonal gaps in the wall
                if (!IsNearGatehouse(x, y - (e2 < dx ? 0 : 0), minX, maxX, minY, maxY, midX, midY, 0))
                {
                    TryPlaceWallSegment(x, y);
                }
            }
            if (e2 < dx)
            {
                err += dx;
                y += sy;
            }
        }
    }

    private void ConnectRoundedWallsToGatehouses(int minX, int maxX, int minY, int maxY, int midX, int midY)
    {
        int southGateX = midX + gatehouseOffset.x;
        int southGateY = minY + gatehouseOffset.y;
        ConnectWallToGatehouseEndpoint(new Vector2Int(southGateX - 1, southGateY), Vector2Int.left, minX, maxX, minY, maxY, midX, midY);
        ConnectWallToGatehouseEndpoint(new Vector2Int(southGateX + 5, southGateY), Vector2Int.right, minX, maxX, minY, maxY, midX, midY);

        int northGateX = midX + gatehouseOffset.x;
        int northGateY = maxY + gatehouseOffset.y;
        ConnectWallToGatehouseEndpoint(new Vector2Int(northGateX - 1, northGateY), Vector2Int.left, minX, maxX, minY, maxY, midX, midY);
        ConnectWallToGatehouseEndpoint(new Vector2Int(northGateX + 5, northGateY), Vector2Int.right, minX, maxX, minY, maxY, midX, midY);

        int westGateX = minX + invertedGatehouseOffset.x;
        int westGateY = midY + invertedGatehouseOffset.y;
        ConnectWallToGatehouseEndpoint(new Vector2Int(westGateX, westGateY - 1), Vector2Int.down, minX, maxX, minY, maxY, midX, midY);
        ConnectWallToGatehouseEndpoint(new Vector2Int(westGateX, westGateY + 5), Vector2Int.up, minX, maxX, minY, maxY, midX, midY);

        int eastGateX = maxX + invertedGatehouseOffset.x;
        int eastGateY = midY + invertedGatehouseOffset.y;
        ConnectWallToGatehouseEndpoint(new Vector2Int(eastGateX, eastGateY - 1), Vector2Int.down, minX, maxX, minY, maxY, midX, midY);
        ConnectWallToGatehouseEndpoint(new Vector2Int(eastGateX, eastGateY + 5), Vector2Int.up, minX, maxX, minY, maxY, midX, midY);
    }

    private void ConnectWallToGatehouseEndpoint(
        Vector2Int endpoint,
        Vector2Int outwardDir,
        int minX, int maxX, int minY, int maxY, int midX, int midY)
    {
        if (!IsInBounds(endpoint.x, endpoint.y)) return;

        const int maxSearchRadius = 10;
        Vector2Int? bestTarget = null;
        int bestDist = int.MaxValue;

        for (int dx = -maxSearchRadius; dx <= maxSearchRadius; dx++)
        {
            if (dx * outwardDir.x < 0) continue;
            for (int dy = -maxSearchRadius; dy <= maxSearchRadius; dy++)
            {
                if (dy * outwardDir.y < 0) continue;
                int dist = Mathf.Abs(dx) + Mathf.Abs(dy);
                if (dist > maxSearchRadius || dist >= bestDist) continue;

                int tx = endpoint.x + dx;
                int ty = endpoint.y + dy;
                if (!IsInBounds(tx, ty)) continue;
                if (cityGrid[tx, ty] == CellType.Wall)
                {
                    bestDist = dist;
                    bestTarget = new Vector2Int(tx, ty);
                }
            }
        }

        if (!bestTarget.HasValue) return;

        Vector2Int target = bestTarget.Value;
        int cx = endpoint.x;
        int cy = endpoint.y;

        if (!IsNearGatehouse(cx, cy, minX, maxX, minY, maxY, midX, midY, 0))
        {
            TryPlaceWallSegment(cx, cy);
        }

        // Step outward first so we clear the gatehouse footprint, then step perpendicularly to meet the wall.
        if (outwardDir.x != 0)
        {
            while (cx != target.x)
            {
                cx += cx < target.x ? 1 : -1;
                if (!IsNearGatehouse(cx, cy, minX, maxX, minY, maxY, midX, midY, 0))
                {
                    TryPlaceWallSegment(cx, cy);
                }
            }
            while (cy != target.y)
            {
                cy += cy < target.y ? 1 : -1;
                if (!IsNearGatehouse(cx, cy, minX, maxX, minY, maxY, midX, midY, 0))
                {
                    TryPlaceWallSegment(cx, cy);
                }
            }
        }
        else
        {
            while (cy != target.y)
            {
                cy += cy < target.y ? 1 : -1;
                if (!IsNearGatehouse(cx, cy, minX, maxX, minY, maxY, midX, midY, 0))
                {
                    TryPlaceWallSegment(cx, cy);
                }
            }
            while (cx != target.x)
            {
                cx += cx < target.x ? 1 : -1;
                if (!IsNearGatehouse(cx, cy, minX, maxX, minY, maxY, midX, midY, 0))
                {
                    TryPlaceWallSegment(cx, cy);
                }
            }
        }
    }

    private bool IsNearGatehouse(int x, int y, int minX, int maxX, int minY, int maxY, int midX, int midY, int pad)
    {
        int southMinX = Mathf.Min(midX, midX + gatehouseOffset.x);
        int southMaxX = Mathf.Max(midX + 3, midX + gatehouseOffset.x + 4);
        int southMinY = Mathf.Min(minY, minY + gatehouseOffset.y);
        int southMaxY = Mathf.Max(minY + 3, minY + gatehouseOffset.y);
        bool south = x >= southMinX - pad && x <= southMaxX + pad && y >= southMinY - pad && y <= southMaxY + pad;

        int northMinY = Mathf.Min(maxY, maxY + gatehouseOffset.y);
        int northMaxY = Mathf.Max(maxY + 3, maxY + gatehouseOffset.y);
        bool north = x >= southMinX - pad && x <= southMaxX + pad && y >= northMinY - pad && y <= northMaxY + pad;

        int westMinX = Mathf.Min(minX, minX + invertedGatehouseOffset.x);
        int westMaxX = Mathf.Max(minX + 3, minX + invertedGatehouseOffset.x);
        int westMinY = Mathf.Min(midY, midY + invertedGatehouseOffset.y);
        int westMaxY = Mathf.Max(midY + 3, midY + invertedGatehouseOffset.y + 4);
        bool west = x >= westMinX - pad && x <= westMaxX + pad && y >= westMinY - pad && y <= westMaxY + pad;

        int eastMinX = Mathf.Min(maxX, maxX + invertedGatehouseOffset.x);
        int eastMaxX = Mathf.Max(maxX + 3, maxX + invertedGatehouseOffset.x);
        bool east = x >= eastMinX - pad && x <= eastMaxX + pad && y >= westMinY - pad && y <= westMaxY + pad;

        return south || north || west || east;
    }

    private bool CanPlaceTowerOnRoundedWall(int startX, int startY)
    {
        for (int x = startX; x < startX + 4; x++)
        {
            for (int y = startY; y < startY + 4; y++)
            {
                if (!IsInBounds(x, y)) return false;
                CellType c = cityGrid[x, y];
                if (c == CellType.River || c == CellType.Gate || c == CellType.Road || c == CellType.Building || c == CellType.Tower)
                {
                    return false;
                }
            }
        }
        return true;
    }

    private bool IsInsideCityPerimeter(int x, int y, float inset = 0f)
    {
        GetCityBounds(out int minX, out int maxX, out int minY, out int maxY);
        if (!roundedWalls || (maxX - minX) < 16 || (maxY - minY) < 16)
        {
            return x >= minX + inset && x <= maxX - inset && y >= minY + inset && y <= maxY - inset;
        }

        float centerX = (minX + maxX) * 0.5f + 1.5f;
        float centerY = (minY + maxY) * 0.5f + 1.5f;
        float dx = x - centerX;
        float dy = y - centerY;
        float theta = Mathf.Atan2(dy, dx);
        float radiusX = Mathf.Max(2f, (maxX - minX) * 0.5f - inset);
        float radiusY = Mathf.Max(2f, (maxY - minY) * 0.5f - inset);
        Vector2 boundary = EvaluateRoundedWallPoint(theta, radiusX, radiusY);

        return (dx * dx + dy * dy) <= (boundary.x * boundary.x + boundary.y * boundary.y);
    }

    private bool IsAreaInsideCityPerimeter(int startX, int startY, int width, int height, float inset = 2f)
    {
        return IsInsideCityPerimeter(startX, startY, inset) &&
               IsInsideCityPerimeter(startX + width - 1, startY, inset) &&
               IsInsideCityPerimeter(startX, startY + height - 1, inset) &&
               IsInsideCityPerimeter(startX + width - 1, startY + height - 1, inset);
    }

    private bool IsInBounds(int x, int y)
    {
        return x >= 0 && y >= 0 && x < mapWidth && y < mapLength;
    }

    private void GenerateWallTowers(int minX, int maxX, int minY, int maxY, int midX, int midY)
    {
        if (towerChunk == null) return;

        int spacing = Mathf.Max(4, towerSpacing);
        spacing -= spacing % 4;
        if (spacing < 4) spacing = 4;

        PlaceTower(minX, minY);
        PlaceTower(maxX, minY);
        PlaceTower(minX, maxY);
        PlaceTower(maxX, maxY);

        if (!enableIncrementalTowers) return;

        for (int x = minX + spacing; x < maxX; x += spacing)
        {
            if (x >= midX && x < midX + 4) continue;
            PlaceTower(x, minY);
            PlaceTower(x, maxY);
        }

        for (int y = minY + spacing; y < maxY; y += spacing)
        {
            if (y >= midY && y < midY + 4) continue;
            PlaceTower(minX, y);
            PlaceTower(maxX, y);
        }
    }

    private void PlaceTower(int startX, int startY)
    {
        if (towerChunk == null) return;

        for (int x = startX; x < startX + 4; x++)
        {
            for (int y = startY; y < startY + 4; y++)
            {
                if (x < 0 || y < 0 || x >= mapWidth || y >= mapLength) return;

                if (cityGrid[x, y] == CellType.River || cityGrid[x, y] == CellType.Gate || cityGrid[x, y] == CellType.Road || cityGrid[x, y] == CellType.Building || cityGrid[x, y] == CellType.Tower)
                {
                    return;
                }
            }
        }

        MarkGridAndQueue(startX, startY, 4, 4, CellType.Tower, towerChunk);
    }

    private void GenerateMainRoads(BattleMapSeedData seedData)
    {
        GetCityBounds(out int cityMin, out int cityMax, out int cityBottom, out int cityTop);
        int midMacroX = (cityMin / 4 + cityMax / 4) / 2;
        int midMacroY = (cityBottom / 4 + cityTop / 4) / 2;
        int macroWidth = Mathf.CeilToInt(mapWidth / 4f);
        int macroHeight = Mathf.CeilToInt(mapLength / 4f);
        bool[,] roadCells = new bool[macroWidth, macroHeight];
        bool[,] plazaCells = new bool[macroWidth, macroHeight];

        // Roads start just inside the gates
        int minMacroX = (cityMin + 4) / 4;
        int maxMacroX = (cityMax - 4) / 4;
        int minMacroY = (cityBottom + 4) / 4;
        int maxMacroY = (cityTop - 4) / 4;

        resolvedRoadLayout = ResolveMainRoadLayout(seedData);

        switch (resolvedRoadLayout)
        {
            case MainRoadLayout.Winding:
                BuildWindingRoads(roadCells, minMacroX, maxMacroX, minMacroY, maxMacroY, midMacroX, midMacroY);
                break;
            case MainRoadLayout.RingRoad:
                BuildRingRoads(roadCells, minMacroX, maxMacroX, minMacroY, maxMacroY, midMacroX, midMacroY);
                break;
            case MainRoadLayout.CentralPlaza:
                BuildCentralPlazaRoads(roadCells, plazaCells, minMacroX, maxMacroX, minMacroY, maxMacroY, midMacroX, midMacroY);
                break;
            case MainRoadLayout.StaggeredGrid:
                BuildStaggeredGridRoads(roadCells, minMacroX, maxMacroX, minMacroY, maxMacroY, midMacroX, midMacroY);
                break;
            case MainRoadLayout.Crossroads:
            default:
                BuildCrossroads(roadCells, minMacroX, maxMacroX, minMacroY, maxMacroY, midMacroX, midMacroY);
                break;
        }

        if (enablePlazas && resolvedRoadLayout != MainRoadLayout.CentralPlaza)
        {
            TryMarkMacroCell(plazaCells, midMacroX, midMacroY);
        }

        for (int macroX = 0; macroX < macroWidth; macroX++)
        {
            for (int macroY = 0; macroY < macroHeight; macroY++)
            {
                if (!roadCells[macroX, macroY] && !plazaCells[macroX, macroY]) continue;

                int tileX = macroX * 4;
                int tileY = macroY * 4;
                int roadMask = GetRoadNeighborMask(roadCells, plazaCells, macroX, macroY);
                bool isRiver = cityGrid[tileX, tileY] == CellType.River;

                if (plazaCells[macroX, macroY] && !isRiver)
                {
                    StructureData plazaData = useBasicDirtRoads
                        ? ResolveDirtRoadChunk()
                        : (plazaChunk != null ? plazaChunk : GetRoadChunkForMask(roadMask));
                    MarkGridAndQueue(tileX, tileY, 4, 4, CellType.Plaza, plazaData);
                }
                else
                {
                    StructureData roadData = isRiver ? bridgeChunk : GetRoadChunkForMask(roadMask);
                    MarkGridAndQueue(tileX, tileY, 4, 4, CellType.Road, roadData);
                }
            }
        }

        if (enablePlazas && landmarkChunk != null)
        {
            TryPlaceCentralLandmark(midMacroX * 4, midMacroY * 4);
        }
    }

    private MainRoadLayout ResolveMainRoadLayout(BattleMapSeedData seedData)
    {
        if (mainRoadLayout != MainRoadLayout.Auto)
        {
            return mainRoadLayout;
        }

        int devLevel = seedData != null && seedData.HasCityData ? seedData.CityDevelopmentLevel : 3;
        if (devLevel <= 1)
        {
            return Random.value < 0.5f ? MainRoadLayout.Crossroads : MainRoadLayout.Winding;
        }
        if (devLevel <= 3)
        {
            MainRoadLayout[] options = { MainRoadLayout.Winding, MainRoadLayout.CentralPlaza, MainRoadLayout.StaggeredGrid };
            return options[Random.Range(0, options.Length)];
        }

        MainRoadLayout[] cityOptions = { MainRoadLayout.RingRoad, MainRoadLayout.CentralPlaza, MainRoadLayout.StaggeredGrid, MainRoadLayout.Winding };
        return cityOptions[Random.Range(0, cityOptions.Length)];
    }

    private void BuildCrossroads(bool[,] roadCells, int minX, int maxX, int minY, int maxY, int midX, int midY)
    {
        CarveMacroLine(roadCells, midX, minY, midX, maxY);
        CarveMacroLine(roadCells, minX, midY, maxX, midY);
    }

    private void BuildWindingRoads(bool[,] roadCells, int minX, int maxX, int minY, int maxY, int midX, int midY)
    {
        int hubX = Mathf.Clamp(midX + Random.Range(-1, 2), minX + 1, maxX - 1);
        int hubY = Mathf.Clamp(midY + Random.Range(-1, 2), minY + 1, maxY - 1);
        if (maxX - minX < 2) hubX = midX;
        if (maxY - minY < 2) hubY = midY;

        CarveWindingMacroPath(roadCells, new Vector2Int(midX, minY), new Vector2Int(hubX, hubY), true, minX, maxX, minY, maxY);
        CarveWindingMacroPath(roadCells, new Vector2Int(hubX, hubY), new Vector2Int(midX, maxY), true, minX, maxX, minY, maxY);
        CarveWindingMacroPath(roadCells, new Vector2Int(minX, midY), new Vector2Int(hubX, hubY), false, minX, maxX, minY, maxY);
        CarveWindingMacroPath(roadCells, new Vector2Int(hubX, hubY), new Vector2Int(maxX, midY), false, minX, maxX, minY, maxY);
    }

    private void BuildRingRoads(bool[,] roadCells, int minX, int maxX, int minY, int maxY, int midX, int midY)
    {
        int ringMinX = (maxX - minX >= 4) ? minX + 1 : minX;
        int ringMaxX = (maxX - minX >= 4) ? maxX - 1 : maxX;
        int ringMinY = (maxY - minY >= 4) ? minY + 1 : minY;
        int ringMaxY = (maxY - minY >= 4) ? maxY - 1 : maxY;

        // Outer-inner ring boulevard
        CarveMacroLine(roadCells, ringMinX, ringMinY, ringMaxX, ringMinY);
        CarveMacroLine(roadCells, ringMinX, ringMaxY, ringMaxX, ringMaxY);
        CarveMacroLine(roadCells, ringMinX, ringMinY, ringMinX, ringMaxY);
        CarveMacroLine(roadCells, ringMaxX, ringMinY, ringMaxX, ringMaxY);

        // Connect all 4 gates to the ring and add central cross-spokes
        CarveMacroLine(roadCells, midX, minY, midX, maxY);
        CarveMacroLine(roadCells, minX, midY, maxX, midY);
    }

    private void BuildCentralPlazaRoads(bool[,] roadCells, bool[,] plazaCells, int minX, int maxX, int minY, int maxY, int midX, int midY)
    {
        int plazaHalf = (maxX - minX >= 5 && maxY - minY >= 5) ? 1 : 0;
        for (int px = midX - plazaHalf; px <= midX + (plazaHalf == 0 ? 0 : 1); px++)
        {
            for (int py = midY - plazaHalf; py <= midY + (plazaHalf == 0 ? 0 : 1); py++)
            {
                if (px >= minX && px <= maxX && py >= minY && py <= maxY)
                {
                    TryMarkMacroCell(plazaCells, px, py);
                }
            }
        }

        CarveMacroLine(roadCells, midX, minY, midX, maxY);
        CarveMacroLine(roadCells, minX, midY, maxX, midY);
    }

    private void BuildStaggeredGridRoads(bool[,] roadCells, int minX, int maxX, int minY, int maxY, int midX, int midY)
    {
        // Primary gate-connected avenues with an offset central jog
        int offsetX = (maxX - minX >= 4) ? (Random.value < 0.5f ? -1 : 1) : 0;
        int offsetY = (maxY - minY >= 4) ? (Random.value < 0.5f ? -1 : 1) : 0;

        int ave1X = Mathf.Clamp(midX + offsetX, minX + 1, maxX - 1);
        int ave2X = Mathf.Clamp(midX - offsetX, minX + 1, maxX - 1);
        int ave1Y = Mathf.Clamp(midY + offsetY, minY + 1, maxY - 1);
        int ave2Y = Mathf.Clamp(midY - offsetY, minY + 1, maxY - 1);

        // Connect gates to the staggered avenues
        CarveMacroLine(roadCells, midX, minY, midX, ave1Y);
        CarveMacroLine(roadCells, midX, ave1Y, ave1X, ave1Y);
        CarveMacroLine(roadCells, ave1X, minY + 1, ave1X, maxY - 1);
        CarveMacroLine(roadCells, ave2X, minY + 1, ave2X, maxY - 1);
        CarveMacroLine(roadCells, midX, ave2Y, midX, maxY);

        CarveMacroLine(roadCells, minX, midY, ave1X, midY);
        CarveMacroLine(roadCells, minX + 1, ave1Y, maxX - 1, ave1Y);
        CarveMacroLine(roadCells, minX + 1, ave2Y, maxX - 1, ave2Y);
        CarveMacroLine(roadCells, ave2X, midY, maxX, midY);
    }

    private void CarveMacroLine(bool[,] roadCells, int x0, int y0, int x1, int y1)
    {
        int stepX = x0 == x1 ? 0 : (x1 > x0 ? 1 : -1);
        int stepY = y0 == y1 ? 0 : (y1 > y0 ? 1 : -1);
        int x = x0;
        int y = y0;

        TryMarkMacroCell(roadCells, x, y);
        while (x != x1 || y != y1)
        {
            if (x != x1) x += stepX;
            else if (y != y1) y += stepY;
            TryMarkMacroCell(roadCells, x, y);
        }
    }

    private void CarveWindingMacroPath(bool[,] roadCells, Vector2Int start, Vector2Int end, bool verticalPrimary, int minX, int maxX, int minY, int maxY)
    {
        Vector2Int current = start;
        TryMarkMacroCell(roadCells, current.x, current.y);

        int safety = 0;
        int lateralOffset = 0;
        while (current != end && safety < 64)
        {
            safety++;
            int dx = end.x - current.x;
            int dy = end.y - current.y;

            bool stepPrimary = Random.value < 0.7f;
            if (verticalPrimary)
            {
                if (dy != 0 && (stepPrimary || dx == 0))
                {
                    current.y += dy > 0 ? 1 : -1;
                    if (Random.value < 0.45f && Mathf.Abs(lateralOffset) < windingDeviation)
                    {
                        int jog = Random.value < 0.5f ? -1 : 1;
                        int candidateX = Mathf.Clamp(current.x + jog, minX, maxX);
                        if (candidateX != current.x)
                        {
                            TryMarkMacroCell(roadCells, current.x, current.y);
                            current.x = candidateX;
                            lateralOffset += jog;
                        }
                    }
                }
                else if (dx != 0)
                {
                    current.x += dx > 0 ? 1 : -1;
                }
            }
            else
            {
                if (dx != 0 && (stepPrimary || dy == 0))
                {
                    current.x += dx > 0 ? 1 : -1;
                    if (Random.value < 0.45f && Mathf.Abs(lateralOffset) < windingDeviation)
                    {
                        int jog = Random.value < 0.5f ? -1 : 1;
                        int candidateY = Mathf.Clamp(current.y + jog, minY, maxY);
                        if (candidateY != current.y)
                        {
                            TryMarkMacroCell(roadCells, current.x, current.y);
                            current.y = candidateY;
                            lateralOffset += jog;
                        }
                    }
                }
                else if (dy != 0)
                {
                    current.y += dy > 0 ? 1 : -1;
                }
            }

            TryMarkMacroCell(roadCells, current.x, current.y);
        }
    }

    private void TryMarkMacroCell(bool[,] grid, int macroX, int macroY)
    {
        if (macroX < 0 || macroY < 0 || macroX >= grid.GetLength(0) || macroY >= grid.GetLength(1)) return;
        int tileX = macroX * 4;
        int tileY = macroY * 4;
        if (!IsInBounds(tileX, tileY)) return;

        if (IsMacroCellSea(macroX, macroY)) return;

        if (cityGrid[tileX, tileY] == CellType.River || cityGrid[tileX, tileY] == CellType.Empty)
        {
            if (roundedWalls && !IsInsideCityPerimeter(tileX + 2, tileY + 2, 0f)) return;
            grid[macroX, macroY] = true;
        }
    }

    private void TryPlaceCentralLandmark(int startX, int startY)
    {
        if (landmarkChunk == null) return;

        int w = Mathf.Max(1, (int)landmarkChunk.footprint.x);
        int h = Mathf.Max(1, (int)landmarkChunk.footprint.y);
        int placeX = startX + Mathf.Max(0, (4 - w) / 2);
        int placeY = startY + Mathf.Max(0, (4 - h) / 2);

        if (!IsInBounds(placeX, placeY) || !IsInBounds(placeX + w - 1, placeY + h - 1)) return;
        MarkGridAndQueue(placeX, placeY, w, h, CellType.Landmark, landmarkChunk);
    }

    private int GetRoadNeighborMask(bool[,] roadCells, bool[,] plazaCells, int macroX, int macroY)
    {
        int mask = 0;
        if (macroX > 0 && (roadCells[macroX - 1, macroY] || plazaCells[macroX - 1, macroY])) mask |= 1;
        if (macroX + 1 < roadCells.GetLength(0) && (roadCells[macroX + 1, macroY] || plazaCells[macroX + 1, macroY])) mask |= 2;
        if (macroY > 0 && (roadCells[macroX, macroY - 1] || plazaCells[macroX, macroY - 1])) mask |= 4;
        if (macroY + 1 < roadCells.GetLength(1) && (roadCells[macroX, macroY + 1] || plazaCells[macroX, macroY + 1])) mask |= 8;
        return mask;
    }

    private StructureData GetRoadChunkForMask(int roadMask)
    {
        if (useBasicDirtRoads)
        {
            return ResolveDirtRoadChunk();
        }

        if (roadChunksByMask != null && roadMask >= 0 && roadMask < roadChunksByMask.Length &&
            roadChunksByMask[roadMask] != null)
        {
            return roadChunksByMask[roadMask];
        }

        return roadChunk;
    }

    private StructureData ResolveDirtRoadChunk()
    {
        if (dirtRoadChunk == null)
        {
            dirtRoadChunk = Resources.Load<StructureData>("StructureData/Infrastructure/DirtRoad_Data");
        }
        return dirtRoadChunk != null ? dirtRoadChunk : roadChunk;
    }

    private StructureData ResolveDirtSideRoadChunk()
    {
        if (dirtSideRoadChunk == null)
        {
            dirtSideRoadChunk = Resources.Load<StructureData>("StructureData/Infrastructure/DirtSideRoad_Data");
        }
        return dirtSideRoadChunk != null ? dirtSideRoadChunk : sideRoadChunk;
    }

    private StructureData ResolveActiveSideRoadChunk()
    {
        if (useBasicDirtRoads)
        {
            return ResolveDirtSideRoadChunk();
        }
        return sideRoadChunk;
    }

    private void GenerateBuildings(BattleMapSeedData seedData)
    {
        GetCityBounds(out int minX, out int maxX, out int minY, out int maxY);
        int buildingsPlaced = 0;

        // First place any specific buildings owned by the MapCity (live or snapshot)
        if (seedData != null)
        {
            IReadOnlyList<StructureData> cityStructures = seedData.GetCityBuildingStructures();
            if (cityStructures != null)
            {
                foreach (StructureData buildingData in cityStructures)
                {
                    if (buildingData != null)
                    {
                        if (TryPlaceBuilding(buildingData, minX, maxX, minY, maxY, minBuildingSpacing) ||
                            TryPlaceBuilding(buildingData, minX, maxX, minY, maxY, 0))
                        {
                            buildingsPlaced++;
                        }
                    }
                }
            }
        }

        if (buildingPrefabs == null) buildingPrefabs = new List<StructureData>();

        // Clean out any empty Inspector slots to prevent Null Reference Exceptions
        buildingPrefabs.RemoveAll(prefab => prefab == null);
        if (buildingPrefabs.Count == 0)
        {
            LoadFallbackBuildingPrefabs();
        }
        if (buildingPrefabs.Count == 0) return;

        // Sort buildings from largest footprint to smallest. 
        // Placing big buildings first is the secret to good procedural generation!
        buildingPrefabs.Sort((StructureData a, StructureData b) =>
        {
            float areaA = a.footprint.x * a.footprint.y;
            float areaB = b.footprint.x * b.footprint.y;
            return areaB.CompareTo(areaA);
        });

        int spawnTarget = totalBuildingsToSpawn > 0
            ? totalBuildingsToSpawn
            : Mathf.Max(12, (maxX - minX) / 2);

        for (int i = buildingsPlaced; i < spawnTarget; i++)
        {
            StructureData building = buildingPrefabs[Random.Range(0, buildingPrefabs.Count)];
            if (TryPlaceBuilding(building, minX, maxX, minY, maxY, minBuildingSpacing))
            {
                buildingsPlaced++;
            }
        }
    }

    private void LoadFallbackBuildingPrefabs()
    {
        string[] candidatePaths =
        {
            "StructureData/Academy_Test_Data",
            "StructureData/PrefabBuilder_Data",
            "StructureData/Fountain_Data",
            "StructureData/testslab"
        };

        foreach (string path in candidatePaths)
        {
            StructureData asset = Resources.Load<StructureData>(path);
            if (asset != null)
            {
                buildingPrefabs.Add(asset);
            }
        }
    }

    /// <summary>
    /// Attempts to place a single building StructureData within the active city bounds.
    /// </summary>
    private bool TryPlaceBuilding(StructureData building, int minX, int maxX, int minY, int maxY, int spacing)
    {
        if (building == null) return false;

        int w = Mathf.Max(1, (int)building.footprint.x);
        int h = Mathf.Max(1, (int)building.footprint.y);
        int innerMinX = minX + 4;
        int innerMaxX = maxX - 4 - w + 1;
        int innerMinY = minY + 4;
        int innerMaxY = maxY - 4 - h + 1;

        if (innerMaxX <= innerMinX || innerMaxY <= innerMinY) return false;

        int attempts = Mathf.Max(25, placementAttemptsPerBuilding);
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            int x = Random.Range(innerMinX, innerMaxX);
            int y = Random.Range(innerMinY, innerMaxY);

            if (CheckAreaEmpty(x, y, w, h) &&
                HasBuildingSpacing(x, y, w, h, spacing) &&
                IsAreaInsideCityPerimeter(x, y, w, h, 2f))
            {
                MarkGridAndQueue(x, y, w, h, CellType.Building, building);
                placedBuildings.Add(new RectInt(x, y, w, h));
                EnsureWheatFireManager()?.RegisterBuildingPlot(new Vector2Int(x, y), w, h, building);
                return true;
            }
        }

        return false;
    }

    private bool HasBuildingSpacing(int startX, int startY, int width, int height, int spacing)
    {
        if (spacing <= 0) return true;

        int checkMinX = Mathf.Max(0, startX - spacing);
        int checkMaxX = Mathf.Min(mapWidth - 1, startX + width - 1 + spacing);
        int checkMinY = Mathf.Max(0, startY - spacing);
        int checkMaxY = Mathf.Min(mapLength - 1, startY + height - 1 + spacing);

        for (int x = checkMinX; x <= checkMaxX; x++)
        {
            for (int y = checkMinY; y <= checkMaxY; y++)
            {
                if (x >= startX && x < startX + width && y >= startY && y < startY + height) continue;
                if (cityGrid[x, y] == CellType.Building) return false;
            }
        }
        return true;
    }

    private static readonly Vector2Int[] CardinalDirs =
    {
        new Vector2Int(1, 0),
        new Vector2Int(-1, 0),
        new Vector2Int(0, 1),
        new Vector2Int(0, -1)
    };

    /// <summary>
    /// Generates 1-tile side roads connecting buildings to main roads, then threads alleyways between buildings.
    /// </summary>
    private void GenerateSmallRoads(List<RectInt> buildings)
    {
        if (sideRoadChunk == null || sideRoadChunk.footprint.x > 1 || sideRoadChunk.footprint.y > 1)
        {
            StructureData fallbackSideRoad = Resources.Load<StructureData>("StructureData/Infrastructure/SideRoad_Data");
            if (fallbackSideRoad != null) sideRoadChunk = fallbackSideRoad;
        }
        StructureData activeSideRoadChunk = ResolveActiveSideRoadChunk();
        if (activeSideRoadChunk == null || buildings == null || buildings.Count == 0) return;

        GetCityBounds(out int minX, out int maxX, out int minY, out int maxY);
        int innerMinX = minX + 1;
        int innerMaxX = maxX - 1;
        int innerMinY = minY + 1;
        int innerMaxY = maxY - 1;

        List<Vector2Int> sideRoadCells = new List<Vector2Int>();

        // 1. Connect each building to the nearest main road, plaza, or existing side road.
        foreach (RectInt building in buildings)
        {
            List<Vector2Int> starts = CollectBuildingPerimeterCandidates(building, innerMinX, innerMaxX, innerMinY, innerMaxY);
            if (starts.Count == 0) continue;

            // If the building already touches a road, plaza, or side road, no new stem is needed.
            bool alreadyConnected = false;
            foreach (Vector2Int s in starts)
            {
                if (IsRoadNetworkCell(cityGrid[s.x, s.y]))
                {
                    alreadyConnected = true;
                    break;
                }
            }
            if (alreadyConnected) continue;

            List<Vector2Int> path = FindSideRoadPath(starts, innerMinX, innerMaxX, innerMinY, innerMaxY, 40, null);
            if (path != null)
            {
                CarveSideRoadPath(path, sideRoadCells);
            }
        }

        if (!enableAlleyways) return;

        // 2. Connect dead-end side road tips to other road/side-road segments to form between-building alleyways.
        foreach (Vector2Int tip in new List<Vector2Int>(sideRoadCells))
        {
            if (cityGrid[tip.x, tip.y] != CellType.SideRoad) continue;
            if (CountRoadNetworkNeighbors(tip.x, tip.y) > 1) continue;

            List<Vector2Int> alleyPath = FindSideRoadPath(
                new List<Vector2Int> { tip },
                innerMinX, innerMaxX, innerMinY, innerMaxY,
                maxAlleyLength,
                candidate => Mathf.Abs(candidate.x - tip.x) + Mathf.Abs(candidate.y - tip.y) >= 3);

            if (alleyPath != null)
            {
                CarveSideRoadPath(alleyPath, sideRoadCells);
            }
        }
    }

    private List<Vector2Int> CollectBuildingPerimeterCandidates(RectInt building, int minX, int maxX, int minY, int maxY)
    {
        List<Vector2Int> candidates = new List<Vector2Int>();
        for (int x = building.xMin; x < building.xMax; x++)
        {
            TryAddPerimeterCandidate(x, building.yMin - 1, minX, maxX, minY, maxY, candidates);
            TryAddPerimeterCandidate(x, building.yMax, minX, maxX, minY, maxY, candidates);
        }
        for (int y = building.yMin; y < building.yMax; y++)
        {
            TryAddPerimeterCandidate(building.xMin - 1, y, minX, maxX, minY, maxY, candidates);
            TryAddPerimeterCandidate(building.xMax, y, minX, maxX, minY, maxY, candidates);
        }
        return candidates;
    }

    private void TryAddPerimeterCandidate(int x, int y, int minX, int maxX, int minY, int maxY, List<Vector2Int> candidates)
    {
        if (x < minX || x > maxX || y < minY || y > maxY) return;
        CellType cell = cityGrid[x, y];
        if (cell == CellType.Empty || IsRoadNetworkCell(cell))
        {
            if (!IsInsideCityPerimeter(x, y, 1f)) return;
            candidates.Add(new Vector2Int(x, y));
        }
    }

    private List<Vector2Int> FindSideRoadPath(
        List<Vector2Int> starts,
        int minX, int maxX, int minY, int maxY,
        int maxSteps,
        System.Predicate<Vector2Int> targetFilter)
    {
        Queue<Vector2Int> queue = new Queue<Vector2Int>();
        Dictionary<Vector2Int, Vector2Int> cameFrom = new Dictionary<Vector2Int, Vector2Int>();
        Dictionary<Vector2Int, int> depth = new Dictionary<Vector2Int, int>();

        foreach (Vector2Int start in starts)
        {
            if (cameFrom.ContainsKey(start)) continue;
            queue.Enqueue(start);
            cameFrom[start] = start;
            depth[start] = 0;
        }

        while (queue.Count > 0)
        {
            Vector2Int current = queue.Dequeue();
            int currentDepth = depth[current];
            if (currentDepth >= maxSteps) continue;

            // Prioritize neighbors adjacent to buildings so alleys naturally hug building edges.
            List<Vector2Int> neighbors = new List<Vector2Int>(4);
            foreach (Vector2Int dir in CardinalDirs)
            {
                Vector2Int next = current + dir;
                if (next.x < minX || next.x > maxX || next.y < minY || next.y > maxY) continue;
                if (cameFrom.ContainsKey(next)) continue;

                CellType nextType = cityGrid[next.x, next.y];
                if (IsRoadNetworkCell(nextType))
                {
                    if (targetFilter == null || targetFilter(next))
                    {
                        return ReconstructPath(cameFrom, current, starts);
                    }
                    continue;
                }

                if (nextType == CellType.Empty)
                {
                    neighbors.Add(next);
                }
            }

            neighbors.Sort((a, b) => CountAdjacentBuildings(b.x, b.y).CompareTo(CountAdjacentBuildings(a.x, a.y)));
            foreach (Vector2Int next in neighbors)
            {
                cameFrom[next] = current;
                depth[next] = currentDepth + 1;
                queue.Enqueue(next);
            }
        }

        return null;
    }

    private List<Vector2Int> ReconstructPath(Dictionary<Vector2Int, Vector2Int> cameFrom, Vector2Int end, List<Vector2Int> starts)
    {
        List<Vector2Int> path = new List<Vector2Int>();
        HashSet<Vector2Int> startSet = new HashSet<Vector2Int>(starts);
        Vector2Int current = end;
        int safety = 0;

        while (safety < 256)
        {
            safety++;
            path.Add(current);
            if (startSet.Contains(current)) break;
            current = cameFrom[current];
        }

        path.Reverse();
        return path;
    }

    private void CarveSideRoadPath(List<Vector2Int> path, List<Vector2Int> sideRoadCells)
    {
        foreach (Vector2Int cell in path)
        {
            if (cityGrid[cell.x, cell.y] == CellType.Empty)
            {
                MarkGridAndQueue(cell.x, cell.y, 1, 1, CellType.SideRoad, ResolveActiveSideRoadChunk());
                sideRoadCells.Add(cell);
            }
        }
    }

    private bool IsRoadNetworkCell(CellType type)
    {
        return type == CellType.Road || type == CellType.SideRoad || type == CellType.Plaza;
    }

    private int CountRoadNetworkNeighbors(int x, int y)
    {
        int count = 0;
        foreach (Vector2Int dir in CardinalDirs)
        {
            int nx = x + dir.x;
            int ny = y + dir.y;
            if (IsInBounds(nx, ny) && IsRoadNetworkCell(cityGrid[nx, ny])) count++;
        }
        return count;
    }

    private int CountAdjacentBuildings(int x, int y)
    {
        int count = 0;
        foreach (Vector2Int dir in CardinalDirs)
        {
            int nx = x + dir.x;
            int ny = y + dir.y;
            if (IsInBounds(nx, ny) && cityGrid[nx, ny] == CellType.Building) count++;
        }
        return count;
    }

    private bool IsFlankedByBuildings(int x, int y)
    {
        bool horizFlank = IsInBounds(x - 1, y) && IsInBounds(x + 1, y) &&
            (cityGrid[x - 1, y] == CellType.Building || cityGrid[x - 1, y] == CellType.Wall) &&
            (cityGrid[x + 1, y] == CellType.Building || cityGrid[x + 1, y] == CellType.Wall);
        bool vertFlank = IsInBounds(x, y - 1) && IsInBounds(x, y + 1) &&
            (cityGrid[x, y - 1] == CellType.Building || cityGrid[x, y - 1] == CellType.Wall) &&
            (cityGrid[x, y + 1] == CellType.Building || cityGrid[x, y + 1] == CellType.Wall);
        return horizFlank || vertFlank;
    }

    /// <summary>
    /// Places destructible barricades at alleyway chokepoints in fortified cities.
    /// </summary>
    private void GenerateBarricades()
    {
        if (maxBarricades <= 0) return;

        GetCityBounds(out int minX, out int maxX, out int minY, out int maxY);
        List<Vector2Int> candidates = new List<Vector2Int>();

        for (int x = minX + 2; x < maxX - 2; x++)
        {
            for (int y = minY + 2; y < maxY - 2; y++)
            {
                if (cityGrid[x, y] != CellType.SideRoad) continue;
                if (!IsFlankedByBuildings(x, y)) continue;
                candidates.Add(new Vector2Int(x, y));
            }
        }

        for (int i = 0; i < candidates.Count && barricadePositions.Count < maxBarricades; i++)
        {
            int pick = Random.Range(i, candidates.Count);
            Vector2Int chosen = candidates[pick];
            candidates[pick] = candidates[i];

            bool tooClose = false;
            foreach (Vector2Int existing in barricadePositions)
            {
                if (Mathf.Abs(existing.x - chosen.x) + Mathf.Abs(existing.y - chosen.y) < 5)
                {
                    tooClose = true;
                    break;
                }
            }
            if (tooClose) continue;

            if (barricadeChunk != null)
            {
                MarkGridAndQueue(chosen.x, chosen.y, 1, 1, CellType.Barricade, barricadeChunk);
            }
            else
            {
                cityGrid[chosen.x, chosen.y] = CellType.Barricade;
            }
            barricadePositions.Add(chosen);
        }
    }

    private void SpawnBarricadeObjects()
    {
        if (destructibleBarricadePrefab == null || barricadePositions.Count == 0) return;
        if (MapManager.i == null || MapManager.i.map == null || MapManager.i.map.Count == 0) return;

        foreach (Vector2Int pos in barricadePositions)
        {
            DestructibleObject instance = Instantiate(destructibleBarricadePrefab, transform);
            instance.InitializeAtTile(pos);
            spawnedBarricades.Add(instance);
        }
    }

    private void ClearSpawnedBarricades()
    {
        for (int i = spawnedBarricades.Count - 1; i >= 0; i--)
        {
            if (spawnedBarricades[i] != null)
            {
                if (Application.isPlaying) Destroy(spawnedBarricades[i].gameObject);
                else DestroyImmediate(spawnedBarricades[i].gameObject);
            }
        }
        spawnedBarricades.Clear();
    }

    private void ClearSpawnedCityLights()
    {
        for (int i = spawnedCityLights.Count - 1; i >= 0; i--)
        {
            if (spawnedCityLights[i] != null)
            {
                if (Application.isPlaying) Destroy(spawnedCityLights[i]);
                else DestroyImmediate(spawnedCityLights[i]);
            }
        }
        spawnedCityLights.Clear();
    }

    private void SpawnCityBrazierLights()
    {
        if (!Application.isPlaying || placer == null || placer.targetTilemaps == null || placer.targetTilemaps.Count == 0) return;
        Tilemap refMap = placer.targetTilemaps[0];
        if (refMap == null || refMap.layoutGrid == null) return;

        Grid grid = refMap.layoutGrid;
        List<Vector2Int> lightCenters = new List<Vector2Int>();

        foreach (PlacementJob job in placementQueue)
        {
            if (job.data == null) continue;
            if (job.data == gatehouseChunk || job.data == invertedGatehouseChunk || job.data == landmarkChunk)
            {
                int cx = job.position.x + Mathf.Max(1, (int)job.data.footprint.x / 2);
                int cy = job.position.y + Mathf.Max(1, (int)job.data.footprint.y / 2);
                lightCenters.Add(new Vector2Int(cx, cy));
            }
        }

        const int maxBraziers = 6;
        for (int idx = 0; idx < lightCenters.Count && spawnedCityLights.Count < maxBraziers; idx++)
        {
            Vector2Int cell = lightCenters[idx];
            Vector3 worldPos = grid.GetCellCenterWorld(new Vector3Int(cell.x, cell.y, 0)) + new Vector3(0f, 0.5f, 0f);
            GameObject lightObj = new GameObject($"CityBrazierLight_{idx}");
            lightObj.transform.SetParent(transform, false);
            lightObj.transform.position = worldPos;

            Light2D light2D = lightObj.AddComponent<Light2D>();
            light2D.lightType = Light2D.LightType.Point;
            light2D.color = brazierLightColor;
            light2D.intensity = brazierLightIntensity;
            light2D.pointLightInnerRadius = 0.6f;
            light2D.pointLightOuterRadius = brazierLightRadius;
            light2D.falloffIntensity = 0.6f;

            spawnedCityLights.Add(lightObj);
        }
    }

    private void EnsureBattleLightingController()
    {
        if (!Application.isPlaying) return;
        if (BattleLightingController.i != null || FindAnyObjectByType<BattleLightingController>() != null) return;

        GameObject lightingRoot = GameObject.Find("Lighting");
        if (lightingRoot == null) lightingRoot = new GameObject("BattleLightingController");
        lightingRoot.AddComponent<BattleLightingController>();
    }

    private void EnsureDynamicCloudOverlay()
    {
        if (!Application.isPlaying || placer == null || placer.targetTilemaps == null || placer.targetTilemaps.Count == 0) return;

        Tilemap refMap = placer.targetTilemaps[0];
        if (refMap == null || refMap.layoutGrid == null) return;

        DynamicCloudOverlay clouds = FindAnyObjectByType<DynamicCloudOverlay>();
        if (clouds == null)
        {
            GameObject cloudObj = new GameObject("DynamicCloudOverlay");
            clouds = cloudObj.AddComponent<DynamicCloudOverlay>();
        }

        Grid grid = refMap.layoutGrid;
        Vector3 p0 = grid.GetCellCenterWorld(new Vector3Int(0, 0, 0));
        Vector3 p1 = grid.GetCellCenterWorld(new Vector3Int(mapWidth, 0, 0));
        Vector3 p2 = grid.GetCellCenterWorld(new Vector3Int(0, mapLength, 0));
        Vector3 p3 = grid.GetCellCenterWorld(new Vector3Int(mapWidth, mapLength, 0));

        Bounds worldBounds = new Bounds(p0, Vector3.zero);
        worldBounds.Encapsulate(p1);
        worldBounds.Encapsulate(p2);
        worldBounds.Encapsulate(p3);
        clouds.ConfigureForMapBounds(worldBounds);
    }

    private void EnsureBattleWeatherController()
    {
        if (!Application.isPlaying) return;

        BattleWeatherController weather = BattleWeatherController.i != null
            ? BattleWeatherController.i
            : FindAnyObjectByType<BattleWeatherController>();

        if (weather == null)
        {
            GameObject weatherObj = new GameObject("BattleWeatherController");
            weather = weatherObj.AddComponent<BattleWeatherController>();
        }

        if (placer != null && placer.targetTilemaps != null && placer.targetTilemaps.Count > 0)
        {
            Tilemap refMap = placer.targetTilemaps[0];
            if (refMap != null && refMap.layoutGrid != null)
            {
                Grid grid = refMap.layoutGrid;
                Vector3 p0 = grid.GetCellCenterWorld(new Vector3Int(0, 0, 0));
                Vector3 p1 = grid.GetCellCenterWorld(new Vector3Int(mapWidth, 0, 0));
                Vector3 p2 = grid.GetCellCenterWorld(new Vector3Int(0, mapLength, 0));
                Vector3 p3 = grid.GetCellCenterWorld(new Vector3Int(mapWidth, mapLength, 0));

                Bounds worldBounds = new Bounds(p0, Vector3.zero);
                worldBounds.Encapsulate(p1);
                worldBounds.Encapsulate(p2);
                worldBounds.Encapsulate(p3);
                weather.ConfigureForMapBounds(worldBounds);
            }
        }
    }

    private BattlefieldMudManager EnsureBattlefieldMudManager()
    {
        if (!Application.isPlaying) return null;

        BattlefieldMudManager mudManager = BattlefieldMudManager.i != null
            ? BattlefieldMudManager.i
            : FindAnyObjectByType<BattlefieldMudManager>();

        if (mudManager == null)
        {
            GameObject mudObj = new GameObject("BattlefieldMudManager");
            mudManager = mudObj.AddComponent<BattlefieldMudManager>();
        }

        mudManager.ConfigureMudStructures(mudTerrainStructures);
        return mudManager;
    }

    /// <summary>
    /// Applies rain mud patches immediately if rain weather is activated after initial map generation.
    /// </summary>
    public void ApplyRainMudIfNeeded()
    {
        if (!Application.isPlaying || !enableRainMudPatches || rainMudApplied || cityGrid == null || placer == null)
        {
            return;
        }

        BattlefieldMudManager mudManager = EnsureBattlefieldMudManager();
        if (mudManager == null)
        {
            return;
        }

        int beforeCount = placementQueue.Count;
        GenerateRainMudPatches(lastSeedData, mudManager);
        if (placementQueue.Count > beforeCount)
        {
            placer.BeginBatch();
            for (int i = beforeCount; i < placementQueue.Count; i++)
            {
                PlacementJob job = placementQueue[i];
                placer.PlaceStructure(job.data, job.position, job.clearWalkableLayer, job.populateWalkableLayer);
            }
            placer.EndBatch();
        }
        rainMudApplied = true;
    }

    private void GenerateRainMudPatches(BattleMapSeedData seedData, BattlefieldMudManager mudManager)
    {
        if (mudManager == null || cityGrid == null) return;

        int[,] terrainSample = seedData != null ? seedData.terrainSample : null;
        int sampleW = terrainSample != null ? terrainSample.GetLength(0) : 0;
        int sampleH = terrainSample != null ? terrainSample.GetLength(1) : 0;
        int sampleScale = Mathf.Max(1, terrainPpu);
        int sampleRegionCountX = Mathf.Max(1, Mathf.CeilToInt(mapWidth / (float)sampleScale));
        int sampleRegionCountY = Mathf.Max(1, Mathf.CeilToInt(mapLength / (float)sampleScale));

        float seedX = Random.Range(0f, 500f);
        float seedY = Random.Range(0f, 500f);

        for (int x = 0; x < mapWidth; x++)
        {
            for (int y = 0; y < mapLength; y++)
            {
                if (cityGrid[x, y] != CellType.Empty) continue;

                if (terrainSample != null && sampleW > 0 && sampleH > 0)
                {
                    int sx = GetTerrainSampleX(x, sampleScale, sampleW, sampleRegionCountX);
                    int sy = GetTerrainSampleY(y, sampleScale, sampleH, sampleRegionCountY);
                    int terrainType = terrainSample[sx, sy];
                    // Skip water (0), roads (2), mountains (5), and bridges (6).
                    if (terrainType == 0 || terrainType == 2 || terrainType == 5 || terrainType == 6)
                    {
                        continue;
                    }
                }

                float n1 = Mathf.PerlinNoise(seedX + x * rainMudNoiseScale, seedY + y * rainMudNoiseScale);
                float n2 = Mathf.PerlinNoise(seedX + 73.1f + x * rainMudNoiseScale * 2.2f, seedY + 41.7f + y * rainMudNoiseScale * 2.2f);
                float density = n1 * 0.72f + n2 * 0.28f;

                if (density >= rainMudThreshold)
                {
                    StructureData mudData = mudManager.GetRandomMudStructure();
                    if (mudData != null)
                    {
                        placementQueue.Add(new PlacementJob
                        {
                            data = mudData,
                            position = new Vector3Int(x, y, 0),
                            clearWalkableLayer = false,
                            populateWalkableLayer = false
                        });
                        mudManager.RegisterPreplacedMudTile(new Vector2Int(x, y));
                    }
                }
            }
        }
    }

    private void ApplyCitySiegeProfile(CitySiegeProfile profile)
    {
        if (profile == null) return;

        enableFarmlands = profile.enableFarmlands;
        woodenWalls = profile.woodenWalls;
        farmlandPatchCount = profile.farmlandPatchCount;
        chunksPerFarmlandPatch = profile.chunksPerFarmlandPatch;
        minFarmlandDistanceFromCity = profile.minFarmlandDistanceFromCity;
        maxFarmlandDistanceFromCity = profile.maxFarmlandDistanceFromCity;

        if (!profile.overrideCitySettings) return;

        mainRoadLayout = profile.mainRoadLayout;
        walledCity = profile.walledCity;
        roundedWalls = profile.roundedWalls;
        wallRoundness = profile.wallRoundness;
        wallOrganicWobble = profile.wallOrganicWobble;
        enableOutcroppings = profile.enableOutcroppings;

        totalBuildingsToSpawn = profile.totalBuildingsToSpawn;
        minBuildingSpacing = profile.minBuildingSpacing;
        enablePlazas = profile.enablePlazas;
        enableAlleyways = profile.enableAlleyways;
        enableBarricades = profile.enableBarricades;
        maxBarricades = profile.maxBarricades;
        enableCoastalDocks = profile.enableCoastalDocks;
        enableCityTrees = profile.enableCityTrees;
        maxCityTrees = profile.maxCityTrees;

        if (profile.customBuildingPrefabs != null && profile.customBuildingPrefabs.Count > 0)
        {
            buildingPrefabs = new List<StructureData>(profile.customBuildingPrefabs);
        }
        if (profile.customWallChunk != null) wallChunk = profile.customWallChunk;
        if (profile.customTowerChunk != null) towerChunk = profile.customTowerChunk;
        if (profile.customGatehouseChunk != null) gatehouseChunk = profile.customGatehouseChunk;
        if (profile.customInvertedGatehouseChunk != null) invertedGatehouseChunk = profile.customInvertedGatehouseChunk;
        if (profile.customRoadChunk != null) roadChunk = profile.customRoadChunk;
        if (profile.customSideRoadChunk != null) sideRoadChunk = profile.customSideRoadChunk;
        if (profile.customPlazaChunk != null) plazaChunk = profile.customPlazaChunk;
        if (profile.customLandmarkChunk != null) landmarkChunk = profile.customLandmarkChunk;
    }

    private void ApplyVitalInfrastructure(BattleMapSeedData seedData)
    {
        useBasicDirtRoads = false;
        if (seedData == null) return;

        if (seedData.HasWallInfrastructure)
        {
            walledCity = true;
            woodenWalls = seedData.UsesWoodenWalls;
        }

        if (seedData.UsesBasicRoads)
        {
            useBasicDirtRoads = true;
        }
    }

    private List<StructureData> GetAvailableTreeChunks()
    {
        List<StructureData> availableTrees = new List<StructureData>();
        if (treeChunks != null)
        {
            foreach (StructureData candidate in treeChunks)
            {
                if (candidate != null) availableTrees.Add(candidate);
            }
        }
        if (availableTrees.Count == 0 && treeChunk != null)
        {
            availableTrees.Add(treeChunk);
        }
        return availableTrees;
    }

    /// <summary>
    /// Scatters trees in open pockets inside the city, keeping roads and gates clear.
    /// </summary>
    private void GenerateCityTrees()
    {
        if (maxCityTrees <= 0) return;

        List<StructureData> availableTrees = GetAvailableTreeChunks();
        if (availableTrees.Count == 0) return;

        GetCityBounds(out int minX, out int maxX, out int minY, out int maxY);
        int placed = 0;

        for (int attempt = 0; attempt < maxCityTrees * 10 && placed < maxCityTrees; attempt++)
        {
            StructureData chosenTree = availableTrees[Random.Range(0, availableTrees.Count)];
            int w = Mathf.Max(1, (int)chosenTree.footprint.x);
            int h = Mathf.Max(1, (int)chosenTree.footprint.y);

            int x = Random.Range(minX + 4, Mathf.Max(minX + 5, maxX - 4 - w));
            int y = Random.Range(minY + 4, Mathf.Max(minY + 5, maxY - 4 - h));
            if (!IsInBounds(x, y) || !IsInBounds(x + w - 1, y + h - 1)) continue;
            if (!IsAreaInsideCityPerimeter(x, y, w, h, 2f)) continue;
            if (!CheckAreaEmpty(x, y, w, h)) continue;

            // Keep 1 tile clear of main roads and gates
            if (CountRoadNetworkNeighbors(x, y) > 0) continue;

            MarkGridAndQueue(x, y, w, h, CellType.Tree, chosenTree);
            placed++;
        }
    }

    /// <summary>
    /// Generates grid-aligned 4x4 wheat farmland patches outside the city bounds.
    /// </summary>
    private void GenerateFarmlands()
    {
        WheatFireManager fireManager = EnsureWheatFireManager();

        StructureData resolvedWheat = wheatChunk != null
            ? wheatChunk
            : Resources.Load<StructureData>("StructureData/WheatChunk_Data");
        if (resolvedWheat == null || farmlandPatchCount <= 0 || chunksPerFarmlandPatch <= 0)
        {
            return;
        }

        int rawW = Mathf.Max(1, (int)resolvedWheat.footprint.x);
        int rawH = Mathf.Max(1, (int)resolvedWheat.footprint.y);
        // WheatChunk_Data is baked with a 5x5 footprint around a 4x4 wheat plot; step by 4x4 so plots tile flush.
        int w = rawW == 5 ? 4 : rawW;
        int h = rawH == 5 ? 4 : rawH;
        bool hasCity = hasCityOrigin || forceCityWithoutOrigin;
        int minDist = Mathf.Max(1, minFarmlandDistanceFromCity);
        int maxDist = Mathf.Max(minDist + 4, maxFarmlandDistanceFromCity);

        int cols = Mathf.Max(1, Mathf.CeilToInt(Mathf.Sqrt(chunksPerFarmlandPatch)));
        int rows = Mathf.Max(1, Mathf.CeilToInt((float)chunksPerFarmlandPatch / cols));
        int halfCols = cols / 2;
        int halfRows = rows / 2;

        // Build square-like grid offsets ordered from center outward so patches stay compact and rectangular.
        List<Vector2Int> squareOffsets = new List<Vector2Int>(cols * rows);
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                squareOffsets.Add(new Vector2Int((c - halfCols) * w, (r - halfRows) * h));
            }
        }
        squareOffsets.Sort((a, b) =>
        {
            int distA = a.x * a.x + a.y * a.y;
            int distB = b.x * b.x + b.y * b.y;
            return distA.CompareTo(distB);
        });

        for (int patch = 0; patch < farmlandPatchCount; patch++)
        {
            Vector2Int? anchor = FindFarmlandPatchAnchor(hasCity, minDist, maxDist, w, h);
            if (!anchor.HasValue)
            {
                continue;
            }

            int placedInPatch = 0;
            for (int i = 0; i < squareOffsets.Count && placedInPatch < chunksPerFarmlandPatch; i++)
            {
                Vector2Int pos = anchor.Value + squareOffsets[i];
                if (!CanPlaceFarmlandChunk(pos.x, pos.y, w, h, hasCity, minDist))
                {
                    continue;
                }

                MarkGridAndQueue(pos.x, pos.y, w, h, CellType.Farmland, resolvedWheat);
                fireManager?.RegisterWheatPlot(pos, w, h, resolvedWheat);
                placedInPatch++;
            }
        }
    }

    private WheatFireManager EnsureWheatFireManager()
    {
        WheatFireManager manager = WheatFireManager.i != null
            ? WheatFireManager.i
            : GetComponent<WheatFireManager>();
        if (manager == null)
        {
            manager = gameObject.AddComponent<WheatFireManager>();
        }

        manager.Configure(burntWheatChunk, burntPlotTile, burntPlotStructure);
        return manager;
    }

    private Vector2Int? FindFarmlandPatchAnchor(bool hasCity, int minDist, int maxDist, int w, int h)
    {
        for (int attempt = 0; attempt < 80; attempt++)
        {
            int x = Random.Range(2, Mathf.Max(3, mapWidth - 2 - w));
            int y = Random.Range(2, Mathf.Max(3, mapLength - 2 - h));
            if (hasCity)
            {
                float dist = DistanceToActiveCityBounds(x, y, w, h);
                if (dist < minDist || dist > maxDist)
                {
                    continue;
                }
            }

            if (CanPlaceFarmlandChunk(x, y, w, h, hasCity, minDist))
            {
                return new Vector2Int(x, y);
            }
        }

        return null;
    }

    private bool CanPlaceFarmlandChunk(int x, int y, int w, int h, bool hasCity, int minDist)
    {
        if (!IsInBounds(x, y) || !IsInBounds(x + w - 1, y + h - 1))
        {
            return false;
        }

        if (hasCity && DistanceToActiveCityBounds(x, y, w, h) < minDist)
        {
            return false;
        }

        if (IsNearSea(x, y, w, h, 1))
        {
            return false;
        }

        if (!CheckAreaEmpty(x, y, w, h))
        {
            return false;
        }

        return CountRoadNetworkNeighbors(x, y) == 0;
    }

    /// <summary>
    /// Generates clustered forest groves outside the city at a configurable distance from the city bounds.
    /// </summary>
    private void GenerateForests()
    {
        List<StructureData> availableTrees = GetAvailableTreeChunks();
        if (availableTrees.Count == 0 || forestClusterCount <= 0 || treesPerForestCluster <= 0) return;

        bool hasCity = hasCityOrigin || forceCityWithoutOrigin;
        int minDist = Mathf.Max(1, minForestDistanceFromCity);
        int maxDist = Mathf.Max(minDist + 4, maxForestDistanceFromCity);

        for (int cluster = 0; cluster < forestClusterCount; cluster++)
        {
            Vector2Int? clusterCenter = FindForestClusterCenter(hasCity, minDist, maxDist);
            if (!clusterCenter.HasValue) continue;

            Vector2Int center = clusterCenter.Value;
            int placedInCluster = 0;
            int maxAttempts = treesPerForestCluster * 6;

            for (int attempt = 0; attempt < maxAttempts && placedInCluster < treesPerForestCluster; attempt++)
            {
                StructureData chosenTree = availableTrees[Random.Range(0, availableTrees.Count)];
                int w = Mathf.Max(1, (int)chosenTree.footprint.x);
                int h = Mathf.Max(1, (int)chosenTree.footprint.y);

                float angle = Random.Range(0f, Mathf.PI * 2f);
                // Bias toward the grove center for denser cores and tapered edges
                float dist = ((Random.value + Random.value) * 0.5f) * forestClusterRadius;
                int x = Mathf.RoundToInt(center.x + Mathf.Cos(angle) * dist);
                int y = Mathf.RoundToInt(center.y + Mathf.Sin(angle) * dist);

                if (!IsInBounds(x, y) || !IsInBounds(x + w - 1, y + h - 1)) continue;
                if (hasCity && DistanceToActiveCityBounds(x, y, w, h) < minDist) continue;
                if (IsNearSea(x, y, w, h, minForestDistanceFromSea)) continue;
                if (!CheckAreaEmpty(x, y, w, h)) continue;
                if (CountRoadNetworkNeighbors(x, y) > 0) continue;

                MarkGridAndQueue(x, y, w, h, CellType.Tree, chosenTree);
                placedInCluster++;
            }
        }
    }

    private Vector2Int? FindForestClusterCenter(bool hasCity, int minDist, int maxDist)
    {
        for (int attempt = 0; attempt < 60; attempt++)
        {
            int x = Random.Range(4, Mathf.Max(5, mapWidth - 4));
            int y = Random.Range(4, Mathf.Max(5, mapLength - 4));
            if (!IsInBounds(x, y) || cityGrid[x, y] != CellType.Empty) continue;

            if (hasCity)
            {
                int dist = DistanceToActiveCityBounds(x, y, 1, 1);
                if (dist < minDist || dist > maxDist) continue;
            }

            if (IsNearSea(x, y, 1, 1, minForestDistanceFromSea)) continue;

            return new Vector2Int(x, y);
        }
        return null;
    }

    private bool IsNearSea(int startX, int startY, int width, int height, int minDist)
    {
        if (oceanChunkGrid == null || minDist <= 0) return false;

        int macroWidth = oceanChunkGrid.GetLength(0);
        int macroHeight = oceanChunkGrid.GetLength(1);
        int minMacroX = Mathf.Max(0, (startX - minDist) / 4);
        int maxMacroX = Mathf.Min(macroWidth - 1, (startX + width - 1 + minDist) / 4);
        int minMacroY = Mathf.Max(0, (startY - minDist) / 4);
        int maxMacroY = Mathf.Min(macroHeight - 1, (startY + height - 1 + minDist) / 4);

        int endX = startX + width - 1;
        int endY = startY + height - 1;

        for (int mx = minMacroX; mx <= maxMacroX; mx++)
        {
            for (int my = minMacroY; my <= maxMacroY; my++)
            {
                if (!oceanChunkGrid[mx, my]) continue;

                int seaMinX = mx * 4;
                int seaMaxX = seaMinX + 3;
                int seaMinY = my * 4;
                int seaMaxY = seaMinY + 3;

                int dx = endX < seaMinX ? seaMinX - endX : (startX > seaMaxX ? startX - seaMaxX : 0);
                int dy = endY < seaMinY ? seaMinY - endY : (startY > seaMaxY ? startY - seaMaxY : 0);
                if (Mathf.Max(dx, dy) < minDist)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private int DistanceToActiveCityBounds(int startX, int startY, int width, int height)
    {
        GetCityBounds(out int minX, out int maxX, out int minY, out int maxY);
        int endX = startX + width - 1;
        int endY = startY + height - 1;

        int dx = 0;
        if (endX < minX) dx = minX - endX;
        else if (startX > maxX) dx = startX - maxX;

        int dy = 0;
        if (endY < minY) dy = minY - endY;
        else if (startY > maxY) dy = startY - maxY;

        return Mathf.Max(dx, dy);
    }

    /// <summary>
    /// Applies road speed bonuses, alleyway cover, and line-of-sight blocking to MapManager's OverlayTiles.
    /// </summary>
    public void ApplyTacticalTileData(MapManager mapManager)
    {
        if (mapManager == null || mapManager.map == null || cityGrid == null) return;

        foreach (KeyValuePair<Vector2Int, OverlayTile> kvp in mapManager.map)
        {
            OverlayTile tile = kvp.Value;
            if (tile == null) continue;

            Vector2Int pos = kvp.Key;
            if (!IsInBounds(pos.x, pos.y)) continue;

            CellType cellType = cityGrid[pos.x, pos.y];
            tile.cityCellType = cellType;

            switch (cellType)
            {
                case CellType.Road:
                    tile.movementCostMultiplier = 75;
                    tile.coverBonus = 0;
                    tile.blocksLineOfSight = false;
                    break;
                case CellType.Plaza:
                    tile.movementCostMultiplier = 85;
                    tile.coverBonus = 0;
                    tile.blocksLineOfSight = false;
                    break;
                case CellType.SideRoad:
                    tile.movementCostMultiplier = 90;
                    tile.coverBonus = IsFlankedByBuildings(pos.x, pos.y) ? 15 : 5;
                    tile.blocksLineOfSight = false;
                    break;
                case CellType.Barricade:
                    tile.movementCostMultiplier = 100;
                    tile.coverBonus = 25;
                    tile.blocksLineOfSight = true;
                    if (destructibleBarricadePrefab == null) tile.isBlocked = true;
                    break;
                case CellType.Building:
                case CellType.Wall:
                case CellType.Gate:
                case CellType.Tower:
                case CellType.Landmark:
                    tile.movementCostMultiplier = 100;
                    tile.coverBonus = 0;
                    tile.blocksLineOfSight = true;
                    if (cellType == CellType.Wall || cellType == CellType.Gate)
                    {
                        tile.isBlocked = true;
                        int hp = (cellType == CellType.Wall && woodenWalls) ? 100 : 200;
                        tile.wallMaxHp = hp;
                        tile.wallCurrentHp = hp;
                    }
                    break;
                case CellType.River:
                    tile.movementCostMultiplier = 100;
                    tile.coverBonus = 0;
                    tile.blocksLineOfSight = false;
                    tile.isBlocked = true;
                    break;
                default:
                    tile.movementCostMultiplier = 100;
                    tile.coverBonus = 0;
                    tile.blocksLineOfSight = false;
                    break;
            }
        }
    }

    /// <summary>
    /// Checks if a mathematical rectangle on the grid is entirely empty.
    /// </summary>
    private bool CheckAreaEmpty(int startX, int startY, int width, int height)
    {
        for (int x = startX; x < startX + width; x++)
        {
            for (int y = startY; y < startY + height; y++)
            {
                if (cityGrid[x, y] != CellType.Empty) return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Claims the space on the mathematical grid, and adds the structure to the placement queue.
    /// </summary>
    private void MarkGridAndQueue(int startX, int startY, int width, int height, CellType type, StructureData data)
    {
        if (data == null) return;

        // Prevent arrays from going out of bounds if an extreme offset pushes placement too far!
        if (startX < 0 || startY < 0 || startX + width > mapWidth || startY + height > mapLength) return;

        //Claim the area on our virtual math grid so nothing else spawns here
        for (int x = startX; x < startX + width; x++)
        {
            for (int y = startY; y < startY + height; y++)
            {
                cityGrid[x, y] = type;
            }
        }

        //Add to queue for the Placer to handle visually later
        placementQueue.Add(new PlacementJob
        {
            data = data,
            position = new Vector3Int(startX, startY, 0),
            clearWalkableLayer = ShouldClearWalkableLayer(type)
        });
    }

    private bool ShouldClearWalkableLayer(CellType type)
    {
        return type == CellType.Building ||
               type == CellType.Tower ||
               type == CellType.Landmark ||
               type == CellType.Tree ||
               type == CellType.River;
    }

    /// <summary>
    /// Updates the procedural city grid when a wall or gate tile is breached during battle.
    /// </summary>
    public void ClearCityWallOrGateCell(Vector2Int pos)
    {
        if (cityGrid == null || !IsInBounds(pos.x, pos.y))
        {
            return;
        }

        CellType existing = cityGrid[pos.x, pos.y];
        if (existing == CellType.Wall)
        {
            cityGrid[pos.x, pos.y] = CellType.Empty;
        }
        else if (existing == CellType.Gate)
        {
            cityGrid[pos.x, pos.y] = CellType.Road;
        }
    }

    /// <summary>
    /// Projects height-accurate isometric shadows onto FloorDecal from structure layers (+1..+10)
    /// and adds subtle ambient occlusion along structure bases.
    /// </summary>
    private void GenerateProjectedShadows()
    {
        if (placer == null || placer.targetTilemaps == null || cityGrid == null) return;

        // Resolve height offset for each layer index in StructurePlacer.targetTilemaps.
        int[] layerHeights = new int[placer.targetTilemaps.Count];
        for (int i = 0; i < layerHeights.Length; i++)
        {
            Tilemap tm = placer.targetTilemaps[i];
            int h = 0;
            if (tm != null)
            {
                string trimmed = tm.gameObject.name.Trim();
                if ((trimmed.StartsWith("+") || trimmed.StartsWith("-")) && int.TryParse(trimmed, out int parsed))
                {
                    h = parsed;
                }
            }
            layerHeights[i] = h;
        }

        // 1. Directional height-projected shadows from upper structure layers (+1..+10)
        foreach (PlacementJob job in placementQueue)
        {
            if (job.data == null || job.data.layers == null || job.populateWalkableLayer) continue;

            int layerCount = Mathf.Min(job.data.layers.Count, layerHeights.Length);
            for (int layerIdx = 0; layerIdx < layerCount; layerIdx++)
            {
                int h = layerHeights[layerIdx];
                if (h < 1) continue;

                LayerData layer = job.data.layers[layerIdx];
                if (layer.columns == null) continue;

                for (int lx = 0; lx < layer.columns.Count; lx++)
                {
                    ColumnData col = layer.columns[lx];
                    if (col.rows == null) continue;

                    for (int ly = 0; ly < col.rows.Count; ly++)
                    {
                        if (col.rows[ly] < 0) continue;

                        // Un-shift the isometric (+h, +h) height offset to find the ground footprint.
                        int baseX = job.position.x + lx - h;
                        int baseY = job.position.y + ly - h;

                        int shadowX = baseX + Mathf.RoundToInt(h * shadowDirection.x);
                        int shadowY = baseY + Mathf.RoundToInt(h * shadowDirection.y);
                        TryStampShadow(shadowX, shadowY);
                    }
                }
            }
        }

        // 2. Grounding ambient occlusion along front-facing structure bases
        if (!enableAmbientOcclusion) return;

        for (int x = 1; x < mapWidth; x++)
        {
            for (int y = 1; y < mapLength; y++)
            {
                CellType cell = cityGrid[x, y];
                if (cell != CellType.Building && cell != CellType.Wall &&
                    cell != CellType.Tower && cell != CellType.Landmark && cell != CellType.Tree)
                {
                    continue;
                }

                TryStampShadow(x - 1, y);
                TryStampShadow(x, y - 1);
            }
        }
    }

    private void TryStampShadow(int x, int y)
    {
        if (!IsInBounds(x, y)) return;
        CellType ground = cityGrid[x, y];
        if (ground == CellType.Building || ground == CellType.Wall ||
            ground == CellType.Tower || ground == CellType.Landmark)
        {
            return;
        }

        placer.PlaceShadowTile(new Vector3Int(x, y, 0), shadowColor);
    }
}