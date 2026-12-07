using UnityEngine;

[System.Serializable]
public class UnitVeterancy : GenericTurnEndEffect
{
    [SerializeField] int veterancyPoints;

    public int VeterancyPoints => veterancyPoints;

    public override void OnEndTurnEffect(MapCity ownerCity)
    {
        // Veterancy from buildings is applied cumulatively when units finish training in ownerCity,
        // rather than repeatedly buffing arbitrary garrisoned units each turn.
    }
}
