using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Canonical TraitID constants matching the TraitDefinition assets under Resources/Traits.
/// </summary>
public static class TraitIDs
{
    public const string Alcoholism = "ALCOHOLISM";
    public const string Appearance = "APPEARANCE";
    public const string CommandTalent = "COMMAND_TALENT";
    public const string Corruption = "CORRUPTION";
    public const string Cowardism = "COWARDISM";
    public const string Health = "HEALTH";
    public const string Hedonism = "HEDONISM";
    public const string LuckyVictory = "LUCKY_VICTORY";
    public const string Madness = "MADNESS";
    public const string Mercenary = "MERCENARY";
    public const string Nobility = "NOBILITY";
    public const string Religion = "RELIGION";
    public const string RespectOfPrisoners = "RESPECT_OF_PRISONERS";
    public const string SpeakingAbility = "SPEAKING_ABILITY";
    public const string Taciturn = "TACITURN";
    public const string Veteran = "VETERAN";

    // Noble / Special Titles
    public const string DukeOfValken = "DUKE_OF_VALKEN";
    public const string HighSherif = "HIGH_SHERIF";
}

public enum PrisonerDisposition
{
    Ransom,
    Release,
    Execute
}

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
    MinPrisonersCaptured,
    OnBattleFought,
    OnUnoutnumberedDefeat
}

[Serializable]
public class DynamicTraitTriggerRule
{
    public string traitID;
    public DynamicTraitCondition condition;
    public int threshold = 1;
    public int pointsAwarded = 1;
    [Range(0f, 1f)] public float triggerChance = 1f;
}

/// <summary>
/// Evaluates battle outcomes, campaign turn events, city/governor assignments,
/// and character initialization to trigger trait progression across all TraitDefinitions.
/// </summary>
public static class DynamicTraitEvaluator
{
    private const float LuckyBattleReligionChance = 0.20f;
    private const float CityIdleAlcoholismChance = 0.10f;
    private const float CityIdleHedonismChance = 0.10f;
    private const float GovernorInitialCorruptionChance = 0.35f;
    private const float GovernorDeepenCorruptionChance = 0.10f;
    private const float HealthDecayChancePerTurn = 0.05f;
    private const float OlderGeneralHealthDecayChancePerTurn = 0.10f;
    private const int OlderGeneralAgeThreshold = 45;

    private static readonly List<DynamicTraitTriggerRule> DefaultRules = new List<DynamicTraitTriggerRule>
    {
        // Veteran: gained by fighting battles (win or lose)
        new DynamicTraitTriggerRule
        {
            traitID = TraitIDs.Veteran,
            condition = DynamicTraitCondition.OnBattleFought,
            threshold = 1,
            pointsAwarded = 1
        },
        // Command Talent: gained by winning battles
        new DynamicTraitTriggerRule
        {
            traitID = TraitIDs.CommandTalent,
            condition = DynamicTraitCondition.OnVictory,
            threshold = 1,
            pointsAwarded = 1
        },
        // Lucky Victory: gained when winning outnumbered or achieving a heroic victory
        new DynamicTraitTriggerRule
        {
            traitID = TraitIDs.LuckyVictory,
            condition = DynamicTraitCondition.OnOutnumberedVictory,
            threshold = 1,
            pointsAwarded = 1
        },
        new DynamicTraitTriggerRule
        {
            traitID = TraitIDs.LuckyVictory,
            condition = DynamicTraitCondition.OnHeroicVictory,
            threshold = 1,
            pointsAwarded = 1
        },
        // Cowardism: gained when defeated despite not being outnumbered
        new DynamicTraitTriggerRule
        {
            traitID = TraitIDs.Cowardism,
            condition = DynamicTraitCondition.OnUnoutnumberedDefeat,
            threshold = 1,
            pointsAwarded = 1
        },
        // Religion: low chance to increase when winning lucky/outnumbered battles
        new DynamicTraitTriggerRule
        {
            traitID = TraitIDs.Religion,
            condition = DynamicTraitCondition.OnOutnumberedVictory,
            threshold = 1,
            pointsAwarded = 1,
            triggerChance = LuckyBattleReligionChance
        }
    };

    public static List<string> EvaluateBattleTraits(
        General general,
        BattleSummary summary,
        bool forPlayerGeneral,
        GeneralRivalryRecord rivalry = null,
        IReadOnlyList<DynamicTraitTriggerRule> customRules = null)
    {
        return EvaluateBattleTraits(general, summary, forPlayerGeneral, rivalry, customRules, null);
    }

    public static List<string> EvaluateBattleTraits(
        General general,
        BattleSummary summary,
        bool forPlayerGeneral,
        GeneralRivalryRecord rivalry,
        IReadOnlyList<DynamicTraitTriggerRule> customRules,
        Func<float> rng)
    {
        List<string> triggeredTraits = new List<string>();
        if (general == null || summary == null)
        {
            return triggeredTraits;
        }

        EnsureTraitDBInitialized();
        Func<float> roll = rng ?? DefaultRng;

        EvaluateRuleSet(general, summary, forPlayerGeneral, rivalry, DefaultRules, triggeredTraits, roll);
        if (customRules != null && customRules.Count > 0)
        {
            EvaluateRuleSet(general, summary, forPlayerGeneral, rivalry, customRules, triggeredTraits, roll);
        }

        return triggeredTraits;
    }

    /// <summary>
    /// Evaluates post-battle prisoner handling (Ransom, Release, Execute) for Respect of Prisoners.
    /// </summary>
    public static bool EvaluatePrisonerDisposition(General general, PrisonerDisposition disposition, int prisonerCount)
    {
        if (general == null || prisonerCount <= 0)
        {
            return false;
        }

        int delta = disposition switch
        {
            PrisonerDisposition.Ransom => 1,
            PrisonerDisposition.Release => 2,
            PrisonerDisposition.Execute => -2,
            _ => 0
        };

        return delta != 0 && general.AddTraitPoints(TraitIDs.RespectOfPrisoners, delta);
    }

    /// <summary>
    /// Evaluates traits when an army retreats on the campaign map.
    /// </summary>
    public static bool EvaluateRetreatTraits(General general)
    {
        if (general == null)
        {
            return false;
        }

        return general.AddTraitPoints(TraitIDs.Cowardism, 1);
    }

    /// <summary>
    /// Evaluates cowardly traits when the player's general is not deployed onto the field of battle.
    /// </summary>
    public static bool EvaluateGeneralAbsentFromBattle(General general)
    {
        if (general == null)
        {
            return false;
        }

        return general.AddTraitPoints(TraitIDs.Cowardism, 1);
    }

    /// <summary>
    /// Evaluates idle-in-city trait progression (Alcoholism and Hedonism) at the end of a turn.
    /// </summary>
    public static List<string> EvaluateCityIdleTurn(General general, Func<float> rng = null)
    {
        List<string> triggered = new List<string>();
        if (general == null)
        {
            return triggered;
        }

        EnsureTraitDBInitialized();
        Func<float> roll = rng ?? DefaultRng;

        if (roll() <= CityIdleAlcoholismChance && general.AddTraitPoints(TraitIDs.Alcoholism, 1))
        {
            triggered.Add(TraitIDs.Alcoholism);
        }

        if (roll() <= CityIdleHedonismChance && general.AddTraitPoints(TraitIDs.Hedonism, 1))
        {
            triggered.Add(TraitIDs.Hedonism);
        }

        return triggered;
    }

    /// <summary>
    /// Evaluates Financial Responsibility / Corruption for a city governor at the end of a turn.
    /// </summary>
    public static bool EvaluateGovernorTurn(General general, Func<float> rng = null)
    {
        if (general == null)
        {
            return false;
        }

        EnsureTraitDBInitialized();
        Func<float> roll = rng ?? DefaultRng;

        if (!general.HasTrait(TraitIDs.Corruption))
        {
            if (roll() <= GovernorInitialCorruptionChance)
            {
                int initialDelta = roll() < 0.5f ? -1 : 1;
                return general.AddTraitPoints(TraitIDs.Corruption, initialDelta);
            }
            return false;
        }

        if (roll() <= GovernorDeepenCorruptionChance)
        {
            int currentPoints = general.GetTraitPoints(TraitIDs.Corruption);
            int delta = currentPoints >= 0 ? 1 : -1;
            return general.AddTraitPoints(TraitIDs.Corruption, delta);
        }

        return false;
    }

    /// <summary>
    /// Evaluates time-based trait changes (e.g., Health randomly lowering over time) at turn end.
    /// </summary>
    public static bool EvaluateCampaignTurnTime(General general, Func<float> rng = null)
    {
        if (general == null)
        {
            return false;
        }

        EnsureTraitDBInitialized();
        Func<float> roll = rng ?? DefaultRng;

        float decayChance = general.noble != null && general.noble.Age >= OlderGeneralAgeThreshold
            ? OlderGeneralHealthDecayChancePerTurn
            : HealthDecayChancePerTurn;

        if (roll() <= decayChance)
        {
            return general.AddTraitPoints(TraitIDs.Health, -1);
        }

        return false;
    }

    /// <summary>
    /// Rolls innate traits for a general that does not yet have traits assigned (or when forced).
    /// </summary>
    public static List<string> InitializeInnateTraits(General general, bool isMercenary = false, bool forceRoll = false, Func<float> rng = null)
    {
        List<string> assigned = new List<string>();
        if (general == null)
        {
            return assigned;
        }

        if (!forceRoll && general.GetAllTraits().Count > 0)
        {
            return assigned;
        }

        EnsureTraitDBInitialized();
        Func<float> roll = rng ?? DefaultRng;

        TryAssignWeightedTrait(general, TraitIDs.Nobility, RollNobilityPoints(general, roll), assigned);
        TryAssignWeightedTrait(general, TraitIDs.Appearance, RollAppearancePoints(roll), assigned);
        TryAssignWeightedTrait(general, TraitIDs.SpeakingAbility, RollSpeakingAbilityPoints(roll), assigned);
        TryAssignWeightedTrait(general, TraitIDs.Religion, RollReligionPoints(roll), assigned);
        TryAssignWeightedTrait(general, TraitIDs.Alcoholism, RollInnateAlcoholismPoints(roll), assigned);
        TryAssignWeightedTrait(general, TraitIDs.Hedonism, RollInnateHedonismPoints(roll), assigned);
        TryAssignWeightedTrait(general, TraitIDs.Health, RollInnateHealthPoints(roll), assigned);
        TryAssignWeightedTrait(general, TraitIDs.Veteran, roll() < 0.6f ? -1 : 1, assigned);

        if (roll() < 0.15f)
        {
            TryAssignWeightedTrait(general, TraitIDs.Taciturn, 1, assigned);
        }

        float madnessRoll = roll();
        if (madnessRoll < 0.02f)
        {
            TryAssignWeightedTrait(general, TraitIDs.Madness, 2, assigned);
        }
        else if (madnessRoll < 0.08f)
        {
            TryAssignWeightedTrait(general, TraitIDs.Madness, 1, assigned);
        }

        if (isMercenary)
        {
            TryAssignWeightedTrait(general, TraitIDs.Mercenary, 1, assigned);
        }

        return assigned;
    }

    /// <summary>
    /// Grants a specific title trait (e.g., DUKE_OF_VALKEN or HIGH_SHERIF) to a general.
    /// </summary>
    public static bool GrantTitleTrait(General general, string titleTraitId)
    {
        if (general == null || string.IsNullOrEmpty(titleTraitId))
        {
            return false;
        }

        if (general.HasTrait(titleTraitId))
        {
            return false;
        }

        return general.AddTraitPoints(titleTraitId, 1);
    }

    /// <summary>
    /// Transfers inheritable noble title traits from a predecessor general to an heir.
    /// </summary>
    public static List<string> InheritTitleTraits(General heir, General predecessor)
    {
        List<string> inherited = new List<string>();
        if (heir == null || predecessor == null)
        {
            return inherited;
        }

        string[] titleTraits = { TraitIDs.DukeOfValken, TraitIDs.HighSherif };
        foreach (string titleId in titleTraits)
        {
            if (predecessor.HasTrait(titleId) && GrantTitleTrait(heir, titleId))
            {
                inherited.Add(titleId);
            }
        }

        return inherited;
    }

    private static void EnsureTraitDBInitialized()
    {
        if (TraitDB.traitDB == null)
        {
            TraitDB.Init();
        }
    }

    private static float DefaultRng()
    {
        return UnityEngine.Random.value;
    }

    private static void TryAssignWeightedTrait(General general, string traitID, int points, List<string> assigned)
    {
        if (points != 0 && general.AddTraitPoints(traitID, points))
        {
            assigned.Add(traitID);
        }
    }

    private static int RollNobilityPoints(General general, Func<float> roll)
    {
        float r = roll();
        bool hasHouse = general.noble != null && general.noble.House != null;
        if (hasHouse)
        {
            if (r < 0.10f) return -1;
            if (r < 0.65f) return 1;
            if (r < 0.92f) return 3;
            return 5;
        }

        if (r < 0.10f) return -3;
        if (r < 0.25f) return -1;
        if (r < 0.70f) return 1;
        if (r < 0.95f) return 3;
        return 5;
    }

    private static int RollAppearancePoints(Func<float> roll)
    {
        float r = roll();
        if (r < 0.08f) return -3;
        if (r < 0.25f) return -1;
        if (r < 0.65f) return 0;
        if (r < 0.90f) return 1;
        return 3;
    }

    private static int RollSpeakingAbilityPoints(Func<float> roll)
    {
        float r = roll();
        if (r < 0.20f) return -1;
        if (r < 0.65f) return 0;
        if (r < 0.90f) return 1;
        return 3;
    }

    private static int RollReligionPoints(Func<float> roll)
    {
        float r = roll();
        if (r < 0.05f) return -3;
        if (r < 0.20f) return -1;
        if (r < 0.65f) return 0;
        if (r < 0.92f) return 1;
        return 3;
    }

    private static int RollInnateAlcoholismPoints(Func<float> roll)
    {
        float r = roll();
        if (r < 0.15f) return -1;
        if (r < 0.80f) return 0;
        return 1;
    }

    private static int RollInnateHedonismPoints(Func<float> roll)
    {
        float r = roll();
        if (r < 0.05f) return -3;
        if (r < 0.20f) return -1;
        if (r < 0.80f) return 0;
        return 1;
    }

    private static int RollInnateHealthPoints(Func<float> roll)
    {
        float r = roll();
        if (r < 0.10f) return -1;
        if (r < 0.75f) return 1;
        return 3;
    }

    private static void EvaluateRuleSet(
        General general,
        BattleSummary summary,
        bool forPlayerGeneral,
        GeneralRivalryRecord rivalry,
        IReadOnlyList<DynamicTraitTriggerRule> rules,
        List<string> triggeredTraits,
        Func<float> roll)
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

            if (rule.triggerChance < 1f && roll() > rule.triggerChance)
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
            case DynamicTraitCondition.OnBattleFought:
                return true;
            case DynamicTraitCondition.OnUnoutnumberedDefeat:
                return !won && !wasOutnumbered;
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
