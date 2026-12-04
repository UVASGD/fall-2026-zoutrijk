using System;
using System.Collections.Generic;
using UnityEngine;

public enum DynamicTraitCondition
{
    OnVictory,
    OnDefeat,
    OnOutnumberedVictory,
    OnHeroicVictory,
    OnDecisiveVictory,
    OnSiegeVictory,
    OnHeavyCasualties,
    OnRivalryFormed,
    OnRivalryVictory,
    MinBattlesFought,
    MinVictories,
    MinPrisonersCaptured
}

[Serializable]
public class DynamicTraitTriggerRule
{
    public string traitID;
    public DynamicTraitCondition condition;
    public int threshold = 1;
    public int pointsAwarded = 1;
}

/// <summary>
/// Evaluates post-battle summaries and general scorecards to trigger dynamic trait progression.
/// </summary>
public static class DynamicTraitEvaluator
{
    private static readonly List<DynamicTraitTriggerRule> DefaultRules = new List<DynamicTraitTriggerRule>
    {
        // Experienced General: gained through victories and sustained campaigning
        new DynamicTraitTriggerRule
        {
            traitID = "EXPERIENCED_GENERAL",
            condition = DynamicTraitCondition.OnVictory,
            threshold = 1,
            pointsAwarded = 1
        },
        // Lucky Victory: gained when winning outnumbered or surviving a close, bloody victory
        new DynamicTraitTriggerRule
        {
            traitID = "LUCKY_VICTORY",
            condition = DynamicTraitCondition.OnOutnumberedVictory,
            threshold = 1,
            pointsAwarded = 1
        },
        new DynamicTraitTriggerRule
        {
            traitID = "LUCKY_VICTORY",
            condition = DynamicTraitCondition.OnHeroicVictory,
            threshold = 1,
            pointsAwarded = 1
        }
    };

    public static List<string> EvaluateBattleTraits(
        General general,
        BattleSummary summary,
        bool forPlayerGeneral,
        GeneralRivalryRecord rivalry = null,
        IReadOnlyList<DynamicTraitTriggerRule> customRules = null)
    {
        List<string> triggeredTraits = new List<string>();
        if (general == null || summary == null)
        {
            return triggeredTraits;
        }

        if (TraitDB.traitDB == null)
        {
            TraitDB.Init();
        }

        EvaluateRuleSet(general, summary, forPlayerGeneral, rivalry, DefaultRules, triggeredTraits);
        if (customRules != null && customRules.Count > 0)
        {
            EvaluateRuleSet(general, summary, forPlayerGeneral, rivalry, customRules, triggeredTraits);
        }

        return triggeredTraits;
    }

    private static void EvaluateRuleSet(
        General general,
        BattleSummary summary,
        bool forPlayerGeneral,
        GeneralRivalryRecord rivalry,
        IReadOnlyList<DynamicTraitTriggerRule> rules,
        List<string> triggeredTraits)
    {
        foreach (DynamicTraitTriggerRule rule in rules)
        {
            if (rule == null || string.IsNullOrEmpty(rule.traitID) || rule.pointsAwarded == 0)
            {
                continue;
            }

            if (TraitDB.traitDB == null || !TraitDB.traitDB.ContainsKey(rule.traitID))
            {
                continue;
            }

            if (!IsConditionMet(rule, general, summary, forPlayerGeneral, rivalry))
            {
                continue;
            }

            if (general.AddTraitPoints(rule.traitID, rule.pointsAwarded))
            {
                triggeredTraits.Add(rule.traitID);
            }
        }
    }

    private static bool IsConditionMet(
        DynamicTraitTriggerRule rule,
        General general,
        BattleSummary summary,
        bool forPlayerGeneral,
        GeneralRivalryRecord rivalry)
    {
        bool won = forPlayerGeneral ? summary.playerVictory : !summary.playerVictory;
        bool wasOutnumbered = forPlayerGeneral ? summary.WasOutnumbered : summary.EnemyWasOutnumbered;
        GeneralScorecard scorecard = general.Scorecard;

        switch (rule.condition)
        {
            case DynamicTraitCondition.OnVictory:
                return won;
            case DynamicTraitCondition.OnDefeat:
                return !won;
            case DynamicTraitCondition.OnOutnumberedVictory:
                return won && wasOutnumbered;
            case DynamicTraitCondition.OnHeroicVictory:
                return won && (forPlayerGeneral ? summary.WasHeroicVictory : wasOutnumbered && !summary.WasHeavyCasualties(false));
            case DynamicTraitCondition.OnDecisiveVictory:
                return won && (forPlayerGeneral ? summary.WasDecisiveVictory : summary.enemyCasualties <= Mathf.Max(1, summary.enemyStartingStrength / 5));
            case DynamicTraitCondition.OnSiegeVictory:
                return won && summary.isSiege;
            case DynamicTraitCondition.OnHeavyCasualties:
                return summary.WasHeavyCasualties(forPlayerGeneral);
            case DynamicTraitCondition.OnRivalryFormed:
                return rivalry != null && rivalry.isRival && rivalry.encounters >= rule.threshold;
            case DynamicTraitCondition.OnRivalryVictory:
                return won && rivalry != null && rivalry.isRival;
            case DynamicTraitCondition.MinBattlesFought:
                return scorecard != null && scorecard.battlesFought >= rule.threshold;
            case DynamicTraitCondition.MinVictories:
                return scorecard != null && scorecard.victories >= rule.threshold;
            case DynamicTraitCondition.MinPrisonersCaptured:
                return forPlayerGeneral && summary.prisonersCaptured >= rule.threshold;
            default:
                return false;
        }
    }
}
