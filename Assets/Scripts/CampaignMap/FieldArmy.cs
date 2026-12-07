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

    public void AssignGeneral(General newGeneral)
    {
        general = General.EnsureRuntimeInstance(newGeneral);
    }
    private float remainingMovement;
    public float RemainingMovement => remainingMovement;
    public bool IsMoving { get; private set; }
    private float movementRange => ZUtilities.BASE_MOVEMENT_RANGE + (ZUtilities.DISCIPLINE_MOVEMENT_RANGE_MULTIPLIER * ZUtilities.BASE_MOVEMENT_RANGE * (general != null ? general.GetStatType(StatType.Discipline) : 0));  //movement range is derived from base range, plus 5% for each point of discipline the general has.

    [SerializeField] private string armyId;
    public string ArmyId => EnsureArmyId();
    [SerializeField] string startingRegion;
    [SerializeField] string startingOwner;
    public string StartingOwner => startingOwner;
    [SerializeField] GameObject movementRangeIndicator; //the aura that indicates remaining movement
    [Tooltip("Logic-layer pixels allowed per unit of remainingMovement.")]
    [SerializeField] private float movementPixelConstant = ZUtilities.CAMPAIGN_MOVEMENT_PIXEL_CONSTANT;

    private static Texture2D sharedAuraTexture;
    private Sprite runtimeAuraSprite;
    private TerrainSampler cachedTerrainSampler;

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
        general = General.EnsureRuntimeInstance(general);
        general?.InitializeInnateTraits();
        UpdateFactionBanner();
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
        general = General.EnsureRuntimeInstance(assignedGeneral);
        units ??= new List<CampaignUnit>();

        if (owner != null && !owner.fieldArmies.Contains(this))
        {
            owner.fieldArmies.Add(this);
        }

        general?.InitializeInnateTraits();
        UpdateFactionBanner();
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
        if (movementRangeIndicator == null) return;
        movementRangeIndicator.SetActive(selected);
        if (selected)
        {
            RefreshMovementIndicator();
        }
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
        if (highlightedRegion == null)
        {
            return false; //null check on highlightedRegion prevents movement onto the sea.
        }

        TerrainSampler sampler = ResolveTerrainSampler();
        if (sampler != null && sampler.EnsureLogicGridCached())
        {
            float pixelConst = Mathf.Max(0.001f, movementPixelConstant);
            float maxPixelBudget = remainingMovement * pixelConst;
            List<Vector2> waypoints = sampler.FindCampaignPath(transform.position, targetPos, maxPixelBudget, out float pixelCostUsed);
            if (waypoints == null || waypoints.Count == 0)
            {
                if (GlobalEditorSettings.i.RichDebugLogs)
                    Debug.Log($"{name} cannot reach {targetPos} within {maxPixelBudget:0.#} logic pixels (water/bridge or range blocked).");
                return false;
            }

            StartCoroutine(MoveArmyWaypointsRoutine(waypoints, onArrived));
            remainingMovement = Mathf.Max(0f, remainingMovement - (pixelCostUsed / pixelConst));
            if (movementRangeIndicator != null) movementRangeIndicator.SetActive(false);
            return true;
        }

        // Fallback if no TerrainSampler is present
        float distance = Vector2.Distance(targetPos, transform.position);
        if (distance > remainingMovement)
        {
            if(GlobalEditorSettings.i.RichDebugLogs) Debug.Log($"{name} does not have {distance} movement range, it only has {remainingMovement}.");
            return false;
        }

        StartCoroutine(MoveArmyRoutine(targetPos, onArrived));
        remainingMovement -= distance;
        if (movementRangeIndicator != null) movementRangeIndicator.SetActive(false);

        return true;
    }

    /// <summary>
    /// Moves an army toward targetPos up to its remaining movement range.
    /// Invokes onArrived only if the army actually reaches targetPos this turn.
    /// </summary>
    public bool MoveArmyToward(Region targetRegion, Vector2 targetPos, Action onArrived = null)
    {
        if (remainingMovement <= 0.01f)
        {
            return false;
        }

        if (targetRegion != null)
        {
            UpdateCurrentRegion(targetRegion);
        }

        TerrainSampler sampler = ResolveTerrainSampler();
        if (sampler != null && sampler.EnsureLogicGridCached())
        {
            float pixelConst = Mathf.Max(0.001f, movementPixelConstant);
            float maxPixelBudget = remainingMovement * pixelConst;
            List<Vector2> waypoints = sampler.FindCampaignPathToward(transform.position, targetPos, maxPixelBudget, out float pixelCostUsed, out bool reachedTarget);
            if (waypoints == null || waypoints.Count == 0)
            {
                return false;
            }

            StartCoroutine(MoveArmyWaypointsRoutine(waypoints, reachedTarget ? onArrived : null));
            remainingMovement = Mathf.Max(0f, remainingMovement - (pixelCostUsed / pixelConst));
            if (movementRangeIndicator != null) movementRangeIndicator.SetActive(false);
            return true;
        }

        float distance = Vector2.Distance(targetPos, transform.position);
        if (distance <= remainingMovement)
        {
            StartCoroutine(MoveArmyRoutine(targetPos, onArrived));
            remainingMovement = Mathf.Max(0f, remainingMovement - distance);
        }
        else
        {
            Vector2 partialTarget = Vector2.MoveTowards(transform.position, targetPos, remainingMovement);
            StartCoroutine(MoveArmyRoutine(partialTarget, null));
            remainingMovement = 0f;
        }

        if (movementRangeIndicator != null) movementRangeIndicator.SetActive(false);
        return true;
    }

    /// <summary>
    /// Moves the army away during a campaign retreat, temporarily providing enough
    /// movement budget to disengage if the army has already spent its movement this turn.
    /// </summary>
    public bool TryRetreatMove(Region targetRegion, Vector2 targetPos, float minimumRetreatDistance)
    {
        bool wasIndicatorActive = movementRangeIndicator != null && movementRangeIndicator.activeSelf;
        bool usedEmergencyMovement = remainingMovement < minimumRetreatDistance;
        if (usedEmergencyMovement)
        {
            remainingMovement = minimumRetreatDistance;
        }

        bool moved = MoveArmyToward(targetRegion, targetPos);
        if (usedEmergencyMovement)
        {
            remainingMovement = 0f;
        }

        if (wasIndicatorActive && movementRangeIndicator != null)
        {
            movementRangeIndicator.SetActive(true);
        }
        RefreshMovementIndicator();

        return moved;
    }

    private IEnumerator MoveArmyWaypointsRoutine(List<Vector2> waypoints, Action onArrived)
    {
        IsMoving = true;
        if (waypoints == null || waypoints.Count == 0)
        {
            IsMoving = false;
            onArrived?.Invoke();
            yield break;
        }

        List<Vector2> points = new List<Vector2>(waypoints.Count + 1) { transform.position };
        points.AddRange(waypoints);

        float totalLength = 0f;
        for (int i = 0; i < points.Count - 1; i++)
        {
            totalLength += Vector2.Distance(points[i], points[i + 1]);
        }

        if (totalLength <= 0.0001f)
        {
            Vector2 endPoint = points[points.Count - 1];
            transform.position = new Vector3(endPoint.x, endPoint.y, transform.position.z);
            IsMoving = false;
            onArrived?.Invoke();
            yield break;
        }

        float preservedZ = transform.position.z;
        float elapsed = 0f;
        while (elapsed < 1f)
        {
            elapsed += Time.deltaTime;
            float targetDist = Mathf.Clamp01(elapsed) * totalLength;
            float accum = 0f;

            for (int i = 0; i < points.Count - 1; i++)
            {
                float segLen = Vector2.Distance(points[i], points[i + 1]);
                if (accum + segLen >= targetDist || i == points.Count - 2)
                {
                    float t = segLen > 0.0001f ? (targetDist - accum) / segLen : 1f;
                    Vector2 lerped = Vector2.Lerp(points[i], points[i + 1], Mathf.Clamp01(t));
                    transform.position = new Vector3(lerped.x, lerped.y, preservedZ);
                    break;
                }
                accum += segLen;
            }
            yield return null;
        }

        Vector2 finalPoint = points[points.Count - 1];
        transform.position = new Vector3(finalPoint.x, finalPoint.y, preservedZ);
        IsMoving = false;
        if (CampaignMapManager.i != null && CampaignMapManager.i.selectedArmy == this)
        {
            OnUnitSelected(true);
        }
        onArrived?.Invoke();
    }

    private IEnumerator MoveArmyRoutine(Vector2 targetPos, Action onArrived)
    {
        IsMoving = true;
        Vector2 startingPosition = transform.position;
        float preservedZ = transform.position.z;
        float elapsed = 0f;

        while (elapsed < 1f)
        {
            elapsed += Time.deltaTime;
            Vector2 lerped = Vector2.Lerp(startingPosition, targetPos, Mathf.Clamp01(elapsed));
            transform.position = new Vector3(lerped.x, lerped.y, preservedZ);
            yield return null;
        }

        transform.position = new Vector3(targetPos.x, targetPos.y, preservedZ);
        IsMoving = false;
        if (CampaignMapManager.i != null && CampaignMapManager.i.selectedArmy == this)
        {
            OnUnitSelected(true);
        }
        onArrived?.Invoke();
    }

    /// <summary>
    /// Refreshes the movement indicator aura as a dynamic polygon sprite reflecting logic-layer obstacles and bridges.
    /// </summary>
    public void RefreshMovementIndicator()
    {
        if (movementRangeIndicator == null) return;

        TerrainSampler sampler = ResolveTerrainSampler();
        SpriteRenderer sr = movementRangeIndicator.GetComponent<SpriteRenderer>();
        if (sampler == null || !sampler.EnsureLogicGridCached() || sr == null)
        {
            float indicatorScale = remainingMovement * 2f;
            movementRangeIndicator.transform.localScale = new Vector3(indicatorScale, indicatorScale, 1f);
            return;
        }

        float pixelConst = Mathf.Max(0.001f, movementPixelConstant);
        float maxPixelBudget = Mathf.Max(0f, remainingMovement * pixelConst);
        List<TerrainSampler.ReachableSpan> spans = sampler.ComputeReachableSpans(transform.position, maxPixelBudget, out float maxWorldRadius);

        if (spans.Count == 0)
        {
            movementRangeIndicator.transform.localScale = Vector3.zero;
            return;
        }

        // Cap spans to stay well within Unity Sprite.OverrideGeometry's 65535 ushort vertex limit
        int maxSpans = Mathf.Min(spans.Count, 15000);
        Vector2[] vertices = new Vector2[maxSpans * 4];
        ushort[] triangles = new ushort[maxSpans * 6];

        float diameter = Mathf.Max(0.5f, maxWorldRadius * 2f);
        float spritePpu = 2f / diameter;

        for (int i = 0; i < maxSpans; i++)
        {
            TerrainSampler.ReachableSpan span = spans[i];
            float x0 = (span.minX / diameter + 0.5f) * 2f;
            float x1 = (span.maxX / diameter + 0.5f) * 2f;
            float y0 = (span.minY / diameter + 0.5f) * 2f;
            float y1 = (span.maxY / diameter + 0.5f) * 2f;

            int v = i * 4;
            vertices[v + 0] = new Vector2(x0, y0);
            vertices[v + 1] = new Vector2(x1, y0);
            vertices[v + 2] = new Vector2(x1, y1);
            vertices[v + 3] = new Vector2(x0, y1);

            int t = i * 6;
            triangles[t + 0] = (ushort)(v + 0);
            triangles[t + 1] = (ushort)(v + 2);
            triangles[t + 2] = (ushort)(v + 1);
            triangles[t + 3] = (ushort)(v + 0);
            triangles[t + 4] = (ushort)(v + 3);
            triangles[t + 5] = (ushort)(v + 2);
        }

        if (sharedAuraTexture == null)
        {
            sharedAuraTexture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            sharedAuraTexture.hideFlags = HideFlags.DontUnloadUnusedAsset;
            for (int px = 0; px < 2; px++)
                for (int py = 0; py < 2; py++)
                    sharedAuraTexture.SetPixel(px, py, Color.white);
            sharedAuraTexture.Apply();
        }

        if (runtimeAuraSprite != null)
        {
            Destroy(runtimeAuraSprite);
        }

        runtimeAuraSprite = Sprite.Create(sharedAuraTexture, new Rect(0f, 0f, 2f, 2f), new Vector2(0.5f, 0.5f), spritePpu);
        runtimeAuraSprite.OverrideGeometry(vertices, triangles);

        sr.sprite = runtimeAuraSprite;
        movementRangeIndicator.transform.localScale = Vector3.one;
    }

    private TerrainSampler ResolveTerrainSampler()
    {
        if (cachedTerrainSampler == null)
        {
            cachedTerrainSampler = FindAnyObjectByType<TerrainSampler>();
        }
        return cachedTerrainSampler;
    }

    private void OnDestroy()
    {
        if (runtimeAuraSprite != null)
        {
            Destroy(runtimeAuraSprite);
        }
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
                    veterancy = unit.Veterancy,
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
                restoredUnit.SetVeterancy(unitData.veterancy);
                units.Add(restoredUnit);
            }
        }

        UpdateFactionBanner();
        RefreshMovementIndicator();
    }

    public void UpdateFactionBanner()
    {
        if (owner == null || owner.fBase == null || owner.fBase.FactionBanner == null)
        {
            return;
        }

        SpriteRenderer sr = GetComponent<SpriteRenderer>();
        if (sr != null)
        {
            sr.sprite = owner.fBase.FactionBanner;
        }
    }

    public void ApplySurvivingUnits(List<UnitSurvivalData> survivingUnits)
    {
        Dictionary<string, int> remainingByUnitType = BuildSurvivalMap(survivingUnits);
        ApplySurvivingUnits(remainingByUnitType);
    }

    public static Dictionary<string, int> BuildSurvivalMap(List<UnitSurvivalData> survivingUnits)
    {
        Dictionary<string, int> remainingByUnitType = new Dictionary<string, int>();
        if (survivingUnits != null)
        {
            foreach (UnitSurvivalData item in survivingUnits)
            {
                if (!string.IsNullOrEmpty(item.unitBaseAssetName) && item.survivingCount > 0)
                {
                    remainingByUnitType[item.unitBaseAssetName] = remainingByUnitType.TryGetValue(item.unitBaseAssetName, out int existing)
                        ? existing + item.survivingCount
                        : item.survivingCount;
                }
            }
        }
        return remainingByUnitType;
    }

    public void ApplySurvivingUnits(Dictionary<string, int> remainingByUnitType)
    {
        if (units == null || remainingByUnitType == null)
        {
            return;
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
    [SerializeField] private int veterancy;
    [SerializeField] private UnitBase attachedUnit; //the associated unitBase for this CampaignUnit
    public float UnitHealth => unitHealth;
    public int Veterancy => veterancy;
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

    /// <summary>
    /// Sets the unit's veterancy points (clamped to 0 or greater).
    /// </summary>
    public void SetVeterancy(int points)
    {
        veterancy = Mathf.Max(0, points);
    }

    /// <summary>
    /// Increases the unit's veterancy points by the given amount.
    /// </summary>
    public void AddVeterancy(int points)
    {
        veterancy = Mathf.Max(0, veterancy + points);
    }

    public CampaignUnit(UnitArmor startingArmor, UnitBase attachedUnit)
    {
        this.unitHealth = 1f; //constructing a unit 
        this.veterancy = 0;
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
        clone.veterancy = veterancy;
        return clone;
    }

    public float GetUnitMaintenance()
    {
        return (float)attachedUnit.UnitMaintenance * unitHealth;
    }

    /// <summary>
    /// Adds <paramref name="incoming"/> to <paramref name="unitList"/>, or merges its strength and
    /// weighted veterancy into an existing entry with the same <see cref="UnitBase"/>.
    /// </summary>
    public static void AddOrMergeUnit(List<CampaignUnit> unitList, CampaignUnit incoming)
    {
        if (unitList == null || incoming == null || incoming.UnitBase == null)
        {
            return;
        }

        for (int i = 0; i < unitList.Count; i++)
        {
            CampaignUnit existing = unitList[i];
            if (existing == null || existing.UnitBase != incoming.UnitBase)
            {
                continue;
            }

            float existingHealth = Mathf.Max(0f, existing.unitHealth);
            float incomingHealth = Mathf.Max(0f, incoming.unitHealth);
            float totalHealth = existingHealth + incomingHealth;
            if (totalHealth > 0f)
            {
                int mergedVeterancy = Mathf.RoundToInt(
                    ((existing.veterancy * existingHealth) + (incoming.veterancy * incomingHealth)) / totalHealth);
                existing.SetVeterancy(mergedVeterancy);
            }

            existing.updateUnitHealth(existingHealth + incomingHealth);
            return;
        }

        unitList.Add(incoming);
    }

    /// <summary>
    /// Consolidates any duplicate same-type <see cref="CampaignUnit"/> entries inside <paramref name="unitList"/>.
    /// </summary>
    public static void ConsolidateSameTypeUnits(List<CampaignUnit> unitList)
    {
        if (unitList == null || unitList.Count <= 1)
        {
            return;
        }

        List<CampaignUnit> merged = new List<CampaignUnit>(unitList.Count);
        for (int i = 0; i < unitList.Count; i++)
        {
            AddOrMergeUnit(merged, unitList[i]);
        }

        unitList.Clear();
        unitList.AddRange(merged);
    }
}