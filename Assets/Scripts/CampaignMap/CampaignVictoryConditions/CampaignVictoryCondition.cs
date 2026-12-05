using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

[Serializable]
public class CampaignVictoryCondition : MonoBehaviour
{
    [SerializeField] List<string> requiredVictoryRegions;
    public int CheckVictoryCondition(MapFaction playerfaction) //return 0 for undetermined, 1 for victory, 2 for defeat
    {
        //first check if the player currently has no regions
        if(playerfaction.ownedRegions.Count == 0) return 2;

        //now check if the player owns all of the required victory regions, if not return zero
        return requiredVictoryRegions.All(requiredRegionCode =>
            playerfaction.ownedRegions.Any(region => region.RegionCode == requiredRegionCode)) ? 1 : 0;
    }
}