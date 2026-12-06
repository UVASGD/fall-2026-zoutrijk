using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

[Serializable]
public class GeneralBattleRecord
{
    public string opponentName;
    public string opponentAssetName;
    public string locationName;
    public bool victory;
    public bool isSiege;
    public int friendlyStrength;
    public int enemyStrength;
    public int friendlyCasualties;
    public int enemyCasualties;
    public int prisonersCaptured;
    public string summaryLine;
}

[Serializable]
public class GeneralRivalryRecord
{
    public string rivalGeneralName;
    public string rivalGeneralAssetName;
    public int encounters;
    public int winsAgainst;
    public int lossesAgainst;
    public int rivalryScore;
    public bool isRival;
    public string rivalryStatus = "Acquainted";

    public void UpdateStatus()
    {
        if (rivalryScore >= 4 || encounters >= 3)
        {
            isRival = true;
            rivalryStatus = "Arch-Rival";
        }
        else if (rivalryScore >= 2 || encounters >= 2 || lossesAgainst >= 1)
        {
            isRival = true;
            rivalryStatus = "Rival";
        }
        else
        {
            isRival = false;
            rivalryStatus = "Fought Once";
        }
    }
}

/// <summary>
/// Tracks a general's battle history, aggregate performance, and rivalries against opposing generals.
/// </summary>
[Serializable]
public class GeneralScorecard
{
    public int battlesFought;
    public int victories;
    public int defeats;
    public int siegesWon;
    public int totalEnemiesDefeated;
    public int totalFriendlyCasualties;
    public int totalPrisonersCaptured;
    public List<GeneralBattleRecord> battleHistory = new List<GeneralBattleRecord>();
    public List<GeneralRivalryRecord> rivalries = new List<GeneralRivalryRecord>();

    public void Clear()
    {
        battlesFought = 0;
        victories = 0;
        defeats = 0;
        siegesWon = 0;
        totalEnemiesDefeated = 0;
        totalFriendlyCasualties = 0;
        totalPrisonersCaptured = 0;
        battleHistory ??= new List<GeneralBattleRecord>();
        battleHistory.Clear();
        rivalries ??= new List<GeneralRivalryRecord>();
        rivalries.Clear();
    }

    public GeneralRivalryRecord RecordBattle(BattleSummary summary, bool forPlayerGeneral)
    {
        if (summary == null)
        {
            return null;
        }

        bool won = forPlayerGeneral ? summary.playerVictory : !summary.playerVictory;
        string opponentName = forPlayerGeneral ? summary.enemyGeneralName : summary.playerGeneralName;
        string opponentAssetName = forPlayerGeneral ? summary.enemyGeneralAssetName : summary.playerGeneralAssetName;
        int friendlyStart = forPlayerGeneral ? summary.playerStartingStrength : summary.enemyStartingStrength;
        int enemyStart = forPlayerGeneral ? summary.enemyStartingStrength : summary.playerStartingStrength;
        int friendlyLost = forPlayerGeneral ? summary.playerCasualties : summary.enemyCasualties;
        int enemyLost = forPlayerGeneral ? summary.enemyCasualties : summary.playerCasualties;

        battlesFought++;
        if (won)
        {
            victories++;
            if (summary.isSiege)
            {
                siegesWon++;
            }
        }
        else
        {
            defeats++;
        }

        totalEnemiesDefeated += Mathf.Max(0, enemyLost);
        totalFriendlyCasualties += Mathf.Max(0, friendlyLost);
        if (forPlayerGeneral)
        {
            totalPrisonersCaptured += Mathf.Max(0, summary.prisonersCaptured);
        }

        battleHistory.Add(new GeneralBattleRecord
        {
            opponentName = opponentName,
            opponentAssetName = opponentAssetName,
            locationName = summary.locationName,
            victory = won,
            isSiege = summary.isSiege,
            friendlyStrength = friendlyStart,
            enemyStrength = enemyStart,
            friendlyCasualties = friendlyLost,
            enemyCasualties = enemyLost,
            prisonersCaptured = forPlayerGeneral ? summary.prisonersCaptured : 0,
            summaryLine = summary.FormatBriefSummary(forPlayerGeneral)
        });

        return UpdateRivalry(opponentName, opponentAssetName, won, summary);
    }

    private GeneralRivalryRecord UpdateRivalry(
        string opponentName,
        string opponentAssetName,
        bool won,
        BattleSummary summary)
    {
        if (string.IsNullOrEmpty(opponentAssetName) && string.IsNullOrEmpty(opponentName))
        {
            return null;
        }

        GeneralRivalryRecord record = rivalries.Find(r =>
            (!string.IsNullOrEmpty(opponentAssetName) && r.rivalGeneralAssetName == opponentAssetName)
            || (!string.IsNullOrEmpty(opponentName) && r.rivalGeneralName == opponentName));

        if (record == null)
        {
            record = new GeneralRivalryRecord
            {
                rivalGeneralName = opponentName,
                rivalGeneralAssetName = opponentAssetName
            };
            rivalries.Add(record);
        }

        record.encounters++;
        if (won)
        {
            record.winsAgainst++;
        }
        else
        {
            record.lossesAgainst++;
        }

        int scoreGain = 1;
        if (!won)
        {
            scoreGain += 1;
        }
        if (summary != null && summary.WasCloseBattle)
        {
            scoreGain += 1;
        }

        record.rivalryScore += scoreGain;
        record.UpdateStatus();
        return record;
    }

    public List<GeneralRivalryRecord> GetActiveRivals()
    {
        List<GeneralRivalryRecord> active = new List<GeneralRivalryRecord>();
        foreach (GeneralRivalryRecord r in rivalries)
        {
            if (r != null && r.isRival)
            {
                active.Add(r);
            }
        }
        return active;
    }

    public string FormatScorecardText(int maxHistoryEntries = 5)
    {
        StringBuilder sb = new StringBuilder();
        sb.AppendLine($"Record: {victories}W - {defeats}L ({battlesFought} battles, {totalEnemiesDefeated} slain)");

        List<GeneralRivalryRecord> activeRivals = GetActiveRivals();
        if (activeRivals.Count > 0)
        {
            sb.Append("Rivals: ");
            for (int i = 0; i < activeRivals.Count; i++)
            {
                GeneralRivalryRecord rival = activeRivals[i];
                if (i > 0) sb.Append(", ");
                sb.Append($"{rival.rivalGeneralName} [{rival.rivalryStatus}: {rival.winsAgainst}W-{rival.lossesAgainst}L]");
            }
            sb.AppendLine();
        }

        if (battleHistory.Count > 0)
        {
            sb.AppendLine("Recent Battles:");
            int start = Mathf.Max(0, battleHistory.Count - Mathf.Max(1, maxHistoryEntries));
            for (int i = battleHistory.Count - 1; i >= start; i--)
            {
                sb.AppendLine($"• {battleHistory[i].summaryLine}");
            }
        }

        return sb.ToString().TrimEnd();
    }
}
