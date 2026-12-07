using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// Sets up a battle from detached campaign snapshots. Automatically places each type of unit in formation with itself on its half of the map.
/// </summary>
public class BattleSetup : MonoBehaviour
{
    public static BattleSetup i;
    [SerializeField] private FieldCharacter fieldCharacterPrefab;
    [SerializeField] private DeploymentPhaseUI deploymentPhaseUI;
    [SerializeField] SpeechStitcher speechStitcher;
    [SerializeField] private int enemyDeploymentDistance = 50;
    [Header("Deployment Zones")]
    [SerializeField] private int deploymentZoneSize = 28;
    [SerializeField] private int surroundingTilePadding = 4;
    [SerializeField] private float deploymentZoneLineWidth = 0.14f;
    [SerializeField] private Color deploymentZoneColor = Color.yellow;
    private UnitBase selectedUnitBase;
    private FieldCharacter firstDeployedCharacter;
    private FieldCharacter lastDeployedCharacter;
    private readonly List<UnitDeploymentCount> deploymentCounts = new List<UnitDeploymentCount>();
    private readonly Dictionary<UnitBase, Queue<VeterancyBatch>> playerVeterancyQueues = new Dictionary<UnitBase, Queue<VeterancyBatch>>();
    private List<string> deploymentSpeech;

    private class VeterancyBatch
    {
        public int veterancy;
        public int remaining;
    }
    private List<string> enemyDeploymentSpeech;
    private BattleArmyData enemyArmy;
    private int initialPlayerUnitCount;
    private int initialEnemyUnitCount;
    private LineRenderer playerDeploymentZoneBoundary;
    private bool deploymentZonesInitialized;
    private bool isSiegeBattle;
    private bool playerAttacking = true;
    private bool hasCityBounds;
    private RectInt activeCityBounds;
    public RectInt PlayerDeploymentZone { get; private set; }
    public RectInt EnemyDeploymentZone { get; private set; }
    public int SelectedUnitCount => selectedUnitBase == null
        ? 0
        : deploymentCounts.Find(item => item.unitBase == selectedUnitBase)?.count ?? 0;
    public int SelectedUnitFormationFootprint => selectedUnitBase != null ? selectedUnitBase.FormationFootprint : 1;

    void Awake()
    {
        if (i == null)
        {
            i = this;
        }

    }

    private void OnDestroy()
    {
        if (MouseController.i != null)
        {
            MouseController.i.deploymentTileClicked -= DeploySelectedUnit;
        }

        ClearPlayerDeploymentZoneBoundary();
    }

    void Start()
    {
        if (MouseController.i == null)
        {
            Debug.LogError("BattleSetup requires a MouseController in the scene.");
            return;
        }

        MouseController.i.deploymentTileClicked += DeploySelectedUnit;
        BattleMapMessenger bMessenger = FindAnyObjectByType<BattleMapMessenger>(); //get the battle map messenger

        if (bMessenger == null || bMessenger.playerArmy == null)
        {
            Debug.LogError("BattleSetup requires a BattleMapMessenger with a player army.");
            return;
        }

        SetupBattle(bMessenger.playerArmy, bMessenger.enemyArmy);
    }

    public void SetupBattle(BattleArmyData playerArmy, BattleArmyData enemyArmy)
    {
        FieldCharacter.ResetBattleAnnouncements();
        firstDeployedCharacter = null;
        lastDeployedCharacter = null;
        BattleManager.i.SetBattleSpeed(0); //set the battle speed to paused to start
        this.enemyArmy = enemyArmy;
        
        //pick a region for the player to be able to place their units (TODO)

        BattleMapMessenger battleMapMessenger = FindAnyObjectByType<BattleMapMessenger>();
        if (battleMapMessenger == null)
        {
            Debug.LogError("BattleSetup requires a BattleMapMessenger.");
            return;
        }
        cachedMessenger = battleMapMessenger;

        deploymentCounts.Clear();
        deploymentCounts.AddRange(battleMapMessenger.unitDeploymentCounts);
        BuildVeterancyQueues(playerArmy, playerVeterancyQueues);
        initialPlayerUnitCount = CountDeploymentUnits(deploymentCounts);
        if (initialPlayerUnitCount == 0 && playerArmy != null)
        {
            initialPlayerUnitCount = CountArmyUnits(playerArmy);
        }
        initialEnemyUnitCount = CountArmyUnits(enemyArmy);

        if (battleMapMessenger.battleContext != null)
        {
            battleMapMessenger.battleContext.playerArmySize = initialPlayerUnitCount;
            battleMapMessenger.battleContext.enemyArmySize = initialEnemyUnitCount;
        }

        if (poolWarmCoroutine != null)
        {
            StopCoroutine(poolWarmCoroutine);
            poolWarmCoroutine = null;
        }
        int totalPoolTarget = initialPlayerUnitCount + initialEnemyUnitCount;
        if (totalPoolTarget > 0)
        {
            poolWarmCoroutine = StartCoroutine(WarmCharacterPoolRoutine(totalPoolTarget));
        }

        deploymentPhaseUI = deploymentPhaseUI != null
            ? deploymentPhaseUI
            : FindAnyObjectByType<DeploymentPhaseUI>();
        deploymentPhaseUI?.Initialize(deploymentCounts);
        if (deploymentPhaseUI != null)
        {
            deploymentPhaseUI.deploymentEnded += EndDeployment;
            deploymentPhaseUI.UpdatePhaseText("Deployment Phase");
        }

        StitchOpeningSpeeches(battleMapMessenger.battleContext);
        CombatMusicManager.i.PlayDeploymentTheme();
        AudioManager.Instance?.PlayAmbience(
            battleMapMessenger.isWinterBattle ? AudioId.winterIncidental : AudioId.summerIncidental);

        BattleUI.i.UpdatePrisonerCount(0); //start off at zero and clear any lingering data
        deploymentZonesInitialized = false;
        StartCoroutine(InitializeDeploymentZonesWhenReady());
    }

    private System.Collections.IEnumerator InitializeDeploymentZonesWhenReady()
    {
        while (MapManager.i == null || MapManager.i.map == null || MapManager.i.map.Count == 0)
        {
            yield return null;
        }

        ComputeDeploymentZones();
        DrawPlayerDeploymentZoneBoundary();
    }

    private void EnsureDeploymentZonesInitialized()
    {
        if (!deploymentZonesInitialized)
        {
            ComputeDeploymentZones();
        }
    }

    private void ComputeDeploymentZones()
    {
        BattleMapMessenger messenger = FindAnyObjectByType<BattleMapMessenger>();
        ProceduralCityGenerator cityGen = FindAnyObjectByType<ProceduralCityGenerator>();

        int mapW = cityGen != null ? cityGen.mapWidth : 64;
        int mapL = cityGen != null ? cityGen.mapLength : 64;
        if (cityGen == null && MapManager.i != null && MapManager.i.WalkableMap != null)
        {
            BoundsInt b = MapManager.i.WalkableMap.cellBounds;
            mapW = Mathf.Max(16, b.size.x);
            mapL = Mathf.Max(16, b.size.y);
        }

        isSiegeBattle = messenger != null && messenger.seedData != null && messenger.seedData.isSiegeBattle;
        playerAttacking = messenger == null || messenger.battleContext == null || messenger.battleContext.playerAttacking;
        activeCityBounds = cityGen != null && (cityGen.HasCityOrigin || isSiegeBattle)
            ? cityGen.ActiveCityBounds
            : default;
        hasCityBounds = isSiegeBattle && activeCityBounds.width > 0 && activeCityBounds.height > 0;

        Vector2 approachDir = messenger != null && messenger.playerApproachDirection != Vector2.zero
            ? messenger.playerApproachDirection.normalized
            : new Vector2(0f, -1f);

        int playerCount = initialPlayerUnitCount > 0
            ? initialPlayerUnitCount
            : (deploymentCounts.Count > 0
                ? CountDeploymentUnits(deploymentCounts)
                : (messenger != null ? CountArmyUnits(messenger.playerArmy) : 0));
        int enemyCount = initialEnemyUnitCount > 0
            ? initialEnemyUnitCount
            : (enemyArmy != null
                ? CountArmyUnits(enemyArmy)
                : (messenger != null ? CountArmyUnits(messenger.enemyArmy) : 0));

        int playerZoneSize = GetScaledDeploymentZoneSize(playerCount, mapW, mapL);
        int enemyZoneSize = GetScaledDeploymentZoneSize(enemyCount, mapW, mapL);
        int[,] terrainSample = messenger != null && messenger.seedData != null ? messenger.seedData.terrainSample : null;

        if (hasCityBounds)
        {
            RectInt cityZone = ClampZoneToMap(activeCityBounds, mapW, mapL);
            if (playerAttacking)
            {
                PlayerDeploymentZone = FindBestSquareZone(playerZoneSize, mapW, mapL, approachDir, true, activeCityBounds, terrainSample);
                EnemyDeploymentZone = cityZone;
            }
            else
            {
                PlayerDeploymentZone = cityZone;
                EnemyDeploymentZone = FindBestSquareZone(enemyZoneSize, mapW, mapL, -approachDir, true, activeCityBounds, terrainSample);
            }
        }
        else
        {
            PlayerDeploymentZone = FindBestSquareZone(playerZoneSize, mapW, mapL, approachDir, false, default, terrainSample);
            EnemyDeploymentZone = FindBestSquareZone(enemyZoneSize, mapW, mapL, -approachDir, false, PlayerDeploymentZone, terrainSample);
        }

        deploymentZonesInitialized = true;
    }

    /// <summary>
    /// Computes a deployment zone side length that scales with the army's total unit count while staying within map bounds.
    /// </summary>
    public int GetScaledDeploymentZoneSize(int armyUnitCount, int mapW, int mapL)
    {
        int minDim = Mathf.Max(8, Mathf.Min(mapW, mapL));
        int maxZoneSize = Mathf.Clamp(Mathf.FloorToInt(minDim * 0.75f / 4f) * 4, 8, minDim);
        int baseSize = Mathf.Max(8, Mathf.RoundToInt(deploymentZoneSize * 0.5f));
        int scaledRaw = baseSize + Mathf.CeilToInt(Mathf.Sqrt(Mathf.Max(0, armyUnitCount)) * 2.5f);
        int rounded = Mathf.RoundToInt(scaledRaw / 4f) * 4;
        return Mathf.Clamp(rounded, 8, maxZoneSize);
    }

    private static int CountDeploymentUnits(List<UnitDeploymentCount> counts)
    {
        if (counts == null)
        {
            return 0;
        }

        int total = 0;
        foreach (UnitDeploymentCount entry in counts)
        {
            if (entry != null)
            {
                total += Mathf.Max(0, entry.count);
            }
        }
        return total;
    }

    private static int CountArmyUnits(BattleArmyData army)
    {
        if (army == null || army.Units == null)
        {
            return 0;
        }

        int total = 0;
        foreach (CampaignUnit unit in army.Units)
        {
            if (unit != null && unit.UnitBase != null)
            {
                total += Mathf.Max(0, Mathf.RoundToInt(unit.UnitHealth));
            }
        }
        return total;
    }

    private RectInt ClampZoneToMap(RectInt zone, int mapW, int mapL)
    {
        int xMin = Mathf.Clamp(zone.xMin, 0, Mathf.Max(0, mapW - 1));
        int yMin = Mathf.Clamp(zone.yMin, 0, Mathf.Max(0, mapL - 1));
        int xMax = Mathf.Clamp(zone.xMax, xMin + 1, mapW);
        int yMax = Mathf.Clamp(zone.yMax, yMin + 1, mapL);
        return new RectInt(xMin, yMin, xMax - xMin, yMax - yMin);
    }

    private RectInt FindBestSquareZone(
        int zoneSize,
        int mapW,
        int mapL,
        Vector2 preferredSideDir,
        bool excludeRect,
        RectInt excludedRect,
        int[,] terrainSample)
    {
        Vector2 mapCenter = new Vector2(mapW * 0.5f, mapL * 0.5f);
        int maxStartX = Mathf.Max(0, mapW - zoneSize);
        int maxStartY = Mathf.Max(0, mapL - zoneSize);

        RectInt bestZone = new RectInt(0, 0, Mathf.Min(zoneSize, mapW), Mathf.Min(zoneSize, mapL));
        float bestScore = float.NegativeInfinity;

        for (int x = 0; x <= maxStartX; x += 4)
        {
            for (int y = 0; y <= maxStartY; y += 4)
            {
                RectInt candidate = new RectInt(x, y, zoneSize, zoneSize);
                if (excludeRect && excludedRect.width > 0 && excludedRect.height > 0 && candidate.Overlaps(excludedRect))
                {
                    continue;
                }

                Vector2 center = new Vector2(x + zoneSize * 0.5f, y + zoneSize * 0.5f);
                float sideAlignment = Vector2.Dot((center - mapCenter).normalized, preferredSideDir);
                int validTileCount = CountValidLogicTilesInZone(candidate, excludeRect, excludedRect, terrainSample);
                if (validTileCount == 0)
                {
                    continue;
                }

                float score = validTileCount + sideAlignment * (zoneSize * zoneSize * 0.75f);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestZone = candidate;
                }
            }
        }

        if (float.IsNegativeInfinity(bestScore))
        {
            int fallbackX = Mathf.Clamp(Mathf.RoundToInt((mapCenter.x + preferredSideDir.x * mapW * 0.25f - zoneSize * 0.5f) / 4f) * 4, 0, maxStartX);
            int fallbackY = Mathf.Clamp(Mathf.RoundToInt((mapCenter.y + preferredSideDir.y * mapL * 0.25f - zoneSize * 0.5f) / 4f) * 4, 0, maxStartY);
            bestZone = new RectInt(fallbackX, fallbackY, Mathf.Min(zoneSize, mapW), Mathf.Min(zoneSize, mapL));
        }

        return ExpandZoneWithSurroundingMargin(bestZone, surroundingTilePadding, mapW, mapL, excludeRect, excludedRect);
    }

    private RectInt ExpandZoneWithSurroundingMargin(
        RectInt zone,
        int padding,
        int mapW,
        int mapL,
        bool excludeRect,
        RectInt excludedRect)
    {
        if (padding <= 0)
        {
            return zone;
        }

        int xMin = Mathf.Max(0, zone.xMin - padding);
        int yMin = Mathf.Max(0, zone.yMin - padding);
        int xMax = Mathf.Min(mapW, zone.xMax + padding);
        int yMax = Mathf.Min(mapL, zone.yMax + padding);

        if (excludeRect && excludedRect.width > 0 && excludedRect.height > 0)
        {
            if (yMax > excludedRect.yMin && yMin < excludedRect.yMax)
            {
                if (zone.xMax <= excludedRect.xMin) xMax = Mathf.Min(xMax, excludedRect.xMin);
                if (zone.xMin >= excludedRect.xMax) xMin = Mathf.Max(xMin, excludedRect.xMax);
            }

            if (xMax > excludedRect.xMin && xMin < excludedRect.xMax)
            {
                if (zone.yMax <= excludedRect.yMin) yMax = Mathf.Min(yMax, excludedRect.yMin);
                if (zone.yMin >= excludedRect.yMax) yMin = Mathf.Max(yMin, excludedRect.yMax);
            }
        }

        return new RectInt(xMin, yMin, Mathf.Max(1, xMax - xMin), Mathf.Max(1, yMax - yMin));
    }

    private int CountValidLogicTilesInZone(
        RectInt zone,
        bool excludeRect,
        RectInt excludedRect,
        int[,] terrainSample)
    {
        if (MapManager.i == null || MapManager.i.map == null)
        {
            return 0;
        }

        int count = 0;
        int sampleW = terrainSample != null ? terrainSample.GetLength(0) : 0;
        int sampleH = terrainSample != null ? terrainSample.GetLength(1) : 0;

        for (int x = zone.xMin; x < zone.xMax; x++)
        {
            for (int y = zone.yMin; y < zone.yMax; y++)
            {
                Vector2Int pos = new Vector2Int(x, y);
                if (excludeRect && excludedRect.Contains(pos))
                {
                    continue;
                }

                if (!MapManager.i.TryGetOverlayTile(pos, out OverlayTile tile) || tile == null || tile.isBlocked)
                {
                    continue;
                }

                if (terrainSample != null && sampleW > 0 && sampleH > 0)
                {
                    int sx = Mathf.Clamp(x, 0, sampleW - 1);
                    int sy = Mathf.Clamp(y, 0, sampleH - 1);
                    int pixel = terrainSample[sx, sy];
                    if (pixel == 0 || pixel == 5)
                    {
                        continue;
                    }
                }

                count++;
            }
        }

        return count;
    }

    public bool IsTileInPlayerDeploymentZone(OverlayTile tile)
    {
        if (tile == null || tile.isBlocked || tile.RestingObject != null)
        {
            return false;
        }

        EnsureDeploymentZonesInitialized();
        Vector2Int pos = tile.gridLocation;
        if (!PlayerDeploymentZone.Contains(pos))
        {
            return false;
        }

        if (hasCityBounds)
        {
            if (playerAttacking && activeCityBounds.Contains(pos))
            {
                return false;
            }

            if (!playerAttacking && !activeCityBounds.Contains(pos))
            {
                return false;
            }
        }

        return true;
    }

    public bool IsTileInEnemyDeploymentZone(OverlayTile tile)
    {
        if (tile == null || tile.isBlocked || tile.RestingObject != null)
        {
            return false;
        }

        EnsureDeploymentZonesInitialized();
        Vector2Int pos = tile.gridLocation;
        if (!EnemyDeploymentZone.Contains(pos))
        {
            return false;
        }

        if (hasCityBounds)
        {
            if (playerAttacking && !activeCityBounds.Contains(pos))
            {
                return false;
            }

            if (!playerAttacking && activeCityBounds.Contains(pos))
            {
                return false;
            }
        }

        return true;
    }

    private void DrawPlayerDeploymentZoneBoundary()
    {
        ClearPlayerDeploymentZoneBoundary();

        if (MapManager.i == null || MapManager.i.WalkableMap == null || PlayerDeploymentZone.width <= 0 || PlayerDeploymentZone.height <= 0)
        {
            return;
        }

        var tilemap = MapManager.i.WalkableMap;
        Vector3 minCenter = tilemap.GetCellCenterWorld(new Vector3Int(PlayerDeploymentZone.xMin, PlayerDeploymentZone.yMin, 0));
        Vector3 xStep = tilemap.GetCellCenterWorld(new Vector3Int(PlayerDeploymentZone.xMin + 1, PlayerDeploymentZone.yMin, 0)) - minCenter;
        Vector3 yStep = tilemap.GetCellCenterWorld(new Vector3Int(PlayerDeploymentZone.xMin, PlayerDeploymentZone.yMin + 1, 0)) - minCenter;

        Vector3 cornerBottom = minCenter - (xStep + yStep) * 0.5f;
        Vector3 cornerRight = cornerBottom + xStep * PlayerDeploymentZone.width;
        Vector3 cornerTop = cornerRight + yStep * PlayerDeploymentZone.height;
        Vector3 cornerLeft = cornerBottom + yStep * PlayerDeploymentZone.height;

        GameObject boundaryObj = new GameObject("Player Deployment Zone");
        playerDeploymentZoneBoundary = boundaryObj.AddComponent<LineRenderer>();
        playerDeploymentZoneBoundary.useWorldSpace = true;
        playerDeploymentZoneBoundary.loop = true;
        playerDeploymentZoneBoundary.positionCount = 4;
        playerDeploymentZoneBoundary.startWidth = deploymentZoneLineWidth;
        playerDeploymentZoneBoundary.endWidth = deploymentZoneLineWidth;
        playerDeploymentZoneBoundary.startColor = deploymentZoneColor;
        playerDeploymentZoneBoundary.endColor = deploymentZoneColor;
        playerDeploymentZoneBoundary.sortingLayerName = "Floor Highlight";
        playerDeploymentZoneBoundary.sortingOrder = 5;
        playerDeploymentZoneBoundary.material = new Material(Shader.Find("Sprites/Default"));
        playerDeploymentZoneBoundary.SetPositions(new[]
        {
            cornerBottom,
            cornerRight,
            cornerTop,
            cornerLeft
        });
    }

    private void ClearPlayerDeploymentZoneBoundary()
    {
        if (playerDeploymentZoneBoundary != null)
        {
            Destroy(playerDeploymentZoneBoundary.gameObject);
            playerDeploymentZoneBoundary = null;
        }
    }

    public void SelectUnitBase(UnitBase unitBase)
    {
        if (BattleManager.i.battleState != BattleState.Deployment)
        {
            return;
        }

        selectedUnitBase = deploymentCounts.Exists(item => item.unitBase == unitBase && item.count > 0)
            ? unitBase
            : null;
    }

    private BattleMapMessenger cachedMessenger;
    private readonly Queue<FieldCharacter> characterPool = new Queue<FieldCharacter>();
    private Transform characterPoolRoot;
    private Coroutine poolWarmCoroutine;
    private const int PoolWarmPerFrame = 20;

    private BattleMapMessenger GetMessenger()
    {
        if (cachedMessenger == null)
        {
            cachedMessenger = FindAnyObjectByType<BattleMapMessenger>();
        }
        return cachedMessenger;
    }

    private bool EnsureFieldCharacterPrefab()
    {
        if (fieldCharacterPrefab != null) return true;
        fieldCharacterPrefab = FindAnyObjectByType<FieldCharacter>();
        return fieldCharacterPrefab != null;
    }

    private void EnsurePoolRoot()
    {
        if (characterPoolRoot != null) return;
        GameObject rootObj = new GameObject("FieldCharacterPool");
        rootObj.SetActive(false);
        characterPoolRoot = rootObj.transform;
    }

    private System.Collections.IEnumerator WarmCharacterPoolRoutine(int targetCount)
    {
        if (!EnsureFieldCharacterPrefab()) yield break;
        EnsurePoolRoot();

        int spawned = 0;
        while (characterPool.Count < targetCount && spawned < targetCount)
        {
            int batch = Mathf.Min(PoolWarmPerFrame, targetCount - characterPool.Count);
            for (int i = 0; i < batch; i++)
            {
                FieldCharacter pooled = Instantiate(fieldCharacterPrefab, characterPoolRoot);
                characterPool.Enqueue(pooled);
                spawned++;
            }
            yield return null;
        }
        poolWarmCoroutine = null;
    }

    private FieldCharacter RentCharacter()
    {
        while (characterPool.Count > 0)
        {
            FieldCharacter pooled = characterPool.Dequeue();
            if (pooled == null) continue;
            pooled.transform.SetParent(null, false);
            pooled.gameObject.SetActive(true);
            return pooled;
        }

        return Instantiate(fieldCharacterPrefab);
    }

    private void DeploySelectedUnit(OverlayTile tile)
    {
        if (selectedUnitBase == null || !IsTileInPlayerDeploymentZone(tile))
        {
            AudioManager.Instance?.PlaySfx(AudioId.clickError);
            return;
        }

        UnitDeploymentCount deploymentCount = deploymentCounts.Find(item => item.unitBase == selectedUnitBase);
        if (deploymentCount == null || !deploymentCount.TryDecrement())
        {
            selectedUnitBase = null;
            AudioManager.Instance?.PlaySfx(AudioId.clickError);
            return;
        }

        if (!EnsureFieldCharacterPrefab())
        {
            Debug.LogError("BattleSetup requires a FieldCharacter prefab for deployment.");
            deploymentCount.count++;
            return;
        }

        SpawnPlayerUnit(selectedUnitBase, tile, GetMessenger());
        deploymentPhaseUI?.TryDecrement(selectedUnitBase);
        selectedUnitBase = deploymentCount.count > 0 ? selectedUnitBase : null;
    }

    /// <summary>
    /// Deploys the currently selected unit type across a batch of tiles in one pass,
    /// refreshing the deployment UI once at the end.
    /// </summary>
    public void DeploySelectedUnits(IReadOnlyList<OverlayTile> tiles)
    {
        if (tiles == null || tiles.Count == 0 || selectedUnitBase == null)
        {
            return;
        }

        UnitDeploymentCount deploymentCount = deploymentCounts.Find(item => item.unitBase == selectedUnitBase);
        if (deploymentCount == null || deploymentCount.count <= 0)
        {
            selectedUnitBase = null;
            return;
        }

        if (!EnsureFieldCharacterPrefab())
        {
            Debug.LogError("BattleSetup requires a FieldCharacter prefab for deployment.");
            return;
        }

        BattleMapMessenger messenger = GetMessenger();
        UnitBase unitToDeploy = selectedUnitBase;
        int deployedAny = 0;

        for (int i = 0; i < tiles.Count; i++)
        {
            OverlayTile tile = tiles[i];
            if (tile == null || tile.RestingObject != null || !IsTileInPlayerDeploymentZone(tile))
            {
                continue;
            }

            if (!deploymentCount.TryDecrement())
            {
                break;
            }

            SpawnPlayerUnit(unitToDeploy, tile, messenger);
            deployedAny++;
        }

        if (deployedAny > 0)
        {
            deploymentPhaseUI?.TryDecrement(unitToDeploy);
        }

        selectedUnitBase = deploymentCount.count > 0 ? unitToDeploy : null;
    }

    private void SpawnPlayerUnit(UnitBase unitBase, OverlayTile tile, BattleMapMessenger messenger)
    {
        FieldCharacter character = RentCharacter();
        character.PlayerControlled = true;
        character.SetupUnit(unitBase, tile.gridLocation);
        character.SetVeterancy(ConsumeNextVeterancy(playerVeterancyQueues, unitBase));
        if (IsGeneralUnitBase(unitBase))
        {
            character.ConfigureAsGeneral(messenger?.battleContext?.playerGeneral);
        }
        if (messenger != null && messenger.battleContext != null)
        {
            character.ApplyGeneralStatModifiers(messenger.battleContext.playerGeneral, messenger.battleContext.enemyGeneral);
        }
        if (firstDeployedCharacter == null)
        {
            firstDeployedCharacter = character;
        }
        lastDeployedCharacter = character;
    }

    private void EndDeployment()
    {
        selectedUnitBase = null;
        ClearPlayerDeploymentZoneBoundary();

        BattleMapMessenger messenger = FindAnyObjectByType<BattleMapMessenger>();
        if (messenger != null && messenger.battleContext != null)
        {
            if (messenger.battleContext.playerGeneral != null)
            {
                messenger.playerGeneralDeployedOnField = HasDeployedPlayerGeneral();
            }

            int deployedPlayerUnits = CountDeployedPlayerUnits();
            if (deployedPlayerUnits != messenger.battleContext.playerArmySize)
            {
                messenger.battleContext.playerArmySize = deployedPlayerUnits;
                StitchOpeningSpeeches(messenger.battleContext);
            }
        }

        DeployEnemyArmy();
        if (lastDeployedCharacter != null)
        {
            ClickDragCam cameraController = Camera.main?.GetComponent<ClickDragCam>();
            cameraController?.PlaceCamera(lastDeployedCharacter.transform.position);
        }

        FieldCharacter playerSpeaker = FindSpeechSpeaker(true);
        FieldCharacter enemySpeaker = FindSpeechSpeaker(false);
        if (playerSpeaker != null)
        {
            BattlefieldAnnouncer.generalSpeechBubble?.AttachToSpeaker(playerSpeaker.transform);
        }

        firstDeployedCharacter = null;
        lastDeployedCharacter = null;
        BattleManager.i.EndDeployment();
        if (speechStitcher != null)
        {
            StartOpeningSpeeches(playerSpeaker, enemySpeaker);
        }
    }

    private void StartOpeningSpeeches(FieldCharacter playerSpeaker, FieldCharacter enemySpeaker)
    {
        ClickDragCam cameraController = Camera.main != null ? Camera.main.GetComponent<ClickDragCam>() : null;
        if (playerSpeaker != null)
        {
            cameraController?.PlaceCamera(playerSpeaker.transform.position);
        }

        if (deploymentSpeech != null && deploymentSpeech.Count > 0)
        {
            BattlefieldAnnouncer playerBubble = BattlefieldAnnouncer.generalSpeechBubble;
            if (playerBubble != null && playerSpeaker != null)
            {
                playerBubble.AttachToSpeaker(playerSpeaker.transform);
            }
            StartCoroutine(speechStitcher.ReadSpeech(deploymentSpeech, playerBubble, playerSpeaker));
        }

        if (enemyDeploymentSpeech != null && enemyDeploymentSpeech.Count > 0)
        {
            BattlefieldAnnouncer enemyBubble = BattlefieldAnnouncer.GetOrCreateEnemySpeechBubble();
            if (enemyBubble != null && enemySpeaker != null && !enemySpeaker.IsDead)
            {
                enemyBubble.AttachToSpeaker(enemySpeaker.transform);
                StartCoroutine(speechStitcher.ReadSpeech(enemyDeploymentSpeech, enemyBubble, enemySpeaker));
            }
        }
    }

    private void StitchOpeningSpeeches(BattleContext context)
    {
        if (speechStitcher == null)
        {
            deploymentSpeech = new List<string>();
            enemyDeploymentSpeech = new List<string>();
            return;
        }

        deploymentSpeech = speechStitcher.StitchSpeeches(context);
        enemyDeploymentSpeech = context != null && enemyArmy != null && enemyArmy.UnitCount > 0
            ? speechStitcher.StitchSpeeches(context.CreateReversedForEnemy())
            : new List<string>();
    }

    private static int CountDeployedPlayerUnits()
    {
        int count = 0;
        foreach (FieldCharacter character in FieldCharacter.ActiveCharacters)
        {
            if (character != null && character.PlayerControlled && !character.IsDead)
            {
                count++;
            }
        }
        return count;
    }

    private static bool IsGeneralUnitBase(UnitBase unitBase)
    {
        if (unitBase == null)
        {
            return false;
        }

        return (!string.IsNullOrEmpty(unitBase.UnitName) &&
                unitBase.UnitName.IndexOf("General", System.StringComparison.OrdinalIgnoreCase) >= 0)
            || (!string.IsNullOrEmpty(unitBase.name) &&
                unitBase.name.IndexOf("General", System.StringComparison.OrdinalIgnoreCase) >= 0);
    }

    private static bool HasDeployedPlayerGeneral()
    {
        foreach (FieldCharacter character in FieldCharacter.ActiveCharacters)
        {
            if (character == null || !character.PlayerControlled || character.IsDead)
            {
                continue;
            }

            if (character.IsGeneral || (character.Unit != null && IsGeneralUnitBase(character.Unit._base)))
            {
                return true;
            }
        }

        return false;
    }

    private FieldCharacter FindSpeechSpeaker(bool playerControlled = true)
    {
        FieldCharacter generalUnit = null;
        foreach (FieldCharacter character in FieldCharacter.ActiveCharacters)
        {
            if (character == null || character.PlayerControlled != playerControlled || character.IsDead) continue;
            if (character.IsGeneral)
            {
                return character;
            }
            if (generalUnit == null && character.Unit != null && character.Unit._base != null &&
                character.Unit._base.UnitName.IndexOf("General", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                generalUnit = character;
            }
        }

        if (generalUnit != null) return generalUnit;
        if (playerControlled && firstDeployedCharacter != null && !firstDeployedCharacter.IsDead) return firstDeployedCharacter;

        foreach (FieldCharacter character in FieldCharacter.ActiveCharacters)
        {
            if (character != null && character.PlayerControlled == playerControlled && !character.IsDead)
            {
                return character;
            }
        }
        return null;
    }

    private void DeployEnemyArmy()
    {
        if (enemyArmy == null || enemyArmy.Units == null || enemyArmy.Units.Count == 0 || MapManager.i == null)
        {
            return;
        }

        List<FieldCharacter> playerCharacters = FieldCharacter.ActiveCharacters
            .Where(character => character != null && character.PlayerControlled && character.TilePosition != null)
            .ToList();
        if (playerCharacters.Count == 0)
        {
            Debug.LogError("BattleSetup could not deploy the enemy army because no player units were deployed.");
            return;
        }

        Vector2Int playerCenter = Vector2Int.zero;
        foreach (FieldCharacter character in playerCharacters)
        {
            playerCenter += character.TilePosition.gridLocation;
        }

        playerCenter /= playerCharacters.Count;
        Vector2Int mapCenter = Vector2Int.zero;
        if (MapManager.i.map != null && MapManager.i.map.Count > 0)
        {
            foreach (Vector2Int location in MapManager.i.map.Keys)
            {
                mapCenter += location;
            }

            mapCenter /= MapManager.i.map.Count;
        }

        Vector2Int enemyDirection = mapCenter - playerCenter;
        if (enemyDirection == Vector2Int.zero)
        {
            enemyDirection = Vector2Int.up;
        }

        EnsureDeploymentZonesInitialized();
        Vector2Int cardinalEnemyDirection = GetCardinalDirection(enemyDirection);
        Vector2Int enemyAnchor = EnemyDeploymentZone.width > 0 && EnemyDeploymentZone.height > 0
            ? new Vector2Int(
                EnemyDeploymentZone.xMin + EnemyDeploymentZone.width / 2,
                EnemyDeploymentZone.yMin + EnemyDeploymentZone.height / 2)
            : playerCenter + cardinalEnemyDirection * Mathf.Max(1, enemyDeploymentDistance);
        HashSet<OverlayTile> occupiedTiles = new HashSet<OverlayTile>(
            playerCharacters.Select(character => character.TilePosition));
        Dictionary<UnitBase, int> enemyUnitCounts = new Dictionary<UnitBase, int>();
        foreach (CampaignUnit campaignUnit in enemyArmy.Units)
        {
            if (campaignUnit == null || campaignUnit.UnitBase == null)
            {
                continue;
            }

            int unitHealth = Mathf.Max(0, Mathf.RoundToInt(campaignUnit.UnitHealth));
            if (unitHealth == 0)
            {
                continue;
            }

            if (enemyUnitCounts.ContainsKey(campaignUnit.UnitBase))
            {
                enemyUnitCounts[campaignUnit.UnitBase] += unitHealth;
            }
            else
            {
                enemyUnitCounts.Add(campaignUnit.UnitBase, unitHealth);
            }
        }

        int totalEnemyUnits = enemyUnitCounts.Values.Sum();
        int width = Mathf.Max(1, Mathf.CeilToInt(Mathf.Sqrt(totalEnemyUnits)));
        int index = 0;

        BattleMapMessenger messenger = FindAnyObjectByType<BattleMapMessenger>();
        General enemyGeneral = messenger != null && messenger.battleContext != null ? messenger.battleContext.enemyGeneral : null;
        General playerGeneral = messenger != null && messenger.battleContext != null ? messenger.battleContext.playerGeneral : null;
        Dictionary<UnitBase, Queue<VeterancyBatch>> enemyVeterancyQueues = new Dictionary<UnitBase, Queue<VeterancyBatch>>();
        BuildVeterancyQueues(enemyArmy, enemyVeterancyQueues);
        List<OverlayTile> fallbackEnemyTiles = null;
        int fallbackTileCursor = 0;

        foreach (KeyValuePair<UnitBase, int> unitGroup in enemyUnitCounts)
        {
            for (int unitIndex = 0; unitIndex < unitGroup.Value; unitIndex++)
            {
                Vector2Int location = enemyAnchor
                    + cardinalEnemyDirection * (index / width)
                    + GetPerpendicularDirection(cardinalEnemyDirection) * (index % width);
                if (!TryFindAvailableEnemyTileFast(location, enemyAnchor, occupiedTiles, ref fallbackEnemyTiles, ref fallbackTileCursor, out OverlayTile tile))
                {
                    Debug.LogError($"BattleSetup could not find a tile for enemy unit {unitGroup.Key.UnitName}.");
                    continue;
                }

                FieldCharacter character = RentCharacter();
                character.PlayerControlled = false;
                character.SetupUnit(unitGroup.Key, tile.gridLocation);
                character.SetVeterancy(ConsumeNextVeterancy(enemyVeterancyQueues, unitGroup.Key));
                if (IsGeneralUnitBase(unitGroup.Key))
                {
                    character.ConfigureAsGeneral(enemyGeneral);
                }
                if (enemyGeneral != null || playerGeneral != null)
                {
                    character.ApplyGeneralStatModifiers(enemyGeneral, playerGeneral);
                }
                occupiedTiles.Add(tile);
                index++;
            }
        }
    }

    private static void BuildVeterancyQueues(BattleArmyData armyData, Dictionary<UnitBase, Queue<VeterancyBatch>> target)
    {
        target.Clear();
        if (armyData == null || armyData.Units == null)
        {
            return;
        }

        foreach (CampaignUnit campaignUnit in armyData.Units)
        {
            if (campaignUnit == null || campaignUnit.UnitBase == null)
            {
                continue;
            }

            int count = Mathf.Max(1, Mathf.RoundToInt(campaignUnit.UnitHealth));
            if (!target.TryGetValue(campaignUnit.UnitBase, out Queue<VeterancyBatch> queue))
            {
                queue = new Queue<VeterancyBatch>();
                target[campaignUnit.UnitBase] = queue;
            }

            queue.Enqueue(new VeterancyBatch
            {
                veterancy = Mathf.Max(0, campaignUnit.Veterancy),
                remaining = count
            });
        }
    }

    private static int ConsumeNextVeterancy(Dictionary<UnitBase, Queue<VeterancyBatch>> queues, UnitBase unitBase)
    {
        if (unitBase == null || queues == null || !queues.TryGetValue(unitBase, out Queue<VeterancyBatch> queue) || queue.Count == 0)
        {
            return 0;
        }

        VeterancyBatch current = queue.Peek();
        int veterancy = current.veterancy;
        current.remaining--;
        if (current.remaining <= 0)
        {
            queue.Dequeue();
        }
        return veterancy;
    }

    private bool TryFindAvailableEnemyTileFast(
        Vector2Int preferredLocation,
        Vector2Int enemyAnchor,
        HashSet<OverlayTile> occupiedTiles,
        ref List<OverlayTile> fallbackTiles,
        ref int fallbackCursor,
        out OverlayTile tile)
    {
        if (MapManager.i != null
            && MapManager.i.TryGetOverlayTile(preferredLocation, out OverlayTile directTile)
            && IsTileInEnemyDeploymentZone(directTile)
            && !occupiedTiles.Contains(directTile))
        {
            tile = directTile;
            return true;
        }

        if (fallbackTiles == null)
        {
            fallbackTiles = new List<OverlayTile>();
            if (MapManager.i != null && MapManager.i.map != null)
            {
                for (int x = EnemyDeploymentZone.xMin; x < EnemyDeploymentZone.xMax; x++)
                {
                    for (int y = EnemyDeploymentZone.yMin; y < EnemyDeploymentZone.yMax; y++)
                    {
                        if (MapManager.i.TryGetOverlayTile(new Vector2Int(x, y), out OverlayTile candidate)
                            && IsTileInEnemyDeploymentZone(candidate))
                        {
                            fallbackTiles.Add(candidate);
                        }
                    }
                }
                fallbackTiles.Sort((a, b) =>
                {
                    int distA = (a.gridLocation - enemyAnchor).sqrMagnitude;
                    int distB = (b.gridLocation - enemyAnchor).sqrMagnitude;
                    return distA.CompareTo(distB);
                });
            }
        }

        while (fallbackCursor < fallbackTiles.Count)
        {
            OverlayTile candidate = fallbackTiles[fallbackCursor++];
            if (!occupiedTiles.Contains(candidate))
            {
                tile = candidate;
                return true;
            }
        }

        tile = null;
        return false;
    }

    private bool TryFindAvailableEnemyTile(
        Vector2Int location,
        HashSet<OverlayTile> occupiedTiles,
        out OverlayTile tile)
    {
        tile = null;
        int maxSearchRadius = Mathf.Max(enemyDeploymentDistance, Mathf.Max(EnemyDeploymentZone.width, EnemyDeploymentZone.height));
        for (int radius = 0; radius <= maxSearchRadius; radius++)
        {
            for (int x = -radius; x <= radius; x++)
            {
                for (int y = -radius; y <= radius; y++)
                {
                    if (Mathf.Max(Mathf.Abs(x), Mathf.Abs(y)) != radius
                        || !MapManager.i.TryGetOverlayTile(location + new Vector2Int(x, y), out OverlayTile candidate)
                        || !IsTileInEnemyDeploymentZone(candidate)
                        || occupiedTiles.Contains(candidate))
                    {
                        continue;
                    }

                    tile = candidate;
                    return true;
                }
            }
        }

        for (int radius = 0; radius <= maxSearchRadius; radius++)
        {
            for (int x = -radius; x <= radius; x++)
            {
                for (int y = -radius; y <= radius; y++)
                {
                    if (Mathf.Max(Mathf.Abs(x), Mathf.Abs(y)) != radius
                        || !MapManager.i.TryGetOverlayTile(location + new Vector2Int(x, y), out OverlayTile candidate)
                        || candidate == null
                        || candidate.isBlocked
                        || candidate.RestingObject != null
                        || occupiedTiles.Contains(candidate))
                    {
                        continue;
                    }

                    if (hasCityBounds)
                    {
                        if (playerAttacking && !activeCityBounds.Contains(candidate.gridLocation)) continue;
                        if (!playerAttacking && activeCityBounds.Contains(candidate.gridLocation)) continue;
                    }

                    tile = candidate;
                    return true;
                }
            }
        }

        return false;
    }

    private Vector2Int GetCardinalDirection(Vector2Int direction)
    {
        return Mathf.Abs(direction.x) >= Mathf.Abs(direction.y)
            ? new Vector2Int((int)Mathf.Sign(direction.x), 0)
            : new Vector2Int(0, (int)Mathf.Sign(direction.y));
    }

    private Vector2Int GetPerpendicularDirection(Vector2Int direction)
    {
        return new Vector2Int(-direction.y, direction.x);
    }
}