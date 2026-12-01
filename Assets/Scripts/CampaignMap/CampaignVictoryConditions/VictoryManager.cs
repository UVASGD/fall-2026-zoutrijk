using System.Collections.Generic;
using UnityEngine;

public class VictoryManager : MonoBehaviour
{
    [SerializeField] List<CampaignVictoryCondition> victoryConditions;
    [SerializeField] List<CampaignVictoryCondition> defeatConditions;
}
