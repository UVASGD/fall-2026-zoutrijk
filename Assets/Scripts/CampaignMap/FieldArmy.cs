using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

public class FieldArmy : MonoBehaviour
{
    [SerializeField] public List<CampaignUnit> units;
    public Region currentRegion { get; private set; }
    public Region targetingRegion { get; private set; } //the region that will be attacked at the end of the turn
    public MapFaction owner { get; private set; }
    [SerializeField] private General general;
    public General General => general; //for read-only UI purposes
    private float remainingMovement;
    public float RemainingMovement => remainingMovement;
    private float movementRange => ZUtilities.BASE_MOVEMENT_RANGE + (ZUtilities.DISCIPLINE_MOVEMENT_RANGE_MULTIPLIER * ZUtilities.BASE_MOVEMENT_RANGE * (general != null ? general.GetStatType(StatType.Discipline) : 0));  //movement range is derived from base range, plus 5% for each point of discipline the general has.

    [SerializeField] private string armyId;
    public string ArmyId => EnsureArmyId();
    [SerializeField] string startingRegion;
    [SerializeField] string startingOwner;
    public string StartingOwner => startingOwner;
    [SerializeField] GameObject movementRangeIndicator; //the aura that indicates remaining movement

    private string EnsureArmyId()
    {
        if (string.IsNullOrEmpty(armyId))
        {
            armyId = gameObject.name;
        }
        return armyId;
    }
    /// <summary>
    /// updates the current region the unit is in.
    /// </summary>
    /// <param name="newRegion"></param>
    public void UpdateCurrentRegion(Region newRegion)
    {
        currentRegion = newRegion;
    }

    /// <summary>
    /// sums up the individual maintenance costs of every unit in the army.
    /// </summary>
    /// <returns></returns>
    public float GetUnitMaintenance()
    {
        float totalMaintenance = 0f;

        foreach (var unit in units)
        {
            totalMaintenance += unit.GetUnitMaintenance();
        }

        return totalMaintenance;
    }

    /// <summary>
    /// Sets up a fieldarmy for use after its creation in a city.
    /// </summary>
    /// <param name="owner"></param>
    public void InitializeArmy()
    {
        EnsureArmyId();
        this.owner = CampaignMapManager.i.getFactionByCode(startingOwner);
        if (this.owner != null && !this.owner.fieldArmies.Contains(this))
        {
            this.owner.fieldArmies.Add(this);
        }
        this.currentRegion = CampaignMapManager.i.getRegionByCode(startingRegion);
        OnTurnStart();
    }

    /// <summary>
    /// Initializes a FieldArmy spawned at runtime (for example, when deploying a city's garrison).
    /// </summary>
    public void InitializeSpawnedArmy(MapFaction ownerFaction, Region region, string newArmyId, General assignedGeneral = null)
    {
        armyId = string.IsNullOrEmpty(newArmyId) ? System.Guid.NewGuid().ToString("N") : newArmyId;
        owner = ownerFaction;
        startingOwner = ownerFaction != null && ownerFaction.fBase != null ? ownerFaction.fBase.FactionTag : string.Empty;
        currentRegion = region;
        startingRegion = region != null ? region.RegionCode : string.Empty;
        general = assignedGeneral;
        units ??= new List<CampaignUnit>();

        if (owner != null && !owner.fieldArmies.Contains(this))
        {
            owner.fieldArmies.Add(this);
        }

        OnTurnStart();
    }

    /// <summary>
    /// Function called on every army when the turn is started.
    /// </summary>
    public void OnTurnStart()
    {
        remainingMovement = movementRange; //reset movement range
        RefreshMovementIndicator();
    }

    /// <summary>
    /// Called when a unit is selected in CampaignMapManager.cs
    /// </summary>
    public void OnUnitSelected(bool selected)
    {
        movementRangeIndicator.SetActive(selected);
        RefreshMovementIndicator();
    }

    /// <summary>
    /// Move an army to a position on the map. Returns false if the movement could not be completed.
    /// </summary>
    /// <param name="targetPos"></param>
    public bool MoveArmy(Region highlightedRegion, Vector2 targetPos)
    {
        return MoveArmy(highlightedRegion, targetPos, null);
    }

    public bool MoveArmy(Region highlightedRegion, Vector2 targetPos, Action onArrived)
    {
        //first check if the position is too far away
        float distance = Vector2.Distance(targetPos, transform.position);
        if (distance > remainingMovement || highlightedRegion == null)
        {
            if(GlobalEditorSettings.i.RichDebugLogs) Debug.Log($"{name} does not have {distance} movement range, it only has {remainingMovement}.");
            return false; //null check on highlightedRegion prevents movement onto the sea. 
        }

        StartCoroutine(MoveArmyRoutine(targetPos, onArrived));
        remainingMovement -= distance;
        movementRangeIndicator.SetActive(false);

        return true;
    }

    private IEnumerator MoveArmyRoutine(Vector2 targetPos, Action onArrived)
    {
        Vector2 startingPosition = transform.position;
        float elapsed = 0f;

        while (elapsed < 1f)
        {
            elapsed += Time.deltaTime;
            transform.position = Vector2.Lerp(startingPosition, targetPos, Mathf.Clamp01(elapsed));
            yield return null;
        }

        transform.position = targetPos;
        onArrived?.Invoke();
    }

    /// <summary>
    /// Refreshes the movement indicator aura according to the remaining Unit movement.
    /// </summary>
    public void RefreshMovementIndicator()
    {
        float indicatorScale = remainingMovement * 2; //because of a circle's radius
        movementRangeIndicator.transform.localScale = new Vector3(indicatorScale, indicatorScale, 1f);
    }

    public ArmySaveData CaptureSaveData()
    {
        ArmySaveData data = new ArmySaveData
        {
            armyId = EnsureArmyId(),
            ownerFactionTag = owner != null && owner.fBase != null ? owner.fBase.FactionTag : startingOwner,
            currentRegionCode = currentRegion != null ? currentRegion.RegionCode : startingRegion,
            generalAssetName = general != null ? general.name : string.Empty,
            posX = transform.position.x,
            posY = transform.position.y,
            remainingMovement = remainingMovement,
            units = new List<CampaignUnitSaveData>()
        };

        if (units != null)
        {
            foreach (CampaignUnit unit in units)
            {
                if (unit == null || unit.UnitBase == null)
                {
                    continue;
                }

                data.units.Add(new CampaignUnitSaveData
                {
                    unitBaseAssetName = unit.UnitBase.name,
                    unitHealth = unit.UnitHealth,
                    plating = unit.Armor != null ? unit.Armor.plating : 0,
                    padding = unit.Armor != null ? unit.Armor.padding : 0,
                    mail = unit.Armor != null ? unit.Armor.mail : 0
                });
            }
        }

        return data;
    }

    public void ApplySaveData(ArmySaveData data)
    {
        if (data == null)
        {
            return;
        }

        armyId = data.armyId;
        if (!string.IsNullOrEmpty(data.ownerFactionTag))
        {
            owner = CampaignMapManager.i.getFactionByCode(data.ownerFactionTag);
            startingOwner = data.ownerFactionTag;
            if (owner != null && !owner.fieldArmies.Contains(this))
            {
                owner.fieldArmies.Add(this);
            }
        }

        if (!string.IsNullOrEmpty(data.currentRegionCode))
        {
            currentRegion = CampaignMapManager.i.getRegionByCode(data.currentRegionCode);
        }

        if (!string.IsNullOrEmpty(data.generalAssetName))
        {
            General loadedGeneral = GeneralDB.GetObjectByName(data.generalAssetName);
            if (loadedGeneral != null)
            {
                general = loadedGeneral;
            }
        }

        transform.position = new Vector3(data.posX, data.posY, transform.position.z);
        remainingMovement = data.remainingMovement;

        units ??= new List<CampaignUnit>();
        units.Clear();
        if (data.units != null)
        {
            foreach (CampaignUnitSaveData unitData in data.units)
            {
                UnitBase unitBase = UnitDB.GetObjectByName(unitData.unitBaseAssetName);
                if (unitBase == null)
                {
                    continue;
                }

                UnitArmor armor = new UnitArmor(unitData.plating, unitData.padding, unitData.mail);
                CampaignUnit restoredUnit = new CampaignUnit(armor, unitBase);
                restoredUnit.updateUnitHealth(unitData.unitHealth);
                units.Add(restoredUnit);
            }
        }

        RefreshMovementIndicator();
    }

    public void ApplySurvivingUnits(List<UnitSurvivalData> survivingUnits)
    {
        if (units == null)
        {
            return;
        }

        Dictionary<string, int> remainingByUnitType = new Dictionary<string, int>();
        if (survivingUnits != null)
        {
            foreach (UnitSurvivalData item in survivingUnits)
            {
                if (!string.IsNullOrEmpty(item.unitBaseAssetName) && item.survivingCount > 0)
                {
                    remainingByUnitType[item.unitBaseAssetName] = item.survivingCount;
                }
            }
        }

        List<CampaignUnit> updatedUnits = new List<CampaignUnit>();
        foreach (CampaignUnit unit in units)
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
                updatedUnits.Add(unit);
            }
            else
            {
                remainingByUnitType[assetName] = remaining - 1;
                updatedUnits.Add(unit);
            }
        }

        units = updatedUnits;
    }
}


/// <summary>
/// stores the details of a single unit in an army for use on the campaign map
/// </summary>
[Serializable]
public class CampaignUnit
{
    [SerializeField] private UnitArmor armor;
    [SerializeField] private float unitHealth; //health of the unit after various battles
    [SerializeField] private UnitBase attachedUnit; //the associated unitBase for this CampaignUnit
    public float UnitHealth => unitHealth;
    public UnitBase UnitBase => attachedUnit;
    public UnitArmor Armor => armor;

    /// <summary>
    /// setter for the unit's armor.
    /// </summary>
    /// <param name="armor"></param>
    public void updateArmor(UnitArmor armor)
    {
        this.armor = armor;
    }

    /// <summary>
    /// setter for the new unit's health (percentage from 0 -> 1)
    /// </summary>
    /// <param name="newHealth"></param>
    public void updateUnitHealth(float newHealth)
    {
        this.unitHealth = newHealth;
    }

    public CampaignUnit(UnitArmor startingArmor, UnitBase attachedUnit)
    {
        this.unitHealth = 1f; //constructing a unit 
        this.armor = startingArmor;
        this.attachedUnit = attachedUnit;
    }

    public CampaignUnit DeepClone()
    {
        UnitArmor clonedArmor = armor == null
            ? null
            : new UnitArmor(armor.plating, armor.padding, armor.mail);
        CampaignUnit clone = new CampaignUnit(clonedArmor, attachedUnit);
        clone.unitHealth = unitHealth;
        return clone;
    }

    public float GetUnitMaintenance()
    {
        return (float)attachedUnit.UnitMaintenance * unitHealth;
    }
}