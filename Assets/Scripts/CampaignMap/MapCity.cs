using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// MapCity is the map depiction of each major settlement. All cities are procedurally generated on the battlefield. MapCity stores population info, buildings, etc. This is a vital class to the campaign architecture.
/// </summary>
public class MapCity : MonoBehaviour
{
    public int recruitablePopulation { get; private set; }
    public string cityName;
    [SerializeField] string homeRegionCode; //the region the settlement is in

    [Tooltip("Level of development. 0 = hamlet, 1 = town, 2 = manor, 3 = castle, 4 = fortress, 5 = city")]
    [SerializeField] int developmentLevel;
    [SerializeField] SpriteRenderer occupationMarker;
    public int DevelopmentLevel => developmentLevel; //public getter for map generation scaling

    [Tooltip("If occupation of this settlement leads to a flip in the political ownership of the entire region. Conquering a capital also leads to a progressive occupation of bordering towns.")]
    [SerializeField] bool regionalCapital;
    public Region HomeRegion { get; private set; }
    public MapFaction owner { get; private set; }
    public void setOwner(MapFaction newOwner)
    {
        this.owner = newOwner;
    }
    [SerializeField] public List<CityBuilding> buildings;
    [SerializeField] public List<CityBuilding> availableToBuildBuildings; //determined by a turnEndEffect from the previous turn.
    [SerializeField] public List<UnitRecruitmentCapability> recruitableUnits; //determined by another turnEndEffect.
    [SerializeField] private List<CampaignUnit> garrison = new List<CampaignUnit>(); //town watch / stationed troops that defend the city under siege.
    public IReadOnlyList<CampaignUnit> Garrison => garrison;
    public bool HasGarrison => garrison != null && garrison.Count > 0;
    public int GarrisonUnitCount => garrison != null ? garrison.Count : 0;
    private Noble governor;
    public Noble Governor => governor;
    private List<Noble> boardingNobles; //nobles currently staying in this city
    public IReadOnlyList<Noble> BoardingNobles => boardingNobles;
    private List<General> stationedGenerals = new List<General>();
    public IReadOnlyList<General> StationedGenerals => stationedGenerals;

    public void SetGovernor(Noble newGovernor)
    {
        if (newGovernor != null && newGovernor.AssociatedGeneral != null && newGovernor.AssociatedGeneral.IsDummyGeneral)
        {
            return;
        }
        governor = newGovernor;
    }

    /// <summary>
    /// Removes a fallen general from this city's stationed generals, boarding nobles, and governor slot.
    /// </summary>
    public bool RemoveGeneral(General deadGeneral)
    {
        if (deadGeneral == null)
        {
            return false;
        }

        bool removed = false;
        if (stationedGenerals != null && stationedGenerals.Remove(deadGeneral))
        {
            removed = true;
        }

        if (deadGeneral.noble != null && boardingNobles != null && boardingNobles.Remove(deadGeneral.noble))
        {
            removed = true;
        }

        if (governor != null && (governor.AssociatedGeneral == deadGeneral || (deadGeneral.noble != null && governor == deadGeneral.noble)))
        {
            governor = null;
            removed = true;
        }

        EnsureGovernorFromStationedGenerals();
        return removed;
    }

    //queues for buildings and unit recruitment
    private List<BuildingConstruction> constructionQueue;//not done in a C# Queue due to serialization limitations
    private List<UnitRecruiment> recruitmentQueue; //as unit recruitment is done in batches, no queue needed
    private Dictionary<UnitBase, int> recruitmentCountByUnitThisTurn = new Dictionary<UnitBase, int>();
    public IReadOnlyList<BuildingConstruction> ConstructionQueue => constructionQueue;
    public IReadOnlyList<UnitRecruiment> RecruitmentQueue => recruitmentQueue;

    [Header("Siege Map Generation Details")]
    [SerializeField] private CitySiegeProfile siegeProfile = new CitySiegeProfile();
    public CitySiegeProfile SiegeProfile => siegeProfile;

    public FieldArmy BesiegingArmy { get; private set; }
    public int SiegeTurnsRemaining { get; private set; }
    public bool IsUnderSiege => BesiegingArmy != null && SiegeTurnsRemaining > 0;
    private string pendingRestoreBesiegingArmyId;

    /// <summary>
    /// Sets up a city for use on the campaign map
    /// </summary>
    public string HomeRegionCode => homeRegionCode;

    public void InitCity()
    {
        HomeRegion = CampaignMapManager.i.getRegionByCode(homeRegionCode); //assign its home region
        owner = HomeRegion != null ? HomeRegion.owner : null;
        if (buildings == null) buildings = new List<CityBuilding>();
        if (garrison == null) garrison = new List<CampaignUnit>();
        if (boardingNobles == null) boardingNobles = new List<Noble>();
        if (stationedGenerals == null) stationedGenerals = new List<General>();
        constructionQueue = new List<BuildingConstruction>();
        recruitmentQueue = new List<UnitRecruiment>();
        availableToBuildBuildings = new List<CityBuilding>();
        recruitableUnits ??= new List<UnitRecruitmentCapability>();
        if (recruitablePopulation <= 0)
        {
            recruitablePopulation = Mathf.Max(5, (developmentLevel + 1) * 5);
        }

        RefreshBuildingAndRecruitmentOptions();
        EnsureGovernorFromStationedGenerals();

        //occupation banner
        UpdateOccupationBanner();
    }

    private static CityBuilding cachedBasicRoadsBuilding;

    private static CityBuilding GetBasicRoadsBuilding()
    {
        if (cachedBasicRoadsBuilding == null)
        {
            cachedBasicRoadsBuilding = Resources.Load<CityBuilding>("CityBuildings/Basic Roads");
        }
        return cachedBasicRoadsBuilding;
    }

    /// <summary>
    /// Evaluates building unlock and unit recruitment effects on all constructed buildings
    /// so Turn 1 and restored cities have their available options populated immediately.
    /// </summary>
    public void RefreshBuildingAndRecruitmentOptions()
    {
        availableToBuildBuildings ??= new List<CityBuilding>();
        recruitableUnits ??= new List<UnitRecruitmentCapability>();

        if (buildings != null)
        {
            foreach (CityBuilding building in buildings)
            {
                if (building == null || building.Effects == null)
                {
                    continue;
                }

                foreach (GenericTurnEndEffect effect in building.Effects)
                {
                    if (effect is UnlockBuildingConstructionEffect || effect is EnableUnitRecruitmentEffect)
                    {
                        effect.OnEndTurnEffect(this);
                    }
                }
            }
        }

        bool hasRoads = buildings != null && buildings.Exists(b =>
            b != null
            && b.IsVitalInfrastructure
            && b.InfrastructureCategory == VitalInfrastructureCategory.Road);
        if (!hasRoads)
        {
            CityBuilding basicRoads = GetBasicRoadsBuilding();
            if (basicRoads != null && !availableToBuildBuildings.Contains(basicRoads))
            {
                availableToBuildBuildings.Add(basicRoads);
            }
        }

        availableToBuildBuildings.RemoveAll(available =>
            available == null
            || (buildings != null && (buildings.Contains(available)
                || buildings.Exists(existing => existing != null && available.IsSupersededBy(existing)))));
    }

    public void OnEndTurn()
    {
        //progress the construction queue
        if (constructionQueue != null && constructionQueue.Count > 0)
        {
            if (constructionQueue[0].CheckConstructionProgress())
            {
                buildings ??= new List<CityBuilding>();
                CityBuilding completed = constructionQueue[0].buildingToConstruct;
                if (completed != null)
                {
                    buildings.RemoveAll(existing => existing != null && existing.IsSupersededBy(completed));
                    availableToBuildBuildings?.RemoveAll(available => available != null && (available == completed || available.IsSupersededBy(completed)));
                    buildings.Add(completed); //add the building
                }
                constructionQueue.Remove(constructionQueue[0]);//now remove it from the front of the list
            }
        }

        //now do the recruitment queue (all queued entries progress simultaneously)
        if (recruitmentQueue != null && recruitmentQueue.Count > 0)
        {
            int trainingVeterancy = GetCumulativeTrainingVeterancy();
            for (int q = recruitmentQueue.Count - 1; q >= 0; q--)
            {
                UnitRecruiment entry = recruitmentQueue[q];
                if (entry == null)
                {
                    recruitmentQueue.RemoveAt(q);
                    continue;
                }

                if (entry.CheckRecruitmentProgress())
                {
                    for (int i = 0; i < entry.batchSize; i++)
                    {
                        Unit recruitedUnit = entry.unitToRecruit;
                        if (recruitedUnit != null && recruitedUnit._base != null)
                        {
                            CampaignUnit trainedUnit = new CampaignUnit(new UnitArmor(0, 0, 0), recruitedUnit._base);
                            if (trainingVeterancy > 0)
                            {
                                trainedUnit.SetVeterancy(trainingVeterancy);
                            }
                            AddToGarrison(trainedUnit);
                        }
                    }
                    recruitmentQueue.RemoveAt(q);
                }
            }
        }

        IncrementRecruitablePopulation(Mathf.Max(1, developmentLevel) * 5);

        if (buildings != null)
        {
            foreach (var building in buildings)
            {
                if (building != null)
                {
                    building.EndTurnImpact(this);
                }
            }
        }

        if (governor != null && governor.AssociatedGeneral != null)
        {
            DynamicTraitEvaluator.EvaluateGovernorTurn(governor.AssociatedGeneral);
        }

        if (boardingNobles != null)
        {
            foreach (Noble noble in boardingNobles)
            {
                if (noble != null && noble.AssociatedGeneral != null)
                {
                    DynamicTraitEvaluator.EvaluateCityIdleTurn(noble.AssociatedGeneral);
                }
            }
        }

        recruitmentCountByUnitThisTurn.Clear();
        ProcessSiegeTurnEnd();
    }

    public void StartOrContinueSiege(FieldArmy attacker)
    {
        if (attacker == null || attacker.owner == owner)
        {
            return;
        }

        if (BesiegingArmy != attacker)
        {
            BesiegingArmy = attacker;
            SiegeTurnsRemaining = Mathf.Max(1, developmentLevel);
        }
    }

    public void ClearSiege()
    {
        BesiegingArmy = null;
        SiegeTurnsRemaining = 0;
        pendingRestoreBesiegingArmyId = null;
    }

    public bool ProcessSiegeTurnEnd()
    {
        if (BesiegingArmy == null && !string.IsNullOrEmpty(pendingRestoreBesiegingArmyId) && CampaignMapManager.i != null)
        {
            BesiegingArmy = CampaignMapManager.i.fieldArmies.Find(a => a != null && a.ArmyId == pendingRestoreBesiegingArmyId);
            pendingRestoreBesiegingArmyId = null;
        }

        if (BesiegingArmy == null)
        {
            return false;
        }

        if (BesiegingArmy.units == null || BesiegingArmy.units.Count == 0 || BesiegingArmy.owner == owner)
        {
            ClearSiege();
            return false;
        }

        SiegeTurnsRemaining--;
        if (SiegeTurnsRemaining <= 0)
        {
            MapFaction conqueror = BesiegingArmy.owner;
            ClearSiege();
            OnCityOccupation(conqueror);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Logic that fires if this settlement is conquered.
    /// </summary>
    public void OnCityOccupation(MapFaction occupier)
    {
        if (developmentLevel > 5 || developmentLevel < 0)
        {
            Debug.LogError("Development Level for this city is out of range 0-5.");
            return;
        }

        owner = occupier;
        garrison ??= new List<CampaignUnit>();
        garrison.Clear(); //conquered cities start garrison-less until the new owner stations troops
        ClearSiege();

        if (regionalCapital && HomeRegion != null)
        {
            //flip regional ownership to the new overlord
            HomeRegion.UpdateOwner(occupier);
        }

        //occupation banner
        UpdateOccupationBanner();
    }

    /// <summary>
    /// Updates the city's occupation banner sprite to match its current owner.
    /// </summary>
    public void UpdateOccupationBanner()
    {
        if (occupationMarker == null && transform.childCount > 0)
        {
            occupationMarker = transform.GetChild(0).GetComponent<SpriteRenderer>();
        }

        MapFaction bannerOwner = owner != null ? owner : HomeRegion?.owner;
        if (occupationMarker != null && bannerOwner != null && bannerOwner.fBase != null && bannerOwner.fBase.FactionBanner != null)
        {
            occupationMarker.sprite = bannerOwner.fBase.FactionBanner;
        }
    }

    /// <summary>
    /// Returns the cumulative starting veterancy granted to units trained in this city
    /// from all constructed buildings with UnitVeterancy effects.
    /// </summary>
    public int GetCumulativeTrainingVeterancy()
    {
        int total = 0;
        if (buildings == null) return total;

        foreach (CityBuilding building in buildings)
        {
            if (building == null || building.Effects == null) continue;
            foreach (GenericTurnEndEffect effect in building.Effects)
            {
                if (effect is UnitVeterancy veterancyEffect)
                {
                    total += Mathf.Max(0, veterancyEffect.VeterancyPoints);
                }
            }
        }

        return total;
    }

    public void AddToGarrison(CampaignUnit newUnit)
    {
        if (newUnit == null || newUnit.UnitBase == null)
        {
            return;
        }

        garrison ??= new List<CampaignUnit>();
        CampaignUnit.AddOrMergeUnit(garrison, newUnit);
    }

    public void AddToGarrison(Unit newUnit)
    {
        if (newUnit == null || newUnit._base == null)
        {
            return;
        }

        AddToGarrison(new CampaignUnit(new UnitArmor(0, 0, 0), newUnit._base));
    }

    private void AddToBuildingQueue(CityBuilding building)
    {
        constructionQueue.Add(new BuildingConstruction(building));
    }

    private void AddToRecruitmentQueue(UnitBase unitBase, int quantity)
    {
        UnitRecruiment entry = new UnitRecruiment(new Unit(unitBase), quantity);
        recruitmentQueue.Add(entry);
        Debug.Log($"[RecruitmentQueue] {cityName}: Queued {quantity}x {unitBase.UnitName} ({entry.turnsRemaining} turns)");
    }

    /// <summary>
    /// checks if conditions are met for adding a recruitment batch to the list. May be expanded to become more complex (citizen qualifications, equipment, etc.) later
    /// </summary>
    /// <param name="unitBase"></param>
    /// <param name="quantity"></param>
    public bool RequestAdditionToRecruitmentQueue(UnitBase unitBase, int quantity)
    {
        if (unitBase == null || quantity <= 0) return false;
        recruitmentQueue ??= new List<UnitRecruiment>();

        int recruitmentCap = GetRecruitmentCap(unitBase);
        recruitmentCountByUnitThisTurn ??= new Dictionary<UnitBase, int>();
        int recruitedThisTurn = recruitmentCountByUnitThisTurn.TryGetValue(unitBase, out int count) ? count : 0;
        if (recruitmentCap > 0 && recruitedThisTurn + quantity > recruitmentCap)
        {
            Debug.LogWarning($"[RecruitmentQueue] {cityName}: Cannot queue {quantity}x {unitBase.UnitName} (remaining cap: {Mathf.Max(0, recruitmentCap - recruitedThisTurn)}).");
            return false;
        }

        int totalCost = unitBase.RecruitmentCost * quantity;
        MapFaction payingFaction = owner != null ? owner : (CampaignMapManager.i != null ? CampaignMapManager.i.PlayerFaction : null);
        if (payingFaction != null && payingFaction.CurrentCurrency < totalCost)
        {
            Debug.LogWarning($"[RecruitmentQueue] {cityName}: Not enough funds to queue {quantity}x {unitBase.UnitName} (need {totalCost}, have {payingFaction.CurrentCurrency}).");
            return false;
        }

        if (recruitablePopulation < quantity)
        {
            Debug.LogWarning($"[RecruitmentQueue] {cityName}: Not enough recruitable population to queue {quantity}x {unitBase.UnitName} (need {quantity}, have {recruitablePopulation}).");
            return false;
        }

        payingFaction?.IncrementMoney(-totalCost);
        recruitablePopulation -= quantity;
        AddToRecruitmentQueue(unitBase, quantity);
        if (recruitmentCap > 0)
        {
            recruitmentCountByUnitThisTurn[unitBase] = recruitedThisTurn + quantity;
        }
        return true;
    }

    /// <summary>
    /// Cancels a queued recruitment batch at the given index, refunding gold, population, and any cap used this turn.
    /// </summary>
    public bool CancelRecruitmentAt(int index)
    {
        if (recruitmentQueue == null || index < 0 || index >= recruitmentQueue.Count)
        {
            return false;
        }

        UnitRecruiment item = recruitmentQueue[index];
        recruitmentQueue.RemoveAt(index);

        if (item == null || item.unitToRecruit == null || item.unitToRecruit._base == null)
        {
            return true;
        }

        UnitBase unitBase = item.unitToRecruit._base;
        int batch = Mathf.Max(0, item.batchSize);

        MapFaction refundFaction = owner != null ? owner : (CampaignMapManager.i != null ? CampaignMapManager.i.PlayerFaction : null);
        if (refundFaction != null && batch > 0)
        {
            refundFaction.IncrementMoney(unitBase.RecruitmentCost * batch);
        }

        recruitablePopulation += batch;

        if (recruitmentCountByUnitThisTurn != null && recruitmentCountByUnitThisTurn.TryGetValue(unitBase, out int usedThisTurn) && usedThisTurn > 0)
        {
            int updated = Mathf.Max(0, usedThisTurn - batch);
            if (updated == 0)
            {
                recruitmentCountByUnitThisTurn.Remove(unitBase);
            }
            else
            {
                recruitmentCountByUnitThisTurn[unitBase] = updated;
            }
        }

        return true;
    }

    public int GetRemainingRecruitmentCap(UnitBase unitBase)
    {
        int recruitmentCap = GetRecruitmentCap(unitBase);
        if (recruitmentCap <= 0)
        {
            return 0;
        }

        int recruitedThisTurn = recruitmentCountByUnitThisTurn != null
            && recruitmentCountByUnitThisTurn.TryGetValue(unitBase, out int count)
            ? count
            : 0;
        return Mathf.Max(0, recruitmentCap - recruitedThisTurn);
    }

    private int GetRecruitmentCap(UnitBase unitBase)
    {
        int recruitmentCap = 0;
        if (unitBase == null || recruitableUnits == null)
        {
            return recruitmentCap;
        }

        foreach (UnitRecruitmentCapability capability in recruitableUnits)
        {
            if (capability.UnitBase == unitBase)
            {
                recruitmentCap = Mathf.Max(recruitmentCap, Mathf.Max(1, capability.RecruitmentCap));
            }
        }

        return recruitmentCap;
    }

    public bool RequestAdditionToBuildingQueue(CityBuilding building)
    {
        if (building == null) return false;
        if (buildings != null && (buildings.Contains(building) || buildings.Exists(existing => existing != null && building.IsSupersededBy(existing))))
        {
            return false;
        }
        constructionQueue ??= new List<BuildingConstruction>();
        if (constructionQueue.Exists(item => item != null && item.buildingToConstruct == building))
        {
            return false;
        }

        MapFaction payingFaction = owner != null ? owner : (CampaignMapManager.i != null ? CampaignMapManager.i.PlayerFaction : null);
        if (payingFaction != null && payingFaction.CurrentCurrency < building.ConstructionCost)
        {
            return false;
        }

        payingFaction?.IncrementMoney(-building.ConstructionCost);
        AddToBuildingQueue(building);
        return true;
    }

    public bool CancelBuildingConstructionAt(int index)
    {
        if (constructionQueue == null || index < 0 || index >= constructionQueue.Count)
        {
            return false;
        }

        BuildingConstruction item = constructionQueue[index];
        constructionQueue.RemoveAt(index);

        if (item != null && item.buildingToConstruct != null)
        {
            MapFaction refundFaction = owner != null ? owner : (CampaignMapManager.i != null ? CampaignMapManager.i.PlayerFaction : null);
            refundFaction?.IncrementMoney(Mathf.Max(0, item.buildingToConstruct.ConstructionCost));
        }

        return true;
    }

    /// <summary>
    /// Sets the recruitable population directly (useful for initialization and tests).
    /// </summary>
    public void SetRecruitablePopulation(int amount)
    {
        recruitablePopulation = Mathf.Max(0, amount);
    }

    /// <summary>
    /// Adjusts the recruitable population by the given delta, clamped at zero.
    /// </summary>
    public void IncrementRecruitablePopulation(int change)
    {
        recruitablePopulation = Mathf.Max(0, recruitablePopulation + change);
    }

    public static bool IsGeneralUnit(CampaignUnit unit)
    {
        if (unit == null || unit.UnitBase == null)
        {
            return false;
        }

        string assetName = unit.UnitBase.name ?? string.Empty;
        string displayName = unit.UnitBase.UnitName ?? string.Empty;
        return assetName.IndexOf("General", System.StringComparison.OrdinalIgnoreCase) >= 0
            || displayName.IndexOf("General", System.StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public bool HasGeneralUnitInGarrison()
    {
        if (garrison == null)
        {
            return false;
        }

        for (int i = 0; i < garrison.Count; i++)
        {
            if (IsGeneralUnit(garrison[i]))
            {
                return true;
            }
        }

        return false;
    }

    private CampaignUnit TakeGeneralUnitFromGarrison()
    {
        if (garrison == null)
        {
            return null;
        }

        for (int i = 0; i < garrison.Count; i++)
        {
            if (IsGeneralUnit(garrison[i]))
            {
                CampaignUnit found = garrison[i];
                garrison.RemoveAt(i);
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// Assigns an incoming general to this city. If this city already has a governor and another
    /// friendly city has neither a governor nor a general unit, the current governor is relocated
    /// there and the incoming general takes over as governor.
    /// </summary>
    public void AssignOrDisplaceGovernor(General incomingGeneral, IEnumerable<MapCity> candidateCities = null)
    {
        if (incomingGeneral == null || incomingGeneral.IsDummyGeneral)
        {
            return;
        }

        if (governor == null)
        {
            SetGovernor(Noble.CreateRuntimeGovernor(incomingGeneral));
            return;
        }

        if (governor.AssociatedGeneral == incomingGeneral)
        {
            return;
        }

        MapCity availableCity = FindNearestAvailableCityForGovernor(candidateCities ?? CampaignMapManager.i?.cities);
        if (availableCity != null)
        {
            Noble displacedGovernor = governor;
            governor = null;

            CampaignUnit displacedGeneralUnit = TakeGeneralUnitFromGarrison();
            if (displacedGeneralUnit != null)
            {
                availableCity.AddToGarrison(displacedGeneralUnit);
            }

            availableCity.SetGovernor(displacedGovernor);
            SetGovernor(Noble.CreateRuntimeGovernor(incomingGeneral));
            return;
        }

        BoardGeneral(incomingGeneral);
    }

    private MapCity FindNearestAvailableCityForGovernor(IEnumerable<MapCity> candidateCities)
    {
        if (candidateCities == null)
        {
            return null;
        }

        MapCity nearest = null;
        float bestDist = float.MaxValue;
        Vector2 origin = transform.position;

        foreach (MapCity candidate in candidateCities)
        {
            if (candidate == null || candidate == this)
            {
                continue;
            }

            if (candidate.owner != owner)
            {
                continue;
            }

            if (candidate.Governor != null || candidate.HasGeneralUnitInGarrison())
            {
                continue;
            }

            float dist = Vector2.SqrMagnitude((Vector2)candidate.transform.position - origin);
            if (dist < bestDist)
            {
                bestDist = dist;
                nearest = candidate;
            }
        }

        return nearest;
    }

    /// <summary>
    /// Turns a field army into garrisoned units inside this city and boards its general.
    /// </summary>
    public bool GarrisonArmy(FieldArmy army)
    {
        if (army == null || army.units == null)
        {
            return false;
        }

        if (owner != null && army.owner != null && army.owner != owner)
        {
            return false;
        }

        garrison ??= new List<CampaignUnit>();
        boardingNobles ??= new List<Noble>();

        if (army.General != null && !army.General.IsDummyGeneral)
        {
            AssignOrDisplaceGovernor(army.General);
        }

        foreach (CampaignUnit unit in army.units)
        {
            if (unit != null && unit.UnitBase != null)
            {
                garrison.Add(unit.DeepClone());
            }
        }

        army.units.Clear();
        return true;
    }

    /// <summary>
    /// Boards a general in this city so they are preserved when an army garrisons or disbands into it.
    /// If the city has no governor, the general becomes the city's governor.
    /// </summary>
    public void BoardGeneral(General general)
    {
        if (general == null || general.IsDummyGeneral)
        {
            return;
        }

        if (governor == null)
        {
            SetGovernor(general.noble != null && general.noble.AssociatedGeneral == general
                ? general.noble
                : Noble.CreateRuntimeGovernor(general));
            return;
        }

        stationedGenerals ??= new List<General>();
        if (!stationedGenerals.Contains(general))
        {
            stationedGenerals.Add(general);
        }

        boardingNobles ??= new List<Noble>();
        if (general.noble != null && !boardingNobles.Contains(general.noble))
        {
            boardingNobles.Add(general.noble);
        }
    }

    /// <summary>
    /// Promotes a stationed general or boarding noble to governor if the city currently has no governor.
    /// </summary>
    public void EnsureGovernorFromStationedGenerals()
    {
        if (governor != null)
        {
            return;
        }

        if (stationedGenerals != null)
        {
            while (stationedGenerals.Count > 0)
            {
                General nextGeneral = stationedGenerals[0];
                stationedGenerals.RemoveAt(0);
                if (nextGeneral == null)
                {
                    continue;
                }

                if (nextGeneral.noble != null && boardingNobles != null)
                {
                    boardingNobles.Remove(nextGeneral.noble);
                }

                SetGovernor(nextGeneral.noble != null && nextGeneral.noble.AssociatedGeneral == nextGeneral
                    ? nextGeneral.noble
                    : Noble.CreateRuntimeGovernor(nextGeneral));
                return;
            }
        }

        if (boardingNobles != null)
        {
            for (int i = 0; i < boardingNobles.Count; i++)
            {
                Noble candidate = boardingNobles[i];
                if (candidate != null && candidate.AssociatedGeneral != null)
                {
                    boardingNobles.RemoveAt(i);
                    SetGovernor(candidate);
                    return;
                }
            }
        }
    }

    /// <summary>
    /// Removes and returns a stationed general for a newly deployed field army, falling back to the governor.
    /// </summary>
    public General TakeGeneralForDeployment()
    {
        if (stationedGenerals != null && stationedGenerals.Count > 0)
        {
            General deployed = stationedGenerals[0];
            stationedGenerals.RemoveAt(0);
            if (deployed != null && deployed.noble != null && boardingNobles != null)
            {
                boardingNobles.Remove(deployed.noble);
            }
            return deployed;
        }

        return TakeGovernorForDeployment();
    }

    /// <summary>
    /// Withdraws and returns this city's governor as a deployable general, clearing the governor slot.
    /// </summary>
    public General TakeGovernorForDeployment()
    {
        if (governor == null)
        {
            return null;
        }

        General governorGeneral = governor.AssociatedGeneral;
        if (boardingNobles != null)
        {
            boardingNobles.Remove(governor);
        }
        governor = null;
        EnsureGovernorFromStationedGenerals();
        return governorGeneral;
    }

    /// <summary>
    /// Transfers specific garrison units out into a field army, which may leave the city garrison-less.
    /// </summary>
    public int DetachGarrisonUnits(List<CampaignUnit> unitsToDetach, FieldArmy targetArmy)
    {
        if (garrison == null || unitsToDetach == null || targetArmy == null)
        {
            return 0;
        }

        targetArmy.units ??= new List<CampaignUnit>();
        int moved = 0;

        foreach (CampaignUnit unit in unitsToDetach)
        {
            if (unit == null)
            {
                continue;
            }

            if (garrison.Remove(unit))
            {
                CampaignUnit.AddOrMergeUnit(targetArmy.units, unit);
                moved++;
                continue;
            }

            if (unit.UnitBase == null || unit.UnitHealth <= 0f)
            {
                continue;
            }

            // Support partial withdrawal from a merged garrison stack.
            for (int i = 0; i < garrison.Count; i++)
            {
                CampaignUnit stack = garrison[i];
                if (stack == null || stack.UnitBase != unit.UnitBase || stack.UnitHealth <= 0f)
                {
                    continue;
                }

                float transferAmount = Mathf.Min(unit.UnitHealth, stack.UnitHealth);
                if (transferAmount <= 0f)
                {
                    continue;
                }

                if (stack.UnitHealth - transferAmount <= 0.01f)
                {
                    garrison.RemoveAt(i);
                    CampaignUnit.AddOrMergeUnit(targetArmy.units, stack);
                }
                else
                {
                    stack.updateUnitHealth(stack.UnitHealth - transferAmount);
                    CampaignUnit transferredSlice = stack.DeepClone();
                    transferredSlice.updateUnitHealth(transferAmount);
                    CampaignUnit.AddOrMergeUnit(targetArmy.units, transferredSlice);
                }
                moved++;
                break;
            }
        }

        return moved;
    }

    /// <summary>
    /// Transfers the entire garrison into a field army, leaving the city garrison-less.
    /// </summary>
    public int DetachAllGarrisonToArmy(FieldArmy targetArmy)
    {
        if (garrison == null || garrison.Count == 0 || targetArmy == null)
        {
            return 0;
        }

        return DetachGarrisonUnits(new List<CampaignUnit>(garrison), targetArmy);
    }

    /// <summary>
    /// Updates surviving garrison units after a siege defense battle.
    /// </summary>
    public void ApplySurvivingGarrison(List<UnitSurvivalData> survivingUnits)
    {
        Dictionary<string, int> remainingByUnitType = FieldArmy.BuildSurvivalMap(survivingUnits);
        ApplySurvivingGarrison(remainingByUnitType);
    }

    public void ApplySurvivingGarrison(Dictionary<string, int> remainingByUnitType)
    {
        if (garrison == null || remainingByUnitType == null)
        {
            return;
        }

        List<CampaignUnit> updatedGarrison = new List<CampaignUnit>();
        foreach (CampaignUnit unit in garrison)
        {
            if (unit == null || unit.UnitBase == null)
            {
                continue;
            }

            string assetName = unit.UnitBase.name;
            if (!remainingByUnitType.TryGetValue(assetName, out int remaining) || remaining <= 0)
            {
                continue;
            }

            int unitCount = Mathf.Max(1, Mathf.RoundToInt(unit.UnitHealth));
            if (unit.UnitHealth > 1f)
            {
                int kept = Mathf.Min(unitCount, remaining);
                unit.updateUnitHealth(kept);
                remainingByUnitType[assetName] = remaining - kept;
                updatedGarrison.Add(unit);
            }
            else
            {
                remainingByUnitType[assetName] = remaining - 1;
                updatedGarrison.Add(unit);
            }
        }

        garrison = updatedGarrison;
    }

    public CitySaveData CaptureSaveData()
    {
        CitySaveData data = new CitySaveData
        {
            cityName = cityName,
            homeRegionCode = homeRegionCode,
            ownerFactionTag = owner != null && owner.fBase != null ? owner.fBase.FactionTag : string.Empty,
            recruitablePopulation = recruitablePopulation,
            besiegingArmyId = BesiegingArmy != null ? BesiegingArmy.ArmyId : string.Empty,
            siegeTurnsRemaining = SiegeTurnsRemaining,
            governorGeneralAssetName = governor != null && governor.AssociatedGeneral != null && !governor.AssociatedGeneral.IsDummyGeneral
                ? governor.AssociatedGeneral.name
                : string.Empty,
            stationedGeneralAssetNames = new List<string>(),
            builtBuildings = new List<string>(),
            garrisonedUnits = new List<string>(),
            garrisonUnitDetails = new List<CampaignUnitSaveData>(),
            constructionQueue = new List<BuildingConstructionSaveData>(),
            recruitmentQueue = new List<UnitRecruitmentSaveData>()
        };

        if (buildings != null)
        {
            foreach (CityBuilding building in buildings)
            {
                if (building != null)
                {
                    data.builtBuildings.Add(building.name);
                }
            }
        }

        if (garrison != null)
        {
            foreach (CampaignUnit unit in garrison)
            {
                if (unit != null && unit.UnitBase != null)
                {
                    data.garrisonedUnits.Add(unit.UnitBase.name);
                    data.garrisonUnitDetails.Add(new CampaignUnitSaveData
                    {
                        unitBaseAssetName = unit.UnitBase.name,
                        unitHealth = unit.UnitHealth,
                        veterancy = unit.Veterancy,
                        plating = unit.Armor != null ? unit.Armor.plating : 0,
                        padding = unit.Armor != null ? unit.Armor.padding : 0,
                        mail = unit.Armor != null ? unit.Armor.mail : 0
                    });
                }
            }
        }

        if (constructionQueue != null)
        {
            foreach (BuildingConstruction construction in constructionQueue)
            {
                if (construction != null && construction.buildingToConstruct != null)
                {
                    data.constructionQueue.Add(new BuildingConstructionSaveData
                    {
                        buildingAssetName = construction.buildingToConstruct.name,
                        turnsRemaining = construction.turnsRemaining
                    });
                }
            }
        }

        if (recruitmentQueue != null)
        {
            foreach (UnitRecruiment recruitment in recruitmentQueue)
            {
                if (recruitment != null && recruitment.unitToRecruit != null && recruitment.unitToRecruit._base != null)
                {
                    data.recruitmentQueue.Add(new UnitRecruitmentSaveData
                    {
                        unitBaseAssetName = recruitment.unitToRecruit._base.name,
                        turnsRemaining = recruitment.turnsRemaining,
                        batchSize = recruitment.batchSize
                    });
                }
            }
        }

        if (recruitmentCountByUnitThisTurn != null)
        {
            data.recruitmentLimitsUsedThisTurn = new List<UnitRecruitmentLimitSaveData>();
            foreach (KeyValuePair<UnitBase, int> item in recruitmentCountByUnitThisTurn)
            {
                if (item.Key != null && item.Value > 0)
                {
                    data.recruitmentLimitsUsedThisTurn.Add(new UnitRecruitmentLimitSaveData
                    {
                        unitBaseAssetName = item.Key.name,
                        count = item.Value
                    });
                }
            }
        }

        if (stationedGenerals != null)
        {
            foreach (General stationed in stationedGenerals)
            {
                if (stationed != null && !stationed.IsDummyGeneral)
                {
                    data.stationedGeneralAssetNames.Add(stationed.name);
                }
            }
        }

        return data;
    }

    public void RestoreFromSaveData(CitySaveData data)
    {
        if (data == null)
        {
            return;
        }

        if (!string.IsNullOrEmpty(data.homeRegionCode))
        {
            HomeRegion = CampaignMapManager.i.getRegionByCode(data.homeRegionCode);
        }

        owner = !string.IsNullOrEmpty(data.ownerFactionTag)
            ? CampaignMapManager.i.getFactionByCode(data.ownerFactionTag)
            : (HomeRegion != null ? HomeRegion.owner : null);

        recruitablePopulation = data.recruitablePopulation;
        BesiegingArmy = null;
        pendingRestoreBesiegingArmyId = data.besiegingArmyId;
        SiegeTurnsRemaining = data.siegeTurnsRemaining;

        buildings ??= new List<CityBuilding>();
        buildings.Clear();
        if (data.builtBuildings != null)
        {
            foreach (string buildingName in data.builtBuildings)
            {
                CityBuilding building = BuildingDB.GetObjectByName(buildingName);
                if (building != null)
                {
                    buildings.Add(building);
                }
            }
        }

        garrison ??= new List<CampaignUnit>();
        garrison.Clear();
        if (data.garrisonUnitDetails != null && data.garrisonUnitDetails.Count > 0)
        {
            foreach (CampaignUnitSaveData unitData in data.garrisonUnitDetails)
            {
                if (unitData == null || string.IsNullOrEmpty(unitData.unitBaseAssetName)) continue;
                UnitBase unitBase = UnitDB.GetObjectByName(unitData.unitBaseAssetName);
                if (unitBase != null)
                {
                    CampaignUnit restoredUnit = new CampaignUnit(
                        new UnitArmor(unitData.plating, unitData.padding, unitData.mail),
                        unitBase);
                    restoredUnit.updateUnitHealth(unitData.unitHealth > 0f ? unitData.unitHealth : 1f);
                    restoredUnit.SetVeterancy(unitData.veterancy);
                    garrison.Add(restoredUnit);
                }
            }
        }
        else if (data.garrisonedUnits != null)
        {
            foreach (string unitName in data.garrisonedUnits)
            {
                UnitBase unitBase = UnitDB.GetObjectByName(unitName);
                if (unitBase != null)
                {
                    garrison.Add(new CampaignUnit(new UnitArmor(0, 0, 0), unitBase));
                }
            }
        }

        constructionQueue ??= new List<BuildingConstruction>();
        constructionQueue.Clear();
        if (data.constructionQueue != null)
        {
            foreach (BuildingConstructionSaveData item in data.constructionQueue)
            {
                CityBuilding building = BuildingDB.GetObjectByName(item.buildingAssetName);
                if (building != null)
                {
                    BuildingConstruction construction = new BuildingConstruction(building);
                    construction.turnsRemaining = item.turnsRemaining;
                    constructionQueue.Add(construction);
                }
            }
        }

        recruitmentQueue ??= new List<UnitRecruiment>();
        recruitmentQueue.Clear();
        if (data.recruitmentQueue != null)
        {
            foreach (UnitRecruitmentSaveData item in data.recruitmentQueue)
            {
                UnitBase unitBase = UnitDB.GetObjectByName(item.unitBaseAssetName);
                if (unitBase != null)
                {
                    UnitRecruiment recruitment = new UnitRecruiment(new Unit(unitBase), item.batchSize);
                    recruitment.turnsRemaining = item.turnsRemaining;
                    recruitmentQueue.Add(recruitment);
                }
            }
        }

        recruitmentCountByUnitThisTurn = new Dictionary<UnitBase, int>();
        if (data.recruitmentLimitsUsedThisTurn != null)
        {
            foreach (UnitRecruitmentLimitSaveData item in data.recruitmentLimitsUsedThisTurn)
            {
                UnitBase unitBase = UnitDB.GetObjectByName(item.unitBaseAssetName);
                if (unitBase != null && item.count > 0)
                {
                    recruitmentCountByUnitThisTurn[unitBase] = item.count;
                }
            }
        }

        RefreshBuildingAndRecruitmentOptions();

        if (!string.IsNullOrEmpty(data.governorGeneralAssetName))
        {
            General govGeneral = GeneralDB.GetObjectByName(data.governorGeneralAssetName);
            if (govGeneral != null)
            {
                SetGovernor(Noble.CreateRuntimeGovernor(General.EnsureRuntimeInstance(govGeneral)));
            }
        }

        if (data.stationedGeneralAssetNames != null)
        {
            foreach (string genAssetName in data.stationedGeneralAssetNames)
            {
                if (string.IsNullOrEmpty(genAssetName)) continue;
                General stationed = GeneralDB.GetObjectByName(genAssetName);
                if (stationed != null)
                {
                    BoardGeneral(General.EnsureRuntimeInstance(stationed));
                }
            }
        }

        EnsureGovernorFromStationedGenerals();
        UpdateOccupationBanner();
    }
}

[System.Serializable]
public class CitySaveData
{
    public string cityName;
    public string homeRegionCode;
    public string ownerFactionTag;
    public int recruitablePopulation;
    public List<string> builtBuildings = new List<string>();
    public int urbanPopulation;
    public string besiegingArmyId;
    public int siegeTurnsRemaining;
    public string governorGeneralAssetName;
    public List<string> stationedGeneralAssetNames = new List<string>();
    public List<string> garrisonedUnits = new List<string>(); //dependent on a UnitDB
    public List<CampaignUnitSaveData> garrisonUnitDetails = new List<CampaignUnitSaveData>();
    public List<BuildingConstructionSaveData> constructionQueue = new List<BuildingConstructionSaveData>();
    public List<UnitRecruitmentSaveData> recruitmentQueue = new List<UnitRecruitmentSaveData>();
    public List<UnitRecruitmentLimitSaveData> recruitmentLimitsUsedThisTurn = new List<UnitRecruitmentLimitSaveData>();
}

[System.Serializable]
public class UnitRecruitmentLimitSaveData
{
    public string unitBaseAssetName;
    public int count;
}

[System.Serializable]
public class BuildingConstructionSaveData
{
    public string buildingAssetName;
    public int turnsRemaining;
}

[System.Serializable]
public class UnitRecruitmentSaveData
{
    public string unitBaseAssetName;
    public int turnsRemaining;
    public int batchSize;
}

/// <summary>
/// Per-city battle map generation settings stored on MapCity and carried through BattleMapMessenger.
/// </summary>
[System.Serializable]
public class CitySiegeProfile
{
    [Tooltip("When enabled, these per-city settings override the battle scene's default ProceduralCityGenerator settings.")]
    public bool overrideCitySettings;

    [Header("Layout & Walls")]
    public ProceduralCityGenerator.MainRoadLayout mainRoadLayout = ProceduralCityGenerator.MainRoadLayout.Auto;
    public bool walledCity = true;
    public bool woodenWalls = false;
    public bool roundedWalls = true;
    [Range(0f, 1f)] public float wallRoundness = 0.78f;
    [Range(0f, 4f)] public float wallOrganicWobble = 2.0f;
    public bool enableOutcroppings = true;

    [Header("Density & Features")]
    [Min(0)] public int totalBuildingsToSpawn = 60;
    [Range(0, 2)] public int minBuildingSpacing = 1;
    public bool enablePlazas = true;
    public bool enableAlleyways = true;
    public bool enableBarricades = true;
    [Range(0, 12)] public int maxBarricades = 5;
    public bool enableCoastalDocks = true;
    public bool enableCityTrees = true;
    [Range(0, 24)] public int maxCityTrees = 10;

    [Header("Farmlands")]
    public bool enableFarmlands = false;
    [Range(1, 32)] public int farmlandPatchCount = 6;
    [Range(1, 128)] public int chunksPerFarmlandPatch = 16;
    [Min(1)] public int minFarmlandDistanceFromCity = 4;
    [Min(4)] public int maxFarmlandDistanceFromCity = 36;

    [Header("Optional Per-City Structure Overrides")]
    public List<StructureData> customBuildingPrefabs = new List<StructureData>();
    public StructureData customWallChunk;
    public StructureData customTowerChunk;
    public StructureData customGatehouseChunk;
    public StructureData customInvertedGatehouseChunk;
    public StructureData customRoadChunk;
    public StructureData customSideRoadChunk;
    public StructureData customPlazaChunk;
    public StructureData customLandmarkChunk;

    public CitySiegeProfile Clone()
    {
        CitySiegeProfile copy = (CitySiegeProfile)MemberwiseClone();
        copy.customBuildingPrefabs = customBuildingPrefabs != null
            ? new List<StructureData>(customBuildingPrefabs)
            : new List<StructureData>();
        return copy;
    }
}