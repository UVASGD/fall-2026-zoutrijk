using System;
using System.Collections.Generic;
using UnityEngine;

public enum CampaignAIActionType
{
    None,
    AttackPlayerArmy,
    Retreat,
    AttackPlayerCity,
    DefendFriendlyCity,
    MergeWithFriendlyArmy,
    GarrisonInCity
}

[Serializable]
public class CampaignAISettings
{
    [Header("Tactical Combat & Retreat")]
    [Tooltip("If AI strength is below (playerStrength * retreatStrengthRatio) while within threatDetectionRange, the AI retreats.")]
    [Range(0.1f, 1.5f)] public float retreatStrengthRatio = 0.7f;

    [Tooltip("Minimum strength ratio (aiStrength / targetStrength) required for AI to attack a player army or garrisoned city.")]
    [Range(0.1f, 1.5f)] public float minAttackStrengthRatio = 0.75f;

    [Tooltip("Distance within which a stronger player army triggers AI retreat.")]
    [Min(0.5f)] public float threatDetectionRange = 12f;

    [Tooltip("Distance bias favoring intercepting a player army over marching on a player city.")]
    [Min(0f)] public float armyTargetDistanceBias = 1.5f;

    [Tooltip("Additional target score per friendly army already committed to attacking the same player city.")]
    [Min(0f)] public float cityTargetCrowdingPenalty = 10f;

    [Header("City Defense & Consolidation")]
    [Tooltip("Distance from a friendly city within which a player army is considered a threat to that city.")]
    [Min(0.5f)] public float cityDefenseRange = 10f;

    [Header("Economy, Recruitment & Army Deployment")]
    [Tooltip("Minimum garrison units an AI city keeps behind when deploying a new field army.")]
    [Min(0)] public int minGarrisonToKeep = 2;

    [Tooltip("Minimum surplus garrison units required to spawn a new AI field army.")]
    [Min(1)] public int minUnitsToDeployArmy = 3;

    [Tooltip("Maximum concurrent field armies an AI faction will maintain.")]
    [Min(1)] public int maxFieldArmiesPerFaction = 3;

    [Tooltip("Maximum queued buildings per AI city.")]
    [Min(0)] public int maxConstructionQueuePerCity = 1;

    [Tooltip("Maximum queued recruitment batches per AI city.")]
    [Min(0)] public int maxRecruitmentQueuePerCity = 2;

    [Tooltip("Maximum fraction of faction treasury spent on buildings per turn.")]
    [Range(0f, 1f)] public float constructionBudgetRatio = 0.5f;

    [Tooltip("Fraction of faction treasury reserved for recruiting units to garrison and raise offensive armies.")]
    [Range(0f, 1f)] public float recruitmentBudgetRatio = 0.5f;

    [Tooltip("Number of turns an AI army stays committed to its current conquest objective before reassessing.")]
    [Min(1)] public int objectiveReassessIntervalTurns = 2;
}

public struct CampaignAIDecision
{
    public CampaignAIActionType ActionType;
    public FieldArmy TargetArmy;
    public MapCity TargetCity;
    public Vector2 Destination;
    public Region DestinationRegion;
    public Vector2 ThreatPosition;
}

public struct CampaignAIDeploymentPlan
{
    public MapCity SourceCity;
    public List<CampaignUnit> UnitsToDeploy;
}

/// <summary>
/// Evaluates campaign-map AI decisions for non-player factions:
/// city construction, unit recruitment, garrison-to-army deployment,
/// and field-army tactical actions (attack, defend, merge, garrison, retreat).
/// </summary>
public static class CampaignAIController
{
    private struct CampaignAIObjectiveState
    {
        public CampaignAIActionType ActionType;
        public FieldArmy TargetArmy;
        public MapCity TargetCity;
        public int TurnsRemaining;
    }

    private static readonly Dictionary<FieldArmy, CampaignAIObjectiveState> activeObjectivesByArmy =
        new Dictionary<FieldArmy, CampaignAIObjectiveState>();

    public static void ResetObjectives()
    {
        activeObjectivesByArmy.Clear();
    }
    public static float EvaluateArmyStrength(FieldArmy army)
    {
        if (army == null || army.units == null || army.units.Count == 0)
        {
            return 0f;
        }

        return EvaluateUnitListStrength(army.units);
    }

    public static float EvaluateCityGarrisonStrength(MapCity city)
    {
        if (city == null || !city.HasGarrison)
        {
            return 0f;
        }

        return EvaluateUnitListStrength(city.Garrison);
    }

    private static float EvaluateUnitListStrength(IReadOnlyList<CampaignUnit> units)
    {
        float strength = 0f;
        foreach (CampaignUnit unit in units)
        {
            if (unit != null)
            {
                strength += Mathf.Max(0f, unit.UnitHealth);
            }
        }

        return strength > 0f ? strength : units.Count;
    }

    /// <summary>
    /// Manages building construction and unit recruitment for all cities owned by the given AI faction.
    /// </summary>
    public static void ManageFactionCities(
        MapFaction faction,
        IReadOnlyList<MapCity> allCities,
        IReadOnlyList<FieldArmy> allArmies,
        MapFaction playerFaction,
        CampaignAISettings settings = null)
    {
        settings ??= new CampaignAISettings();

        if (faction == null || faction == playerFaction || allCities == null)
        {
            return;
        }

        List<MapCity> ownedCities = CollectOwnedCities(faction, allCities);
        if (ownedCities.Count == 0)
        {
            return;
        }

        bool hasAnyMilitaryForce = HasAnyFactionMilitaryForce(faction, ownedCities, allArmies);
        int treasury = Mathf.Max(0, faction.CurrentCurrency);
        int recruitmentBudget = hasAnyMilitaryForce
            ? Mathf.FloorToInt(treasury * Mathf.Clamp01(settings.recruitmentBudgetRatio))
            : treasury;

        // 1) Queue building construction within remaining budget (preserving recruitmentBudget for raising armies).
        if (settings.maxConstructionQueuePerCity > 0 && hasAnyMilitaryForce && treasury > recruitmentBudget)
        {
            int maxBuildingSpend = Mathf.FloorToInt(treasury * Mathf.Clamp01(settings.constructionBudgetRatio));
            int buildingBudget = Mathf.Min(maxBuildingSpend, Mathf.Max(0, treasury - recruitmentBudget));

            int spentOnBuildings = 0;
            foreach (MapCity city in ownedCities)
            {
                if (buildingBudget - spentOnBuildings <= 0)
                {
                    break;
                }

                int queuedCount = city.ConstructionQueue != null ? city.ConstructionQueue.Count : 0;
                if (queuedCount >= settings.maxConstructionQueuePerCity)
                {
                    continue;
                }

                CityBuilding bestBuilding = SelectBestBuilding(city, buildingBudget - spentOnBuildings);
                if (bestBuilding != null && city.RequestAdditionToBuildingQueue(bestBuilding))
                {
                    spentOnBuildings += bestBuilding.ConstructionCost;
                }
            }
        }

        // 2) Prioritize threatened or undefended cities for unit recruitment within recruitmentBudget.
        if (settings.maxRecruitmentQueuePerCity <= 0)
        {
            return;
        }

        ownedCities.Sort((a, b) => CompareCityRecruitmentPriority(a, b, allArmies, playerFaction, settings));
        int spentOnRecruitment = 0;

        foreach (MapCity city in ownedCities)
        {
            int safetyIterations = 0;
            while ((city.RecruitmentQueue == null ? 0 : city.RecruitmentQueue.Count) < settings.maxRecruitmentQueuePerCity &&
                   safetyIterations++ < 8)
            {
                int remainingRecruitmentBudget = Mathf.Min(
                    Mathf.Max(0, faction.CurrentCurrency),
                    Mathf.Max(0, recruitmentBudget - spentOnRecruitment));
                if (remainingRecruitmentBudget <= 0)
                {
                    break;
                }

                if (city.recruitablePopulation <= 0 || city.recruitableUnits == null || city.recruitableUnits.Count == 0)
                {
                    break;
                }

                UnitBase bestUnit = SelectBestUnitToRecruit(city, remainingRecruitmentBudget);
                if (bestUnit == null)
                {
                    break;
                }

                int remainingCap = city.GetRemainingRecruitmentCap(bestUnit);
                if (remainingCap <= 0)
                {
                    break;
                }

                int maxAffordable = bestUnit.RecruitmentCost > 0
                    ? remainingRecruitmentBudget / bestUnit.RecruitmentCost
                    : remainingCap;
                int batchQuantity = Mathf.Min(remainingCap, city.recruitablePopulation, maxAffordable, 2);
                if (batchQuantity <= 0 || !city.RequestAdditionToRecruitmentQueue(bestUnit, batchQuantity))
                {
                    break;
                }

                spentOnRecruitment += Mathf.Max(0, bestUnit.RecruitmentCost) * batchQuantity;
            }
        }
    }

    /// <summary>
    /// Determines which AI cities have enough surplus garrison units to deploy a new field army.
    /// </summary>
    public static List<CampaignAIDeploymentPlan> SelectCityDeploymentPlans(
        MapFaction faction,
        IReadOnlyList<MapCity> allCities,
        IReadOnlyList<FieldArmy> allArmies,
        CampaignAISettings settings = null)
    {
        settings ??= new CampaignAISettings();
        List<CampaignAIDeploymentPlan> plans = new List<CampaignAIDeploymentPlan>();

        if (faction == null || allCities == null || (faction.fBase != null && faction.fBase.IsNeutral))
        {
            return plans;
        }

        int currentArmyCount = CountActiveFactionArmies(faction, allArmies);
        if (currentArmyCount >= settings.maxFieldArmiesPerFaction)
        {
            return plans;
        }

        List<MapCity> ownedCities = CollectOwnedCities(faction, allCities);
        // Deploy from largest garrisons first.
        ownedCities.Sort((a, b) => b.GarrisonUnitCount.CompareTo(a.GarrisonUnitCount));

        foreach (MapCity city in ownedCities)
        {
            if (currentArmyCount >= settings.maxFieldArmiesPerFaction)
            {
                break;
            }

            if (!city.HasGarrison || city.IsUnderSiege)
            {
                continue;
            }

            int stackSurplus = city.GarrisonUnitCount - settings.minGarrisonToKeep;
            List<CampaignUnit> unitsToDeploy;
            if (stackSurplus >= settings.minUnitsToDeployArmy)
            {
                unitsToDeploy = SelectStrongestUnits(city.Garrison, stackSurplus);
            }
            else
            {
                int totalStrength = Mathf.RoundToInt(EvaluateCityGarrisonStrength(city));
                int strengthSurplus = totalStrength - settings.minGarrisonToKeep;
                if (strengthSurplus < settings.minUnitsToDeployArmy)
                {
                    continue;
                }
                unitsToDeploy = SelectSurplusFromMergedStacks(city.Garrison, strengthSurplus);
            }

            if (unitsToDeploy.Count == 0)
            {
                continue;
            }

            plans.Add(new CampaignAIDeploymentPlan
            {
                SourceCity = city,
                UnitsToDeploy = unitsToDeploy
            });
            currentArmyCount++;
        }

        return plans;
    }

    /// <summary>
    /// Evaluates the tactical action for an individual AI FieldArmy on its turn.
    /// </summary>
    public static CampaignAIDecision DecideAction(
        FieldArmy aiArmy,
        IReadOnlyList<FieldArmy> allArmies,
        IReadOnlyList<MapCity> allCities,
        MapFaction playerFaction,
        float engagementDistance,
        CampaignAISettings settings = null,
        bool isNeutral = false)
    {
        settings ??= new CampaignAISettings();

        if (aiArmy == null || aiArmy.owner == null || aiArmy.owner == playerFaction ||
            aiArmy.units == null || aiArmy.units.Count == 0)
        {
            return default;
        }

        float aiStrength = EvaluateArmyStrength(aiArmy);
        Vector2 aiPos = aiArmy.transform.position;
        float engagementGap = Mathf.Max(0.1f, engagementDistance);

        // 1) If a nearby player army significantly outmatches this AI army, merge with a stronger ally,
        // garrison in an adjacent friendly city, or retreat.
        FieldArmy nearestThreat = FindNearestThreat(aiPos, aiStrength, allArmies, playerFaction, settings);
        if (nearestThreat != null)
        {
            activeObjectivesByArmy.Remove(aiArmy);
            float threatStrength = EvaluateArmyStrength(nearestThreat);
            FieldArmy mergePartner = FindBestMergePartner(aiArmy, aiStrength, threatStrength, allArmies, settings);
            if (mergePartner != null)
            {
                return BuildMergeDecision(mergePartner);
            }

            MapCity nearestFriendlyCity = FindNearestFriendlyCity(aiPos, aiArmy.owner, allCities);
            if (nearestFriendlyCity != null &&
                Vector2.Distance(aiPos, nearestFriendlyCity.transform.position) <= engagementGap)
            {
                return BuildGarrisonDecision(nearestFriendlyCity, nearestThreat.transform.position);
            }

            return BuildRetreatDecision(aiArmy, nearestThreat, allCities, engagementGap);
        }

        // 1b) Keep following the committed conquest objective until it completes, becomes invalid, or
        // the reassessment interval elapses (prevents turn-by-turn back-and-forth oscillation).
        if (!isNeutral && activeObjectivesByArmy.TryGetValue(aiArmy, out CampaignAIObjectiveState existingObjective)
            && existingObjective.TurnsRemaining > 0
            && IsObjectiveStillValid(aiArmy, existingObjective, playerFaction, settings))
        {
            existingObjective.TurnsRemaining--;
            activeObjectivesByArmy[aiArmy] = existingObjective;
            return BuildDecisionFromObjective(aiPos, existingObjective, engagementGap);
        }

        int commitTurns = Mathf.Max(1, settings.objectiveReassessIntervalTurns) - 1;

        // 2) Defend a threatened friendly city if a player army is closing in on it.
        if (TryBuildCityDefenseDecision(aiArmy, aiPos, aiStrength, allArmies, allCities, playerFaction, engagementGap, settings, out CampaignAIDecision defenseDecision))
        {
            CommitObjective(aiArmy, defenseDecision, commitTurns);
            return defenseDecision;
        }

        if (isNeutral)
        {
            activeObjectivesByArmy.Remove(aiArmy);
            return default;
        }

        // 3) Attack closest viable player army or player city (offensive sieges require a siege engine).
        FieldArmy bestPlayerArmy = FindClosestViablePlayerArmy(aiPos, aiStrength, allArmies, playerFaction, settings, out float bestArmyDist);
        float bestCityScore = float.MaxValue;
        MapCity bestPlayerCity = HasSiegeEngine(aiArmy)
            ? FindBestViablePlayerCity(aiArmy, aiStrength, allCities, playerFaction, settings, out bestCityScore)
            : null;

        if (bestPlayerArmy != null && bestPlayerCity != null)
        {
            CampaignAIDecision chosen = bestArmyDist <= bestCityScore + settings.armyTargetDistanceBias
                ? BuildAttackArmyDecision(aiPos, bestPlayerArmy, engagementGap)
                : BuildAttackCityDecision(aiPos, bestPlayerCity, engagementGap);
            CommitObjective(aiArmy, chosen, commitTurns);
            return chosen;
        }

        if (bestPlayerArmy != null)
        {
            CampaignAIDecision chosen = BuildAttackArmyDecision(aiPos, bestPlayerArmy, engagementGap);
            CommitObjective(aiArmy, chosen, commitTurns);
            return chosen;
        }

        if (bestPlayerCity != null)
        {
            CampaignAIDecision chosen = BuildAttackCityDecision(aiPos, bestPlayerCity, engagementGap);
            CommitObjective(aiArmy, chosen, commitTurns);
            return chosen;
        }

        // 4) No solo offensive target: try merging with a friendly army to form a viable force.
        FieldArmy consolidationPartner = FindAnyFriendlyArmy(aiArmy, allArmies);
        if (consolidationPartner != null)
        {
            CampaignAIDecision chosen = BuildMergeDecision(consolidationPartner);
            CommitObjective(aiArmy, chosen, commitTurns);
            return chosen;
        }

        // 5) Generalized conquest fallback: advance toward a viable player city if one exists,
        // otherwise fall back to retreating away from stronger player forces.
        MapCity conquestFallbackCity = FindBestViablePlayerCity(aiArmy, aiStrength, allCities, playerFaction, settings, out _);
        if (conquestFallbackCity != null)
        {
            CampaignAIDecision chosen = BuildAttackCityDecision(aiPos, conquestFallbackCity, engagementGap);
            CommitObjective(aiArmy, chosen, commitTurns);
            return chosen;
        }

        FieldArmy anyStrongerPlayerArmy = FindNearestThreat(aiPos, aiStrength, allArmies, playerFaction, settings, ignoreRangeLimit: true);
        if (anyStrongerPlayerArmy != null)
        {
            activeObjectivesByArmy.Remove(aiArmy);
            return BuildRetreatDecision(aiArmy, anyStrongerPlayerArmy, allCities, engagementGap);
        }

        activeObjectivesByArmy.Remove(aiArmy);
        return default;
    }

    private static void CommitObjective(FieldArmy aiArmy, CampaignAIDecision decision, int turnsRemaining)
    {
        if (turnsRemaining <= 0 || decision.ActionType == CampaignAIActionType.None)
        {
            activeObjectivesByArmy.Remove(aiArmy);
            return;
        }

        activeObjectivesByArmy[aiArmy] = new CampaignAIObjectiveState
        {
            ActionType = decision.ActionType,
            TargetArmy = decision.TargetArmy,
            TargetCity = decision.TargetCity,
            TurnsRemaining = turnsRemaining
        };
    }

    private static bool IsObjectiveStillValid(
        FieldArmy aiArmy,
        CampaignAIObjectiveState objective,
        MapFaction playerFaction,
        CampaignAISettings settings)
    {
        switch (objective.ActionType)
        {
            case CampaignAIActionType.AttackPlayerArmy:
                return objective.TargetArmy != null
                    && IsActiveFactionArmy(objective.TargetArmy, playerFaction)
                    && EvaluateArmyStrength(aiArmy) >= EvaluateArmyStrength(objective.TargetArmy) * settings.minAttackStrengthRatio;

            case CampaignAIActionType.AttackPlayerCity:
                return objective.TargetCity != null
                    && objective.TargetCity.owner == playerFaction;

            case CampaignAIActionType.MergeWithFriendlyArmy:
                return objective.TargetArmy != null
                    && objective.TargetArmy != aiArmy
                    && IsActiveFactionArmy(objective.TargetArmy, aiArmy.owner);

            case CampaignAIActionType.DefendFriendlyCity:
                return objective.TargetCity != null
                    && objective.TargetCity.owner == aiArmy.owner
                    && objective.TargetArmy != null
                    && IsActiveFactionArmy(objective.TargetArmy, playerFaction);

            default:
                return false;
        }
    }

    private static CampaignAIDecision BuildDecisionFromObjective(
        Vector2 aiPos,
        CampaignAIObjectiveState objective,
        float engagementGap)
    {
        switch (objective.ActionType)
        {
            case CampaignAIActionType.AttackPlayerArmy:
                return BuildAttackArmyDecision(aiPos, objective.TargetArmy, engagementGap);

            case CampaignAIActionType.AttackPlayerCity:
                return BuildAttackCityDecision(aiPos, objective.TargetCity, engagementGap);

            case CampaignAIActionType.MergeWithFriendlyArmy:
                return BuildMergeDecision(objective.TargetArmy);

            case CampaignAIActionType.DefendFriendlyCity:
                return new CampaignAIDecision
                {
                    ActionType = CampaignAIActionType.DefendFriendlyCity,
                    TargetCity = objective.TargetCity,
                    TargetArmy = objective.TargetArmy,
                    Destination = objective.TargetCity.transform.position,
                    DestinationRegion = objective.TargetCity.HomeRegion
                };

            default:
                return default;
        }
    }

    private static bool TryBuildCityDefenseDecision(
        FieldArmy aiArmy,
        Vector2 aiPos,
        float aiStrength,
        IReadOnlyList<FieldArmy> allArmies,
        IReadOnlyList<MapCity> allCities,
        MapFaction playerFaction,
        float engagementGap,
        CampaignAISettings settings,
        out CampaignAIDecision decision)
    {
        decision = default;
        if (allCities == null || allArmies == null)
        {
            return false;
        }

        MapCity mostThreatenedCity = null;
        FieldArmy cityThreat = null;
        float bestScore = float.MaxValue;

        foreach (MapCity city in allCities)
        {
            if (city == null || city.owner != aiArmy.owner)
            {
                continue;
            }

            FieldArmy nearestToCity = FindNearestFactionArmy(city.transform.position, playerFaction, allArmies, out float threatDistToCity);
            if (nearestToCity == null || threatDistToCity > settings.cityDefenseRange)
            {
                continue;
            }

            float distFromAi = Vector2.Distance(aiPos, city.transform.position);
            float score = threatDistToCity + distFromAi * 0.5f;
            if (score < bestScore)
            {
                bestScore = score;
                mostThreatenedCity = city;
                cityThreat = nearestToCity;
            }
        }

        if (mostThreatenedCity == null || cityThreat == null)
        {
            return false;
        }

        float threatStrength = EvaluateArmyStrength(cityThreat);
        if (aiStrength >= threatStrength * settings.minAttackStrengthRatio)
        {
            decision = BuildAttackArmyDecision(aiPos, cityThreat, engagementGap);
            return true;
        }

        // If not strong enough to defeat the threat in open field, reinforce the city's defense.
        float distToCity = Vector2.Distance(aiPos, mostThreatenedCity.transform.position);
        Vector2 dest = distToCity <= engagementGap
            ? aiPos
            : Vector2.MoveTowards(aiPos, mostThreatenedCity.transform.position, distToCity - engagementGap);

        decision = new CampaignAIDecision
        {
            ActionType = CampaignAIActionType.DefendFriendlyCity,
            TargetCity = mostThreatenedCity,
            TargetArmy = cityThreat,
            Destination = dest,
            DestinationRegion = mostThreatenedCity.HomeRegion,
            ThreatPosition = cityThreat.transform.position
        };
        return true;
    }

    /// <summary>
    /// Returns true when a besieged AI city's garrison is strong enough to sally forth
    /// and defeat the besieging army.
    /// </summary>
    public static bool ShouldGarrisonSallyForth(MapCity city, CampaignAISettings settings = null)
    {
        if (city == null
            || !city.IsUnderSiege
            || city.BesiegingArmy == null
            || !city.HasGarrison
            || city.owner == null
            || city.BesiegingArmy.owner == city.owner)
        {
            return false;
        }

        CampaignAISettings resolvedSettings = settings ?? new CampaignAISettings();
        float garrisonStrength = EvaluateCityGarrisonStrength(city);
        float besiegerStrength = EvaluateArmyStrength(city.BesiegingArmy);
        return besiegerStrength <= 0f || garrisonStrength >= besiegerStrength * resolvedSettings.minAttackStrengthRatio;
    }

    public static bool HasSiegeEngine(FieldArmy army)
    {
        if (army == null || army.units == null)
        {
            return false;
        }

        for (int i = 0; i < army.units.Count; i++)
        {
            CampaignUnit unit = army.units[i];
            if (unit != null
                && unit.UnitBase != null
                && unit.UnitBase.RangedProjectile != null
                && unit.UnitBase.RangedProjectile.LeaveCraterOnImpact)
            {
                return true;
            }
        }

        return false;
    }

    private static List<MapCity> CollectOwnedCities(MapFaction faction, IReadOnlyList<MapCity> allCities)
    {
        List<MapCity> owned = new List<MapCity>();
        foreach (MapCity city in allCities)
        {
            if (city != null && city.owner == faction)
            {
                owned.Add(city);
            }
        }
        return owned;
    }

    private static bool HasAnyFactionMilitaryForce(MapFaction faction, List<MapCity> ownedCities, IReadOnlyList<FieldArmy> allArmies)
    {
        if (CountActiveFactionArmies(faction, allArmies) > 0)
        {
            return true;
        }

        foreach (MapCity city in ownedCities)
        {
            if (city.HasGarrison)
            {
                return true;
            }
        }

        return false;
    }

    private static int CountActiveFactionArmies(MapFaction faction, IReadOnlyList<FieldArmy> allArmies)
    {
        if (allArmies == null || faction == null)
        {
            return 0;
        }

        int count = 0;
        foreach (FieldArmy army in allArmies)
        {
            if (IsActiveFactionArmy(army, faction))
            {
                count++;
            }
        }
        return count;
    }

    private static CityBuilding SelectBestBuilding(MapCity city, int maxBudget)
    {
        if (city == null || city.availableToBuildBuildings == null || city.availableToBuildBuildings.Count == 0)
        {
            return null;
        }

        CityBuilding best = null;
        float bestScore = float.MinValue;

        foreach (CityBuilding candidate in city.availableToBuildBuildings)
        {
            if (candidate == null || candidate.ConstructionCost > maxBudget)
            {
                continue;
            }

            if (city.buildings != null && city.buildings.Contains(candidate))
            {
                continue;
            }

            if (IsBuildingQueued(city, candidate))
            {
                continue;
            }

            float score = ScoreBuilding(candidate, city);
            if (score > bestScore)
            {
                bestScore = score;
                best = candidate;
            }
        }

        return best;
    }

    private static bool IsBuildingQueued(MapCity city, CityBuilding building)
    {
        if (city.ConstructionQueue == null)
        {
            return false;
        }

        foreach (BuildingConstruction item in city.ConstructionQueue)
        {
            if (item != null && item.buildingToConstruct == building)
            {
                return true;
            }
        }
        return false;
    }

    private static float ScoreBuilding(CityBuilding building, MapCity city)
    {
        float score = 10f;
        bool cityHasRecruitment = city.recruitableUnits != null && city.recruitableUnits.Count > 0;

        if (building.Effects != null)
        {
            foreach (GenericTurnEndEffect effect in building.Effects)
            {
                if (effect is EnableUnitRecruitmentEffect)
                {
                    score += cityHasRecruitment ? 25f : 60f;
                }
                else if (effect is PassiveIncomeEffect || effect is CompoundInterestEffect)
                {
                    score += 40f;
                }
                else if (effect is UnlockBuildingConstructionEffect)
                {
                    score += 30f;
                }
                else if (effect is RecruitablePopulationEffect)
                {
                    score += city.recruitablePopulation < 5 ? 35f : 20f;
                }
                else if (effect is UnitVeterancy || effect is TraitChanceEffect)
                {
                    score += 20f;
                }
                else if (effect != null)
                {
                    score += 10f;
                }
            }
        }

        // Slight preference for faster, cheaper buildings when scores tie.
        score -= building.ConstructionTime * 2f;
        score -= building.ConstructionCost * 0.01f;
        return score;
    }

    private static UnitBase SelectBestUnitToRecruit(MapCity city, int availableGold)
    {
        if (city == null || city.recruitableUnits == null)
        {
            return null;
        }

        bool needsRanged = !GarrisonHasUnitType(city, UnitType.Ranged);
        UnitBase best = null;
        float bestScore = float.MinValue;

        foreach (UnitRecruitmentCapability capability in city.recruitableUnits)
        {
            UnitBase unit = capability.UnitBase;
            if (unit == null)
            {
                continue;
            }

            if (unit.RecruitmentCost > availableGold || city.GetRemainingRecruitmentCap(unit) <= 0)
            {
                continue;
            }

            float combatPower = unit.Vitality + (unit.Strength * 2f) + unit.Morale;
            float costFactor = Mathf.Max(1f, unit.RecruitmentCost * 0.1f);
            float score = combatPower / costFactor + combatPower * 0.15f;

            if (needsRanged && unit.UnitType == UnitType.Ranged)
            {
                score += 4f;
            }

            if (score > bestScore)
            {
                bestScore = score;
                best = unit;
            }
        }

        return best;
    }

    private static bool GarrisonHasUnitType(MapCity city, UnitType unitType)
    {
        if (city == null || city.Garrison == null)
        {
            return false;
        }

        foreach (CampaignUnit unit in city.Garrison)
        {
            if (unit != null && unit.UnitBase != null && unit.UnitBase.UnitType == unitType)
            {
                return true;
            }
        }
        return false;
    }

    private static int CompareCityRecruitmentPriority(
        MapCity a,
        MapCity b,
        IReadOnlyList<FieldArmy> allArmies,
        MapFaction playerFaction,
        CampaignAISettings settings)
    {
        float threatA = GetCityThreatScore(a, allArmies, playerFaction, settings);
        float threatB = GetCityThreatScore(b, allArmies, playerFaction, settings);
        int threatCompare = threatB.CompareTo(threatA);
        if (threatCompare != 0)
        {
            return threatCompare;
        }

        return a.GarrisonUnitCount.CompareTo(b.GarrisonUnitCount);
    }

    private static float GetCityThreatScore(
        MapCity city,
        IReadOnlyList<FieldArmy> allArmies,
        MapFaction playerFaction,
        CampaignAISettings settings)
    {
        if (city == null)
        {
            return 0f;
        }

        float score = city.HasGarrison ? 0f : 50f;
        if (allArmies != null && playerFaction != null)
        {
            FieldArmy nearestPlayer = FindNearestFactionArmy(city.transform.position, playerFaction, allArmies, out float dist);
            if (nearestPlayer != null && dist <= settings.cityDefenseRange)
            {
                score += 100f + (settings.cityDefenseRange - dist);
            }
        }
        return score;
    }

    private static List<CampaignUnit> SelectStrongestUnits(IReadOnlyList<CampaignUnit> garrison, int count)
    {
        List<CampaignUnit> sorted = new List<CampaignUnit>();
        foreach (CampaignUnit unit in garrison)
        {
            if (unit != null && unit.UnitBase != null)
            {
                sorted.Add(unit);
            }
        }

        sorted.Sort((a, b) =>
        {
            bool aGen = IsGeneralUnit(a);
            bool bGen = IsGeneralUnit(b);
            if (aGen != bGen) return bGen.CompareTo(aGen);
            return b.UnitHealth.CompareTo(a.UnitHealth);
        });
        int takeCount = Mathf.Min(count, sorted.Count);
        return sorted.GetRange(0, takeCount);
    }

    private static List<CampaignUnit> SelectSurplusFromMergedStacks(IReadOnlyList<CampaignUnit> garrison, int surplusUnits)
    {
        List<CampaignUnit> selected = new List<CampaignUnit>();
        if (garrison == null || surplusUnits <= 0)
        {
            return selected;
        }

        List<CampaignUnit> sorted = new List<CampaignUnit>();
        foreach (CampaignUnit unit in garrison)
        {
            if (unit != null && unit.UnitBase != null && unit.UnitHealth > 0f)
            {
                sorted.Add(unit);
            }
        }
        sorted.Sort((a, b) =>
        {
            bool aGen = IsGeneralUnit(a);
            bool bGen = IsGeneralUnit(b);
            if (aGen != bGen) return bGen.CompareTo(aGen);
            return b.UnitHealth.CompareTo(a.UnitHealth);
        });

        int remaining = surplusUnits;
        foreach (CampaignUnit stack in sorted)
        {
            if (remaining <= 0)
            {
                break;
            }

            int stackCount = Mathf.Max(1, Mathf.RoundToInt(stack.UnitHealth));
            if (stackCount <= remaining)
            {
                selected.Add(stack);
                remaining -= stackCount;
            }
            else
            {
                CampaignUnit slice = stack.DeepClone();
                slice.updateUnitHealth(remaining);
                selected.Add(slice);
                remaining = 0;
            }
        }

        return selected;
    }

    private static bool IsGeneralUnit(CampaignUnit unit)
    {
        if (unit == null || unit.UnitBase == null)
        {
            return false;
        }

        string assetName = unit.UnitBase.name ?? string.Empty;
        string displayName = unit.UnitBase.UnitName ?? string.Empty;
        return assetName.IndexOf("General", StringComparison.OrdinalIgnoreCase) >= 0
            || displayName.IndexOf("General", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static FieldArmy FindBestMergePartner(
        FieldArmy aiArmy,
        float aiStrength,
        float threatStrength,
        IReadOnlyList<FieldArmy> allArmies,
        CampaignAISettings settings)
    {
        if (allArmies == null)
        {
            return null;
        }

        Vector2 aiPos = aiArmy.transform.position;
        FieldArmy bestPartner = null;
        float bestDist = float.MaxValue;

        foreach (FieldArmy candidate in allArmies)
        {
            if (candidate == null || candidate == aiArmy || !IsActiveFactionArmy(candidate, aiArmy.owner))
            {
                continue;
            }

            float combinedStrength = aiStrength + EvaluateArmyStrength(candidate);
            if (combinedStrength < threatStrength * settings.minAttackStrengthRatio)
            {
                continue;
            }

            float dist = Vector2.Distance(aiPos, candidate.transform.position);
            if (dist < bestDist)
            {
                bestDist = dist;
                bestPartner = candidate;
            }
        }

        return bestPartner;
    }

    private static FieldArmy FindAnyFriendlyArmy(FieldArmy aiArmy, IReadOnlyList<FieldArmy> allArmies)
    {
        if (allArmies == null)
        {
            return null;
        }

        Vector2 aiPos = aiArmy.transform.position;
        FieldArmy best = null;
        float bestDist = float.MaxValue;

        foreach (FieldArmy candidate in allArmies)
        {
            if (candidate == null || candidate == aiArmy || !IsActiveFactionArmy(candidate, aiArmy.owner))
            {
                continue;
            }

            float dist = Vector2.Distance(aiPos, candidate.transform.position);
            if (dist < bestDist)
            {
                bestDist = dist;
                best = candidate;
            }
        }

        return best;
    }

    private static FieldArmy FindNearestFactionArmy(
        Vector2 origin,
        MapFaction faction,
        IReadOnlyList<FieldArmy> allArmies,
        out float bestDist)
    {
        bestDist = float.MaxValue;
        if (allArmies == null || faction == null)
        {
            return null;
        }

        FieldArmy best = null;
        foreach (FieldArmy candidate in allArmies)
        {
            if (!IsActiveFactionArmy(candidate, faction))
            {
                continue;
            }

            float dist = Vector2.Distance(origin, candidate.transform.position);
            if (dist < bestDist)
            {
                bestDist = dist;
                best = candidate;
            }
        }

        return best;
    }

    private static FieldArmy FindNearestThreat(
        Vector2 aiPos,
        float aiStrength,
        IReadOnlyList<FieldArmy> allArmies,
        MapFaction playerFaction,
        CampaignAISettings settings,
        bool ignoreRangeLimit = false)
    {
        if (allArmies == null)
        {
            return null;
        }

        FieldArmy nearestThreat = null;
        float nearestDist = float.MaxValue;

        foreach (FieldArmy candidate in allArmies)
        {
            if (!IsActiveFactionArmy(candidate, playerFaction))
            {
                continue;
            }

            float dist = Vector2.Distance(aiPos, candidate.transform.position);
            if (!ignoreRangeLimit && dist > settings.threatDetectionRange)
            {
                continue;
            }

            float playerStrength = EvaluateArmyStrength(candidate);
            if (aiStrength < playerStrength * settings.retreatStrengthRatio && dist < nearestDist)
            {
                nearestDist = dist;
                nearestThreat = candidate;
            }
        }

        return nearestThreat;
    }

    private static FieldArmy FindClosestViablePlayerArmy(
        Vector2 aiPos,
        float aiStrength,
        IReadOnlyList<FieldArmy> allArmies,
        MapFaction playerFaction,
        CampaignAISettings settings,
        out float bestDist)
    {
        bestDist = float.MaxValue;
        if (allArmies == null)
        {
            return null;
        }

        FieldArmy best = null;
        foreach (FieldArmy candidate in allArmies)
        {
            if (!IsActiveFactionArmy(candidate, playerFaction))
            {
                continue;
            }

            float playerStrength = EvaluateArmyStrength(candidate);
            if (aiStrength < playerStrength * settings.minAttackStrengthRatio)
            {
                continue;
            }

            float dist = Vector2.Distance(aiPos, candidate.transform.position);
            if (dist < bestDist)
            {
                bestDist = dist;
                best = candidate;
            }
        }

        return best;
    }

    private static MapCity FindBestViablePlayerCity(
        FieldArmy aiArmy,
        float aiStrength,
        IReadOnlyList<MapCity> allCities,
        MapFaction playerFaction,
        CampaignAISettings settings,
        out float bestScore)
    {
        bestScore = float.MaxValue;
        if (aiArmy == null || allCities == null)
        {
            return null;
        }

        Vector2 aiPos = aiArmy.transform.position;
        MapCity best = null;
        foreach (MapCity city in allCities)
        {
            if (city == null || city.owner != playerFaction)
            {
                continue;
            }

            if (city.HasGarrison)
            {
                float garrisonStrength = EvaluateCityGarrisonStrength(city);
                if (aiStrength < garrisonStrength * settings.minAttackStrengthRatio)
                {
                    continue;
                }
            }

            float dist = Vector2.Distance(aiPos, city.transform.position);
            float targetScore = dist + CountFriendlyArmiesTargetingCity(aiArmy, city) * Mathf.Max(0f, settings.cityTargetCrowdingPenalty);
            if (targetScore < bestScore)
            {
                bestScore = targetScore;
                best = city;
            }
        }

        return best;
    }

    private static int CountFriendlyArmiesTargetingCity(FieldArmy aiArmy, MapCity city)
    {
        int count = 0;
        foreach (KeyValuePair<FieldArmy, CampaignAIObjectiveState> objective in activeObjectivesByArmy)
        {
            FieldArmy committedArmy = objective.Key;
            if (committedArmy == aiArmy
                || !IsActiveFactionArmy(committedArmy, aiArmy.owner)
                || objective.Value.ActionType != CampaignAIActionType.AttackPlayerCity
                || objective.Value.TargetCity != city)
            {
                continue;
            }

            count++;
        }

        return count;
    }

    private static CampaignAIDecision BuildRetreatDecision(
        FieldArmy aiArmy,
        FieldArmy threatArmy,
        IReadOnlyList<MapCity> allCities,
        float engagementGap)
    {
        Vector2 aiPos = aiArmy.transform.position;
        Vector2 threatPos = threatArmy.transform.position;

        MapCity nearestFriendlyCity = FindNearestFriendlyCity(aiPos, aiArmy.owner, allCities);
        if (nearestFriendlyCity != null &&
            Vector2.Distance(aiPos, nearestFriendlyCity.transform.position) > engagementGap)
        {
            return new CampaignAIDecision
            {
                ActionType = CampaignAIActionType.Retreat,
                TargetCity = nearestFriendlyCity,
                Destination = nearestFriendlyCity.transform.position,
                DestinationRegion = nearestFriendlyCity.HomeRegion,
                ThreatPosition = threatPos
            };
        }

        Vector2 awayDir = (aiPos - threatPos).normalized;
        if (awayDir.sqrMagnitude < 0.0001f)
        {
            awayDir = Vector2.right;
        }

        float retreatStep = Mathf.Max(1f, aiArmy.RemainingMovement);
        return new CampaignAIDecision
        {
            ActionType = CampaignAIActionType.Retreat,
            Destination = aiPos + awayDir * retreatStep,
            DestinationRegion = aiArmy.currentRegion,
            ThreatPosition = threatPos
        };
    }

    private static CampaignAIDecision BuildMergeDecision(FieldArmy targetAlly)
    {
        return new CampaignAIDecision
        {
            ActionType = CampaignAIActionType.MergeWithFriendlyArmy,
            TargetArmy = targetAlly,
            Destination = targetAlly.transform.position,
            DestinationRegion = targetAlly.currentRegion
        };
    }

    private static CampaignAIDecision BuildGarrisonDecision(MapCity targetCity, Vector2 threatPos)
    {
        return new CampaignAIDecision
        {
            ActionType = CampaignAIActionType.GarrisonInCity,
            TargetCity = targetCity,
            Destination = targetCity.transform.position,
            DestinationRegion = targetCity.HomeRegion,
            ThreatPosition = threatPos
        };
    }

    private static CampaignAIDecision BuildAttackArmyDecision(Vector2 aiPos, FieldArmy targetArmy, float engagementGap)
    {
        float dist = Vector2.Distance(aiPos, targetArmy.transform.position);
        Vector2 destination = dist <= engagementGap
            ? aiPos
            : Vector2.MoveTowards(aiPos, targetArmy.transform.position, dist - engagementGap);

        return new CampaignAIDecision
        {
            ActionType = CampaignAIActionType.AttackPlayerArmy,
            TargetArmy = targetArmy,
            Destination = destination,
            DestinationRegion = targetArmy.currentRegion
        };
    }

    private static CampaignAIDecision BuildAttackCityDecision(Vector2 aiPos, MapCity targetCity, float engagementGap)
    {
        float dist = Vector2.Distance(aiPos, targetCity.transform.position);
        Vector2 destination = dist <= engagementGap
            ? aiPos
            : Vector2.MoveTowards(aiPos, targetCity.transform.position, dist - engagementGap);

        return new CampaignAIDecision
        {
            ActionType = CampaignAIActionType.AttackPlayerCity,
            TargetCity = targetCity,
            Destination = destination,
            DestinationRegion = targetCity.HomeRegion
        };
    }

    private static MapCity FindNearestFriendlyCity(Vector2 aiPos, MapFaction owner, IReadOnlyList<MapCity> allCities)
    {
        if (allCities == null || owner == null)
        {
            return null;
        }

        MapCity best = null;
        float bestDist = float.MaxValue;
        foreach (MapCity city in allCities)
        {
            if (city == null || city.owner != owner)
            {
                continue;
            }

            float dist = Vector2.Distance(aiPos, city.transform.position);
            if (dist < bestDist)
            {
                bestDist = dist;
                best = city;
            }
        }

        return best;
    }

    private static bool IsActiveFactionArmy(FieldArmy army, MapFaction faction)
    {
        return army != null &&
               army.owner == faction &&
               army.units != null &&
               army.units.Count > 0;
    }
}
