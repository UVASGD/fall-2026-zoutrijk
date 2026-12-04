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

        //grab the ratio of player manpower to enemy manpower
        float relativeNumbers = context.relativeStrength;
        if (ratioThreshold < 1.0f)
        {
            // Threshold < 1 means outnumbered: proc when player/enemy ratio is at or below threshold
            return relativeNumbers <= ratioThreshold;
        }

        // Threshold >= 1 means outnumbering: proc when player/enemy ratio is at or above threshold
        return relativeNumbers >= ratioThreshold;
    }
}