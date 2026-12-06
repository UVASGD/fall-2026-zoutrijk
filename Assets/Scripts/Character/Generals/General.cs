using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Class governing general stats and names, associated with a local noble. Gameplay-side of characters.
/// </summary>
[CreateAssetMenu(menuName = "General/Create New General")]
public class General : ScriptableObject
{
    [SerializeField] string givenName;
    [ReadOnly] [SerializeField] string epithet; //accounts for epithets if we add them ("The Great", "The Cowardly" etc.)
    public string GivenName => givenName;
    public string FullName => givenName + " " + epithet;
    [ReadOnly][SerializeField] Dictionary<StatType, int> stats; //stat ints mapped to each type of stat.
    [SerializeField] Noble associatedNoble; //the map noble this general is associated with
    [SerializeField] TraitController traitController; //the general's traits and their effects on stats
    [SerializeField] private GeneralScorecard scorecard = new GeneralScorecard();
    [SerializeField] private List<DynamicTraitTriggerRule> customDynamicTraitRules = new List<DynamicTraitTriggerRule>();
    public Noble noble => associatedNoble; //public getter
    public GeneralScorecard Scorecard => scorecard ?? (scorecard = new GeneralScorecard());
    void Awake() //for SOs this is called on instantiation
    {
        stats = new Dictionary<StatType, int>();
        int[] statTypes = (int[])Enum.GetValues(typeof(StatType)); //some of the worst code I've ever written
        for (int i = 0; i < statTypes.Length; i++)
        {
            stats.Add((StatType)statTypes[i], 0); //insert a blank zero whenever a character is created for the first time.
        }
    }

    /// <summary>
    /// Checks which epithet is the most fitting for the general based on their traits
    /// </summary>
    public void UpdateEpithet()
    {
        epithet = string.Empty;
        if (traitController == null || traitController.activeTraits == null)
        {
            return;
        }

        int lowestPriority = int.MaxValue;
        foreach (var trait in traitController.activeTraits.Values)
        {
            if (trait.CurrentLevel != null && trait.CurrentLevel.epithet != null && !string.IsNullOrEmpty(trait.CurrentLevel.epithet.title) && trait.CurrentLevel.epithet.priority < lowestPriority)
            {
                epithet = trait.CurrentLevel.epithet.title;
                lowestPriority = trait.CurrentLevel.epithet.priority;
            }
        }
    }

    public bool AddTraitPoints(string traitID, int points)
    {
        if (string.IsNullOrEmpty(traitID) || points == 0)
        {
            return false;
        }

        if (traitController == null)
        {
            traitController = new TraitController();
        }

        if (TraitDB.traitDB == null)
        {
            TraitDB.Init();
        }

        if (TraitDB.traitDB == null || !TraitDB.traitDB.ContainsKey(traitID))
        {
            return false;
        }

        traitController.AddTraitPoints(traitID, points);
        RecalculateStats();
        return true;
    }

    /// <summary>
    /// Records a completed battle on this general's scorecard, updates rivalries, and triggers dynamic traits.
    /// </summary>
    public List<string> RecordBattle(BattleSummary summary, bool forPlayerGeneral)
    {
        if (summary == null)
        {
            return new List<string>();
        }

        GeneralRivalryRecord rivalry = Scorecard.RecordBattle(summary, forPlayerGeneral);
        return DynamicTraitEvaluator.EvaluateBattleTraits(
            this,
            summary,
            forPlayerGeneral,
            rivalry,
            customDynamicTraitRules);
    }

    /// <summary>
    /// Just an accessor for the general stat values from its trait controller.
    /// </summary>
    /// <param name="stat"></param>
    /// <returns></returns>
    public int GetStatType(StatType stat)
    {
        return traitController != null ? traitController.GetTotalStatVal(stat) : 0;
    }

    [ContextMenu("Recalculate Stats")]
    private void RecalculateStats()
    {
        if (stats == null)
        {
            stats = new Dictionary<StatType, int>();
        }

        int[] statTypes = (int[])Enum.GetValues(typeof(StatType));
        for (int i = 0; i < statTypes.Length; i++)
        {
            stats[(StatType)statTypes[i]] = traitController != null
                ? traitController.GetTotalStatVal((StatType)statTypes[i])
                : 0;
        }

        UpdateEpithet();
    }

    /// <summary>
    /// If this general has a trait at a specified level or higher. Used for the speech generator.
    /// </summary>
    /// <param name="traitBuilder"></param>
    /// <returns></returns>
    public bool HasTraitLevel(TraitBuilder traitBuilder)
    {
        if (traitController == null || traitController.activeTraits == null) return false;
        if (!traitController.activeTraits.ContainsKey(traitBuilder.traitName)) return false;
        var level = traitController.activeTraits[traitBuilder.traitName].CurrentLevel;
        if (level == null || Math.Abs(level.requiredPoints) < Math.Abs(traitBuilder.traitPoints)) return false;
        return true;
    }

    public bool HasTrait(string traitID)
    {
        return !string.IsNullOrEmpty(traitID)
            && traitController != null
            && traitController.activeTraits != null
            && traitController.activeTraits.ContainsKey(traitID);
    }

    public int GetTraitPoints(string traitID)
    {
        if (HasTrait(traitID))
        {
            return traitController.activeTraits[traitID].CurrentPoints;
        }
        return 0;
    }

    public List<string> InitializeInnateTraits(bool isMercenary = false, bool forceRoll = false)
    {
        return DynamicTraitEvaluator.InitializeInnateTraits(this, isMercenary, forceRoll);
    }

    /// <summary>
    /// Returns a list of all active traits for this general.
    /// </summary>
    /// <returns></returns>
    public List<Trait> GetAllTraits()
    {
        return traitController != null && traitController.activeTraits != null
            ? new List<Trait>(traitController.activeTraits.Values)
            : new List<Trait>();
    }
}

/// <summary>
/// Types of stats that a general influences.
/// </summary>
public enum StatType
{
    Respect, //how much soldiers respect this general's orders (improves morale)
    Dread, //how feared this general's presence is on the battlefield (reduces enemy morale)
    Discipline, //how well trained troops are against their humane instincts (impacts morale, resistance to sacking, movement speed, etc.)
    Administration //this general's abilities as a governor

}

[Serializable]
public class StatModifier
{
    public StatType Stat;
    public int Value;
}