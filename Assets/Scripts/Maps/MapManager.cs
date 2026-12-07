using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

public class MapManager : MonoBehaviour
{
    public static MapManager i;

    [SerializeField] public Dictionary<Vector2Int, OverlayTile> map;
    public OverlayTile overlayTilePrefab;
    public GameObject overlayParent;

    [SerializeField] Tilemap walkableMap;
    [SerializeField] Tilemap groundMap;
    public Tilemap WalkableMap => walkableMap;
    public Tilemap GroundMap
    {
        get
        {
            if (groundMap != null) return groundMap;
            StructurePlacer placer = FindAnyObjectByType<StructurePlacer>();
            if (placer != null && placer.targetTilemaps != null && placer.targetTilemaps.Count > 0)
            {
                groundMap = placer.targetTilemaps[0];
            }
            return groundMap;
        }
    }

    public void SetGroundTile(Vector2Int gridLocation, TileBase tile)
    {
        if (tile == null) return;
        Tilemap targetMap = GroundMap != null ? GroundMap : walkableMap;
        if (targetMap == null) return;

        targetMap.SetTile(new Vector3Int(gridLocation.x, gridLocation.y, 0), tile);
    }

    [SerializeField] GameObject pathArrowHead;
    [SerializeField] Transform arrowParent;
    [SerializeField] Color pathLineColor = new Color(0.2f, 0.85f, 1f, 1f);
    [SerializeField] float pathLineWidth = 0.2f;
    [SerializeField] string pathLineSortingLayer = "Default";

    private readonly List<OverlayTile> losIndicatorTiles = new List<OverlayTile>();

    void Awake()
    {
        if (i == null) i = this;
    }

    void Start()
    {
        BoundsInt bounds = walkableMap.cellBounds;
        int capacity = Mathf.Max(16, bounds.size.x * bounds.size.y);
        map = new Dictionary<Vector2Int, OverlayTile>(capacity);

        TileBase[] allTiles = walkableMap.GetTilesBlock(bounds);
        Grid layoutGrid = walkableMap.layoutGrid;
        Transform parentTransform = overlayParent != null ? overlayParent.transform : null;
        int floorHighlightLayerId = SortingLayer.NameToID("Floor Highlight");

        int sizeX = bounds.size.x;
        int sizeY = bounds.size.y;
        int sizeZ = bounds.size.z;

        // Loop through all tiles using the bulk GetTilesBlock array
        for (int z = 0; z < sizeZ; z++)
        {
            int zOffset = z * sizeX * sizeY;
            for (int y = 0; y < sizeY; y++)
            {
                int rowOffset = zOffset + y * sizeX;
                int worldY = bounds.min.y + y;
                for (int x = 0; x < sizeX; x++)
                {
                    if (allTiles[rowOffset + x] == null) continue;

                    int worldX = bounds.min.x + x;
                    var tileKey = new Vector2Int(worldX, worldY);
                    if (map.ContainsKey(tileKey)) continue;

                    var tileLocation = new Vector3Int(worldX, worldY, bounds.min.z + z);
                    var cellWorldPosition = layoutGrid.GetCellCenterWorld(tileLocation);
                    var overlayTile = Instantiate(
                        overlayTilePrefab,
                        new Vector3(cellWorldPosition.x, cellWorldPosition.y - 0.125f, cellWorldPosition.z),
                        Quaternion.identity,
                        parentTransform);
                    overlayTile.InitializeOverlay(tileKey, floorHighlightLayerId);

                    map.Add(tileKey, overlayTile);
                }
            }
        }

        ProceduralCityGenerator cityGenerator = FindAnyObjectByType<ProceduralCityGenerator>();
        if (cityGenerator != null)
        {
            cityGenerator.ApplyTacticalTileData(this);
        }

        RebuildAccessibilityRegions();
    }

    public bool HasAccessibilityRegions { get; private set; }

    private static readonly Vector2Int[] AccessibilityDirections =
    {
        new Vector2Int(0, 1),
        new Vector2Int(1, 1),
        new Vector2Int(1, 0),
        new Vector2Int(1, -1),
        new Vector2Int(0, -1),
        new Vector2Int(-1, -1),
        new Vector2Int(-1, 0),
        new Vector2Int(-1, 1)
    };

    /// <summary>
    /// Flood-fills non-blocked tiles into connected components so PathFinder can reject
    /// walled-off or unreachable destinations in O(1) without exhausting the node budget.
    /// </summary>
    public void RebuildAccessibilityRegions()
    {
        if (map == null || map.Count == 0)
        {
            HasAccessibilityRegions = false;
            return;
        }

        foreach (OverlayTile tile in map.Values)
        {
            if (tile != null)
            {
                tile.accessibilityRegionId = 0;
            }
        }

        int currentRegionId = 1;
        Queue<OverlayTile> bfsQueue = new Queue<OverlayTile>();

        foreach (OverlayTile seed in map.Values)
        {
            if (seed == null || seed.isBlocked || seed.accessibilityRegionId != 0)
            {
                continue;
            }

            seed.accessibilityRegionId = currentRegionId;
            bfsQueue.Enqueue(seed);

            while (bfsQueue.Count > 0)
            {
                OverlayTile current = bfsQueue.Dequeue();
                for (int d = 0; d < AccessibilityDirections.Length; d++)
                {
                    if (!map.TryGetValue(current.gridLocation + AccessibilityDirections[d], out OverlayTile neighbor)
                        || neighbor == null
                        || neighbor.isBlocked
                        || neighbor.accessibilityRegionId != 0)
                    {
                        continue;
                    }

                    neighbor.accessibilityRegionId = currentRegionId;
                    bfsQueue.Enqueue(neighbor);
                }
            }

            currentRegionId++;
        }

        HasAccessibilityRegions = true;
    }

    public bool IsTileAccessibleFrom(OverlayTile source, OverlayTile target)
    {
        if (!HasAccessibilityRegions)
        {
            return true;
        }

        if (source == null || target == null)
        {
            return false;
        }

        return source.accessibilityRegionId > 0
            && source.accessibilityRegionId == target.accessibilityRegionId;
    }

    /// <summary>
    /// Destroys the rendered line segments for a pathfinding line renderer
    /// </summary>
    public void DestroyPathfindingArrows()
    {
        if (arrowParent == null)
        {
            return;
        }

        DestroyAllChildrenOfGameobject(arrowParent.gameObject);
    }

    /// <summary>
    /// Given a list of overlay tiles, computes corner points and draws a dynamic path line.
    /// </summary>
    /// <param name="tiles"></param>
    public void DrawPathfindingArrows(List<OverlayTile> tiles)
    {
        if (arrowParent == null)
        {
            return;
        }

        DestroyPathfindingArrows();
    }
    public bool TryGetOverlayTile(Vector2 tilePosition, out OverlayTile overlayTile)
    {
        overlayTile = null;

        if (map == null)
        {
            return false;
        }

        Vector2Int tileKey = new Vector2Int(Mathf.RoundToInt(tilePosition.x), Mathf.RoundToInt(tilePosition.y));
        return map.TryGetValue(tileKey, out overlayTile);
    }
    static void DestroyAllChildrenOfGameobject(GameObject go)
    {
        for(int i = go.transform.childCount - 1; i >=0; i--)
        {
            Destroy(go.transform.GetChild(i).gameObject);
        }
    }
    public bool CheckLineOfSight(OverlayTile t1, OverlayTile t2)
    {
        //checks the line of sight between two tiles, drawing a straight line and seeing if any restingObjects are in the way
        List<OverlayTile> lineTiles = BuildLineOfSightTiles(t1, t2);

        if (lineTiles.Count == 0)
        {
            return false;
        }

        return lineTiles.Count > 0 && lineTiles[lineTiles.Count - 1] == t2;
    }

    public void UpdateLOSIndicator(OverlayTile sourceTile, OverlayTile targetTile)
    {
        ClearLOSIndicator();

        List<OverlayTile> lineTiles = BuildLineOfSightTiles(sourceTile, targetTile);
        foreach (OverlayTile tile in lineTiles)
        {
            if (tile == null)
            {
                continue;
            }

            tile.ShowTile();
            losIndicatorTiles.Add(tile);
        }
    }

    void ClearLOSIndicator()
    {
        for (int i = 0; i < losIndicatorTiles.Count; i++)
        {
            if (losIndicatorTiles[i] != null)
            {
                losIndicatorTiles[i].HideTile();
            }
        }

        losIndicatorTiles.Clear();
    }

    List<OverlayTile> BuildLineOfSightTiles(OverlayTile sourceTile, OverlayTile targetTile)
    {
        List<OverlayTile> lineTiles = new List<OverlayTile>();

        if (sourceTile == null || targetTile == null || map == null)
        {
            return lineTiles;
        }

        Vector2Int start = sourceTile.gridLocation;
        Vector2Int end = targetTile.gridLocation;

        int x0 = start.x;
        int y0 = start.y;
        int x1 = end.x;
        int y1 = end.y;

        int dx = Mathf.Abs(x1 - x0);
        int sx = x0 < x1 ? 1 : -1;
        int dy = -Mathf.Abs(y1 - y0);
        int sy = y0 < y1 ? 1 : -1;
        int error = dx + dy;

        bool isFirstTile = true;

        while (true)
        {
            Vector2Int currentKey = new Vector2Int(x0, y0);

            if (map.TryGetValue(currentKey, out OverlayTile currentTile))
            {
                lineTiles.Add(currentTile);

                if (!isFirstTile && currentKey != end && (currentTile.RestingObject != null || currentTile.blocksLineOfSight))
                {
                    CursorHandler.i.UpdateCursor(CursorState.LOSX);
                    break;
                }
            }

            if (x0 == x1 && y0 == y1)
            {
                break;
            }

            int doubledError = error * 2;

            if (doubledError >= dy)
            {
                error += dy;
                x0 += sx;
            }

            if (doubledError <= dx)
            {
                error += dx;
                y0 += sy;
            }

            isFirstTile = false;
        }

        CursorHandler.i.UpdateCursor(CursorState.LOSCheck);
        return lineTiles;
    }
}