using System;
using System.Collections.Generic;
/// <summary>
/// This class is what the campaign map passes to the battle scene in order to generate the map. This includes the MapCity, BiomePalette, and terrain SampleGrid.
/// </summary>
[Serializable]
public class BattleMapSeedData
{
    public int[,] terrainSample;
    public BiomePalette biome;
    private MapCity localCity; //crucially, NEEDs to change if we ever have twin cities in the game (which would be insanely cool)
    public MapCity city => localCity; //we use a getter because accidentally editing a localCity would be really bad

    // Detached snapshot fields so city data survives scene transitions after MapCity is destroyed.
    public bool hasCitySnapshot;
    public string cityName;
    public int cityDevelopmentLevel = 3;
    public bool isSiegeBattle;
    public List<StructureData> cityBuildingStructures = new List<StructureData>();
    public CitySiegeProfile citySiegeProfile;
    public bool hasStoneWallInfrastructure;
    public bool hasWoodenWallInfrastructure;
    public bool hasPavedRoadInfrastructure;
    public bool hasBasicRoadInfrastructure;

    public bool HasCityData => localCity != null || hasCitySnapshot;
    public int CityDevelopmentLevel => localCity != null ? localCity.DevelopmentLevel : cityDevelopmentLevel;

    public bool HasWallInfrastructure
    {
        get
        {
            GetVitalInfrastructureFlags(out bool stoneWall, out bool woodenWall, out _, out _);
            return stoneWall || woodenWall;
        }
    }

    public bool UsesWoodenWalls
    {
        get
        {
            GetVitalInfrastructureFlags(out bool stoneWall, out bool woodenWall, out _, out _);
            return woodenWall && !stoneWall;
        }
    }

    public bool UsesBasicRoads
    {
        get
        {
            GetVitalInfrastructureFlags(out _, out _, out bool pavedRoad, out bool basicRoad);
            return basicRoad && !pavedRoad;
        }
    }

    public BattleMapSeedData(int[,] terrainSample, BiomePalette biome, MapCity localCity, bool isSiegeBattle = false)
    {
        this.terrainSample = terrainSample;
        this.biome = biome;
        this.localCity = localCity;
        this.isSiegeBattle = isSiegeBattle;

        if (localCity != null)
        {
            hasCitySnapshot = true;
            cityName = localCity.cityName;
            cityDevelopmentLevel = localCity.DevelopmentLevel;
            if (localCity.SiegeProfile != null)
            {
                citySiegeProfile = localCity.SiegeProfile.Clone();
            }
            if (localCity.buildings != null)
            {
                foreach (CityBuilding building in localCity.buildings)
                {
                    if (building == null) continue;

                    if (building.IsVitalInfrastructure)
                    {
                        AccumulateVitalInfrastructure(
                            building,
                            ref hasStoneWallInfrastructure,
                            ref hasWoodenWallInfrastructure,
                            ref hasPavedRoadInfrastructure,
                            ref hasBasicRoadInfrastructure);
                        continue;
                    }

                    if (building.BuildingData != null)
                    {
                        cityBuildingStructures.Add(building.BuildingData);
                    }
                }
            }
        }
    }

    public IReadOnlyList<StructureData> GetCityBuildingStructures()
    {
        if (localCity != null && localCity.buildings != null)
        {
            List<StructureData> liveStructures = new List<StructureData>();
            foreach (CityBuilding building in localCity.buildings)
            {
                if (building != null && !building.IsVitalInfrastructure && building.BuildingData != null)
                {
                    liveStructures.Add(building.BuildingData);
                }
            }
            return liveStructures;
        }

        return cityBuildingStructures;
    }

    private void GetVitalInfrastructureFlags(out bool stoneWall, out bool woodenWall, out bool pavedRoad, out bool basicRoad)
    {
        if (localCity != null && localCity.buildings != null)
        {
            stoneWall = false;
            woodenWall = false;
            pavedRoad = false;
            basicRoad = false;
            foreach (CityBuilding building in localCity.buildings)
            {
                if (building != null && building.IsVitalInfrastructure)
                {
                    AccumulateVitalInfrastructure(building, ref stoneWall, ref woodenWall, ref pavedRoad, ref basicRoad);
                }
            }
            return;
        }

        stoneWall = hasStoneWallInfrastructure;
        woodenWall = hasWoodenWallInfrastructure;
        pavedRoad = hasPavedRoadInfrastructure;
        basicRoad = hasBasicRoadInfrastructure;
    }

    private static void AccumulateVitalInfrastructure(
        CityBuilding building,
        ref bool stoneWall,
        ref bool woodenWall,
        ref bool pavedRoad,
        ref bool basicRoad)
    {
        switch (building.InfrastructureCategory)
        {
            case VitalInfrastructureCategory.Wall:
                if (building.WallType == WallInfrastructureType.Wooden)
                {
                    woodenWall = true;
                }
                else
                {
                    stoneWall = true;
                }
                break;
            case VitalInfrastructureCategory.Road:
                if (building.RoadType == RoadInfrastructureType.Basic)
                {
                    basicRoad = true;
                }
                else
                {
                    pavedRoad = true;
                }
                break;
        }
    }
}