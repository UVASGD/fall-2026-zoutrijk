using System.Collections.Generic;
using UnityEngine;

public class BattleMapMessenger : MonoBehaviour
{
    //object that serves as the messenger between the campaign map and battle map.
    public BattleMapSeedData seedData;
    public BattleArmyData playerArmy;
    public BattleArmyData enemyArmy;
    [HideInInspector] public BattleContext battleContext;
    public List<UnitDeploymentCount> unitDeploymentCounts = new List<UnitDeploymentCount>();

    [Header("Campaign Round-Trip State")]
    public string returnSceneName = "TestCampaign";
    public string playerArmyId;
    public string enemyArmyId;
    public string enemyFactionTag;
    public Vector2 battleWorldPosition;
    public List<string> reinforcingPlayerArmyIds = new List<string>();
    public List<string> reinforcingEnemyArmyIds = new List<string>();
    public string targetCityName;
    public string battleRegionCode;
    public string battleRegionName;
    public Vector2 playerApproachDirection;
    public bool playerGeneralDeployedOnField = true;
    [HideInInspector] public CampaignStateCapture campaignSnapshot;
    [HideInInspector] public BattleOutcomeData battleOutcome;

    [Header("Battle Lighting & Season")]
    public bool hasRandomizedLighting;
    public bool isWinterBattle;
    public BattleLightingController.LightingMood battleLightingMood = BattleLightingController.LightingMood.Auto;
    public bool hasRandomizedWeather;
    public BattleWeatherController.WeatherType battleWeather = BattleWeatherController.WeatherType.Auto;

    public void ResetForNewBattle()
    {
        unitDeploymentCounts.Clear();
        battleOutcome = null;
        campaignSnapshot = null;
        playerArmyId = null;
        enemyArmyId = null;
        enemyFactionTag = null;
        battleWorldPosition = Vector2.zero;
        reinforcingPlayerArmyIds.Clear();
        reinforcingEnemyArmyIds.Clear();
        targetCityName = null;
        battleRegionCode = null;
        battleRegionName = null;
        playerApproachDirection = Vector2.zero;
        playerGeneralDeployedOnField = true;
        hasRandomizedLighting = false;
        isWinterBattle = false;
        battleLightingMood = BattleLightingController.LightingMood.Auto;
        hasRandomizedWeather = false;
        battleWeather = BattleWeatherController.WeatherType.Auto;
    }

    /// <summary>
    /// Randomizes the battle time-of-day mood and weather while respecting the current campaign season
    /// (WinterPale and Snow are only eligible during winter turns).
    /// </summary>
    public void RandomizeBattleLighting(bool isWinter)
    {
        isWinterBattle = isWinter;
        hasRandomizedLighting = true;

        BattleLightingController.LightingMood[] pool = isWinter
            ? new[]
            {
                BattleLightingController.LightingMood.WinterPale,
                BattleLightingController.LightingMood.WinterPale,
                BattleLightingController.LightingMood.OvercastNoon,
                BattleLightingController.LightingMood.DuskTorchlit,
                BattleLightingController.LightingMood.GoldenHour
            }
            : new[]
            {
                BattleLightingController.LightingMood.Daylight,
                BattleLightingController.LightingMood.Daylight,
                BattleLightingController.LightingMood.GoldenHour,
                BattleLightingController.LightingMood.OvercastNoon,
                BattleLightingController.LightingMood.DuskTorchlit
            };

        battleLightingMood = pool[Random.Range(0, pool.Length)];
        RandomizeBattleWeather(isWinter);
    }

    /// <summary>
    /// Randomizes the battle weather while respecting the current campaign season
    /// (Snow is exclusive to winter battles).
    /// </summary>
    public void RandomizeBattleWeather(bool isWinter)
    {
        isWinterBattle = isWinter;
        hasRandomizedWeather = true;
        battleWeather = BattleWeatherController.ResolveAutoWeather(isWinter);
    }

    public void SetUnitDeploymentCounts(BattleArmyData army)
    {
        unitDeploymentCounts.Clear();

        if (army == null)
        {
            return;
        }

        foreach (CampaignUnit campaignUnit in army.Units)
        {
            if (campaignUnit == null || campaignUnit.UnitBase == null)
            {
                continue;
            }

            int unitCount = Mathf.Max(1, Mathf.RoundToInt(campaignUnit.UnitHealth));
            UnitDeploymentCount deploymentCount = unitDeploymentCounts.Find(
                item => item.unitBase == campaignUnit.UnitBase);

            if (deploymentCount == null)
            {
                unitDeploymentCounts.Add(new UnitDeploymentCount(campaignUnit.UnitBase, unitCount));
            }
            else
            {
                deploymentCount.count += unitCount;
            }
        }
    }

    public void AppendUndeployedPlayerUnits(List<UnitSurvivalData> playerSurvivors)
    {
        if (playerSurvivors == null || unitDeploymentCounts == null)
        {
            return;
        }

        foreach (UnitDeploymentCount deploymentCount in unitDeploymentCounts)
        {
            if (deploymentCount == null || deploymentCount.unitBase == null || deploymentCount.count <= 0)
            {
                continue;
            }

            playerSurvivors.Add(new UnitSurvivalData
            {
                unitBaseAssetName = deploymentCount.unitBase.name,
                survivingCount = deploymentCount.count
            });
        }
    }
}

[System.Serializable]
public class BattleOutcomeData
{
    public bool hasOutcome;
    public bool playerVictory;
    public bool playerSurrendered;
    public bool playerGeneralDied;
    public bool enemyGeneralDied;
    public int surrenderRansomCost;
    public int prisonersCaptured;
    public PrisonerDisposition prisonerDisposition = PrisonerDisposition.Ransom;
    public int playerCasualties;
    public int enemyCasualties;
    public int burntFieldsCount;
    public int playerBurntFieldsCount;
    public int playerBurntBuildingsCount;
    public int enemyBurntFieldsCount;
    public int enemyBurntBuildingsCount;
    public BattleSummary battleSummary;
    public List<UnitSurvivalData> survivingPlayerUnits = new List<UnitSurvivalData>();
    public List<UnitSurvivalData> survivingEnemyUnits = new List<UnitSurvivalData>();
}

[System.Serializable]
public class UnitSurvivalData
{
    public string unitBaseAssetName;
    public int survivingCount;
}

[System.Serializable]
public class BattleArmyData
{
    [SerializeField] private List<CampaignUnit> units = new List<CampaignUnit>();
    public IReadOnlyList<CampaignUnit> Units => units;
    public int UnitCount => units.Count;

    public BattleArmyData(FieldArmy source)
    {
        if (source == null || source.units == null)
        {
            return;
        }

        foreach (CampaignUnit unit in source.units)
        {
            if (unit != null)
            {
                units.Add(unit.DeepClone());
            }
        }
    }

    public BattleArmyData(IReadOnlyList<CampaignUnit> sourceUnits)
    {
        if (sourceUnits == null)
        {
            return;
        }

        foreach (CampaignUnit unit in sourceUnits)
        {
            if (unit != null)
            {
                units.Add(unit.DeepClone());
            }
        }
    }

    public void AddReinforcements(FieldArmy reinforcementArmy)
    {
        if (reinforcementArmy == null || reinforcementArmy.units == null)
        {
            return;
        }

        foreach (CampaignUnit unit in reinforcementArmy.units)
        {
            if (unit != null)
            {
                units.Add(unit.DeepClone());
            }
        }
    }

    public float GetUnitMaintenance()
    {
        float totalMaintenance = 0f;
        foreach (CampaignUnit unit in units)
        {
            totalMaintenance += unit.GetUnitMaintenance();
        }

        return totalMaintenance;
    }
}

/// <summary>
/// contains a UnitBase and a count integer, used in the deployment phase
/// </summary>
[System.Serializable]
public class UnitDeploymentCount
{
    public UnitBase unitBase;
    public int count;

    public UnitDeploymentCount(UnitBase unitBase, int count)
    {
        this.unitBase = unitBase;
        this.count = count;
    }

    public bool TryDecrement()
    {
        if (count <= 0)
        {
            return false;
        }

        count--;
        return true;
    }
}