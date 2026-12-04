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

    public bool HasCityData => localCity != null || hasCitySnapshot;
    public int CityDevelopmentLevel => localCity != null ? localCity.DevelopmentLevel : cityDevelopmentLevel;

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
                    if (building != null && building.BuildingData != null)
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
                if (building != null && building.BuildingData != null)
                {
                    liveStructures.Add(building.BuildingData);
                }
            }
            return liveStructures;
        }

        return cityBuildingStructures;
    }
}