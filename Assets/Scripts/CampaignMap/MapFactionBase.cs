using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Faction/New Faction Base")]
public class MapFactionBase : ScriptableObject
{
    [SerializeField] string factionTag;
    [SerializeField] string factionName;
    [SerializeField] string factionAdjective;
    [SerializeField] Sprite factionBanner;
    [SerializeField] List<string> startingRegions;
    [SerializeField] Color mapColor;
    [SerializeField] Color secondaryColor;
    [SerializeField] Material mapMaterial;
    [SerializeField] List<CultureType> acceptedCultures;
    [SerializeField] int startingMoney;
    [SerializeField] bool isNeutral;

    //getters
    public string FactionTag => factionTag;
    public string FactionName => factionName;
    public string FactionAdjective => factionAdjective;
    public Sprite FactionBanner => factionBanner;
    public List<string> StartingRegions => startingRegions;
    public Color MapColor => mapColor;
    public Color SecondaryColor => secondaryColor;
    public Material MapMaterial => mapMaterial;
    public List<CultureType> AcceptedCultures => acceptedCultures;
    public int StartingMoney => startingMoney;
    public bool IsNeutral => isNeutral;
}
public enum CultureType
{
    Dolebian,
    Livernic,
    Opterian,
    Saffrontyr
}