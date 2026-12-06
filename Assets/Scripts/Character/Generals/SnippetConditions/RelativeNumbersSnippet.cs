using UnityEngine;

/// <summary>
/// 
/// </summary>
public class RelativeNumbersSnippet : SnippetCondition
{
    [Header("If less than 1, will proc if the manpower ratio is below, and vice versa")]
    [SerializeField] float ratioThreshold;
    public override bool OnCauseCheck(BattleContext context)
    {
        if (context == null) return false;

        // Ratio of enemy manpower to player manpower (1.3 = enemy has 30% more units)
        float relativeNumbers = context.relativeStrength;
        if (ratioThreshold < 1.0f)
        {
            // Threshold < 1 means player outnumbers enemy: proc when enemy/player ratio is at or below threshold
            return relativeNumbers <= ratioThreshold;
        }

        // Threshold >= 1 means outnumbered by enemy: proc when enemy/player ratio is at or above threshold
        return relativeNumbers >= ratioThreshold;
    }
}