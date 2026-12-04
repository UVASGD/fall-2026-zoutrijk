using System;
using UnityEngine;

/// <summary>
/// Post-battle summary generated when a battle ends, used to record general scorecards,
/// evaluate dynamic trait triggers, and develop rival enemy generals.
/// </summary>
[Serializable]
public class BattleSummary
{
    public bool playerVictory;
    public bool isSiege;
    public bool playerWasAttacking;
    public string locationName;
    public string playerGeneralName;
    public string playerGeneralAssetName;
    public string enemyGeneralName;
    public string enemyGeneralAssetName;
    public int playerStartingStrength;
    public int enemyStartingStrength;
    public int playerCasualties;
    public int enemyCasualties;
    public int prisonersCaptured;

    public bool WasOutnumbered =>
        playerStartingStrength > 0 && enemyStartingStrength > playerStartingStrength;

    public bool EnemyWasOutnumbered =>
        enemyStartingStrength > 0 && playerStartingStrength > enemyStartingStrength;

    public bool WasHeroicVictory =>
        playerVictory
        && playerStartingStrength > 0
        && (enemyStartingStrength >= Mathf.CeilToInt(playerStartingStrength * 1.5f)
            || (WasOutnumbered && playerCasualties < Mathf.Max(1, playerStartingStrength / 2)));

    public bool WasDecisiveVictory =>
        playerVictory
        && playerStartingStrength > 0
        && playerCasualties <= Mathf.Max(1, playerStartingStrength / 5);

    public bool WasCloseBattle =>
        playerStartingStrength > 0
        && playerCasualties >= Mathf.CeilToInt(playerStartingStrength * 0.45f)
        && enemyCasualties >= Mathf.CeilToInt(Mathf.Max(1, enemyStartingStrength) * 0.45f);

    public bool WasHeavyCasualties(bool forPlayer)
    {
        int start = forPlayer ? playerStartingStrength : enemyStartingStrength;
        int lost = forPlayer ? playerCasualties : enemyCasualties;
        return start > 0 && lost >= Mathf.CeilToInt(start * 0.5f);
    }

    public string FormatBriefSummary(bool forPlayer)
    {
        bool won = forPlayer ? playerVictory : !playerVictory;
        string result = won ? "Victory" : "Defeat";
        string opponent = forPlayer
            ? (string.IsNullOrEmpty(enemyGeneralName) ? "Enemy Garrison" : enemyGeneralName)
            : (string.IsNullOrEmpty(playerGeneralName) ? "Player Force" : playerGeneralName);
        string location = string.IsNullOrEmpty(locationName) ? "the field" : locationName;
        int friendlyStart = forPlayer ? playerStartingStrength : enemyStartingStrength;
        int foeStart = forPlayer ? enemyStartingStrength : playerStartingStrength;
        int friendlyLost = forPlayer ? playerCasualties : enemyCasualties;
        int foeLost = forPlayer ? enemyCasualties : playerCasualties;

        string battleKind = isSiege ? "Siege of " : "Battle at ";
        return $"{result} vs. {opponent} ({battleKind}{location}) — {friendlyStart} vs. {foeStart}, {friendlyLost} lost, {foeLost} slain";
    }
}
