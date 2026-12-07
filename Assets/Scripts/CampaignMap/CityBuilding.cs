using UnityEngine;
using System.Collections.Generic;
public enum VitalInfrastructureCategory
{
    Wall,
    Road
}

public enum WallInfrastructureType
{
    Stone,
    Wooden
}

public enum RoadInfrastructureType
{
    Paved,
    Basic
}

/// <summary>
/// A city building is stored inside of a city, and makes up the blocks of a city's infrastructure and recuitment capabilities.
/// </summary>
[CreateAssetMenu(menuName = "CityBuilding/Create New CityBuilding")]
public class CityBuilding : ScriptableObject
{
    /// <summary>
    /// Upfront cost to constructing the building
    /// </summary>
    [SerializeField] int constructionCost;

    /// <summary>
    /// How many turns construction takes
    /// </summary>
    [SerializeField] int constructionTime;

    /// <summary>
    /// The StructureData of the CityBuilding.
    /// </summary>
    [SerializeField] StructureData buildingData;

    [Header("Vital Infrastructure")]
    [Tooltip("If true, this building represents city-wide vital infrastructure and will not spawn as an individual building on the battle map.")]
    [SerializeField] bool isVitalInfrastructure;
    [SerializeField] VitalInfrastructureCategory vitalInfrastructureCategory = VitalInfrastructureCategory.Wall;
    [SerializeField] WallInfrastructureType wallInfrastructureType = WallInfrastructureType.Stone;
    [SerializeField] RoadInfrastructureType roadInfrastructureType = RoadInfrastructureType.Paved;

    [Header("List of effects that happen after a turn is ended")]
    [SerializeReference] List<GenericTurnEndEffect> TurnEndEffects = new List<GenericTurnEndEffect>(); //the list of effects cycled through when a turn is ended.

    /// <summary>
    /// Called at the end of a turn to see if it has some passive impact. Used for population growth, etc.
    /// </summary>
    public void EndTurnImpact(MapCity parentCity)
    {
        if (TurnEndEffects == null) return;
        foreach(var effect in TurnEndEffects)
        {
            effect?.OnEndTurnEffect(parentCity);
        }
    }

    public int ConstructionCost {get {return constructionCost;}}
    public int ConstructionTime {get {return constructionTime;}}
    public StructureData BuildingData {get {return buildingData;}}
    public bool IsVitalInfrastructure => isVitalInfrastructure;
    public VitalInfrastructureCategory InfrastructureCategory => vitalInfrastructureCategory;
    public WallInfrastructureType WallType => wallInfrastructureType;
    public RoadInfrastructureType RoadType => roadInfrastructureType;
    public IReadOnlyList<GenericTurnEndEffect> Effects => TurnEndEffects;

    /// <summary>
    /// Returns true if this building is a lower-tier vital infrastructure asset
    /// that is replaced by <paramref name="other"/> (e.g. Wooden Walls -> Stone Walls, Basic Roads -> Paved Roads).
    /// </summary>
    public bool IsSupersededBy(CityBuilding other)
    {
        if (!isVitalInfrastructure || other == null || !other.isVitalInfrastructure)
        {
            return false;
        }

        if (vitalInfrastructureCategory != other.vitalInfrastructureCategory)
        {
            return false;
        }

        if (vitalInfrastructureCategory == VitalInfrastructureCategory.Wall)
        {
            return wallInfrastructureType == WallInfrastructureType.Wooden
                && other.wallInfrastructureType == WallInfrastructureType.Stone;
        }

        if (vitalInfrastructureCategory == VitalInfrastructureCategory.Road)
        {
            return roadInfrastructureType == RoadInfrastructureType.Basic
                && other.roadInfrastructureType == RoadInfrastructureType.Paved;
        }

        return false;
    }

    public void AddOnTurnEndCause(GenericTurnEndEffect effect)
    {
        TurnEndEffects.Add(effect);
    }

    public string GetPanelDisplayText()
    {
        string output = $"{name}: \n";
        if (TurnEndEffects != null)
        {
            foreach(var effect in TurnEndEffects)
            {
                if (effect != null)
                {
                    output += effect.EffectName + "\n";
                }
            }
        }
        return output;
    }
}

/// <summary>
/// Used for checking back on if a building construction is complete or not
/// </summary>
public class BuildingConstruction
{
    public CityBuilding buildingToConstruct;
    public int turnsRemaining;

    public BuildingConstruction(CityBuilding toBuild)
    {
        this.buildingToConstruct = toBuild;
        turnsRemaining = toBuild.ConstructionTime;     
    }

    public bool CheckConstructionProgress()
    {
        turnsRemaining--;
        if(turnsRemaining <= 0) return true; //construction is complete
        else return false;
    }
}