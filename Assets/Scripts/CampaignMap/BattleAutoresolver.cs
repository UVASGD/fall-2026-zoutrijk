using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Resolves campaign battles without entering the tactical combat scene,
/// producing a <see cref="BattleOutcomeData"/> compatible with <see cref="CampaignMapManager"/>.
/// </summary>
public static class BattleAutoresolver
{
    private const float SiegeDefenderMultiplier = 1.2f;
    private const float PrisonerCaptureRate = 0.15f;

    public static BattleOutcomeData Resolve(
        IReadOnlyList<CampaignUnit> playerUnits,
        IReadOnlyList<CampaignUnit> enemyUnits,
        General playerGeneral,
        General enemyGeneral,
        bool isSiege,
        bool playerAttacking,
        string locationName,
        string fallbackEnemyCommanderName = "Enemy Commander",
        float? randomFactorOverride = null)
    {
        int playerStartingStrength = CountTotalManpower(playerUnits);
        int enemyStartingStrength = CountTotalManpower(enemyUnits);

        float playerPower = CalculateSidePower(playerUnits, playerGeneral, enemyGeneral, isSiege && !playerAttacking);
        float enemyPower = CalculateSidePower(enemyUnits, enemyGeneral, playerGeneral, isSiege && playerAttacking);

        float variance = randomFactorOverride ?? Random.Range(0.92f, 1.08f);
        float effectivePlayerPower = playerPower * variance;
        bool playerVictory = effectivePlayerPower >= enemyPower;

        float winnerPower = Mathf.Max(1f, playerVictory ? effectivePlayerPower : enemyPower);
        float loserPower = Mathf.Max(0f, playerVictory ? enemyPower : effectivePlayerPower);

        float powerRatio = loserPower / winnerPower;
        float winnerCasualtyRate = Mathf.Clamp(0.45f * powerRatio, 0.05f, 0.55f);
        float loserCasualtyRate = powerRatio < 0.3f
            ? 1f
            : Mathf.Clamp(0.55f + 0.35f * (winnerPower / (winnerPower + loserPower)), 0.55f, 0.95f);

        float playerCasualtyRate = playerVictory ? winnerCasualtyRate : loserCasualtyRate;
        float enemyCasualtyRate = playerVictory ? loserCasualtyRate : winnerCasualtyRate;

        List<UnitSurvivalData> survivingPlayerUnits = ComputeSurvivingUnits(
            playerUnits,
            playerCasualtyRate,
            guaranteeOneSurvivor: playerVictory,
            out int playerSurvivors);
        List<UnitSurvivalData> survivingEnemyUnits = ComputeSurvivingUnits(
            enemyUnits,
            enemyCasualtyRate,
            guaranteeOneSurvivor: !playerVictory,
            out int enemySurvivors);

        int playerCasualties = Mathf.Max(0, playerStartingStrength - playerSurvivors);
        int enemyCasualties = Mathf.Max(0, enemyStartingStrength - enemySurvivors);
        int prisonersCaptured = playerVictory
            ? Mathf.RoundToInt(enemyCasualties * PrisonerCaptureRate)
            : 0;

        string enemyCommanderName = enemyGeneral != null
            ? enemyGeneral.FullName.Trim()
            : (string.IsNullOrEmpty(fallbackEnemyCommanderName) ? "Enemy Commander" : fallbackEnemyCommanderName);

        BattleSummary summary = new BattleSummary
        {
            playerVictory = playerVictory,
            isSiege = isSiege,
            playerWasAttacking = playerAttacking,
            locationName = locationName,
            playerGeneralName = playerGeneral != null ? playerGeneral.FullName.Trim() : string.Empty,
            playerGeneralAssetName = playerGeneral != null ? playerGeneral.name : string.Empty,
            enemyGeneralName = enemyCommanderName,
            enemyGeneralAssetName = enemyGeneral != null ? enemyGeneral.name : string.Empty,
            playerStartingStrength = playerStartingStrength,
            enemyStartingStrength = enemyStartingStrength,
            playerCasualties = playerCasualties,
            enemyCasualties = enemyCasualties,
            prisonersCaptured = prisonersCaptured
        };

        return new BattleOutcomeData
        {
            hasOutcome = true,
            playerVictory = playerVictory,
            prisonersCaptured = prisonersCaptured,
            playerCasualties = playerCasualties,
            enemyCasualties = enemyCasualties,
            battleSummary = summary,
            survivingPlayerUnits = survivingPlayerUnits,
            survivingEnemyUnits = survivingEnemyUnits
        };
    }

    public static int CountTotalManpower(IReadOnlyList<CampaignUnit> units)
    {
        if (units == null)
        {
            return 0;
        }

        int total = 0;
        foreach (CampaignUnit unit in units)
        {
            if (unit != null)
            {
                total += Mathf.Max(1, Mathf.RoundToInt(unit.UnitHealth));
            }
        }
        return total;
    }

    public static float CalculateSidePower(
        IReadOnlyList<CampaignUnit> units,
        General friendlyGeneral,
        General opposingGeneral,
        bool isSiegeDefender)
    {
        if (units == null || units.Count == 0)
        {
            return 0f;
        }

        float totalPower = 0f;
        foreach (CampaignUnit unit in units)
        {
            if (unit == null)
            {
                continue;
            }

            int manpower = Mathf.Max(1, Mathf.RoundToInt(unit.UnitHealth));
            float qualityMultiplier = 1f;
            if (unit.UnitBase != null)
            {
                float statSum = unit.UnitBase.Vitality + unit.UnitBase.Strength + unit.UnitBase.Agility + unit.UnitBase.Morale + (unit.Veterancy * ZUtilities.VETERANCY_MORALE_BONUS_PER_POINT);
                qualityMultiplier += Mathf.Max(0f, statSum) * 0.04f;
            }

            if (unit.Armor != null)
            {
                qualityMultiplier += Mathf.Max(0, unit.Armor.weight) * 0.02f;
            }

            totalPower += manpower * qualityMultiplier;
        }

        int respect = friendlyGeneral != null ? friendlyGeneral.GetStatType(StatType.Respect) : 0;
        int discipline = friendlyGeneral != null ? friendlyGeneral.GetStatType(StatType.Discipline) : 0;
        int enemyDread = opposingGeneral != null ? opposingGeneral.GetStatType(StatType.Dread) : 0;

        float leadershipMultiplier = Mathf.Clamp(1f + (respect + discipline) * 0.03f - enemyDread * 0.02f, 0.7f, 1.6f);
        totalPower *= leadershipMultiplier;

        if (isSiegeDefender)
        {
            totalPower *= SiegeDefenderMultiplier;
        }

        return totalPower;
    }

    private static List<UnitSurvivalData> ComputeSurvivingUnits(
        IReadOnlyList<CampaignUnit> units,
        float casualtyRate,
        bool guaranteeOneSurvivor,
        out int totalSurvivors)
    {
        List<UnitSurvivalData> result = new List<UnitSurvivalData>();
        totalSurvivors = 0;

        if (units == null || units.Count == 0)
        {
            return result;
        }

        float survivalRate = Mathf.Clamp01(1f - casualtyRate);
        Dictionary<string, int> survivingByAsset = new Dictionary<string, int>();
        string firstValidAssetName = null;

        foreach (CampaignUnit unit in units)
        {
            if (unit == null)
            {
                continue;
            }

            int manpower = Mathf.Max(1, Mathf.RoundToInt(unit.UnitHealth));
            int survivors = Mathf.Clamp(Mathf.RoundToInt(manpower * survivalRate), 0, manpower);
            totalSurvivors += survivors;

            if (unit.UnitBase == null)
            {
                continue;
            }

            string assetName = unit.UnitBase.name;
            if (firstValidAssetName == null)
            {
                firstValidAssetName = assetName;
            }

            if (survivors > 0)
            {
                survivingByAsset[assetName] = survivingByAsset.TryGetValue(assetName, out int existing)
                    ? existing + survivors
                    : survivors;
            }
        }

        if (guaranteeOneSurvivor && totalSurvivors <= 0)
        {
            totalSurvivors = 1;
            if (!string.IsNullOrEmpty(firstValidAssetName))
            {
                survivingByAsset[firstValidAssetName] = 1;
            }
        }

        foreach (KeyValuePair<string, int> entry in survivingByAsset)
        {
            result.Add(new UnitSurvivalData
            {
                unitBaseAssetName = entry.Key,
                survivingCount = entry.Value
            });
        }

        return result;
    }
}
