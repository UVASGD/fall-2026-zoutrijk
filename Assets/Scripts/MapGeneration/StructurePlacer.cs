using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// The manager responsible for placing structures and painting them onto a tilemap, the heaviest part of world generation.
/// </summary>
public class StructurePlacer : MonoBehaviour
{
    public static StructurePlacer i;

    [Header("Tilemaps")]
    [Tooltip("Place the scene tilemaps here, where index 0 is structure layer 0, etc.")]
    [SerializeField] public List<Tilemap> targetTilemaps;
    [Tooltip("Optional explicit reference to the walkable tilemap layer (defaults to targetTilemaps[3] when present).")]
    [SerializeField] private Tilemap walkableTilemap;

    //A dictionary for mapping sprites to Unity tiles quickly.
    private Dictionary<Sprite, Tile> tileCache = new Dictionary<Sprite, Tile>();

    // Optional batch buffers to flush all tilemap writes in one Tilemap.SetTiles call per layer.
    private bool isBatching;
    private readonly Dictionary<Tilemap, Dictionary<Vector3Int, TileBase>> batchBuffers =
        new Dictionary<Tilemap, Dictionary<Vector3Int, TileBase>>();

    /// <summary>
    /// Begins batching PlaceStructure and ClearWalkableTiles calls into per-Tilemap buffers.
    /// </summary>
    public void BeginBatch()
    {
        isBatching = true;
        foreach (var buffer in batchBuffers.Values)
        {
            buffer.Clear();
        }
    }

    /// <summary>
    /// Flushes all buffered tile changes to their respective Tilemaps in a single SetTiles call per layer.
    /// </summary>
    public void EndBatch()
    {
        if (!isBatching) return;
        isBatching = false;

        foreach (KeyValuePair<Tilemap, Dictionary<Vector3Int, TileBase>> entry in batchBuffers)
        {
            Tilemap tilemap = entry.Key;
            Dictionary<Vector3Int, TileBase> writes = entry.Value;
            if (tilemap == null || writes.Count == 0) continue;

            Vector3Int[] positions = new Vector3Int[writes.Count];
            TileBase[] tiles = new TileBase[writes.Count];
            int idx = 0;
            foreach (KeyValuePair<Vector3Int, TileBase> write in writes)
            {
                positions[idx] = write.Key;
                tiles[idx] = write.Value;
                idx++;
            }

            tilemap.SetTiles(positions, tiles);
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                UnityEditor.EditorUtility.SetDirty(tilemap);
            }
#endif
            writes.Clear();
        }
    }

    /// <summary>
    /// Places a baked structure onto a scene's tilemaps.
    /// </summary>
    /// <param name="structure">The StructureData that is to be converted onto the tilemap</param>
    /// <param name="origin">The point that is assigned to the StructureData's (0,0) position.</param>
    public void PlaceStructure(StructureData structure, Vector3Int origin)
    {
        PlaceStructure(structure, origin, false);
    }

    /// <summary>
    /// Places a baked structure onto a scene's tilemaps, optionally clearing the walkable layer underneath its footprint.
    /// </summary>
    public void PlaceStructure(StructureData structure, Vector3Int origin, bool clearWalkableLayer)
    {
        //quick null check before things get messy
        if (structure == null)
        {
            Debug.LogWarning("Structure data is null!");
            return;
        }

        //warning if the data has more layers than the scene
        if (targetTilemaps.Count < structure.layers.Count)
        {
            Debug.LogWarning("Top layers of structure are cut off due to scene not containing as many");
        }

        int layerCount = Mathf.Min(structure.layers.Count, targetTilemaps.Count);

        for (int i = 0; i < layerCount; i++)
        {
            Tilemap currentMap = targetTilemaps[i];

            LayerData layerData = structure.layers[i];

            // Iterate over the X axis (Columns)
            for (int x = 0; x < layerData.columns.Count; x++)
            {
                ColumnData columnData = layerData.columns[x];

                // Iterate over the Y axis (Rows)
                for (int y = 0; y < columnData.rows.Count; y++)
                {
                    int paletteIndex = columnData.rows[y];

                    // -1 means there is no tile painted at this local coordinate
                    if (paletteIndex != -1)
                    {
                        Sprite sprite = structure.tilePalette[paletteIndex];
                        Tile tileToPlace = GetOrCreateTile(sprite);

                        // Calculate absolute world grid position
                        Vector3Int targetPos = new Vector3Int(origin.x + x, origin.y + y, 0);

                        if (isBatching)
                        {
                            GetBatchBuffer(currentMap)[targetPos] = tileToPlace;
                        }
                        else
                        {
                            currentMap.SetTile(targetPos, tileToPlace);
                        }
                    }
                }
            }

#if UNITY_EDITOR
            if (!isBatching && !Application.isPlaying)
            {
                //marking dirty so ctrl+z can be used to undo progress
                UnityEditor.EditorUtility.SetDirty(currentMap);
            }
#endif
        }

        if (clearWalkableLayer)
        {
            int w = Mathf.Max(1, Mathf.RoundToInt(structure.footprint.x));
            int h = Mathf.Max(1, Mathf.RoundToInt(structure.footprint.y));
            ClearWalkableTiles(origin, w, h);
        }
    }

    /// <summary>
    /// Removes tiles from the walkable layer within the given rectangular footprint.
    /// </summary>
    public void ClearWalkableTiles(Vector3Int origin, int width, int height)
    {
        Tilemap walkable = ResolveWalkableTilemap();
        if (walkable == null) return;

        if (isBatching)
        {
            Dictionary<Vector3Int, TileBase> buffer = GetBatchBuffer(walkable);
            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < height; y++)
                {
                    buffer[new Vector3Int(origin.x + x, origin.y + y, 0)] = null;
                }
            }
            return;
        }

        for (int x = 0; x < width; x++)
        {
            for (int y = 0; y < height; y++)
            {
                walkable.SetTile(new Vector3Int(origin.x + x, origin.y + y, 0), null);
            }
        }

#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            UnityEditor.EditorUtility.SetDirty(walkable);
        }
#endif
    }

    private Dictionary<Vector3Int, TileBase> GetBatchBuffer(Tilemap tilemap)
    {
        if (!batchBuffers.TryGetValue(tilemap, out Dictionary<Vector3Int, TileBase> buffer))
        {
            buffer = new Dictionary<Vector3Int, TileBase>();
            batchBuffers[tilemap] = buffer;
        }
        return buffer;
    }

    private Tilemap ResolveWalkableTilemap()
    {
        if (walkableTilemap != null) return walkableTilemap;
        if (MapManager.i != null && MapManager.i.WalkableMap != null) return MapManager.i.WalkableMap;
        if (targetTilemaps != null && targetTilemaps.Count > 3) return targetTilemaps[3];
        return null;
    }

    /// <summary>
    /// retrieves a cached tile based on a sprite, or creates one if it doesn't exist yet.
    /// </summary>
    private Tile GetOrCreateTile(Sprite sprite)
    {
        if (sprite == null) return null;

        // If we've already generated a tile for this sprite, return it instantly
        if (tileCache.TryGetValue(sprite, out Tile existingTile))
        {
            return existingTile;
        }

        // Or create a new lightweight tile in memory
        Tile newTile = ScriptableObject.CreateInstance<Tile>();
        newTile.sprite = sprite;

        tileCache.Add(sprite, newTile);

        return newTile;
    }

    [Header("Testing")]
    [SerializeField] StructureData testStructure;
    [SerializeField] Vector3Int testOrigin;

    /// <summary>
    /// A test function in the inspector to place a structure
    /// </summary>
    [ContextMenu("Test Place Structure")]
    private void TestPlacement()
    {
        PlaceStructure(testStructure, testOrigin);
    }
    
    [ContextMenu("Clear All Layers")]
    public void ClearTestTilemaps()
    {
        if (targetTilemaps == null || targetTilemaps.Count == 0)
        {
            Debug.LogWarning("No target tilemaps assigned to clear.");
            return;
        }

        foreach (Tilemap tilemap in targetTilemaps)
        {
            if (tilemap == null)
            {
                continue;
            }

            tilemap.ClearAllTiles();

#if UNITY_EDITOR
            UnityEditor.EditorUtility.SetDirty(tilemap);
#endif
        }
    }
    void Awake()
    {
        if (i == null) i = this;
        else
        {
            this.enabled = false; //disable this component if another one already exists.
            Debug.LogWarning("Duplicate StructurePlacer instance found. Please delete the second StructurePlacer, developer!");
        }
    }
}