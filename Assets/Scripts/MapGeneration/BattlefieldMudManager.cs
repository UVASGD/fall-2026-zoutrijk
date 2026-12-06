using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// Replaces open-field floor tiles with 1x1 mud StructureData variants around bombard craters,
/// in areas of heavy combat conflict, and in Perlin-noise chunks during rainy weather.
/// </summary>
public class BattlefieldMudManager : MonoBehaviour
{
    public static BattlefieldMudManager i;

    [Header("1x1 Mud StructureData Variants")]
    [SerializeField] private List<StructureData> mudStructures = new List<StructureData>();

    [Header("Conflict Mud Settings")]
    [SerializeField] private int conflictThresholdDry = 5;
    [SerializeField] private int conflictThresholdRain = 3;

    private readonly Dictionary<Vector2Int, int> conflictHeat = new Dictionary<Vector2Int, int>();
    private readonly HashSet<Vector2Int> muddedTiles = new HashSet<Vector2Int>();

    private static readonly Vector2Int[] CardinalAndDiagonalOffsets =
    {
        new Vector2Int(-1, 0), new Vector2Int(1, 0),
        new Vector2Int(0, -1), new Vector2Int(0, 1),
        new Vector2Int(-1, -1), new Vector2Int(1, -1),
        new Vector2Int(-1, 1), new Vector2Int(1, 1)
    };

    private void Awake()
    {
        if (i == null) i = this;
        EnsureMudStructuresLoaded();
    }

    private void OnDestroy()
    {
        if (i == this) i = null;
    }

    public void ConfigureMudStructures(List<StructureData> structures)
    {
        if (structures != null && structures.Count > 0)
        {
            mudStructures.Clear();
            foreach (StructureData s in structures)
            {
                if (s != null) mudStructures.Add(s);
            }
        }
        EnsureMudStructuresLoaded();
    }

    public void RegisterPreplacedMudTile(Vector2Int gridLocation)
    {
        muddedTiles.Add(gridLocation);
    }

    public StructureData GetRandomMudStructure()
    {
        EnsureMudStructuresLoaded();
        if (mudStructures.Count == 0) return null;
        return mudStructures[Random.Range(0, mudStructures.Count)];
    }

    /// <summary>
    /// Replaces several open-field tiles around a bombard crater with mud variants.
    /// </summary>
    public void ApplyMudAroundCrater(Vector2Int craterCenter)
    {
        if (StructurePlacer.i == null || MapManager.i == null) return;

        int placed = 0;
        for (int iOffset = 0; iOffset < CardinalAndDiagonalOffsets.Length; iOffset++)
        {
            Vector2Int neighbor = craterCenter + CardinalAndDiagonalOffsets[iOffset];
            bool isCardinal = iOffset < 4;
            float chance = isCardinal ? 0.65f : 0.40f;
            if (Random.value <= chance && TryApplyMudAt(neighbor))
            {
                placed++;
            }
        }

        if (placed == 0)
        {
            for (int iOffset = 0; iOffset < 4; iOffset++)
            {
                if (TryApplyMudAt(craterCenter + CardinalAndDiagonalOffsets[iOffset]))
                {
                    break;
                }
            }
        }
    }

    /// <summary>
    /// Accumulates combat conflict heat at a grid tile and turns open-field ground into mud
    /// once sustained fighting or casualties occur there.
    /// </summary>
    public void RecordConflictAt(Vector2Int gridLocation, int weight = 1)
    {
        if (weight <= 0 || muddedTiles.Contains(gridLocation)) return;
        if (!IsOpenFieldTile(gridLocation)) return;

        conflictHeat.TryGetValue(gridLocation, out int current);
        int updated = current + weight;
        conflictHeat[gridLocation] = updated;

        bool isRaining = BattleWeatherController.i != null
            && BattleWeatherController.i.ActiveWeather == BattleWeatherController.WeatherType.Rain;
        int threshold = isRaining ? conflictThresholdRain : conflictThresholdDry;

        if (updated >= threshold)
        {
            if (TryApplyMudAt(gridLocation) && Random.value <= 0.35f)
            {
                Vector2Int spill = gridLocation + CardinalAndDiagonalOffsets[Random.Range(0, 4)];
                TryApplyMudAt(spill);
            }
        }
    }

    public bool TryApplyMudAt(Vector2Int gridLocation)
    {
        if (muddedTiles.Contains(gridLocation)) return false;
        if (!IsOpenFieldTile(gridLocation)) return false;
        if (StructurePlacer.i == null) return false;

        StructureData mudData = GetRandomMudStructure();
        if (mudData == null) return false;

        StructurePlacer.i.PlaceStructure(mudData, new Vector3Int(gridLocation.x, gridLocation.y, 0), false, false);
        muddedTiles.Add(gridLocation);
        return true;
    }

    public static bool IsOpenFieldTile(Vector2Int gridLocation)
    {
        if (MapManager.i == null
            || !MapManager.i.TryGetOverlayTile(gridLocation, out OverlayTile tile)
            || tile == null)
        {
            return false;
        }

        if (tile.isBlocked || tile.cityCellType != ProceduralCityGenerator.CellType.Empty)
        {
            return false;
        }

        if (StructurePlacer.i != null && StructurePlacer.i.targetTilemaps != null)
        {
            Vector3Int cell = new Vector3Int(gridLocation.x, gridLocation.y, 0);
            for (int iLayer = 6; iLayer < StructurePlacer.i.targetTilemaps.Count; iLayer++)
            {
                Tilemap upperMap = StructurePlacer.i.targetTilemaps[iLayer];
                if (upperMap != null && upperMap.HasTile(cell))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private void EnsureMudStructuresLoaded()
    {
        mudStructures.RemoveAll(s => s == null);
        if (mudStructures.Count > 0) return;

        string[] resourceNames =
        {
            "StructureData/mud1_Data",
            "StructureData/mud2_Data",
            "StructureData/mud3_Data"
        };

        foreach (string resName in resourceNames)
        {
            StructureData loaded = Resources.Load<StructureData>(resName);
            if (loaded != null)
            {
                mudStructures.Add(loaded);
            }
        }
    }
}
