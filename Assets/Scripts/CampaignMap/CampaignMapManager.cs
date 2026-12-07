using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

public class CampaignMapManager : MonoBehaviour
{
    #region fields
    public static CampaignMapManager i;
    [SerializeField] List<Region> regions;
    [SerializeField] List<MapFactionBase> factionBases;
    [SerializeField] List<FieldArmy> startingArmies;
    [SerializeField] List<MapCity> startingCities;
    private List<MapFaction> factions;
    private MapFaction playerFaction;
    public MapFaction PlayerFaction => playerFaction;
    private int turnCount = 0; //starts at zero
    public bool IsWinterTurn => turnCount % 2 != 0;
    private Region highlightedRegion;
    private FieldArmy highlightedArmy;
    private MapCity highlightedCity;

    [SerializeField] Transform unitParent;
    [SerializeField] Transform cityParent;

    [Header("Globally Accessible Fields")]
    [SerializeField] CampaignVictoryCondition victoryCheck;
    [SerializeField] CampaignResultsScreen resultsScreen;
    public List<Region> regionList => regions;
    [SerializeField] Material defaultRegionMaterial; //should just be sprite unlit default
    public Material DefaultRegionMaterial => defaultRegionMaterial;
    public FieldArmy selectedArmy { get; private set; } //an army that is currently selected
    public MapCity selectedCity { get; private set; } //a settlement that is currently selected
    public List<FieldArmy> fieldArmies { get; private set; }
    public List<MapCity> cities { get; private set; }
    #endregion

    #region Helper Scripts
    [SerializeField] CampaignUI campaignUI;
    [SerializeField] CameraEffects cameraEffects;
    [SerializeField] TerrainSampler terrainSampler;
    [SerializeField] BattleMapMessenger battleMapMessenger;
    [SerializeField] FieldArmy fieldArmyPrefab;
    [SerializeField, Min(0.1f)] float battleEngagementDistance = 1f;
    [SerializeField, Min(0.5f)] float reinforcementRadius = 3f;

    [Header("Campaign AI")]
    [SerializeField] private CampaignAISettings aiSettings = new CampaignAISettings();
    #endregion

    private InputSystem_Actions inputActions;
    private Coroutine battleMapTransitionCoroutine;
    private bool isLoadingBattleTransition;
    private bool isProcessingAITurn;
    private FieldArmy pendingPlayerArmy;
    private FieldArmy pendingEnemyArmy;
    private MapCity pendingTargetCity;
    private bool hasPendingBattle => pendingPlayerArmy != null || (pendingEnemyArmy != null && pendingTargetCity != null);
    public bool CanRetreatPendingBattle => hasPendingBattle && pendingPlayerArmy != null;

    void Awake()
    {
        if (i == null)
            i = this;

        //Keyboard actions setup
        inputActions = new InputSystem_Actions();
        inputActions.Player.TestLoadMap.performed += OnTestLoadMap;
        inputActions.Player.Enable();

        MapFaction.OnAnyCurrencyChanged += HandleFactionCurrencyChanged;
    }

    void OnDestroy()
    {
        MapFaction.OnAnyCurrencyChanged -= HandleFactionCurrencyChanged;
        if (inputActions != null)
        {
            inputActions.Player.TestLoadMap.performed -= OnTestLoadMap;
            inputActions.Dispose();
        }
        if (i == this)
        {
            i = null;
        }
    }

    private void HandleFactionCurrencyChanged(MapFaction faction, int newCurrency)
    {
        if (faction != null && faction == playerFaction && campaignUI != null)
        {
            campaignUI.UpdateCurrencyText(newCurrency);
        }
    }

    void Start()
    {
        SetupCampaign("BRE");

        BattleMapMessenger incomingMessenger = SceneTransfer.PassedObject != null
            ? SceneTransfer.PassedObject.GetComponent<BattleMapMessenger>()
            : null;

        if (incomingMessenger != null)
        {
            if (incomingMessenger.campaignSnapshot != null)
            {
                RestoreCampaignState(incomingMessenger.campaignSnapshot);
            }

            if (incomingMessenger.battleOutcome != null && incomingMessenger.battleOutcome.hasOutcome)
            {
                ApplyBattleOutcome(incomingMessenger);
            }

            Destroy(incomingMessenger.gameObject);
            SceneTransfer.ClearPassedObject();
        }
        else
        {
            ClearAllCampaignGeneralScorecards();
        }

        RefreshCampaignHUD();
    }

    private void ClearAllCampaignGeneralScorecards()
    {
        foreach (Noble noble in Resources.FindObjectsOfTypeAll<Noble>())
        {
            noble?.ResetRuntimeGeneral();
        }

        if (fieldArmies != null)
        {
            foreach (FieldArmy army in fieldArmies)
            {
                army?.General?.ClearScorecard();
            }
        }

        if (cities != null)
        {
            foreach (MapCity city in cities)
            {
                if (city == null) continue;
                city.Governor?.AssociatedGeneral?.ClearScorecard();

                if (city.BoardingNobles != null)
                {
                    foreach (Noble noble in city.BoardingNobles)
                    {
                        noble?.AssociatedGeneral?.ClearScorecard();
                    }
                }

                if (city.StationedGenerals != null)
                {
                    foreach (General stationed in city.StationedGenerals)
                    {
                        stationed?.ClearScorecard();
                    }
                }
            }
        }
    }

    public void RefreshCampaignHUD()
    {
        campaignUI.UpdateTurncountText(turnCount);
        if (playerFaction != null)
        {
            campaignUI.UpdateCurrencyText(playerFaction.CurrentCurrency);
        }
        campaignUI.RefreshCityPanelIfOpen();
    }

    private void OnTestLoadMap(InputAction.CallbackContext context)
    {
        if (GlobalEditorSettings.i.MapGenTester && !isLoadingBattleTransition && battleMapTransitionCoroutine == null)
        {
            battleMapTransitionCoroutine = StartCoroutine(BattleMapTransitionTest());
        }
    }

    public IEnumerator BattleMapTransitionTest()
    {
        Debug.Log("TestLoadMap input received.");

        cameraEffects.LerpCamera(new Vector3(worldPosition.x, worldPosition.y, -10f), 1.5f);

        //while this is happening, grab a sample of the to-be battle map and pack it into a seed data
        BattleMapSeedData seedData = new BattleMapSeedData(terrainSampler.TestTerrainSampleAtPosition(worldPosition, 64), highlightedRegion.BiomePalette, highlightedRegion.RegionCapital);
        battleMapMessenger.seedData = seedData;
        battleMapMessenger.RandomizeBattleLighting(IsWinterTurn);

        yield return new WaitForSeconds(1.5f); //forced pause

        yield return cameraEffects.ZoomCamera(1f, 2f, true); //zoom the camera in to the focus

        yield return Fader.i.FadeImage(0.25f, true, Color.black); //fade out the image

        LoadBattleTransition();
    }

    /// <summary>
    /// Loads the transition between the campaign and battle map gen
    /// </summary>
    public void LoadBattleTransition()
    {
        if (isLoadingBattleTransition) return;

        if (battleMapMessenger == null)
        {
            Debug.LogError("Cannot load the battle scene because BattleMapMessenger is not assigned.");
            return;
        }

        isLoadingBattleTransition = true;

        if (battleMapTransitionCoroutine != null)
        {
            StopCoroutine(battleMapTransitionCoroutine);
            battleMapTransitionCoroutine = null;
        }

        SceneTransfer.LoadSceneWithObject("BlankCombatScene", battleMapMessenger.gameObject);
    }

    private Vector2 mousePosition;
    private Vector3 worldPosition;
    void Update()
    {
        if (hasPendingBattle || isLoadingBattleTransition || isProcessingAITurn)
        {
            return;
        }

        if (Mouse.current == null || Camera.main == null)
        {
            return;
        }

        mousePosition = Mouse.current.position.ReadValue();
        worldPosition = Camera.main.ScreenToWorldPoint(mousePosition);
        Collider2D objectCollider = Physics2D.OverlapPoint(worldPosition);

        ResolveHoveredObject(objectCollider, out FieldArmy hoveredArmy, out MapCity hoveredCity, out Region hoveredRegion);
        UpdateHoveredObject(hoveredArmy, hoveredCity, hoveredRegion);

        if (Mouse.current.rightButton.wasPressedThisFrame)
        {
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            {
                return; //so clicking on a city/general UI is possible
            }

            MapCity activeGarrisonCity = selectedCity != null
                ? selectedCity
                : (campaignUI != null ? campaignUI.ActiveCityPanelCity : null);

            if (selectedArmy != null && (hoveredArmy != null || hoveredCity != null || hoveredRegion != null))
            {
                CloseContextMenus();
                IssueArmyRightClickOrder(selectedArmy, hoveredArmy, hoveredCity, hoveredRegion, worldPosition);
            }
            else if (activeGarrisonCity != null && activeGarrisonCity.owner == playerFaction && activeGarrisonCity.HasGarrison && hoveredCity != activeGarrisonCity)
            {
                CloseContextMenus();
                DeployGarrisonAsFieldArmy(activeGarrisonCity, hoveredArmy, hoveredCity, hoveredRegion, worldPosition);
            }
            else
            {
                if (hoveredArmy == null && hoveredCity == null)
                {
                    ClearSelectedObject();
                }
                OpenContextMenu(hoveredArmy, hoveredCity, hoveredRegion);
            }
        }
        else if (Mouse.current.leftButton.wasPressedThisFrame)
        {
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            {
                return;
            }

            CloseContextMenus();
            SelectHoveredObject();
        }
    }

    private void BeginBattle(FieldArmy playerArmy, FieldArmy enemyArmy, bool playerAttacking = true)
    {
        if (isLoadingBattleTransition || battleMapMessenger == null || playerArmy == null || enemyArmy == null)
        {
            return;
        }

        Region battleRegion = playerAttacking
            ? (enemyArmy.currentRegion ?? playerArmy.currentRegion ?? highlightedRegion)
            : (playerArmy.currentRegion ?? enemyArmy.currentRegion ?? highlightedRegion);
        if (battleRegion == null || terrainSampler == null)
        {
            Debug.LogError("Cannot start army battle without a battle region and terrain sampler.");
            return;
        }

        battleMapMessenger.ResetForNewBattle();
        battleMapMessenger.returnSceneName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        battleMapMessenger.playerArmyId = playerArmy.ArmyId;
        battleMapMessenger.enemyArmyId = enemyArmy.ArmyId;
        battleMapMessenger.enemyFactionTag = enemyArmy.owner != null && enemyArmy.owner.fBase != null ? enemyArmy.owner.fBase.FactionTag : null;
        battleMapMessenger.battleWorldPosition = enemyArmy.transform.position;
        battleMapMessenger.battleRegionCode = battleRegion.RegionCode;
        battleMapMessenger.battleRegionName = battleRegion.RegionName;
        battleMapMessenger.playerApproachDirection = ((Vector2)playerArmy.transform.position - (Vector2)enemyArmy.transform.position).normalized;

        battleMapMessenger.playerArmy = new BattleArmyData(playerArmy);
        battleMapMessenger.enemyArmy = new BattleArmyData(enemyArmy);

        Vector2 battlePosition = (playerArmy.transform.position + enemyArmy.transform.position) * 0.5f;
        List<FieldArmy> playerReinforcements = FindReinforcingArmies(playerArmy.owner, battlePosition, playerArmy);
        List<FieldArmy> enemyReinforcements = FindReinforcingArmies(enemyArmy.owner, battlePosition, enemyArmy);
        AppendReinforcements(battleMapMessenger.playerArmy, playerReinforcements, battleMapMessenger.reinforcingPlayerArmyIds);
        AppendReinforcements(battleMapMessenger.enemyArmy, enemyReinforcements, battleMapMessenger.reinforcingEnemyArmyIds);

        battleMapMessenger.SetUnitDeploymentCounts(battleMapMessenger.playerArmy);
        
        battleMapMessenger.battleContext = new BattleContext(
            playerArmy.General,
            enemyArmy.General,
            BattleAutoresolver.CountTotalManpower(battleMapMessenger.playerArmy.Units),
            BattleAutoresolver.CountTotalManpower(battleMapMessenger.enemyArmy.Units),
            playerAttacking)
        {
            playerFactionBanner = playerArmy.owner != null && playerArmy.owner.fBase != null ? playerArmy.owner.fBase.FactionBanner : playerFaction?.fBase?.FactionBanner,
            enemyFactionBanner = enemyArmy.owner != null && enemyArmy.owner.fBase != null ? enemyArmy.owner.fBase.FactionBanner : null
        };
        
        Vector2 samplePos = playerAttacking ? (Vector2)enemyArmy.transform.position : (Vector2)playerArmy.transform.position;
        battleMapMessenger.seedData = new BattleMapSeedData(
            terrainSampler.TestTerrainSampleAtPosition(samplePos, 64),
            battleRegion.BiomePalette,
            battleRegion.RegionCapital);
        battleMapMessenger.RandomizeBattleLighting(IsWinterTurn);

        pendingPlayerArmy = playerArmy;
        pendingEnemyArmy = enemyArmy;
        pendingTargetCity = null;
        AudioManager.Instance?.PlaySfx(AudioId.armiesMeet);
        cameraEffects?.LerpCamera(new Vector3(battlePosition.x, battlePosition.y, -10f), 1.5f);

        FieldArmy attacker = playerAttacking ? playerArmy : enemyArmy;
        FieldArmy defender = playerAttacking ? enemyArmy : playerArmy;
        float extraAttackerManpower = SumArmyManpower(playerAttacking ? playerReinforcements : enemyReinforcements);
        float extraDefenderManpower = SumArmyManpower(playerAttacking ? enemyReinforcements : playerReinforcements);
        campaignUI?.ShowBattleDecision(attacker, defender, battleRegion, extraAttackerManpower, extraDefenderManpower);
    }

    private void IssueArmyRightClickOrder(FieldArmy playerArmy, FieldArmy targetArmy, MapCity targetCity, Region targetRegion, Vector2 destination)
    {
        if (playerArmy == null)
        {
            return;
        }

        if (targetArmy != null && targetArmy != playerArmy && targetArmy.owner == playerFaction)
        {
            float engagementGap = Mathf.Max(0.1f, battleEngagementDistance);
            float distanceToAlly = Vector2.Distance(playerArmy.transform.position, targetArmy.transform.position);
            if (distanceToAlly <= engagementGap)
            {
                MergeArmies(playerArmy, targetArmy);
            }
            else
            {
                if (playerArmy.MoveArmy(targetArmy.currentRegion, targetArmy.transform.position, () => MergeArmies(playerArmy, targetArmy)))
            {
                ClearSiegeForArmy(playerArmy);
            }
            }
        }
        else if (targetArmy != null && targetArmy != playerArmy && targetArmy.StartingOwner != "BRE")
        {
            float engagementGap = Mathf.Max(0.1f, battleEngagementDistance);
            float distanceToEnemy = Vector2.Distance(playerArmy.transform.position, targetArmy.transform.position);

            if (distanceToEnemy <= engagementGap)
            {
                BeginBattle(playerArmy, targetArmy);
            }
            else
            {
                Vector2 engagementPosition = Vector2.MoveTowards(
                    playerArmy.transform.position,
                    targetArmy.transform.position,
                    distanceToEnemy - engagementGap);
                if (playerArmy.MoveArmy(targetArmy.currentRegion, engagementPosition, () => BeginBattle(playerArmy, targetArmy)))
                {
                    ClearSiegeForArmy(playerArmy);
                }
            }
        }
        else if (targetCity != null)
        {
            if (targetCity.owner == playerFaction)
            {
                MoveToCityAndExecute(playerArmy, targetCity, GarrisonArmyInCity);
            }
            else
            {
                MoveToCityAndExecute(playerArmy, targetCity, EngageCity);
            }
        }
        else if (targetRegion != null)
        {
            if (playerArmy.MoveArmy(targetRegion, destination))
            {
                ClearSiegeForArmy(playerArmy);
            }
        }
    }

    public bool DeploySingleUnitFromGarrison(MapCity sourceCity, CampaignUnit unit, Vector2 worldPosition)
    {
        if (sourceCity == null || unit == null || sourceCity.owner != playerFaction)
        {
            return false;
        }

        ResolveWorldDropTarget(worldPosition, out FieldArmy dropArmy, out MapCity dropCity, out Region dropRegion);

        if (dropCity == sourceCity)
        {
            return false;
        }

        if (dropArmy != null && dropArmy.owner == playerFaction)
        {
            List<CampaignUnit> detached = new List<CampaignUnit> { unit };
            if (sourceCity.DetachGarrisonUnits(detached, dropArmy) > 0)
            {
                bool movingGeneralUnit = IsGeneralUnit(unit);
                if (movingGeneralUnit || !sourceCity.HasGarrison)
                {
                    General withdrawn = movingGeneralUnit
                        ? (sourceCity.TakeGovernorForDeployment() ?? sourceCity.TakeGeneralForDeployment())
                        : sourceCity.TakeGeneralForDeployment();
                    if (withdrawn != null && (dropArmy.General == null || dropArmy.General.IsDummyGeneral))
                    {
                        dropArmy.AssignGeneral(withdrawn);
                    }
                    else if (withdrawn != null && dropArmy.General != null && withdrawn != dropArmy.General)
                    {
                        MapCity ungoverned = FindNearestUngovernedFriendlyCity(dropArmy.owner, dropArmy.transform.position);
                        if (ungoverned != null)
                        {
                            ungoverned.SetGovernor(Noble.CreateRuntimeGovernor(withdrawn));
                        }
                        else
                        {
                            sourceCity.BoardGeneral(withdrawn);
                        }
                    }
                }
                EnsureDummyGeneralIfGeneralless(dropArmy, sourceCity);
                RefreshArmyUI(dropArmy);
                RefreshCampaignHUD();
                return true;
            }
            return false;
        }

        if (dropCity != null && dropCity.owner == playerFaction)
        {
            FieldArmy tempTarget = CreateDetachedArmyAt(worldPosition, dropRegion != null ? dropRegion : dropCity.HomeRegion, "Transfer");
            if (tempTarget == null) return false;
            if (sourceCity.DetachGarrisonUnits(new List<CampaignUnit> { unit }, tempTarget) > 0)
            {
                bool movingGeneralUnit = IsGeneralUnit(unit);
                if (movingGeneralUnit || !sourceCity.HasGarrison)
                {
                    General withdrawn = movingGeneralUnit
                        ? (sourceCity.TakeGovernorForDeployment() ?? sourceCity.TakeGeneralForDeployment())
                        : sourceCity.TakeGeneralForDeployment();
                    if (withdrawn != null)
                    {
                        tempTarget.AssignGeneral(withdrawn);
                    }
                }
                dropCity.GarrisonArmy(tempTarget);
                RemoveArmy(tempTarget);
                RefreshCampaignHUD();
                return true;
            }
            RemoveArmy(tempTarget);
            return false;
        }

        FieldArmy spawnedArmy = CreateDetachedArmyAt(
            worldPosition,
            dropRegion != null ? dropRegion : sourceCity.HomeRegion,
            $"{sourceCity.cityName} Detachment",
            sourceCity.transform.position.z);
        if (spawnedArmy == null)
        {
            return false;
        }

        if (sourceCity.DetachGarrisonUnits(new List<CampaignUnit> { unit }, spawnedArmy) <= 0)
        {
            RemoveArmy(spawnedArmy);
            return false;
        }

        bool isGeneralUnit = IsGeneralUnit(unit);
        if (isGeneralUnit || !sourceCity.HasGarrison)
        {
            General withdrawn = isGeneralUnit
                ? (sourceCity.TakeGovernorForDeployment() ?? sourceCity.TakeGeneralForDeployment())
                : sourceCity.TakeGeneralForDeployment();
            if (withdrawn != null) spawnedArmy.AssignGeneral(withdrawn);
        }

        EnsureDummyGeneralIfGeneralless(spawnedArmy, sourceCity);

        SelectDetachedArmy(spawnedArmy);
        return true;
    }

    private static UnitBase cachedGeneralUnitBase;

    private static UnitBase ResolveGeneralUnitBase()
    {
        if (cachedGeneralUnitBase == null)
        {
            cachedGeneralUnitBase = Resources.Load<UnitBase>("Units/General")
                ?? Resources.Load<UnitBase>("Units/General Bodyguard")
                ?? UnitDB.GetObjectByName("General");
        }
        return cachedGeneralUnitBase;
    }

    private static void EnsureGeneralUnitInArmy(FieldArmy army)
    {
        if (army == null || army.General == null)
        {
            return;
        }

        army.units ??= new List<CampaignUnit>();
        for (int i = 0; i < army.units.Count; i++)
        {
            if (IsGeneralUnit(army.units[i]))
            {
                return;
            }
        }

        UnitBase generalUnitBase = ResolveGeneralUnitBase();
        if (generalUnitBase != null)
        {
            army.units.Insert(0, new CampaignUnit(new UnitArmor(0, 0, 0), generalUnitBase));
        }
    }

    private static General CreateDummyGeneralForRegion(Region region, MapFaction owner, string fallbackName = null)
    {
        string regionName = region != null && !string.IsNullOrWhiteSpace(region.RegionName)
            ? region.RegionName
            : (region != null && !string.IsNullOrWhiteSpace(region.RegionCode)
                ? region.RegionCode
                : fallbackName);
        return General.CreateDummyGeneral(regionName, owner);
    }

    private static void EnsureDummyGeneralIfGeneralless(FieldArmy army, MapCity fallbackCity = null)
    {
        if (army == null || army.General != null)
        {
            return;
        }

        Region region = army.currentRegion != null ? army.currentRegion : fallbackCity?.HomeRegion;
        string fallbackName = fallbackCity != null ? fallbackCity.cityName : null;
        army.AssignGeneral(CreateDummyGeneralForRegion(region, army.owner, fallbackName));
    }

    private void RefreshArmyUI(FieldArmy army)
    {
        if (army == null || campaignUI == null)
        {
            return;
        }

        if (selectedArmy == army)
        {
            campaignUI.UpdateHighlightedArmyUI(army);
            campaignUI.ShowArmyContents(army);
        }
        campaignUI.RefreshGeneralDetailsIfOpen(army);
    }

    private static General CreateDummyGeneralForCity(MapCity sourceCity)
    {
        if (sourceCity == null)
        {
            return General.CreateDummyGeneral(null, null);
        }

        return CreateDummyGeneralForRegion(sourceCity.HomeRegion, sourceCity.owner, sourceCity.cityName);
    }

    private static bool IsGeneralUnit(CampaignUnit unit)
    {
        if (unit == null || unit.UnitBase == null)
        {
            return false;
        }

        string assetName = unit.UnitBase.name ?? string.Empty;
        string displayName = unit.UnitBase.UnitName ?? string.Empty;
        return assetName.IndexOf("General", System.StringComparison.OrdinalIgnoreCase) >= 0
            || displayName.IndexOf("General", System.StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public bool SplitSingleUnitFromArmy(FieldArmy sourceArmy, CampaignUnit unit, Vector2 worldPosition)
    {
        if (sourceArmy == null || unit == null || sourceArmy.owner != playerFaction || sourceArmy.units == null)
        {
            return false;
        }

        ResolveWorldDropTarget(worldPosition, out FieldArmy dropArmy, out MapCity dropCity, out Region dropRegion);

        if (dropArmy == sourceArmy)
        {
            return false;
        }

        bool movingGeneralUnit = IsGeneralUnit(unit);

        if (dropArmy != null && dropArmy.owner == playerFaction)
        {
            if (!sourceArmy.units.Remove(unit))
            {
                return false;
            }
            dropArmy.units ??= new List<CampaignUnit>();
            CampaignUnit.AddOrMergeUnit(dropArmy.units, unit);

            if ((movingGeneralUnit || sourceArmy.units.Count == 0)
                && sourceArmy.General != null
                && !sourceArmy.General.IsDummyGeneral)
            {
                General transferredGeneral = sourceArmy.General;
                if (dropArmy.General == null || dropArmy.General.IsDummyGeneral)
                {
                    dropArmy.AssignGeneral(transferredGeneral);
                    sourceArmy.AssignGeneral(null);
                }
                else if (dropArmy.General != transferredGeneral)
                {
                    MapCity ungoverned = FindNearestUngovernedFriendlyCity(dropArmy.owner, dropArmy.transform.position);
                    if (ungoverned != null)
                    {
                        ungoverned.SetGovernor(Noble.CreateRuntimeGovernor(transferredGeneral));
                    }
                    else
                    {
                        FindNearestFriendlyCity(dropArmy.owner, dropArmy.transform.position)?.BoardGeneral(transferredGeneral);
                    }
                    sourceArmy.AssignGeneral(null);
                }
            }

            if (sourceArmy.units.Count > 0)
            {
                EnsureDummyGeneralIfGeneralless(sourceArmy);
                RefreshArmyUI(sourceArmy);
            }
            EnsureDummyGeneralIfGeneralless(dropArmy);
            RefreshArmyUI(dropArmy);
            CleanupEmptySourceArmy(sourceArmy);
            RefreshCampaignHUD();
            return true;
        }

        if (dropCity != null && dropCity.owner == playerFaction)
        {
            if (!sourceArmy.units.Remove(unit))
            {
                return false;
            }
            dropCity.AddToGarrison(unit);
            if ((movingGeneralUnit || sourceArmy.units.Count == 0)
                && sourceArmy.General != null
                && !sourceArmy.General.IsDummyGeneral)
            {
                if (dropCity.Governor == null)
                {
                    dropCity.SetGovernor(Noble.CreateRuntimeGovernor(sourceArmy.General));
                }
                else
                {
                    dropCity.BoardGeneral(sourceArmy.General);
                }
                sourceArmy.AssignGeneral(null);
            }
            if (sourceArmy.units.Count > 0)
            {
                EnsureDummyGeneralIfGeneralless(sourceArmy);
                RefreshArmyUI(sourceArmy);
            }
            CleanupEmptySourceArmy(sourceArmy);
            RefreshCampaignHUD();
            return true;
        }

        if (!sourceArmy.units.Remove(unit))
        {
            return false;
        }

        FieldArmy spawnedArmy = CreateDetachedArmyAt(
            worldPosition,
            dropRegion != null ? dropRegion : sourceArmy.currentRegion,
            $"{sourceArmy.name} Detachment",
            sourceArmy.transform.position.z);
        if (spawnedArmy == null)
        {
            sourceArmy.units.Add(unit);
            return false;
        }

        spawnedArmy.units.Add(unit);
        if ((movingGeneralUnit || sourceArmy.units.Count == 0)
            && sourceArmy.General != null
            && !sourceArmy.General.IsDummyGeneral)
        {
            spawnedArmy.AssignGeneral(sourceArmy.General);
            sourceArmy.AssignGeneral(null);
        }
        EnsureDummyGeneralIfGeneralless(spawnedArmy);
        if (sourceArmy.units.Count > 0)
        {
            EnsureDummyGeneralIfGeneralless(sourceArmy);
            RefreshArmyUI(sourceArmy);
        }
        CleanupEmptySourceArmy(sourceArmy);
        SelectDetachedArmy(spawnedArmy);
        return true;
    }

    public bool MergeArmies(FieldArmy sourceArmy, FieldArmy targetArmy)
    {
        if (sourceArmy == null || targetArmy == null || sourceArmy == targetArmy || sourceArmy.owner != targetArmy.owner)
        {
            return false;
        }

        targetArmy.units ??= new List<CampaignUnit>();

        bool bothHaveDistinctGenerals = sourceArmy.General != null
            && !sourceArmy.General.IsDummyGeneral
            && targetArmy.General != null
            && !targetArmy.General.IsDummyGeneral
            && sourceArmy.General != targetArmy.General;

        if (bothHaveDistinctGenerals)
        {
            MapCity ungovernedCity = FindNearestUngovernedFriendlyCity(targetArmy.owner, targetArmy.transform.position);
            if (ungovernedCity != null)
            {
                ungovernedCity.SetGovernor(Noble.CreateRuntimeGovernor(sourceArmy.General));
                sourceArmy.AssignGeneral(null);

                if (sourceArmy.units != null)
                {
                    for (int idx = 0; idx < sourceArmy.units.Count; idx++)
                    {
                        CampaignUnit candidate = sourceArmy.units[idx];
                        if (IsGeneralUnit(candidate))
                        {
                            sourceArmy.units.RemoveAt(idx);
                            ungovernedCity.AddToGarrison(candidate);
                            break;
                        }
                    }
                }
            }
            else
            {
                int sourceUnitCount = sourceArmy.units != null ? sourceArmy.units.Count : 0;
                if (sourceUnitCount <= 1)
                {
                    return false;
                }

                // Transfer all extra units, leaving the general behind as a single-unit army.
                for (int idx = sourceArmy.units.Count - 1; idx >= 1; idx--)
                {
                    CampaignUnit unit = sourceArmy.units[idx];
                    if (unit != null && unit.UnitBase != null)
                    {
                        CampaignUnit.AddOrMergeUnit(targetArmy.units, unit);
                    }
                    sourceArmy.units.RemoveAt(idx);
                }

                CampaignUnit.ConsolidateSameTypeUnits(targetArmy.units);

                if (targetArmy.owner == playerFaction)
                {
                    selectedCity = null;
                    selectedArmy = targetArmy;
                    campaignUI?.PlaceHighlightCursor(targetArmy.transform);
                    targetArmy.OnUnitSelected(true);
                    campaignUI?.ShowArmyContents(targetArmy);
                }

                RefreshCampaignHUD();
                return true;
            }
        }

        if (sourceArmy.units != null)
        {
            foreach (CampaignUnit unit in sourceArmy.units)
            {
                if (unit != null && unit.UnitBase != null)
                {
                    CampaignUnit.AddOrMergeUnit(targetArmy.units, unit);
                }
            }
            sourceArmy.units.Clear();
        }

        CampaignUnit.ConsolidateSameTypeUnits(targetArmy.units);

        if (sourceArmy.General != null && (targetArmy.General == null || (!sourceArmy.General.IsDummyGeneral && targetArmy.General.IsDummyGeneral)))
        {
            targetArmy.AssignGeneral(sourceArmy.General);
        }
        EnsureDummyGeneralIfGeneralless(targetArmy);

        RemoveArmy(sourceArmy);

        if (targetArmy.owner == playerFaction)
        {
            selectedCity = null;
            selectedArmy = targetArmy;
            campaignUI?.PlaceHighlightCursor(targetArmy.transform);
            targetArmy.OnUnitSelected(true);
            campaignUI?.UpdateHighlightedArmyUI(targetArmy);
            campaignUI?.ShowArmyContents(targetArmy);
            campaignUI?.RefreshGeneralDetailsIfOpen(targetArmy);
        }

        RefreshCampaignHUD();
        return true;
    }

    private void ResolveWorldDropTarget(Vector2 worldPos, out FieldArmy army, out MapCity city, out Region region)
    {
        Collider2D col = Physics2D.OverlapPoint(worldPos);
        ResolveHoveredObject(col, out army, out city, out region);
    }

    private FieldArmy CreateDetachedArmyAt(Vector2 worldPos, Region region, string armyDisplayName, float? overrideZ = null)
    {
        FieldArmy prefabToInstantiate = ResolveFieldArmyPrefab();
        if (prefabToInstantiate == null)
        {
            return null;
        }

        float zPos = overrideZ ?? prefabToInstantiate.transform.position.z;
        FieldArmy spawnedArmy = Instantiate(prefabToInstantiate, new Vector3(worldPos.x, worldPos.y, zPos), Quaternion.identity, unitParent);
        spawnedArmy.name = armyDisplayName;
        spawnedArmy.units?.Clear();
        spawnedArmy.InitializeSpawnedArmy(
            playerFaction,
            region,
            $"{armyDisplayName}_{System.Guid.NewGuid():N}");

        fieldArmies ??= new List<FieldArmy>();
        fieldArmies.Add(spawnedArmy);
        return spawnedArmy;
    }

    private void CleanupEmptySourceArmy(FieldArmy sourceArmy)
    {
        if (sourceArmy != null && (sourceArmy.units == null || sourceArmy.units.Count == 0))
        {
            if (selectedArmy == sourceArmy)
            {
                selectedArmy = null;
            }
            RemoveArmy(sourceArmy);
        }
    }

    private void SelectDetachedArmy(FieldArmy spawnedArmy)
    {
        if (spawnedArmy == null) return;
        selectedCity = null;
        selectedArmy = spawnedArmy;
        campaignUI?.PlaceHighlightCursor(spawnedArmy.transform);
        spawnedArmy.OnUnitSelected(true);
        campaignUI?.UpdateHighlightedArmyUI(spawnedArmy);
        campaignUI?.ShowArmyContents(spawnedArmy);
        campaignUI?.RefreshGeneralDetailsIfOpen(spawnedArmy);
        RefreshCampaignHUD();
    }

    private MapCity FindNearestFriendlyCity(MapFaction faction, Vector2 position)
    {
        if (cities == null || faction == null) return null;
        MapCity nearest = null;
        float bestDist = float.MaxValue;
        foreach (MapCity city in cities)
        {
            if (city == null || city.owner != faction) continue;
            float dist = Vector2.SqrMagnitude((Vector2)city.transform.position - position);
            if (dist < bestDist)
            {
                bestDist = dist;
                nearest = city;
            }
        }
        return nearest;
    }

    private MapCity FindNearestUngovernedFriendlyCity(MapFaction faction, Vector2 position)
    {
        if (cities == null || faction == null) return null;
        MapCity nearest = null;
        float bestDist = float.MaxValue;
        foreach (MapCity city in cities)
        {
            if (city == null || city.owner != faction || city.Governor != null) continue;
            float dist = Vector2.SqrMagnitude((Vector2)city.transform.position - position);
            if (dist < bestDist)
            {
                bestDist = dist;
                nearest = city;
            }
        }
        return nearest;
    }

    private void DeployGarrisonAsFieldArmy(MapCity city, FieldArmy targetArmy, MapCity targetCity, Region targetRegion, Vector2 destination)
    {
        if (city == null || !city.HasGarrison)
        {
            return;
        }

        FieldArmy prefabToInstantiate = ResolveFieldArmyPrefab();
        if (prefabToInstantiate == null)
        {
            Debug.LogWarning("DeployGarrisonAsFieldArmy failed: no FieldArmy prefab available.");
            return;
        }

        FieldArmy spawnedArmy = Instantiate(prefabToInstantiate, city.transform.position, Quaternion.identity, unitParent);
        spawnedArmy.name = $"{city.cityName} Garrison";
        spawnedArmy.units?.Clear();
        General assignedGeneral = city.TakeGeneralForDeployment();
        spawnedArmy.InitializeSpawnedArmy(
            playerFaction,
            city.HomeRegion != null ? city.HomeRegion : targetRegion,
            $"{city.cityName}_Garrison_{System.Guid.NewGuid():N}",
            assignedGeneral);

        city.DetachAllGarrisonToArmy(spawnedArmy);
        EnsureDummyGeneralIfGeneralless(spawnedArmy, city);
        fieldArmies ??= new List<FieldArmy>();
        fieldArmies.Add(spawnedArmy);

        selectedCity = null;
        selectedArmy = spawnedArmy;
        campaignUI?.ShowCityPanel(false);
        campaignUI?.PlaceHighlightCursor(spawnedArmy.transform);
        spawnedArmy.OnUnitSelected(true);
        campaignUI?.UpdateHighlightedArmyUI(spawnedArmy);
        campaignUI?.RefreshGeneralDetailsIfOpen(spawnedArmy);

        // Clamp plain region movement only when no logic-layer TerrainSampler is present
        Vector2 clampedDestination = destination;
        if (targetArmy == null && targetCity == null && (terrainSampler == null || !terrainSampler.EnsureLogicGridCached()))
        {
            float distance = Vector2.Distance(city.transform.position, destination);
            if (distance > spawnedArmy.RemainingMovement && spawnedArmy.RemainingMovement > 0.1f)
            {
                clampedDestination = Vector2.MoveTowards(city.transform.position, destination, spawnedArmy.RemainingMovement - 0.05f);
            }
        }

        IssueArmyRightClickOrder(spawnedArmy, targetArmy, targetCity, targetRegion != null ? targetRegion : city.HomeRegion, clampedDestination);
        RefreshCampaignHUD();
    }

    private FieldArmy ResolveFieldArmyPrefab()
    {
        if (fieldArmyPrefab != null)
        {
            return fieldArmyPrefab;
        }

#if UNITY_EDITOR
        fieldArmyPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<FieldArmy>("Assets/Prefabs/ArmyPrefab.prefab");
        if (fieldArmyPrefab != null)
        {
            return fieldArmyPrefab;
        }
#endif

        fieldArmyPrefab = Resources.Load<FieldArmy>("ArmyPrefab");
        if (fieldArmyPrefab != null)
        {
            return fieldArmyPrefab;
        }

        if (fieldArmies != null)
        {
            foreach (FieldArmy army in fieldArmies)
            {
                if (army != null) return army;
            }
        }

        return null;
    }

    private void MoveToCityAndExecute(FieldArmy playerArmy, MapCity targetCity, System.Action<FieldArmy, MapCity> onArrived)
    {
        if (playerArmy == null || targetCity == null || onArrived == null)
        {
            return;
        }

        float engagementGap = Mathf.Max(0.1f, battleEngagementDistance);
        float distanceToCity = Vector2.Distance(playerArmy.transform.position, targetCity.transform.position);

        if (distanceToCity <= engagementGap)
        {
            onArrived(playerArmy, targetCity);
        }
        else
        {
            Vector2 engagementPosition = Vector2.MoveTowards(
                playerArmy.transform.position,
                targetCity.transform.position,
                distanceToCity - engagementGap);
            if (playerArmy.MoveArmy(targetCity.HomeRegion, engagementPosition, () => onArrived(playerArmy, targetCity)))
            {
                ClearSiegeForArmy(playerArmy);
            }
        }
    }

    private void GarrisonArmyInCity(FieldArmy playerArmy, MapCity targetCity)
    {
        if (playerArmy == null || targetCity == null)
        {
            return;
        }

        if (targetCity.GarrisonArmy(playerArmy))
        {
            RemoveArmy(playerArmy);
            RefreshCampaignHUD();
        }
    }

    private void EngageCity(FieldArmy playerArmy, MapCity targetCity)
    {
        if (playerArmy == null || targetCity == null)
        {
            return;
        }

        // Garrison-less enemy cities fall immediately without a battle
        if (!targetCity.HasGarrison)
        {
            targetCity.OnCityOccupation(playerArmy.owner);
            RefreshCampaignHUD();
            CampaignSaveSystem.SaveToFile(CaptureCampaignState(), CampaignSaveSystem.AutosaveSlot);
            return;
        }

        BeginSiegeBattle(playerArmy, targetCity);
    }

    private void BeginSiegeBattle(FieldArmy playerArmy, MapCity targetCity)
    {
        if (isLoadingBattleTransition || battleMapMessenger == null || playerArmy == null || targetCity == null)
        {
            return;
        }

        Region battleRegion = targetCity.HomeRegion != null ? targetCity.HomeRegion : highlightedRegion;
        if (battleRegion == null || terrainSampler == null)
        {
            Debug.LogError("Cannot start siege battle without a battle region and terrain sampler.");
            return;
        }

        battleMapMessenger.ResetForNewBattle();
        battleMapMessenger.returnSceneName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        battleMapMessenger.playerArmyId = playerArmy.ArmyId;
        battleMapMessenger.targetCityName = targetCity.cityName;
        battleMapMessenger.enemyFactionTag = targetCity.owner != null && targetCity.owner.fBase != null ? targetCity.owner.fBase.FactionTag : null;
        battleMapMessenger.battleWorldPosition = targetCity.transform.position;
        battleMapMessenger.battleRegionCode = battleRegion.RegionCode;
        battleMapMessenger.battleRegionName = battleRegion.RegionName;
        battleMapMessenger.playerApproachDirection = ((Vector2)playerArmy.transform.position - (Vector2)targetCity.transform.position).normalized;

        battleMapMessenger.playerArmy = new BattleArmyData(playerArmy);
        battleMapMessenger.enemyArmy = new BattleArmyData(targetCity.Garrison);

        Vector2 battlePosition = (playerArmy.transform.position + targetCity.transform.position) * 0.5f;
        List<FieldArmy> playerReinforcements = FindReinforcingArmies(playerArmy.owner, battlePosition, playerArmy);
        List<FieldArmy> enemyReinforcements = FindReinforcingArmies(targetCity.owner, targetCity.transform.position, null);
        AppendReinforcements(battleMapMessenger.playerArmy, playerReinforcements, battleMapMessenger.reinforcingPlayerArmyIds);
        AppendReinforcements(battleMapMessenger.enemyArmy, enemyReinforcements, battleMapMessenger.reinforcingEnemyArmyIds);

        battleMapMessenger.SetUnitDeploymentCounts(battleMapMessenger.playerArmy);
        battleMapMessenger.battleContext = new BattleContext(
            playerArmy.General,
            null,
            BattleAutoresolver.CountTotalManpower(battleMapMessenger.playerArmy.Units),
            BattleAutoresolver.CountTotalManpower(battleMapMessenger.enemyArmy.Units),
            true)
        {
            playerFactionBanner = playerArmy.owner != null && playerArmy.owner.fBase != null ? playerArmy.owner.fBase.FactionBanner : playerFaction?.fBase?.FactionBanner,
            enemyFactionBanner = targetCity.owner != null && targetCity.owner.fBase != null ? targetCity.owner.fBase.FactionBanner : null
        };
        battleMapMessenger.seedData = new BattleMapSeedData(
            terrainSampler.TestTerrainSampleAtPosition(targetCity.transform.position, 64),
            battleRegion.BiomePalette,
            targetCity,
            true);
        battleMapMessenger.RandomizeBattleLighting(IsWinterTurn);

        pendingPlayerArmy = playerArmy;
        pendingEnemyArmy = null;
        pendingTargetCity = targetCity;
        cameraEffects.LerpCamera(new Vector3(battlePosition.x, battlePosition.y, -10f), 1.5f);
        campaignUI.ShowSiegeDecision(
            playerArmy,
            targetCity,
            canRetreat: true,
            extraAttackerManpower: SumArmyManpower(playerReinforcements),
            extraDefenderManpower: SumArmyManpower(enemyReinforcements));
    }

    private void EngageCityByAI(FieldArmy aiArmy, MapCity targetCity)
    {
        if (aiArmy == null || targetCity == null || aiArmy.owner == null || targetCity.owner == aiArmy.owner)
        {
            return;
        }

        if (!targetCity.HasGarrison)
        {
            targetCity.OnCityOccupation(aiArmy.owner);
            RefreshCampaignHUD();
            CampaignSaveSystem.SaveToFile(CaptureCampaignState(), CampaignSaveSystem.AutosaveSlot);
            return;
        }

        if (!CampaignAIController.HasSiegeEngine(aiArmy))
        {
            return;
        }

        BeginEnemySiegeBattle(aiArmy, targetCity);
    }

    private void BeginEnemySiegeBattle(FieldArmy aiArmy, MapCity targetCity)
    {
        if (isLoadingBattleTransition || battleMapMessenger == null || aiArmy == null || targetCity == null)
        {
            return;
        }

        Region battleRegion = targetCity.HomeRegion != null ? targetCity.HomeRegion : aiArmy.currentRegion;
        if (battleRegion == null || terrainSampler == null)
        {
            Debug.LogError("Cannot start enemy siege battle without a battle region and terrain sampler.");
            return;
        }

        battleMapMessenger.ResetForNewBattle();
        battleMapMessenger.returnSceneName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        battleMapMessenger.playerArmyId = string.Empty;
        battleMapMessenger.enemyArmyId = aiArmy.ArmyId;
        battleMapMessenger.targetCityName = targetCity.cityName;
        battleMapMessenger.enemyFactionTag = aiArmy.owner != null && aiArmy.owner.fBase != null ? aiArmy.owner.fBase.FactionTag : null;
        battleMapMessenger.battleWorldPosition = targetCity.transform.position;
        battleMapMessenger.battleRegionCode = battleRegion.RegionCode;
        battleMapMessenger.battleRegionName = battleRegion.RegionName;
        battleMapMessenger.playerApproachDirection = ((Vector2)targetCity.transform.position - (Vector2)aiArmy.transform.position).normalized;

        battleMapMessenger.playerArmy = new BattleArmyData(targetCity.Garrison);
        battleMapMessenger.enemyArmy = new BattleArmyData(aiArmy);

        Vector2 battlePosition = (aiArmy.transform.position + targetCity.transform.position) * 0.5f;
        List<FieldArmy> playerReinforcements = FindReinforcingArmies(targetCity.owner, targetCity.transform.position, null);
        List<FieldArmy> enemyReinforcements = FindReinforcingArmies(aiArmy.owner, battlePosition, aiArmy);
        AppendReinforcements(battleMapMessenger.playerArmy, playerReinforcements, battleMapMessenger.reinforcingPlayerArmyIds);
        AppendReinforcements(battleMapMessenger.enemyArmy, enemyReinforcements, battleMapMessenger.reinforcingEnemyArmyIds);

        battleMapMessenger.SetUnitDeploymentCounts(battleMapMessenger.playerArmy);
        battleMapMessenger.battleContext = new BattleContext(
            null,
            aiArmy.General,
            BattleAutoresolver.CountTotalManpower(battleMapMessenger.playerArmy.Units),
            BattleAutoresolver.CountTotalManpower(battleMapMessenger.enemyArmy.Units),
            false)
        {
            playerFactionBanner = targetCity.owner != null && targetCity.owner.fBase != null ? targetCity.owner.fBase.FactionBanner : playerFaction?.fBase?.FactionBanner,
            enemyFactionBanner = aiArmy.owner != null && aiArmy.owner.fBase != null ? aiArmy.owner.fBase.FactionBanner : null
        };
        battleMapMessenger.seedData = new BattleMapSeedData(
            terrainSampler.TestTerrainSampleAtPosition(targetCity.transform.position, 64),
            battleRegion.BiomePalette,
            targetCity,
            true);
        battleMapMessenger.RandomizeBattleLighting(IsWinterTurn);

        pendingPlayerArmy = null;
        pendingEnemyArmy = aiArmy;
        pendingTargetCity = targetCity;
        AudioManager.Instance?.PlaySfx(AudioId.armiesMeet);
        cameraEffects?.LerpCamera(new Vector3(battlePosition.x, battlePosition.y, -10f), 1.5f);
        campaignUI?.ShowSiegeDecision(
            aiArmy,
            targetCity,
            canRetreat: false,
            extraAttackerManpower: SumArmyManpower(enemyReinforcements),
            extraDefenderManpower: SumArmyManpower(playerReinforcements));
    }

    public void FightPendingBattle()
    {
        if (!hasPendingBattle || battleMapTransitionCoroutine != null)
        {
            return;
        }

        CampaignStateCapture snapshot = CaptureCampaignState();
        battleMapMessenger.campaignSnapshot = snapshot;
        CampaignSaveSystem.SaveToFile(snapshot, CampaignSaveSystem.AutosaveSlot);

        campaignUI.HideBattleDecision();
        battleMapTransitionCoroutine = StartCoroutine(BattleMapTransitionToBattle());
    }

    private IEnumerator BattleMapTransitionToBattle()
    {
        AudioManager.Instance?.PlaySfx(AudioId.tacticalTransition);
        yield return cameraEffects.ZoomCamera(1f, 2f, true);
        yield return Fader.i.FadeImage(0.25f, true, Color.black);

        LoadBattleTransition();
    }

    public void AutoresolvePendingBattle()
    {
        if (!hasPendingBattle)
        {
            return;
        }

        IReadOnlyList<CampaignUnit> playerUnits = battleMapMessenger != null && battleMapMessenger.playerArmy != null && battleMapMessenger.playerArmy.UnitCount > 0
            ? battleMapMessenger.playerArmy.Units
            : (pendingPlayerArmy != null ? (IReadOnlyList<CampaignUnit>)pendingPlayerArmy.units : pendingTargetCity?.Garrison);
        IReadOnlyList<CampaignUnit> enemyUnits = battleMapMessenger != null && battleMapMessenger.enemyArmy != null && battleMapMessenger.enemyArmy.UnitCount > 0
            ? battleMapMessenger.enemyArmy.Units
            : (pendingEnemyArmy != null ? (IReadOnlyList<CampaignUnit>)pendingEnemyArmy.units : pendingTargetCity?.Garrison);

        bool isSiege = pendingTargetCity != null;
        bool playerAttacking = pendingPlayerArmy != null &&
            (pendingEnemyArmy == null || battleMapMessenger == null || battleMapMessenger.battleContext == null || battleMapMessenger.battleContext.playerAttacking);

        General playerGeneral = pendingPlayerArmy != null
            ? pendingPlayerArmy.General
            : battleMapMessenger?.battleContext?.playerGeneral;
        General enemyGeneral = pendingEnemyArmy != null
            ? pendingEnemyArmy.General
            : battleMapMessenger?.battleContext?.enemyGeneral;

        string locationName = pendingTargetCity != null
            ? pendingTargetCity.cityName
            : (battleMapMessenger != null && !string.IsNullOrEmpty(battleMapMessenger.battleRegionName)
                ? battleMapMessenger.battleRegionName
                : (battleMapMessenger?.battleRegionCode
                    ?? pendingEnemyArmy?.currentRegion?.RegionName
                    ?? pendingPlayerArmy?.currentRegion?.RegionName));

        string fallbackEnemyCommanderName = isSiege && pendingTargetCity != null
            ? $"{pendingTargetCity.cityName} Garrison"
            : "Enemy Commander";

        BattleOutcomeData outcome = BattleAutoresolver.Resolve(
            playerUnits,
            enemyUnits,
            playerGeneral,
            enemyGeneral,
            isSiege,
            playerAttacking,
            locationName,
            fallbackEnemyCommanderName);

        if (battleMapMessenger != null)
        {
            battleMapMessenger.battleOutcome = outcome;
            ApplyBattleOutcome(battleMapMessenger);
            battleMapMessenger.ResetForNewBattle();
        }

        pendingPlayerArmy = null;
        pendingEnemyArmy = null;
        pendingTargetCity = null;
        campaignUI?.HideBattleDecision();
        RefreshCampaignHUD();
    }

    public void RetreatPendingBattle()
    {
        if (!CanRetreatPendingBattle || battleMapTransitionCoroutine != null)
        {
            return;
        }

        FieldArmy retreatingArmy = pendingPlayerArmy;
        Vector2 threatPosition = pendingEnemyArmy != null
            ? (Vector2)pendingEnemyArmy.transform.position
            : (pendingTargetCity != null
                ? (Vector2)pendingTargetCity.transform.position
                : (Vector2)retreatingArmy.transform.position);

        float minSeparation = Mathf.Max(1.5f, battleEngagementDistance * 2f);
        if (TryMovePlayerRetreat(retreatingArmy, threatPosition, minSeparation) && retreatingArmy.General != null)
        {
            DynamicTraitEvaluator.EvaluateRetreatTraits(retreatingArmy.General);
        }
        retreatingArmy.OnUnitSelected(selectedArmy == retreatingArmy);

        pendingPlayerArmy = null;
        pendingEnemyArmy = null;
        pendingTargetCity = null;
        battleMapMessenger?.ResetForNewBattle();
        campaignUI?.HideBattleDecision();
        RefreshCampaignHUD();
    }

    public void ContinuePendingSiege()
    {
        if (battleMapTransitionCoroutine != null || pendingPlayerArmy == null || pendingTargetCity == null)
        {
            return;
        }

        pendingTargetCity.StartOrContinueSiege(pendingPlayerArmy);
        pendingPlayerArmy = null;
        pendingEnemyArmy = null;
        pendingTargetCity = null;
        battleMapMessenger?.ResetForNewBattle();
        campaignUI?.HideBattleDecision();
        RefreshCampaignHUD();
        CampaignSaveSystem.SaveToFile(CaptureCampaignState(), CampaignSaveSystem.AutosaveSlot);
    }

    private void ClearSiegeForArmy(FieldArmy army)
    {
        if (army == null || cities == null)
        {
            return;
        }

        foreach (MapCity city in cities)
        {
            if (city != null && city.BesiegingArmy == army)
            {
                city.ClearSiege();
            }
        }
    }

    private bool TryMovePlayerRetreat(FieldArmy army, Vector2 threatPosition, float retreatDistance)
    {
        if (army == null)
        {
            return false;
        }

        Vector2 currentPos = army.transform.position;
        Vector2 awayDir = (currentPos - threatPosition).normalized;
        if (awayDir.sqrMagnitude < 0.0001f)
        {
            Vector2 approachDir = battleMapMessenger != null ? battleMapMessenger.playerApproachDirection : Vector2.zero;
            awayDir = approachDir.sqrMagnitude > 0.0001f ? -approachDir.normalized : Vector2.left;
        }

        if (army.TryRetreatMove(army.currentRegion, currentPos + awayDir * retreatDistance, retreatDistance))
        {
            return true;
        }

        float[] fallbackAngles = { 45f, -45f, 90f, -90f, 135f, -135f };
        foreach (float angle in fallbackAngles)
        {
            Vector2 rotatedDir = Quaternion.Euler(0f, 0f, angle) * awayDir;
            if (army.TryRetreatMove(army.currentRegion, currentPos + rotatedDir * retreatDistance, retreatDistance))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Resolves the object under the cursor using army, city, then region priority.
    /// </summary>
    /// <param name="objectCollider">The collider currently under the cursor.</param>
    /// <param name="army">The hovered army, if one was found.</param>
    /// <param name="city">The hovered city, if no army was found.</param>
    /// <param name="region">The hovered region, if no army or city was found.</param>
    private void ResolveHoveredObject(Collider2D objectCollider, out FieldArmy army, out MapCity city, out Region region)
    {
        army = objectCollider != null ? objectCollider.GetComponent<FieldArmy>() : null;
        city = army == null && objectCollider != null ? objectCollider.GetComponent<MapCity>() : null;
        region = city == null && objectCollider != null ? objectCollider.GetComponent<Region>() : null;
    }

    /// <summary>
    /// Updates the cached object under the cursor and clears stale hover state.
    /// </summary>
    /// <param name="army">The hovered army, if one was found.</param>
    /// <param name="city">The hovered city, if one was found.</param>
    /// <param name="region">The hovered region, if one was found.</param>
    private void UpdateHoveredObject(FieldArmy army, MapCity city, Region region)
    {
        if (army != null && army != highlightedArmy)
        {
            UpdateArmy(army);
        }
        else if (city != null && city != highlightedCity)
        {
            UpdateCity(city);
        }
        else if (region != null && region != highlightedRegion)
        {
            UpdateRegion(region);
        }
        else if (army == null && city == null && region == null &&
                 (highlightedArmy != null || highlightedCity != null || highlightedRegion != null))
        {
            ClearHoveredObject();
        }
    }

    /// <summary>
    /// Closes existing context menus and opens the highest-priority menu for the hovered object.
    /// </summary>
    /// <param name="army">The hovered army, if one was found.</param>
    /// <param name="city">The hovered city, if one was found.</param>
    /// <param name="region">The hovered region, if one was found.</param>
    private void OpenContextMenu(FieldArmy army, MapCity city, Region region)
    {
        CloseContextMenus();

        if (army != null)
        {
            campaignUI.ShowGeneralDetails(army);
        }
        else if (city != null)
        {
            campaignUI.ShowCityPanel(true, city);
        }
    }

    /// <summary>
    /// Closes the city, region, and army context menus.
    /// </summary>
    private void CloseContextMenus()
    {
        campaignUI.ShowCityPanel(false);
        campaignUI.HideRegionDetails();
        campaignUI.HideGeneralDetails();
    }

    /// <summary>
    /// Selects the cached army or city, or clears the current selection on empty space or a region.
    /// </summary>
    private void SelectHoveredObject()
    {
        if (highlightedArmy != null)
        {
            if(highlightedArmy.StartingOwner != "BRE") return; //only should apply for player armies.
            if (selectedArmy != null && selectedArmy != highlightedArmy)
            {
                selectedArmy.OnUnitSelected(false);
            }
            selectedArmy = highlightedArmy;
            selectedCity = null;
            campaignUI.PlaceHighlightCursor(selectedArmy.transform);
            selectedArmy.OnUnitSelected(true);
            campaignUI?.ShowArmyContents(selectedArmy);
            campaignUI?.RefreshGeneralDetailsIfOpen(selectedArmy);
        }
        else if (highlightedCity != null)
        {
            selectedArmy?.OnUnitSelected(false);
            selectedCity = highlightedCity;
            selectedArmy = null;
            campaignUI.PlaceHighlightCursor(selectedCity.transform);
            if (selectedCity.owner == playerFaction)
            {
                campaignUI?.ShowGarrisonContents(selectedCity);
            }
            else
            {
                campaignUI?.HideArmyContents();
            }
        }
        else
        {
            ClearSelectedObject();
        }
    }

    /// <summary>
    /// Clears the selected army and city and disables the selection cursor.
    /// </summary>
    private void ClearSelectedObject()
    {
        selectedArmy?.OnUnitSelected(false);
        selectedArmy = null;
        selectedCity = null;
        campaignUI.DisableHighlightCursor();
        campaignUI?.HideArmyContents();
    }

    /// <summary>
    /// Clears all cached hover targets and disables the army hover indicator.
    /// </summary>
    private void ClearHoveredObject()
    {
        if (highlightedArmy != null && highlightedArmy != selectedArmy)
        {
            highlightedArmy.OnUnitSelected(false);
        }
        highlightedArmy = null;
        highlightedCity = null;
        highlightedRegion = null;
    }

    /// <summary>
    /// updates the currently cached "highlighted region" inside of the CampaignMapManager
    /// </summary>
    /// <param name="region"></param>
    public void UpdateRegion(Region region)
    {
        if (highlightedArmy != null && highlightedArmy != selectedArmy)
        {
            highlightedArmy.OnUnitSelected(false);
        }
        highlightedRegion = region;
        highlightedArmy = null;
        highlightedCity = null;
        campaignUI.UpdateHighlightedRegionUI(region, MapmodeManager.i.mapmode);
    }

    /// <summary>
    /// updates the cached hovered army, in similar function to UpdateRegion.
    /// </summary>
    /// <param name="army"></param>
    public void UpdateArmy(FieldArmy army)
    {
        if (highlightedArmy != null && highlightedArmy != army && highlightedArmy != selectedArmy)
        {
            highlightedArmy.OnUnitSelected(false);
        }
        highlightedArmy = army;
        highlightedRegion = null;
        highlightedCity = null;
        campaignUI.UpdateHighlightedArmyUI(army);
        army.OnUnitSelected(true);
    }

    /// <summary>
    /// caches the hovered upon city
    /// </summary>
    /// <param name="city"></param>
    public void UpdateCity(MapCity city)
    {
        highlightedCity = city;
        highlightedRegion = null;
        if (highlightedArmy != null && highlightedArmy != selectedArmy)
        {
            highlightedArmy.OnUnitSelected(false);
        }
        highlightedArmy = null;
        campaignUI.UpdateHighlightedCityUI(city);
    }

    /// <summary>
    /// sets up a campaign, passing the factionCode of the player faction.
    /// </summary>
    /// <param name="playerFaction"></param>
    public void SetupCampaign(string playerFaction)
    {
        i = this;
        General.ResetDummyNamePool();
        CampaignAIController.ResetObjectives();

        //initializing various lists
        factions = new List<MapFaction>();
        mapRegions = new Dictionary<string, Region>();
        factionDictionary = new Dictionary<string, MapFaction>();

        fieldArmies = new List<FieldArmy>();
        foreach (FieldArmy startingArmy in startingArmies)
        {
            if (startingArmy != null && !fieldArmies.Contains(startingArmy))
            {
                fieldArmies.Add(startingArmy);
            }
        }
        foreach (FieldArmy sceneArmy in FindObjectsByType<FieldArmy>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (sceneArmy != null && !fieldArmies.Contains(sceneArmy))
            {
                fieldArmies.Add(sceneArmy);
            }
        }
        cities = new List<MapCity>();

        foreach (var region in regions)
        {
            region.InitializeRegion();
            mapRegions.Add(region.RegionCode, region);
        }

        foreach (var faction in factionBases)
        {
            MapFaction mFaction = new MapFaction(faction); //construct a new faction from its base

            mFaction.IncrementMoney(faction.StartingMoney); //set their starting wealth

            //check if this faction is the player faction
            if (playerFaction.Equals(faction.FactionTag))
            {
                this.playerFaction = mFaction; //store it as the playerFaction in memory
            }

            factions.Add(mFaction); //add it to the factions list
            factionDictionary.Add(mFaction.fBase.FactionTag, mFaction);//also add it to the faction dictionary

            //now assign owned regions to the faction
            foreach (string region in mFaction.fBase.StartingRegions)
            {
                mFaction.OccupyRegion(mapRegions[region]); //update using the dictionary
            }
        }

        foreach (var city in startingCities)
        {
            city.InitCity();
            cities.Add(city);
        }

        //call init on all FieldArmies on the map.
        foreach (var army in fieldArmies)
        {
            army.InitializeArmy();
            if (army.owner == this.playerFaction)
            {
                EnsureDummyGeneralIfGeneralless(army);
            }
        }
    }

    /// <summary>
    /// Dictionary that returns a Region from its regionCode.
    /// </summary>
    private Dictionary<string, Region> mapRegions;

    /// <summary>
    /// Dictionary that returns a MapFaction from its factionCode. 
    /// </summary>
    private Dictionary<string, MapFaction> factionDictionary;

    //null-checked getters for the dictionaries:
    public MapFaction getFactionByCode(string code)
    {
        if (factionDictionary.ContainsKey(code))
            return factionDictionary[code];
        else return null;
    }

    public Region getRegionByCode(string code)
    {
        if (mapRegions.ContainsKey(code))
            return mapRegions[code];
        else return null;
    }

    public void OnEndTurn()
    {
        if (isProcessingAITurn || hasPendingBattle || isLoadingBattleTransition)
        {
            return;
        }

        AudioManager.Instance?.PlaySfx(AudioId.endTurn);

        foreach (var army in fieldArmies)
        {
            army?.OnTurnStart();
        }

        StartCoroutine(RunAITurnAndCompleteEndTurn());
    }

    private IEnumerator RunAITurnAndCompleteEndTurn()
    {
        isProcessingAITurn = true;

        // Faction-level campaign management: city construction, unit recruitment, and garrison-to-army deployment.
        if (factions != null)
        {
            foreach (MapFaction faction in factions)
            {
                if (faction == null || faction == playerFaction)
                {
                    continue;
                }

                CampaignAIController.ManageFactionCities(faction, cities, fieldArmies, playerFaction, aiSettings);

                List<CampaignAIDeploymentPlan> deploymentPlans = CampaignAIController.SelectCityDeploymentPlans(faction, cities, fieldArmies, aiSettings);
                foreach (CampaignAIDeploymentPlan plan in deploymentPlans)
                {
                    SpawnAIFieldArmyFromCity(plan.SourceCity, plan.UnitsToDeploy);
                }
            }
        }

        // Besieged AI garrisons sally forth if they judge they can defeat the besieging army.
        if (cities != null)
        {
            foreach (MapCity city in cities)
            {
                if (city == null || city.owner == null || city.owner == playerFaction)
                {
                    continue;
                }

                if (!CampaignAIController.ShouldGarrisonSallyForth(city, aiSettings))
                {
                    continue;
                }

                FieldArmy besieger = city.BesiegingArmy;
                List<CampaignUnit> sallyUnits = new List<CampaignUnit>(city.Garrison);
                FieldArmy sallyArmy = SpawnAIFieldArmyFromCity(city, sallyUnits);
                city.ClearSiege();

                if (sallyArmy != null && besieger != null && besieger.owner == playerFaction)
                {
                    BeginBattle(besieger, sallyArmy, playerAttacking: false);
                    while (hasPendingBattle || isLoadingBattleTransition)
                    {
                        yield return null;
                    }
                }
            }
        }

        List<FieldArmy> armySnapshot = new List<FieldArmy>(fieldArmies);
        foreach (FieldArmy aiArmy in armySnapshot)
        {
            if (aiArmy == null || aiArmy.owner == null || aiArmy.owner == playerFaction ||
                aiArmy.units == null || aiArmy.units.Count == 0)
            {
                continue;
            }

            if (aiArmy.General == null)
            {
                string regionName = aiArmy.currentRegion != null && !string.IsNullOrWhiteSpace(aiArmy.currentRegion.RegionName)
                    ? aiArmy.currentRegion.RegionName
                    : (aiArmy.currentRegion != null ? aiArmy.currentRegion.RegionCode : null);
                aiArmy.AssignGeneral(General.CreateDummyGeneral(regionName, aiArmy.owner));
            }
            EnsureGeneralUnitInArmy(aiArmy);

            CampaignAIDecision decision = CampaignAIController.DecideAction(
                aiArmy,
                fieldArmies,
                cities,
                playerFaction,
                battleEngagementDistance,
                aiSettings);

            ExecuteAIDecision(aiArmy, decision);

            Transform camTransform = cameraEffects != null
                ? cameraEffects.transform
                : (Camera.main != null ? Camera.main.transform : null);
            const float aiFollowSpeed = 8f;

            while (aiArmy != null && aiArmy.IsMoving)
            {
                if (camTransform != null)
                {
                    Vector3 targetCamPos = new Vector3(aiArmy.transform.position.x, aiArmy.transform.position.y, camTransform.position.z);
                    camTransform.position = Vector3.Lerp(camTransform.position, targetCamPos, Mathf.Clamp01(Time.deltaTime * aiFollowSpeed));
                }
                yield return null;
            }

            while (hasPendingBattle || isLoadingBattleTransition)
            {
                yield return null;
            }
        }

        foreach (var city in cities)
        {
            city?.OnEndTurn();
        }

        EvaluateEndOfTurnGeneralTimeTraits();

        if (playerFaction != null)
        {
            campaignUI?.UpdateCurrencyText(playerFaction.CurrentCurrency);
        }

        isProcessingAITurn = false;

        //then, start a new turn at the end of this function.
        OnStartTurn();
    }

    private void ExecuteAIDecision(FieldArmy aiArmy, CampaignAIDecision decision)
    {
        if (aiArmy == null || decision.ActionType == CampaignAIActionType.None)
        {
            return;
        }

        float engagementGap = Mathf.Max(0.1f, battleEngagementDistance);

        switch (decision.ActionType)
        {
            case CampaignAIActionType.AttackPlayerArmy:
                if (decision.TargetArmy == null) return;
                if (Vector2.Distance(aiArmy.transform.position, decision.TargetArmy.transform.position) <= engagementGap)
                {
                    BeginBattle(decision.TargetArmy, aiArmy, playerAttacking: false);
                }
                else
                {
                    aiArmy.MoveArmyToward(
                        decision.DestinationRegion,
                        decision.Destination,
                        () => BeginBattle(decision.TargetArmy, aiArmy, playerAttacking: false));
                }
                break;

            case CampaignAIActionType.AttackPlayerCity:
                if (decision.TargetCity == null) return;
                if (Vector2.Distance(aiArmy.transform.position, decision.TargetCity.transform.position) <= engagementGap)
                {
                    EngageCityByAI(aiArmy, decision.TargetCity);
                }
                else
                {
                    aiArmy.MoveArmyToward(
                        decision.DestinationRegion,
                        decision.Destination,
                        () => EngageCityByAI(aiArmy, decision.TargetCity));
                }
                break;

            case CampaignAIActionType.DefendFriendlyCity:
                if (decision.TargetCity == null) return;
                if (decision.TargetArmy != null &&
                    Vector2.Distance(aiArmy.transform.position, decision.TargetArmy.transform.position) <= engagementGap)
                {
                    BeginBattle(decision.TargetArmy, aiArmy, playerAttacking: false);
                }
                else if (Vector2.Distance(aiArmy.transform.position, decision.TargetCity.transform.position) > engagementGap)
                {
                    aiArmy.MoveArmyToward(decision.DestinationRegion, decision.Destination);
                }
                break;

            case CampaignAIActionType.MergeWithFriendlyArmy:
                if (decision.TargetArmy == null || decision.TargetArmy == aiArmy) return;
                if (Vector2.Distance(aiArmy.transform.position, decision.TargetArmy.transform.position) <= engagementGap)
                {
                    MergeArmies(aiArmy, decision.TargetArmy);
                }
                else
                {
                    aiArmy.MoveArmyToward(
                        decision.DestinationRegion,
                        decision.Destination,
                        () => MergeArmies(aiArmy, decision.TargetArmy));
                }
                break;

            case CampaignAIActionType.GarrisonInCity:
                if (decision.TargetCity == null) return;
                if (Vector2.Distance(aiArmy.transform.position, decision.TargetCity.transform.position) <= engagementGap)
                {
                    GarrisonArmyInCity(aiArmy, decision.TargetCity);
                }
                else
                {
                    aiArmy.MoveArmyToward(
                        decision.DestinationRegion,
                        decision.Destination,
                        () => GarrisonArmyInCity(aiArmy, decision.TargetCity));
                }
                break;

            case CampaignAIActionType.Retreat:
                if (TryMoveAIRetreat(aiArmy, decision) && aiArmy.General != null)
                {
                    DynamicTraitEvaluator.EvaluateRetreatTraits(aiArmy.General);
                }
                break;
        }
    }

    private FieldArmy SpawnAIFieldArmyFromCity(MapCity sourceCity, List<CampaignUnit> unitsToDeploy)
    {
        if (sourceCity == null || sourceCity.owner == null || unitsToDeploy == null || unitsToDeploy.Count == 0)
        {
            return null;
        }

        FieldArmy prefabToInstantiate = ResolveFieldArmyPrefab();
        if (prefabToInstantiate == null)
        {
            return null;
        }

        FieldArmy spawnedArmy = Instantiate(prefabToInstantiate, sourceCity.transform.position, Quaternion.identity, unitParent);
        spawnedArmy.name = $"{sourceCity.cityName} Army";
        spawnedArmy.units?.Clear();

        General assignedGeneral = sourceCity.StationedGenerals != null && sourceCity.StationedGenerals.Count > 0
            ? sourceCity.TakeGeneralForDeployment()
            : null;
        bool assignedCaptain = false;
        if (assignedGeneral == null)
        {
            assignedGeneral = CreateDummyGeneralForCity(sourceCity);
            assignedCaptain = true;
        }

        spawnedArmy.InitializeSpawnedArmy(
            sourceCity.owner,
            sourceCity.HomeRegion,
            $"{sourceCity.cityName}_AI_{System.Guid.NewGuid():N}",
            assignedGeneral);

        if (sourceCity.DetachGarrisonUnits(unitsToDeploy, spawnedArmy) <= 0)
        {
            if (assignedGeneral != null && !assignedCaptain)
            {
                sourceCity.BoardGeneral(assignedGeneral);
            }
            RemoveArmy(spawnedArmy);
            return null;
        }

        EnsureGeneralUnitInArmy(spawnedArmy);

        fieldArmies ??= new List<FieldArmy>();
        fieldArmies.Add(spawnedArmy);
        return spawnedArmy;
    }

    private bool TryMoveAIRetreat(FieldArmy aiArmy, CampaignAIDecision decision)
    {
        if (aiArmy.MoveArmyToward(decision.DestinationRegion, decision.Destination))
        {
            return true;
        }

        // If direct retreat destination is blocked (e.g. water/coast), try angled fallback directions.
        Vector2 aiPos = aiArmy.transform.position;
        Vector2 baseDir = (decision.Destination - aiPos).normalized;
        if (baseDir.sqrMagnitude < 0.0001f)
        {
            return false;
        }

        float step = Mathf.Max(1f, aiArmy.RemainingMovement);
        float[] fallbackAngles = { 45f, -45f, 90f, -90f, 135f, -135f };
        foreach (float angle in fallbackAngles)
        {
            Vector2 rotatedDir = Quaternion.Euler(0f, 0f, angle) * baseDir;
            if (aiArmy.MoveArmyToward(decision.DestinationRegion, aiPos + rotatedDir * step))
            {
                return true;
            }
        }

        return false;
    }

    private void OnStartTurn()
    {
        //check for victory conditions
        int checkforVictoryConditions = victoryCheck.CheckVictoryCondition(playerFaction);
        if(checkforVictoryConditions == 0)
        {
            campaignUI.OnTurnStart();
            if (selectedArmy != null)
            {
                selectedArmy.OnUnitSelected(true);
            }
        }
        else if(checkforVictoryConditions == 1)
            resultsScreen.CampaignVictory();
        else if(checkforVictoryConditions == 2)
            resultsScreen.CampaignDefeat();

    }

    public int IncrementTurnCounter()
    {
        turnCount++;
        return turnCount;
    }

    public bool SaveCampaign(string slotName = CampaignSaveSystem.AutosaveSlot)
    {
        CampaignStateCapture snapshot = CaptureCampaignState();
        return CampaignSaveSystem.SaveToFile(snapshot, slotName);
    }

    public bool LoadCampaign(string slotName = CampaignSaveSystem.AutosaveSlot)
    {
        if (!CampaignSaveSystem.TryLoadFromFile(slotName, out CampaignStateCapture state))
        {
            return false;
        }

        RestoreCampaignState(state);
        RefreshCampaignHUD();
        return true;
    }

    public CampaignStateCapture CaptureCampaignState()
    {
        CampaignStateCapture state = new CampaignStateCapture
        {
            turnCount = turnCount,
            playerFactionTag = playerFaction != null && playerFaction.fBase != null ? playerFaction.fBase.FactionTag : "BRE"
        };

        if (factions != null)
        {
            foreach (MapFaction faction in factions)
            {
                if (faction == null || faction.fBase == null)
                {
                    continue;
                }

                FactionSaveData factionData = new FactionSaveData
                {
                    factionTag = faction.fBase.FactionTag,
                    currentMoney = faction.CurrentCurrency,
                    ownedRegions = new List<string>()
                };

                foreach (Region region in faction.ownedRegions)
                {
                    if (region != null)
                    {
                        factionData.ownedRegions.Add(region.RegionCode);
                    }
                }

                state.savedFactions.Add(factionData);
            }
        }

        if (regions != null)
        {
            foreach (Region region in regions)
            {
                if (region == null)
                {
                    continue;
                }

                state.savedRegions.Add(new RegionSaveData
                {
                    regionCode = region.RegionCode,
                    ownerFactionTag = region.owner != null && region.owner.fBase != null ? region.owner.fBase.FactionTag : string.Empty,
                    currentPopulation = region.currentPopulation
                });
            }
        }

        if (cities != null)
        {
            foreach (MapCity city in cities)
            {
                if (city != null)
                {
                    state.savedCities.Add(city.CaptureSaveData());
                }
            }
        }

        if (fieldArmies != null)
        {
            foreach (FieldArmy army in fieldArmies)
            {
                if (army != null)
                {
                    state.savedArmies.Add(army.CaptureSaveData());
                }
            }
        }

        return state;
    }

    public void RestoreCampaignState(CampaignStateCapture state)
    {
        if (state == null)
        {
            return;
        }

        turnCount = state.turnCount;

        if (!string.IsNullOrEmpty(state.playerFactionTag))
        {
            MapFaction restoredPlayer = getFactionByCode(state.playerFactionTag);
            if (restoredPlayer != null)
            {
                playerFaction = restoredPlayer;
            }
        }

        if (state.savedFactions != null)
        {
            foreach (FactionSaveData factionData in state.savedFactions)
            {
                MapFaction faction = getFactionByCode(factionData.factionTag);
                if (faction == null)
                {
                    continue;
                }

                faction.SetCurrency(factionData.currentMoney);
                if (factionData.ownedRegions != null)
                {
                    foreach (string regionCode in factionData.ownedRegions)
                    {
                        Region region = getRegionByCode(regionCode);
                        if (region != null && region.owner != faction)
                        {
                            faction.OccupyRegion(region);
                        }
                    }
                }
            }
        }

        if (state.savedRegions != null)
        {
            foreach (RegionSaveData regionData in state.savedRegions)
            {
                Region region = getRegionByCode(regionData.regionCode);
                if (region == null)
                {
                    continue;
                }

                region.currentPopulation = regionData.currentPopulation;
                if (!string.IsNullOrEmpty(regionData.ownerFactionTag))
                {
                    MapFaction ownerFaction = getFactionByCode(regionData.ownerFactionTag);
                    if (ownerFaction != null && region.owner != ownerFaction)
                    {
                        ownerFaction.OccupyRegion(region);
                    }
                }
            }
        }

        if (state.savedCities != null && cities != null)
        {
            foreach (CitySaveData cityData in state.savedCities)
            {
                MapCity city = cities.Find(c => c != null && c.HomeRegionCode == cityData.homeRegionCode);
                city?.RestoreFromSaveData(cityData);
            }
        }

        if (state.savedArmies != null && fieldArmies != null)
        {
            HashSet<string> savedIds = new HashSet<string>();
            foreach (ArmySaveData armyData in state.savedArmies)
            {
                if (!string.IsNullOrEmpty(armyData.armyId))
                {
                    savedIds.Add(armyData.armyId);
                }
            }

            for (int idx = fieldArmies.Count - 1; idx >= 0; idx--)
            {
                FieldArmy existingArmy = fieldArmies[idx];
                if (existingArmy == null || !savedIds.Contains(existingArmy.ArmyId))
                {
                    RemoveArmy(existingArmy);
                }
            }

            foreach (ArmySaveData armyData in state.savedArmies)
            {
                FieldArmy army = fieldArmies.Find(a => a != null && a.ArmyId == armyData.armyId);
                if (army == null && fieldArmyPrefab != null)
                {
                    army = Instantiate(fieldArmyPrefab, unitParent);
                    fieldArmies.Add(army);
                }

                army?.ApplySaveData(armyData);
            }
        }
    }

    private void HandleGeneralDeathInBattle(FieldArmy army, General deadGeneral)
    {
        if (army != null)
        {
            army.AssignGeneral(null);
        }

        if (deadGeneral != null && cities != null)
        {
            foreach (MapCity city in cities)
            {
                city?.RemoveGeneral(deadGeneral);
            }
        }
    }

    private void ApplyBattleOutcome(BattleMapMessenger messenger)
    {
        if (messenger == null || messenger.battleOutcome == null || !messenger.battleOutcome.hasOutcome)
        {
            return;
        }

        BattleOutcomeData outcome = messenger.battleOutcome;
        FieldArmy pArmy = fieldArmies.Find(a => a != null && a.ArmyId == messenger.playerArmyId);
        FieldArmy eArmy = fieldArmies.Find(a => a != null && a.ArmyId == messenger.enemyArmyId);
        MapCity targetCity = !string.IsNullOrEmpty(messenger.targetCityName)
            ? cities.Find(c => c != null && c.cityName == messenger.targetCityName)
            : null;

        MapFaction enemyFaction = !string.IsNullOrEmpty(messenger.enemyFactionTag)
            ? getFactionByCode(messenger.enemyFactionTag)
            : null;
        if (enemyFaction == null && eArmy != null && eArmy.owner != playerFaction)
        {
            enemyFaction = eArmy.owner;
        }
        if (enemyFaction == null && targetCity != null && targetCity.owner != playerFaction)
        {
            enemyFaction = targetCity.owner;
        }

        Vector2 battlePosition = messenger.battleWorldPosition;
        if (battlePosition == Vector2.zero)
        {
            if (eArmy != null) battlePosition = eArmy.transform.position;
            else if (targetCity != null) battlePosition = targetCity.transform.position;
            else if (pArmy != null) battlePosition = pArmy.transform.position;
        }

        General playerGeneral = pArmy != null && pArmy.General != null
            ? pArmy.General
            : messenger.battleContext?.playerGeneral;
        General enemyGeneral = eArmy != null && eArmy.General != null
            ? eArmy.General
            : messenger.battleContext?.enemyGeneral;

        if (outcome.battleSummary != null)
        {
            playerGeneral?.RecordBattle(outcome.battleSummary, true);
            enemyGeneral?.RecordBattle(outcome.battleSummary, false);
        }

        if (!messenger.playerGeneralDeployedOnField && playerGeneral != null)
        {
            DynamicTraitEvaluator.EvaluateGeneralAbsentFromBattle(playerGeneral);
        }

        if (outcome.playerGeneralDied)
        {
            HandleGeneralDeathInBattle(pArmy, playerGeneral);
        }

        if (outcome.enemyGeneralDied)
        {
            HandleGeneralDeathInBattle(eArmy, enemyGeneral);
        }

        Dictionary<string, int> remainingPlayerSurvivors = FieldArmy.BuildSurvivalMap(outcome.survivingPlayerUnits);
        Dictionary<string, int> remainingEnemySurvivors = FieldArmy.BuildSurvivalMap(outcome.survivingEnemyUnits);

        if (pArmy != null)
        {
            pArmy.ApplySurvivingUnits(remainingPlayerSurvivors);
            if (pArmy.units == null || pArmy.units.Count == 0)
            {
                RemoveArmy(pArmy);
            }
        }

        if (eArmy != null)
        {
            eArmy.ApplySurvivingUnits(remainingEnemySurvivors);
            if (eArmy.units == null || eArmy.units.Count == 0)
            {
                RemoveArmy(eArmy);
            }
        }

        if (targetCity != null)
        {
            bool playerAttacking = messenger.battleContext == null || messenger.battleContext.playerAttacking;
            if (playerAttacking)
            {
                if (outcome.playerVictory)
                {
                    targetCity.OnCityOccupation(playerFaction);
                }
                else
                {
                    targetCity.ApplySurvivingGarrison(remainingEnemySurvivors);
                }
            }
            else
            {
                if (outcome.playerVictory)
                {
                    targetCity.ApplySurvivingGarrison(remainingPlayerSurvivors);
                }
                else if (eArmy != null && eArmy.owner != null && eArmy.owner != playerFaction)
                {
                    targetCity.OnCityOccupation(eArmy.owner);
                }
            }
        }

        ApplySurvivorsToReinforcements(messenger.reinforcingPlayerArmyIds, remainingPlayerSurvivors);
        ApplySurvivorsToReinforcements(messenger.reinforcingEnemyArmyIds, remainingEnemySurvivors);

        if (outcome.burntFieldsCount > 0)
        {
            const int burntFieldPopulationPenalty = 5;
            MapCity affectedCity = targetCity;
            if (affectedCity == null && !string.IsNullOrEmpty(messenger.battleRegionCode) && cities != null)
            {
                affectedCity = cities.Find(c => c != null && c.HomeRegionCode == messenger.battleRegionCode);
            }

            affectedCity?.IncrementRecruitablePopulation(-burntFieldPopulationPenalty * outcome.burntFieldsCount);
        }

        const int burntFieldSpoilsGold = 15;
        const int burntBuildingSpoilsGold = 30;
        int playerSpoils = (outcome.playerBurntFieldsCount * burntFieldSpoilsGold)
            + (outcome.playerBurntBuildingsCount * burntBuildingSpoilsGold);
        if (playerSpoils > 0 && playerFaction != null)
        {
            playerFaction.IncrementMoney(playerSpoils);
        }

        int enemySpoils = (outcome.enemyBurntFieldsCount * burntFieldSpoilsGold)
            + (outcome.enemyBurntBuildingsCount * burntBuildingSpoilsGold);
        if (enemySpoils > 0 && enemyFaction != null)
        {
            enemyFaction.IncrementMoney(enemySpoils);
        }

        if (outcome.playerVictory && playerFaction != null && outcome.prisonersCaptured > 0)
        {
            const int prisonerRansomValue = 25;
            if (outcome.prisonerDisposition == PrisonerDisposition.Ransom)
            {
                playerFaction.IncrementMoney(outcome.prisonersCaptured * prisonerRansomValue);
            }
            else if (outcome.prisonerDisposition == PrisonerDisposition.Release && enemyFaction != null)
            {
                MapCity nearestEnemyCity = FindNearestFriendlyCity(enemyFaction, battlePosition);
                nearestEnemyCity?.IncrementRecruitablePopulation(outcome.prisonersCaptured);
            }

            DynamicTraitEvaluator.EvaluatePrisonerDisposition(
                playerGeneral,
                outcome.prisonerDisposition,
                outcome.prisonersCaptured);
        }

        if (outcome.playerSurrendered)
        {
            int ransomCost = Mathf.Max(0, outcome.surrenderRansomCost);
            if (ransomCost > 0)
            {
                playerFaction?.IncrementMoney(-ransomCost);
                enemyFaction?.IncrementMoney(ransomCost);
            }

            if (pArmy != null)
            {
                float minSeparation = Mathf.Max(1.5f, battleEngagementDistance * 2f);
                if (TryMovePlayerRetreat(pArmy, battlePosition, minSeparation) && pArmy.General != null)
                {
                    DynamicTraitEvaluator.EvaluateRetreatTraits(pArmy.General);
                }
                pArmy.OnUnitSelected(selectedArmy == pArmy);
            }
        }

        CampaignSaveSystem.SaveToFile(CaptureCampaignState(), CampaignSaveSystem.AutosaveSlot);
    }

    private void EvaluateEndOfTurnGeneralTimeTraits()
    {
        HashSet<General> evaluatedGenerals = new HashSet<General>();

        if (fieldArmies != null)
        {
            foreach (FieldArmy army in fieldArmies)
            {
                if (army != null && army.General != null && evaluatedGenerals.Add(army.General))
                {
                    DynamicTraitEvaluator.EvaluateCampaignTurnTime(army.General);
                }
            }
        }

        if (cities != null)
        {
            foreach (MapCity city in cities)
            {
                if (city == null)
                {
                    continue;
                }

                if (city.Governor != null && city.Governor.AssociatedGeneral != null && evaluatedGenerals.Add(city.Governor.AssociatedGeneral))
                {
                    DynamicTraitEvaluator.EvaluateCampaignTurnTime(city.Governor.AssociatedGeneral);
                }

                if (city.BoardingNobles != null)
                {
                    foreach (Noble noble in city.BoardingNobles)
                    {
                        if (noble != null && noble.AssociatedGeneral != null && evaluatedGenerals.Add(noble.AssociatedGeneral))
                        {
                            DynamicTraitEvaluator.EvaluateCampaignTurnTime(noble.AssociatedGeneral);
                        }
                    }
                }
            }
        }
    }

    private List<FieldArmy> FindReinforcingArmies(MapFaction faction, Vector2 battleCenter, FieldArmy primaryArmy)
    {
        List<FieldArmy> reinforcements = new List<FieldArmy>();
        if (faction == null || fieldArmies == null)
        {
            return reinforcements;
        }

        float maxDist = Mathf.Max(0.5f, reinforcementRadius);
        foreach (FieldArmy army in fieldArmies)
        {
            if (army == null || army == primaryArmy || army.owner != faction || army.units == null || army.units.Count == 0)
            {
                continue;
            }

            if (Vector2.Distance(army.transform.position, battleCenter) <= maxDist)
            {
                reinforcements.Add(army);
            }
        }

        return reinforcements;
    }

    private static void AppendReinforcements(BattleArmyData battleArmy, List<FieldArmy> reinforcements, List<string> targetIdList)
    {
        if (battleArmy == null || reinforcements == null)
        {
            return;
        }

        foreach (FieldArmy army in reinforcements)
        {
            if (army == null)
            {
                continue;
            }

            battleArmy.AddReinforcements(army);
            if (targetIdList != null && !string.IsNullOrEmpty(army.ArmyId))
            {
                targetIdList.Add(army.ArmyId);
            }
        }
    }

    private static float SumArmyManpower(List<FieldArmy> armies)
    {
        if (armies == null || armies.Count == 0)
        {
            return 0f;
        }

        float total = 0f;
        foreach (FieldArmy army in armies)
        {
            if (army == null || army.units == null)
            {
                continue;
            }

            foreach (CampaignUnit unit in army.units)
            {
                if (unit != null)
                {
                    total += unit.UnitHealth;
                }
            }
        }
        return total;
    }

    private void ApplySurvivorsToReinforcements(List<string> armyIds, Dictionary<string, int> remainingByUnitType)
    {
        if (armyIds == null || armyIds.Count == 0 || fieldArmies == null)
        {
            return;
        }

        foreach (string armyId in armyIds)
        {
            if (string.IsNullOrEmpty(armyId))
            {
                continue;
            }

            FieldArmy reinforcingArmy = fieldArmies.Find(a => a != null && a.ArmyId == armyId);
            if (reinforcingArmy == null)
            {
                continue;
            }

            reinforcingArmy.ApplySurvivingUnits(remainingByUnitType);
            if (reinforcingArmy.units == null || reinforcingArmy.units.Count == 0)
            {
                RemoveArmy(reinforcingArmy);
            }
        }
    }

    private void RemoveArmy(FieldArmy army)
    {
        if (army == null)
        {
            return;
        }

        if (selectedArmy == army)
        {
            ClearSelectedObject();
        }

        ClearSiegeForArmy(army);
        army.owner?.fieldArmies.Remove(army);
        fieldArmies.Remove(army);
        Destroy(army.gameObject);
    }
}