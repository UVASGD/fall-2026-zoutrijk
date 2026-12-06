using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Gives this building a chance to give all stationed generals points towards a particular trait.
/// </summary>
[System.Serializable]
public class TraitChanceEffect : GenericTurnEndEffect
{
    [SerializeField] string traitKey; //the key of the trait so it can be found in the TraitDB
    [SerializeField] int incrementPoints; //how many points are gained per proc
    [SerializeField] float procChance; //the chance (out of 1) that a trait point will proc for each general.

    public override void OnEndTurnEffect(MapCity ownerCity)
    {
        if (ownerCity == null || string.IsNullOrEmpty(traitKey) || incrementPoints == 0 || procChance <= 0f)
        {
            return;
        }

        HashSet<General> stationedGenerals = new HashSet<General>();
        if (ownerCity.Governor != null && ownerCity.Governor.AssociatedGeneral != null)
        {
            stationedGenerals.Add(ownerCity.Governor.AssociatedGeneral);
        }

        if (ownerCity.BoardingNobles != null)
        {
            foreach (Noble noble in ownerCity.BoardingNobles)
            {
                if (noble != null && noble.AssociatedGeneral != null)
                {
                    stationedGenerals.Add(noble.AssociatedGeneral);
                }
            }
        }

        foreach (General general in stationedGenerals)
        {
            if (Random.value <= procChance)
            {
                general.AddTraitPoints(traitKey, incrementPoints);
            }
        }
    }
}
