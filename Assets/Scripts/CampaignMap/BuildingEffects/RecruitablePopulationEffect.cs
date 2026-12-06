using UnityEngine;

/// <summary>
/// Increases a city's recruitable population at the end of each turn.
/// </summary>
[System.Serializable]
public class RecruitablePopulationEffect : GenericTurnEndEffect
{
    [SerializeField] private int populationIncrease = 1;
    [Tooltip("Optional maximum recruitable population this building can grow the city up to (0 = no cap).")]
    [SerializeField] private int maxPopulationCap = 0;

    public override void OnEndTurnEffect(MapCity ownerCity)
    {
        if (ownerCity == null || populationIncrease <= 0)
        {
            return;
        }

        if (maxPopulationCap > 0)
        {
            if (ownerCity.recruitablePopulation >= maxPopulationCap)
            {
                return;
            }

            int allowedIncrease = Mathf.Min(populationIncrease, maxPopulationCap - ownerCity.recruitablePopulation);
            ownerCity.IncrementRecruitablePopulation(allowedIncrease);
            return;
        }

        ownerCity.IncrementRecruitablePopulation(populationIncrease);
    }
}
