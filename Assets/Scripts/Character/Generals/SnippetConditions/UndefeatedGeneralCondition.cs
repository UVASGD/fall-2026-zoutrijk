using UnityEngine;

/// <summary>
/// Passes when the speaking general (or optionally the opposing general) has zero recorded defeats.
/// </summary>
public class UndefeatedGeneralCondition : SnippetCondition
{
    [Tooltip("If enabled, requires at least one victory in addition to zero defeats so brand-new generals don't count as undefeated veterans.")]
    [SerializeField] private bool requireAtLeastOneVictory = true;

    [Tooltip("If enabled, checks the opposing general's scorecard instead of the speaking general's.")]
    [SerializeField] private bool checkEnemyGeneral = false;

    public override bool OnCauseCheck(BattleContext context)
    {
        if (context == null)
        {
            return false;
        }

        General targetGeneral = checkEnemyGeneral ? context.enemyGeneral : context.playerGeneral;
        if (targetGeneral == null)
        {
            return false;
        }

        GeneralScorecard scorecard = targetGeneral.Scorecard;
        if (scorecard == null || scorecard.defeats > 0)
        {
            return false;
        }

        return !requireAtLeastOneVictory || scorecard.victories > 0;
    }
}
