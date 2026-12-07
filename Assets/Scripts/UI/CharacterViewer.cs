using System;
using System.Collections.Generic;
using TMPro;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.UI;

public class CharacterViewer : MonoBehaviour
{
    [SerializeField] Image portrait;
    [SerializeField] TMP_Text nameText;
    [SerializeField] GameObject traitTextPrefab; //the prefab that is instantiated (then .getComponent<TextHoverTrigger>()) to represent traits
    [SerializeField] Transform traitTextParent;
    [SerializeField] GameObject graphicsParent;

    [Header("Scorecard & Rivalries")]
    [SerializeField] TMP_Text scorecardText;
    [SerializeField] TMP_Text rivalsText;

    [Header("Stat Icon Spawning")]
    [SerializeField] List<Sprite> statIcons;
    [SerializeField] List<Transform> statIconParents;
    [SerializeField] GameObject statImagePrefab;

    public bool IsOpen => graphicsParent != null && graphicsParent.activeSelf;

    /// <summary>
    /// Updates the character viewer UI to display the general's portrait and traits
    /// </summary>
    /// <param name="general"></param>
    public void ViewCharacter(General general, Sprite defaultFactionBanner = null)
    {
        if (traitTextParent != null)
        {
            ZUtilities.DestroyAllChildren(traitTextParent.gameObject);
        }

        if (statIconParents != null)
        {
            foreach (var parent in statIconParents)
            {
                if (parent != null)
                {
                    ZUtilities.DestroyAllChildren(parent.gameObject);
                }
            }
        }

        if (general == null)
        {
            if (nameText != null) nameText.text = "No General";
            if (portrait != null) portrait.sprite = defaultFactionBanner;
            if (scorecardText != null) scorecardText.text = string.Empty;
            if (rivalsText != null) rivalsText.text = "Rivals: None";
            return;
        }

        //View a character's traits in the UI.
        Noble noble = general.noble;
        if (nameText != null)
        {
            nameText.text = general.FullName;
        }
        if (portrait != null)
        {
            portrait.sprite = noble != null && noble.Portrait != null
                ? noble.Portrait
                : defaultFactionBanner;
        }

        //instantiate each trait text
        if (traitTextPrefab != null && traitTextParent != null)
        {
            foreach (var trait in general.GetAllTraits())
            {
                GameObject traitTextObj = Instantiate(traitTextPrefab, traitTextParent);
                TextHoverTrigger hoverTrigger = traitTextObj.GetComponent<TextHoverTrigger>();
                hoverTrigger.tooltipText = $"{trait.CurrentLevel.flavorText} ({trait.CurrentLevel.GetResultantString()})";
                hoverTrigger.gameObject.GetComponent<TMP_Text>().text = $"{trait.CurrentLevel.levelName}";
            }
        }

        //now assign each stat by instantiating its icon to correspond with its value
        if (statImagePrefab != null && statIconParents != null && statIcons != null)
        {
            foreach (StatType stat in Enum.GetValues(typeof(StatType)))
            {
                int statIndex = (int)stat;
                if (statIndex < 0 || statIndex >= statIconParents.Count || statIndex >= statIcons.Count) continue;
                int statValue = general.GetStatType(stat);
                if (statValue <= 0) continue; //don't instantiate if there is none
                statValue = math.min(10, statValue); //cap at 10 just in case it didn't elsewhere
                for (int i = 0; i < statValue; i++)
                {
                    Image instantiated = Instantiate(statImagePrefab, statIconParents[statIndex]).GetComponent<Image>();
                    instantiated.sprite = statIcons[statIndex]; //instantiate the image, parent it to the vertical layout group, and set its icon
                }
            }
        }

        if (scorecardText != null)
        {
            scorecardText.text = general.Scorecard.FormatScorecardText();
        }

        if (rivalsText != null)
        {
            List<GeneralRivalryRecord> activeRivals = general.Scorecard.GetActiveRivals();
            if (activeRivals.Count == 0)
            {
                rivalsText.text = "Rivals: None";
            }
            else
            {
                List<string> rivalEntries = new List<string>();
                foreach (GeneralRivalryRecord rival in activeRivals)
                {
                    rivalEntries.Add($"{rival.rivalGeneralName} ({rival.rivalryStatus}, {rival.winsAgainst}W-{rival.lossesAgainst}L)");
                }
                rivalsText.text = "Rivals: " + string.Join(", ", rivalEntries);
            }
        }
    }

    public void OpenMenu(bool open)
    {
        graphicsParent.SetActive(open);
    }
}
