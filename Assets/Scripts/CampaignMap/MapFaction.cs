using System;
using System.Collections.Generic;
using UnityEngine;

public class MapFaction
{
    public MapFactionBase fBase {get; private set;}
    public string DisplayName => fBase.name;
    public List<Region> ownedRegions {get; private set;}
    public List<FieldArmy> fieldArmies {get; private set;}
    [SerializeField] private int currentCurrency;
    public int CurrentCurrency => currentCurrency;
    public event Action<int> OnCurrencyChanged;
    public static event Action<MapFaction, int> OnAnyCurrencyChanged;

    /// <summary>
    /// Initializes a MapFaction using its base.
    /// </summary>
    /// <param name="fBase"></param>
    public MapFaction(MapFactionBase fBase)
    {
        this.fBase = fBase;
        ownedRegions = new List<Region>();
        fieldArmies = new List<FieldArmy>();
    }

    public void OccupyRegion(Region region)
    {
        region?.UpdateOwner(this);
    }

    internal void AddOwnedRegion(Region region)
    {
        if (region != null && !ownedRegions.Contains(region))
        {
            ownedRegions.Add(region);
        }
    }
    
    public void LoseRegion(Region region)
    {
        if (ownedRegions.Contains(region))
        {
            ownedRegions.Remove(region);
        }
        else
        {
            Debug.LogError("Tried to remove a region that does not belong to this faction");
        }
    }

    public void IncrementMoney(int change)
    {
        if (change == 0) return;
        currentCurrency += change;
        NotifyCurrencyChanged();
    }

    public void SetCurrency(int amount)
    {
        if (currentCurrency == amount) return;
        currentCurrency = amount;
        NotifyCurrencyChanged();
    }

    private void NotifyCurrencyChanged()
    {
        OnCurrencyChanged?.Invoke(currentCurrency);
        OnAnyCurrencyChanged?.Invoke(this, currentCurrency);
    }
}

[System.Serializable]
public class FactionSaveData
{
    public string factionTag;
    public List<string> ownedRegions = new List<string>();
    public int currentMoney;
}