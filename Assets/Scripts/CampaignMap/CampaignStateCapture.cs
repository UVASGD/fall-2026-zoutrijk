using System;
using System.Collections.Generic;

[Serializable]
public class CampaignStateCapture
{
    public int turnCount;
    public string playerFactionTag;
    public List<FactionSaveData> savedFactions = new List<FactionSaveData>();
    public List<RegionSaveData> savedRegions = new List<RegionSaveData>();
    public List<CitySaveData> savedCities = new List<CitySaveData>();
    public List<ArmySaveData> savedArmies = new List<ArmySaveData>();
}

[Serializable]
public class RegionSaveData
{
    public string regionCode;
    public string ownerFactionTag;
    public int currentPopulation;
}

[Serializable]
public class ArmySaveData
{
    public string armyId;
    public string ownerFactionTag;
    public string currentRegionCode;
    public string generalAssetName;
    public float posX;
    public float posY;
    public float remainingMovement;
    public List<CampaignUnitSaveData> units = new List<CampaignUnitSaveData>();
}

[Serializable]
public class CampaignUnitSaveData
{
    public string unitBaseAssetName;
    public float unitHealth;
    public int veterancy;
    public int plating;
    public int padding;
    public int mail;
}
