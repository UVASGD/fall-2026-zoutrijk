using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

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
    public float TimeScaleMultiplier => battleSpeed <= 0 ? 0f : battleSpeed;
    void Awake()
    {
        if (i == null) i = this;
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

    public void RegisterPrisoner(FieldCharacter prisoner)
    {
        if (prisoner == null || prisoner.Unit == null || prisoners.Contains(prisoner))
        {
            return;
        }

        prisoners.Add(prisoner);
        BattleUI.i.UpdatePrisonerCount(prisoners.Count);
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
        CombatMusicManager.i?.PlayTacticalTheme();
        GetComponent<EnemyBattleAI>()?.BeginBattleAI();
    }

    void OnDestroy()
    {
        SpeedButton.onSpeedButtonClicked -= SetBattleSpeed;
    }

    private bool isReturningToCampaign;

    void Update()
    {
        if (battleState == BattleState.BattleEnded)
        {
            return;
        }

        MouseController.i.HandleUpdate(battleState);
    }

    public void OnUnitDied(FieldCharacter deadUnit)
    {
        if (battleState == BattleState.Deployment || battleState == BattleState.BattleEnded)
        {
            return;
        }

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
    }

    public void EndBattle(bool playerVictory, FieldCharacter lastDeadUnit = null)
    {
        if (battleState == BattleState.BattleEnded)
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

    private BattleOutcomeData BuildBattleOutcome(bool playerVictory, FieldCharacter lastDeadUnit, BattleMapMessenger messenger = null)
    {
        BattleOutcomeData outcome = new BattleOutcomeData
        {
            hasOutcome = true,
            playerVictory = playerVictory,
            prisonersCaptured = prisoners.Count,
            playerCasualties = FieldCharacter.FriendlyUnitsKilled,
            enemyCasualties = FieldCharacter.EnemiesKilled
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

    public void SetBattleSpeed(int speed)
    {
        if(GlobalEditorSettings.i.RichDebugLogs) Debug.Log($"Battle speed set to {speed}");
        battleSpeed = Mathf.Max(0, speed);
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
            int baseDamage = attacker.Unit.strength + attacker.UnitWeapon.BaseDamage;
            int attackerDamage = Mathf.Max(1, Mathf.RoundToInt(baseDamage * attacker.AttackDamageMultiplier));
            receiver.TakeDamage(attackerDamage, attacker.UnitWeapon.DamageType);
            if (receiver is FieldCharacter)
            {
                CombatMusicManager.i?.NotifyFirstMeleeDamage();
            }
        }
        else if(attackType == AttackType.Ranged)
        {
            if (GlobalEditorSettings.i.RichDebugLogs)
            {
                Debug.Log($"Ranged attack from {attacker.name} to {attacker.AttackTarget?.name ?? receiver.ToString()}.");
            }

            if (attacker.RangedProjectile != null && attacker.AttackTarget != null)
            {
                LaunchProjectile(attacker);
                return;
            }

            List<FieldCharacter> opponentArmy = FieldCharacter.ActiveCharacters
                .Where(character => character != null && !character.IsDead && (character.PlayerControlled ^ attacker.PlayerControlled) && character.TilePosition != null)
                .ToList();
            int splashRadius = attacker.RangedProjectile != null
                ? attacker.RangedProjectile.SplashRadius
                : 0;
            foreach (FieldCharacter opponent in opponentArmy)
            {
                if (attacker.AttackTarget.GetTileDistanceTo(opponent) <= splashRadius)
                {
                    int rangedDamage = Mathf.Max(1, Mathf.RoundToInt(attacker.UnitWeapon.BaseDamage * attacker.AttackDamageMultiplier));
                    opponent.TakeDamage(rangedDamage, attacker.UnitWeapon.DamageType);
                }
            }
        }
    }

    private void LaunchProjectile(FieldCharacter attacker)
    {
        TriggerBombardFireShake(attacker);

        GameObject projectileObject = new GameObject($"{attacker.name} Projectile");
        projectileObject.transform.position = attacker.transform.position;
        ProjectileInstance projectileInstance = projectileObject.AddComponent<ProjectileInstance>();
        projectileInstance.Initialize(
            attacker.RangedProjectile,
            attacker.AttackTarget,
            attacker.UnitWeapon.DamageType,
            attacker.PlayerControlled,
            0.2f,
            attacker.AttackDamageMultiplier);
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

        TriggerBombardFireShake(attacker);

        GameObject projectileObject = new GameObject($"{attacker.name} GroundProjectile");
        projectileObject.transform.position = attacker.transform.position;
        ProjectileInstance projectileInstance = projectileObject.AddComponent<ProjectileInstance>();
        DamageType damageType = attacker.UnitWeapon != null ? attacker.UnitWeapon.DamageType : DamageType.Blunt;
        projectileInstance.Initialize(
            attacker.RangedProjectile,
            null,
            damageType,
            attacker.PlayerControlled,
            0.2f,
            attacker.AttackDamageMultiplier,
            targetTile);
    }

    private static void TriggerBombardFireShake(FieldCharacter attacker)
    {
        if (!IsBombardUnit(attacker)) return;
        CameraEffects.ShakeNear(attacker.transform.position, 0.85f, 0.5f, 26f);
    }

    private static bool IsBombardUnit(FieldCharacter attacker)
    {
        if (attacker == null || attacker.RangedProjectile == null) return false;
        if (attacker.RangedProjectile.SplashRadius > 0 || attacker.RangedProjectile.CraterTile != null) return true;
        if (attacker.Unit != null && attacker.Unit._base != null &&
            attacker.Unit._base.name.IndexOf("Bombard", System.StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return true;
        }
        return attacker.RangedProjectile.name.IndexOf("Bombard", System.StringComparison.OrdinalIgnoreCase) >= 0;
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