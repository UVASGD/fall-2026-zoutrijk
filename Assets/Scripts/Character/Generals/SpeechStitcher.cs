using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// Tasked with stitching together a combination of speech snippets, creating an (ideally) unique speech for each battle.
/// </summary>
public class SpeechStitcher : MonoBehaviour
{

    private int activeSpeechCount;

    void OnDisable()
    {
        activeSpeechCount = 0;
        AudioManager.Instance?.StopSpeech();
    }

    /// <summary>
    /// Uses the general's battlefield announcer to read the speech sequentially, with a small delay between each line.
    /// Stops early if the speaking unit dies.
    /// </summary>
    /// <param name="lines"></param>
    public IEnumerator ReadSpeech(List<string> lines, BattlefieldAnnouncer targetAnnouncer = null, FieldCharacter speaker = null)
    {
        if (lines == null || lines.Count == 0)
        {
            yield break;
        }

        if (speaker != null && speaker.IsDead)
        {
            yield break;
        }

        BattlefieldAnnouncer speakerBubble = targetAnnouncer != null
            ? targetAnnouncer
            : BattlefieldAnnouncer.generalSpeechBubble;
        if (speakerBubble == null)
        {
            yield break;
        }

        activeSpeechCount++;
        if (activeSpeechCount == 1)
        {
            AudioManager.Instance?.PlaySpeech();
        }

        try
        {
            foreach (string line in lines)
            {
                if (speaker != null && speaker.IsDead)
                {
                    yield break;
                }

                speakerBubble.BattlefieldAnnouncement(line);

                float elapsed = 0f;
                while (elapsed < 4f)
                {
                    if (speaker != null && speaker.IsDead)
                    {
                        yield break;
                    }
                    elapsed += Time.deltaTime;
                    yield return null;
                }
            }
        }
        finally
        {
            activeSpeechCount = Mathf.Max(0, activeSpeechCount - 1);
            if (activeSpeechCount == 0)
            {
                AudioManager.Instance?.StopSpeech();
            }
        }
    }

    /// <summary>
    /// Uses the current BattleContext to create a new dynamic general speech.
    /// </summary>
    /// <param name="battleContext"></param>
    /// <returns></returns>
    public List<string> StitchSpeeches(BattleContext battleContext)
    {
        return StitchSpeeches(SnippetDB.GetAllObjects(), battleContext);
    }

    /// <summary>
    /// Stitches a speech from the provided candidate snippets using the current BattleContext.
    /// </summary>
    public List<string> StitchSpeeches(IEnumerable<SpeechSnippet> availableSnippets, BattleContext battleContext)
    {
        List<SpeechSnippet> eligibleSnippets = (availableSnippets ?? Enumerable.Empty<SpeechSnippet>())
            .Where(s => s != null && s.CheckSnippetCondition(battleContext))
            .ToList();

        List<SpeechSnippet> exclusiveCandidates = eligibleSnippets
            .Where(s => s.ExclusiveSpeech && s.RollSnippetChance())
            .ToList();
        if (exclusiveCandidates.Count > 0)
        {
            SpeechSnippet chosenExclusive = ZUtilities.GetRandomElement(exclusiveCandidates);
            return new List<string>(chosenExclusive.exportString ?? new List<string>());
        }

        List<SpeechSnippet> nonExclusive = eligibleSnippets.Where(s => !s.ExclusiveSpeech).ToList();
        List<SpeechSnippet> allIntros = nonExclusive.Where(s => s.SnippetType == SnippetType.Intro).ToList();
        List<SpeechSnippet> allBody = nonExclusive.Where(s => s.SnippetType == SnippetType.Body).ToList();
        List<SpeechSnippet> allOutros = nonExclusive.Where(s => s.SnippetType == SnippetType.Outro).ToList();

        List<string> snippetTexts = new List<string>();

        foreach (SpeechSnippet bodySnippet in allBody)
        {
            if (bodySnippet.RollSnippetChance())
            {
                snippetTexts.AddRange(bodySnippet.exportString);
            }
        }

        bool richDebug = GlobalEditorSettings.i != null && GlobalEditorSettings.i.RichDebugLogs;

        //Pick an intro
        if (richDebug) Debug.Log($"{allIntros.Count} intros passed this context");
        if (allIntros.Count > 0) snippetTexts.AddRange(ZUtilities.GetRandomElement(allIntros).exportString); //pick one random member

        //Pick an outro
        if (richDebug) Debug.Log($"{allOutros.Count} outros passed this context");
        if (allOutros.Count > 0) snippetTexts.AddRange(ZUtilities.GetRandomElement(allOutros).exportString); //pick one random member

        if (richDebug) Debug.Log($"Speech stitched to be {snippetTexts.Count} lines long");

        return snippetTexts;
    }
}