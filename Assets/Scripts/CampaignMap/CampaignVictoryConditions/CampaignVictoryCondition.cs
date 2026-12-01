using System;

[Serializable]
public abstract class CampaignVictoryCondition
{
    public abstract bool checkVictoryCondition(MapFaction playerbase); //based on the current victory conditions
}