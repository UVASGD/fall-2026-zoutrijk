using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Main controller for the flow of combat states. Make sure to outsource as much functionality as possible to prevent a script 2000+ lines long.
/// </summary>
public class BattleManager : MonoBehaviour
{
    public static BattleManager i;
    public BattleState battleState { get; private set; }
    private Stack<BattleState> currentStates;
    public List<FieldCharacter> prisoners { get; private set; } = new List<FieldCharacter>();
    public List<FieldCharacter> prisonerLedger => prisoners;
    public int battleSpeed {get; private set;} //can either be 0 (paused), 1 (normal), or 2 (sped up)
    private int lastNonZeroBattleSpeed = 1;
    public float TimeScaleMultiplier => battleSpeed <= 0 ? 0f : battleSpeed;
    private bool playerGeneralDied;
    private bool enemyGeneralDied;
    void Awake()
    {
        if (i == null) i = this;
        playerGeneralDied = false;
        enemyGeneralDied = false;
        MouseController.i.updateBattleState += UpdateBattleState;
        SpeedButton.onSpeedButtonClicked += SetBattleSpeed;
        currentStates = new Stack<BattleState>();

        battleSpeed = 1;
        currentStates.Push(BattleState.Deployment);
        battleState = currentStates.Peek();
        prisoners.Clear();
        EnableDeploymentPhaseUI();
        if (GetComponent<BattleSetup>() == null)
        {
            gameObject.AddComponent<BattleSetup>();
        }
        if (GetComponent<EnemyBattleAI>() == null)
        {
            gameObject.AddComponent<EnemyBattleAI>();
        }

        EnsureFormationBannerManager();
    }

    void Start()
    {
        EnsureFormationBannerManager();
    }

    private void EnsureFormationBannerManager()
    {
        if (BattleUI.i != null && BattleUI.i.GetComponent<FormationBannerManager>() == null)
        {
            BattleUI.i.gameObject.AddComponent<FormationBannerManager>();
        }
    }

    public void NotifyGeneralDied(FieldCharacter deadGeneral)
    {
        if (deadGeneral == null || !deadGeneral.IsGeneral)
        {
            return;
        }

        if (deadGeneral.PlayerControlled)
        {
            playerGeneralDied = true;
        }
        else
        {
            enemyGeneralDied = true;
        }
    }

    public void RegisterPrisoner(FieldCharacter prisoner)
    {
        if (prisoner == null || prisoner.Unit == null || prisoners.Contains(prisoner))
        {
            return;
        }

        prisoners.Add(prisoner);
        BattleUI.i?.UpdatePrisonerCount(prisoners.Count);
    }

    private void EnableDeploymentPhaseUI()
    {
        DeploymentPhaseUI deploymentPhaseUI = FindAnyObjectByType<DeploymentPhaseUI>();
        deploymentPhaseUI?.EnableGraphics();
    }

    public void EndDeployment()
    {
        currentStates.Clear();
        currentStates.Push(BattleState.SelectUnit);
        battleState = BattleState.SelectUnit;
        SetBattleSpeed(1);

        RecordInitialGroupCounts();

        nextSurrenderCheckTime = Time.time + SurrenderCheckInterval;
        nextTotalRoutCheckTime = Time.time + TotalRoutCheckInterval;
        CombatMusicManager.i?.PlayTacticalTheme();
        GetComponent<EnemyBattleAI>()?.BeginBattleAI();
    }

    void OnDestroy()
    {
        SpeedButton.onSpeedButtonClicked -= SetBattleSpeed;
    }

    private bool isReturningToCampaign;
    private readonly Dictionary<string, int> initialGroupCounts = new Dictionary<string, int>();
    private readonly Dictionary<string, (string Title, bool IsPlayerGroup)> trackedFormations =
        new Dictionary<string, (string Title, bool IsPlayerGroup)>();
    private readonly HashSet<string> resolvedFormations = new HashSet<string>();
    private readonly List<FormationBannerManager.UnitGroupSnapshot> unitGroupsScratch = new List<FormationBannerManager.UnitGroupSnapshot>();
    private float nextSurrenderCheckTime;
    private float nextTotalRoutCheckTime;
    private const float SurrenderCheckInterval = 0.5f;
    private const float TotalRoutCheckInterval = 10f;
    private const float MinOutnumberRatioForTotalRout = 3f;
    private const int MaxHoldoutUnitsForMassSurrender = 5;
    private const int MinOutnumberRatioForMassSurrender = 5;
    private const int SurroundRadiusTiles = 8;

    void Update()
    {
        if (battleState == BattleState.BattleEnded)
        {
            return;
        }

        if (battleState != BattleState.Deployment
            && Keyboard.current != null
            && Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            TogglePause();
        }

        MouseController.i.HandleUpdate(battleState);

        if (battleState != BattleState.Deployment && Time.time >= nextSurrenderCheckTime)
        {
            nextSurrenderCheckTime = Time.time + SurrenderCheckInterval;
            TrySurrenderVastlyDecimatedSide();
        }

        if (battleState != BattleState.Deployment && Time.time >= nextTotalRoutCheckTime)
        {
            nextTotalRoutCheckTime = Time.time + TotalRoutCheckInterval;
            TryTriggerTotalEnemyRout();
        }
    }

    public static float CalculateTotalEnemyRoutChance(int livingPlayers, int livingEnemies)
    {
        if (livingEnemies <= 0 || livingPlayers <= livingEnemies * MinOutnumberRatioForTotalRout)
        {
            return 0f;
        }

        float ratio = (float)livingPlayers / livingEnemies;
        return Mathf.Clamp(0.05f + ((ratio - MinOutnumberRatioForTotalRout) * 0.05f), 0.05f, 0.75f);
    }

    public bool TryTriggerTotalEnemyRout(System.Func<float> rng = null)
    {
        if (battleState == BattleState.Deployment || battleState == BattleState.BattleEnded)
        {
            return false;
        }

        int livingPlayers = 0;
        List<FieldCharacter> routableEnemies = new List<FieldCharacter>();

        foreach (FieldCharacter character in FieldCharacter.ActiveCharacters)
        {
            if (character == null || character.Unit == null || character.IsDead)
            {
                continue;
            }

            if (character.PlayerControlled)
            {
                livingPlayers++;
            }
            else if (!character.IsRoutingToEdge)
            {
                routableEnemies.Add(character);
            }
        }

        float routChance = CalculateTotalEnemyRoutChance(livingPlayers, routableEnemies.Count);
        if (routChance <= 0f)
        {
            return false;
        }

        float roll = rng != null ? rng() : UnityEngine.Random.value;
        if (roll >= routChance)
        {
            return false;
        }

        BattlefieldAnnouncer.i?.BattlefieldAnnouncement("The enemy army is overwhelmed and routing!");
        foreach (FieldCharacter enemy in routableEnemies)
        {
            enemy.BeginTotalRoutToEdge();
        }
        return true;
    }

    public void OnUnitDied(FieldCharacter deadUnit)
    {
        if (battleState == BattleState.Deployment || battleState == BattleState.BattleEnded)
        {
            return;
        }

        CheckAndAnnounceWipedFormations(deadUnit);

        int livingPlayers = 0;
        int livingEnemies = 0;

        foreach (FieldCharacter character in FieldCharacter.ActiveCharacters)
        {
            if (character == null || character == deadUnit || character.Unit == null || character.IsDead)
            {
                continue;
            }

            if (character.PlayerControlled)
            {
                livingPlayers++;
            }
            else
            {
                livingEnemies++;
            }
        }

        if (livingEnemies == 0)
        {
            EndBattle(true, deadUnit);
        }
        else if (livingPlayers == 0)
        {
            EndBattle(false, deadUnit);
        }
        else
        {
            TrySurrenderVastlyDecimatedSide(deadUnit);
        }
    }

    private void RecordInitialGroupCounts()
    {
        initialGroupCounts.Clear();
        trackedFormations.Clear();
        resolvedFormations.Clear();
        FormationBannerManager.CollectUnitGroups(unitGroupsScratch);
        foreach (FormationBannerManager.UnitGroupSnapshot group in unitGroupsScratch)
        {
            initialGroupCounts[group.GroupKey] = group.Units.Count;
            trackedFormations[group.GroupKey] = (group.Title, group.IsPlayerGroup);
        }
    }

    private void CheckAndAnnounceWipedFormations(FieldCharacter excludedUnit)
    {
        FormationBannerManager.CollectUnitGroups(unitGroupsScratch, excludedUnit);
        HashSet<string> activeKeys = new HashSet<string>();
        foreach (FormationBannerManager.UnitGroupSnapshot group in unitGroupsScratch)
        {
            activeKeys.Add(group.GroupKey);
            if (!trackedFormations.ContainsKey(group.GroupKey))
            {
                trackedFormations[group.GroupKey] = (group.Title, group.IsPlayerGroup);
            }
        }

        foreach (KeyValuePair<string, (string Title, bool IsPlayerGroup)> entry in trackedFormations)
        {
            if (resolvedFormations.Contains(entry.Key) || activeKeys.Contains(entry.Key))
            {
                continue;
            }

            resolvedFormations.Add(entry.Key);
            string sideLabel = entry.Value.IsPlayerGroup ? "Friendly" : "Enemy";
            BattlefieldAnnouncer.i?.BattlefieldAnnouncement($"{sideLabel} {entry.Value.Title} formation has been wiped out!");
        }
    }

    public bool TrySurrenderVastlyDecimatedSide(FieldCharacter excludedUnit = null)
    {
        if (battleState == BattleState.Deployment || battleState == BattleState.BattleEnded)
        {
            return false;
        }

        List<FieldCharacter> livingPlayers = new List<FieldCharacter>();
        List<FieldCharacter> livingEnemies = new List<FieldCharacter>();

        foreach (FieldCharacter character in FieldCharacter.ActiveCharacters)
        {
            if (character == null || character == excludedUnit || character.Unit == null || character.IsDead)
            {
                continue;
            }

            if (character.PlayerControlled)
            {
                livingPlayers.Add(character);
            }
            else
            {
                livingEnemies.Add(character);
            }
        }

        if (livingPlayers.Count == 0 || livingEnemies.Count == 0)
        {
            return false;
        }

        FormationBannerManager.CollectUnitGroups(unitGroupsScratch, excludedUnit);
        bool anyGroupSurrendered = false;

        foreach (FormationBannerManager.UnitGroupSnapshot group in unitGroupsScratch)
        {
            if (!initialGroupCounts.TryGetValue(group.GroupKey, out int initialGroupCount))
            {
                initialGroupCount = group.Units.Count;
                initialGroupCounts[group.GroupKey] = initialGroupCount;
            }

            List<FieldCharacter> opposingSide = group.IsPlayerGroup ? livingEnemies : livingPlayers;
            if (ShouldSideSurrender(group.Units, opposingSide, initialGroupCount))
            {
                resolvedFormations.Add(group.GroupKey);
                ExecuteGroupSurrender(group.Units, group.Title, isEnemyGroup: !group.IsPlayerGroup);
                anyGroupSurrendered = true;
            }
        }

        if (!anyGroupSurrendered)
        {
            return false;
        }

        int remainingPlayers = 0;
        int remainingEnemies = 0;
        foreach (FieldCharacter character in FieldCharacter.ActiveCharacters)
        {
            if (character == null || character == excludedUnit || character.Unit == null || character.IsDead)
            {
                continue;
            }

            if (character.PlayerControlled) remainingPlayers++;
            else remainingEnemies++;
        }

        if (remainingEnemies == 0)
        {
            EndBattle(true, excludedUnit);
        }
        else if (remainingPlayers == 0)
        {
            EndBattle(false, excludedUnit);
        }

        return true;
    }

    private static bool ShouldSideSurrender(
        List<FieldCharacter> minoritySide,
        List<FieldCharacter> majoritySide,
        int initialMinorityCount)
    {
        if (minoritySide == null || majoritySide == null || minoritySide.Count == 0)
        {
            return false;
        }

        int maxHoldouts = initialMinorityCount > 0
            ? Mathf.Min(MaxHoldoutUnitsForMassSurrender, Mathf.Max(2, Mathf.FloorToInt(initialMinorityCount * 0.25f)))
            : MaxHoldoutUnitsForMassSurrender;

        if (minoritySide.Count > maxHoldouts)
        {
            return false;
        }

        if (majoritySide.Count < minoritySide.Count * MinOutnumberRatioForMassSurrender)
        {
            return false;
        }

        foreach (FieldCharacter holdout in minoritySide)
        {
            if (!IsUnitSurrounded(holdout, majoritySide))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsUnitSurrounded(FieldCharacter unit, List<FieldCharacter> opponents)
    {
        if (unit == null || opponents == null || opponents.Count == 0)
        {
            return false;
        }

        int nearbyOpponents = 0;
        bool hasPosX = false;
        bool hasNegX = false;
        bool hasPosY = false;
        bool hasNegY = false;

        foreach (FieldCharacter opponent in opponents)
        {
            if (opponent == null || opponent.IsDead)
            {
                continue;
            }

            float dx;
            float dy;
            float dist;
            if (unit.TilePosition != null && opponent.TilePosition != null)
            {
                dx = opponent.TilePosition.gridLocation.x - unit.TilePosition.gridLocation.x;
                dy = opponent.TilePosition.gridLocation.y - unit.TilePosition.gridLocation.y;
                dist = Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy));
            }
            else
            {
                dx = opponent.transform.position.x - unit.transform.position.x;
                dy = opponent.transform.position.y - unit.transform.position.y;
                dist = Vector2.Distance(unit.transform.position, opponent.transform.position);
            }

            if (dist > SurroundRadiusTiles)
            {
                continue;
            }

            nearbyOpponents++;
            if (dx > 0f) hasPosX = true;
            else if (dx < 0f) hasNegX = true;
            if (dy > 0f) hasPosY = true;
            else if (dy < 0f) hasNegY = true;
        }

        int quadrantsOccupied = (hasPosX ? 1 : 0) + (hasNegX ? 1 : 0) + (hasPosY ? 1 : 0) + (hasNegY ? 1 : 0);
        return quadrantsOccupied >= 2 || nearbyOpponents >= 3;
    }

    private void ExecuteGroupSurrender(List<FieldCharacter> surrenderingUnits, string groupTitle, bool isEnemyGroup)
    {
        foreach (FieldCharacter unit in surrenderingUnits)
        {
            if (unit == null || unit.IsDead)
            {
                continue;
            }

            if (isEnemyGroup)
            {
                RegisterPrisoner(unit);
            }
            unit.SurrenderUnit();
        }

        string label = string.IsNullOrEmpty(groupTitle)
            ? (isEnemyGroup ? "Enemy unit group" : "Your unit group")
            : groupTitle;
        BattlefieldAnnouncer.i?.BattlefieldAnnouncement($"{label} is surrounded and has surrendered!");
    }

    public void EndBattle(bool playerVictory, FieldCharacter lastDeadUnit = null)
    {
        if (battleState == BattleState.BattleEnded)
        {
            return;
        }

        if (battleState != BattleState.Deployment
            && Keyboard.current != null
            && Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            TogglePause();
        }

        currentStates.Clear();
        currentStates.Push(BattleState.BattleEnded);
        battleState = BattleState.BattleEnded;
        GetComponent<EnemyBattleAI>()?.StopBattleAI();
        SetBattleSpeed(0);
        AudioManager.Instance?.StopMusic();
        AudioManager.Instance?.StopSpeech();
        AudioManager.Instance?.StopMeleeSfx();
        AudioManager.Instance?.StopAmbience();
        AudioManager.Instance?.StopBattleAmbience();

        BattleMapMessenger messenger = FindAnyObjectByType<BattleMapMessenger>();
        BattleOutcomeData outcome = BuildBattleOutcome(playerVictory, lastDeadUnit, messenger);

        if (messenger != null)
        {
            messenger.battleOutcome = outcome;
        }

        string announcement = playerVictory
            ? $"Victory! Enemies killed: {outcome.enemyCasualties}. Friendly units dead: {outcome.playerCasualties}."
            : $"Defeat! Friendly units dead: {outcome.playerCasualties}. Enemies killed: {outcome.enemyCasualties}.";
        BattlefieldAnnouncer.i?.BattlefieldAnnouncement(announcement);

        BattleUI.i?.ShowBattleResults(outcome);
    }

    public int CalculateSurrenderRansomCost()
    {
        int livingPlayerUnits = 0;
        foreach (FieldCharacter character in FieldCharacter.ActiveCharacters)
        {
            if (character != null && !character.IsDead && character.PlayerControlled)
            {
                livingPlayerUnits++;
            }
        }

        return Mathf.Max(50, livingPlayerUnits * 25);
    }

    public void SurrenderBattle()
    {
        if (battleState == BattleState.BattleEnded || isReturningToCampaign)
        {
            return;
        }

        currentStates.Clear();
        currentStates.Push(BattleState.BattleEnded);
        battleState = BattleState.BattleEnded;
        GetComponent<EnemyBattleAI>()?.StopBattleAI();
        SetBattleSpeed(0);
        AudioManager.Instance?.StopMusic();
        AudioManager.Instance?.StopSpeech();
        AudioManager.Instance?.StopMeleeSfx();
        AudioManager.Instance?.StopAmbience();
        AudioManager.Instance?.StopBattleAmbience();

        int ransomCost = CalculateSurrenderRansomCost();
        BattleMapMessenger messenger = FindAnyObjectByType<BattleMapMessenger>();
        BattleOutcomeData outcome = BuildBattleOutcome(playerVictory: false, lastDeadUnit: null, messenger: messenger);
        outcome.playerSurrendered = true;
        outcome.surrenderRansomCost = ransomCost;

        if (messenger != null)
        {
            messenger.battleOutcome = outcome;
        }

        BattlefieldAnnouncer.i?.BattlefieldAnnouncement($"Full Surrender! Paid {ransomCost} gold ransom to retreat.");
        BattleUI.i?.ShowBattleResults(outcome);
    }

    private BattleOutcomeData BuildBattleOutcome(bool playerVictory, FieldCharacter lastDeadUnit, BattleMapMessenger messenger = null)
    {
        BattleOutcomeData outcome = new BattleOutcomeData
        {
            hasOutcome = true,
            playerVictory = playerVictory,
            playerGeneralDied = playerGeneralDied || (lastDeadUnit != null && lastDeadUnit.IsGeneral && lastDeadUnit.PlayerControlled),
            enemyGeneralDied = enemyGeneralDied || (lastDeadUnit != null && lastDeadUnit.IsGeneral && !lastDeadUnit.PlayerControlled),
            prisonersCaptured = prisoners.Count,
            playerCasualties = FieldCharacter.FriendlyUnitsKilled,
            enemyCasualties = FieldCharacter.EnemiesKilled,
            burntFieldsCount = WheatFireManager.i != null ? WheatFireManager.i.CountBurntFields() : 0,
            playerBurntFieldsCount = WheatFireManager.i != null ? WheatFireManager.i.CountBurntFields(true) : 0,
            playerBurntBuildingsCount = WheatFireManager.i != null ? WheatFireManager.i.CountBurntBuildings(true) : 0,
            enemyBurntFieldsCount = WheatFireManager.i != null ? WheatFireManager.i.CountBurntFields(false) : 0,
            enemyBurntBuildingsCount = WheatFireManager.i != null ? WheatFireManager.i.CountBurntBuildings(false) : 0
        };

        Dictionary<string, int> playerCounts = new Dictionary<string, int>();
        Dictionary<string, int> enemyCounts = new Dictionary<string, int>();

        foreach (FieldCharacter character in FieldCharacter.ActiveCharacters)
        {
            if (character == null || character == lastDeadUnit || character.Unit == null || character.Unit._base == null || character.IsDead)
            {
                continue;
            }

            string unitAssetName = character.Unit._base.name;
            Dictionary<string, int> targetMap = character.PlayerControlled ? playerCounts : enemyCounts;
            targetMap[unitAssetName] = targetMap.TryGetValue(unitAssetName, out int count) ? count + 1 : 1;
        }

        foreach (KeyValuePair<string, int> entry in playerCounts)
        {
            outcome.survivingPlayerUnits.Add(new UnitSurvivalData
            {
                unitBaseAssetName = entry.Key,
                survivingCount = entry.Value
            });
        }

        foreach (KeyValuePair<string, int> entry in enemyCounts)
        {
            outcome.survivingEnemyUnits.Add(new UnitSurvivalData
            {
                unitBaseAssetName = entry.Key,
                survivingCount = entry.Value
            });
        }

        BattleContext context = messenger != null ? messenger.battleContext : null;
        bool isSiege = messenger != null && messenger.seedData != null && messenger.seedData.isSiegeBattle;
        int survivingPlayerTotal = playerCounts.Values.Sum();
        int survivingEnemyTotal = enemyCounts.Values.Sum();
        int deployedPlayerStrength = survivingPlayerTotal + outcome.playerCasualties;
        int deployedEnemyStrength = survivingEnemyTotal + outcome.enemyCasualties;
        string locationName = !string.IsNullOrEmpty(messenger?.targetCityName)
            ? messenger.targetCityName
            : (!string.IsNullOrEmpty(messenger?.battleRegionName)
                ? messenger.battleRegionName
                : (!string.IsNullOrEmpty(context?.currentLocation)
                    ? context.currentLocation
                    : messenger?.battleRegionCode));

        outcome.battleSummary = new BattleSummary
        {
            playerVictory = playerVictory,
            isSiege = isSiege,
            playerWasAttacking = context == null || context.playerAttacking,
            locationName = locationName,
            playerGeneralName = context?.playerGeneral != null ? context.playerGeneral.FullName.Trim() : string.Empty,
            playerGeneralAssetName = context?.playerGeneral != null ? context.playerGeneral.name : string.Empty,
            enemyGeneralName = context?.enemyGeneral != null
                ? context.enemyGeneral.FullName.Trim()
                : (isSiege && !string.IsNullOrEmpty(messenger?.targetCityName)
                    ? $"{messenger.targetCityName} Garrison"
                    : "Enemy Commander"),
            enemyGeneralAssetName = context?.enemyGeneral != null ? context.enemyGeneral.name : string.Empty,
            playerStartingStrength = deployedPlayerStrength > 0
                ? deployedPlayerStrength
                : (context != null ? context.playerArmySize : 0),
            enemyStartingStrength = deployedEnemyStrength > 0
                ? deployedEnemyStrength
                : (context != null ? context.enemyArmySize : 0),
            playerCasualties = outcome.playerCasualties,
            enemyCasualties = outcome.enemyCasualties,
            prisonersCaptured = outcome.prisonersCaptured
        };

        messenger?.AppendUndeployedPlayerUnits(outcome.survivingPlayerUnits);
        return outcome;
    }

    public void ReturnToCampaign()
    {
        if (isReturningToCampaign)
        {
            return;
        }

        isReturningToCampaign = true;
        StartCoroutine(ReturnToCampaignRoutine());
    }

    private IEnumerator ReturnToCampaignRoutine()
    {
        if (Fader.i != null)
        {
            yield return Fader.i.FadeImage(0.25f, true, Color.black);
        }

        BattleMapMessenger messenger = FindAnyObjectByType<BattleMapMessenger>();
        if (messenger != null)
        {
            string targetScene = string.IsNullOrEmpty(messenger.returnSceneName) ? "TestCampaign" : messenger.returnSceneName;
            SceneTransfer.LoadSceneWithObject(targetScene, messenger.gameObject);
        }
        else
        {
            UnityEngine.SceneManagement.SceneManager.LoadScene("TestCampaign", UnityEngine.SceneManagement.LoadSceneMode.Single);
        }
    }

    public void TogglePause()
    {
        if (battleState == BattleState.Deployment || battleState == BattleState.BattleEnded)
        {
            return;
        }

        SetBattleSpeed(battleSpeed > 0 ? 0 : lastNonZeroBattleSpeed);
    }

    public void SetBattleSpeed(int speed)
    {
        if(GlobalEditorSettings.i.RichDebugLogs) Debug.Log($"Battle speed set to {speed}");
        int previousSpeed = battleSpeed;
        battleSpeed = Mathf.Max(0, speed);
        if (battleSpeed > 0)
        {
            lastNonZeroBattleSpeed = battleSpeed;
        }

        if (battleState != BattleState.Deployment && battleState != BattleState.BattleEnded)
        {
            if (previousSpeed > 0 && battleSpeed == 0)
            {
                AudioManager.Instance?.PauseMusic();
            }
            else if (previousSpeed == 0 && battleSpeed > 0)
            {
                AudioManager.Instance?.ResumeMusic();
            }
        }
    }

    /// <summary>
    /// Setter for battle state. Not to be called directly (to avoid a circular dependency). Invoke an event instead.
    /// </summary>
    /// <param name="state"></param>
    private void UpdateBattleState(BattleState state)
    {
        currentStates.Push(state);
        battleState = currentStates.Peek();
    }

    /// <summary>
    /// Performs an attack from one unit towards any object that can take damage (the ObjectHP interface)
    /// </summary>
    /// <param name="attacker">The unit performing the attack.</param>
    /// <param name="receiver">The unit receiving the attack.</param>
    /// <param name="attackType">The type of attack being performed.</param>
    public void PerformAttack(FieldCharacter attacker, ObjectHP receiver, AttackType attackType)
    {
        if (attacker == null || attacker.IsDead || receiver == null)
        {
            return;
        }

        if (attackType == AttackType.Ranged && attacker.IsReloading)
        {
            return;
        }

        if (receiver is FieldCharacter targetCharacter)
        {
            if (targetCharacter.IsDead || !attacker.IsTargetInWeaponRange(targetCharacter))
            {
                return;
            }
        }

        if (attackType == AttackType.Melee)
        {
            AudioManager.Instance?.PlayMeleeSfx(attacker.MeleeAttackSfx, attacker.transform.position);
        }

        if(attackType == AttackType.Melee)
        {
            attacker.ConsumeFatigue(FieldCharacter.FatigueAttackCost);
            int baseDamage = attacker.Unit != null && attacker.UnitWeapon != null
                ? attacker.Unit.strength + attacker.UnitWeapon.BaseDamage
                : (attacker.Unit != null ? attacker.Unit.strength : 1);
            int attackerDamage = Mathf.Max(1, Mathf.RoundToInt(baseDamage * attacker.AttackDamageMultiplier));
            DamageType dmgType = attacker.UnitWeapon != null ? attacker.UnitWeapon.DamageType : DamageType.Blunt;
            if (receiver is FieldCharacter targetFieldChar)
            {
                targetFieldChar.TakeDamage(attackerDamage, dmgType, attacker.transform.position);
                CombatMusicManager.i?.NotifyFirstMeleeDamage();
            }
            else
            {
                receiver.TakeDamage(attackerDamage, dmgType);
            }
        }
        else if(attackType == AttackType.Ranged)
        {
            if (GlobalEditorSettings.i.RichDebugLogs)
            {
                Debug.Log($"Ranged attack from {attacker.name} to {attacker.AttackTarget?.name ?? receiver.ToString()}.");
            }

            attacker.StartRangedReloadCooldown();

            if (attacker.RangedProjectile != null && attacker.AttackTarget != null)
            {
                LaunchProjectile(attacker);
                return;
            }

            int splashRadius = GetEffectiveSplashRadius(attacker);
            int fallbackDamage = attacker.UnitWeapon != null ? attacker.UnitWeapon.BaseDamage : attacker.RangedProjectile != null ? attacker.RangedProjectile.Damage : 1;
            DamageType fallbackDmgType = attacker.UnitWeapon != null ? attacker.UnitWeapon.DamageType : DamageType.Blunt;
            int rangedDamage = Mathf.Max(1, Mathf.RoundToInt(fallbackDamage * attacker.AttackDamageMultiplier));
            foreach (FieldCharacter opponent in FieldCharacter.ActiveCharacters)
            {
                if (opponent != null
                    && !opponent.IsDead
                    && opponent != attacker
                    && (attacker.PlayerControlled || opponent.PlayerControlled != attacker.PlayerControlled)
                    && opponent.TilePosition != null
                    && attacker.AttackTarget != null
                    && attacker.AttackTarget.GetTileDistanceTo(opponent) <= splashRadius)
                {
                    opponent.TakeDamage(rangedDamage, fallbackDmgType, attacker.transform.position);
                }
            }
        }
    }

    private void LaunchProjectile(FieldCharacter attacker)
    {
        TriggerBombardFireShake(attacker);

        int effectiveSplash = GetEffectiveSplashRadius(attacker);
        DamageType dmgType = attacker.UnitWeapon != null ? attacker.UnitWeapon.DamageType : DamageType.Blunt;
        ProjectileInstance projectileInstance = ProjectileInstance.Spawn(attacker.transform.position);
        projectileInstance.Initialize(
            attacker.RangedProjectile,
            attacker.AttackTarget,
            dmgType,
            attacker.PlayerControlled,
            0.40f,
            attacker.AttackDamageMultiplier,
            null,
            effectiveSplash);
    }

    public void PerformGroundAttack(FieldCharacter attacker, OverlayTile targetTile)
    {
        if (attacker == null || attacker.IsDead || attacker.IsReloading || targetTile == null)
        {
            return;
        }

        if (!attacker.IsRanged || attacker.RangedProjectile == null)
        {
            return;
        }

        attacker.StartRangedReloadCooldown();
        TriggerBombardFireShake(attacker);

        DamageType damageType = attacker.UnitWeapon != null ? attacker.UnitWeapon.DamageType : DamageType.Blunt;
        int effectiveSplash = GetEffectiveSplashRadius(attacker);
        ProjectileInstance projectileInstance = ProjectileInstance.Spawn(attacker.transform.position);
        projectileInstance.Initialize(
            attacker.RangedProjectile,
            null,
            damageType,
            attacker.PlayerControlled,
            0.40f,
            attacker.AttackDamageMultiplier,
            targetTile,
            effectiveSplash);
    }

    /// <summary>
    /// Computes effective AOE radius for a ranged unit. Non-crater projectiles (e.g. archers)
    /// scale wider when more matching ranged units are grouped in the formation.
    /// </summary>
    public static int GetEffectiveSplashRadius(FieldCharacter attacker, IReadOnlyList<FieldCharacter> formationUnits = null)
    {
        if (attacker == null || attacker.RangedProjectile == null)
        {
            return 0;
        }

        Projectile projectile = attacker.RangedProjectile;
        int baseSplash = projectile.SplashRadius;
        if (projectile.LeaveCraterOnImpact)
        {
            return baseSplash;
        }

        int formationCount = 0;
        if (formationUnits != null && formationUnits.Count > 0)
        {
            for (int i = 0; i < formationUnits.Count; i++)
            {
                FieldCharacter member = formationUnits[i];
                if (member != null && !member.IsDead && member.IsRanged && member.RangedProjectile == projectile)
                {
                    formationCount++;
                }
            }
        }
        else
        {
            if (attacker.PlayerControlled
                && MouseController.i != null
                && MouseController.i.selectedCharacters != null
                && MouseController.i.selectedCharacters.Contains(attacker))
            {
                foreach (FieldCharacter selected in MouseController.i.selectedCharacters)
                {
                    if (selected != null && !selected.IsDead && selected.IsRanged && selected.RangedProjectile == projectile)
                    {
                        formationCount++;
                    }
                }
            }

            if (attacker.TilePosition != null)
            {
                int nearbyCount = 0;
                foreach (FieldCharacter ally in FieldCharacter.ActiveCharacters)
                {
                    if (ally != null
                        && !ally.IsDead
                        && ally.PlayerControlled == attacker.PlayerControlled
                        && ally.IsRanged
                        && ally.RangedProjectile == projectile
                        && ally.TilePosition != null
                        && attacker.GetTileDistanceTo(ally) <= 10)
                    {
                        nearbyCount++;
                    }
                }
                formationCount = Mathf.Max(formationCount, nearbyCount);
            }
        }

        int bonus = formationCount <= 1
            ? 0
            : Mathf.Clamp(Mathf.FloorToInt(Mathf.Sqrt(formationCount) * 0.65f) - 1, 0, 5);
        return baseSplash + bonus;
    }

    private static void TriggerBombardFireShake(FieldCharacter attacker)
    {
        if (attacker == null || attacker.RangedProjectile == null) return;
        Projectile projectile = attacker.RangedProjectile;
        if (!projectile.CauseScreenShakeOnFire) return;

        CameraEffects.ShakeNear(
            attacker.transform.position,
            projectile.FireShakeIntensity,
            projectile.FireShakeDuration,
            projectile.FireShakeMaxDistance);
    }

    /// <summary>
    /// Pops the current BattleState and restores the one before, allowing and undoing of the last action in battle.
    /// </summary>
    public void PopBattleState()
    {
        currentStates.Pop();
        battleState = currentStates.Peek(); //peek the top value of the stack.
    }

    /// <summary>
    /// Clears the stack of BattleStates, due to a new turn or irreversible action.
    /// </summary>
    public void ClearBattleStates()
    {
        currentStates.Clear();
        currentStates.Push(BattleState.Deployment);
        battleState = currentStates.Peek();
    }
}

public enum BattleState
{
    Deployment,
    SelectUnit,
    UnitSelected,
    CheckingLOS, //checking ranged line of sight
    BattleEnded
}
/// <summary>
/// Whether or not an attack from a Unit is melee or ranged.
/// </summary>
public enum AttackType
{
    Melee,
    Ranged,
    None //placeholder for when the alt attack type for a unit is no different from the regular attack type.
    //For example, archers' alt is a weak melee. Swordsmen do not have an alt, so theirs would be null.
}