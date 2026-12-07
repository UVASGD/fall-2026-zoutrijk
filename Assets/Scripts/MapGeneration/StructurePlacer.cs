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

    [Header("Layer Height Shading")]
    [Tooltip("Applies subtle luminance stepping across -3..-1 (darker) and +1..+10 (brighter) layers.")]
    [SerializeField] private bool enableLayerHeightShading = true;
    [Range(0f, 0.15f)] [SerializeField] private float recessedLayerDarkenPerStep = 0.06f;
    [Range(0f, 0.08f)] [SerializeField] private float elevatedLayerBrightenPerStep = 0.02f;
    [Range(0f, 0.25f)] [SerializeField] private float maxElevationBrighten = 0.12f;

    //A dictionary for mapping (sprite, tint) pairs to Unity tiles quickly.
    private readonly Dictionary<(Sprite, Color32), Tile> tileCache = new Dictionary<(Sprite, Color32), Tile>();
    private Tile cachedGrassTile;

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
        PlaceStructure(structure, origin, false, false);
    }

    /// <summary>
    /// Places a grass tile on both the walkable Floor Layer (index 3) and the +1 ground surface layer (index 4)
    /// so destroyed wall/gate tiles never expose a sunken void.
    /// </summary>
    public void SetWalkableGrassAt(Vector2Int gridPos)
    {
        if (targetTilemaps == null || targetTilemaps.Count == 0)
        {
            return;
        }

        Tilemap resolvedWalkable = walkableTilemap != null
            ? walkableTilemap
            : (targetTilemaps.Count > 3 ? targetTilemaps[3] : targetTilemaps[0]);
        Tilemap surfaceLayer = targetTilemaps.Count > 4 ? targetTilemaps[4] : null;
        if (resolvedWalkable == null && surfaceLayer == null)
        {
            return;
        }

        if (cachedGrassTile == null)
        {
            StructureData grassData = Resources.Load<StructureData>("StructureData/grasshighres_Data");
            if (grassData == null)
            {
                grassData = Resources.Load<StructureData>("StructureData/TerrainElements/Grass_Data");
            }
            if (grassData == null)
            {
                grassData = Resources.Load<StructureData>("StructureData/WalkableGrass_Data");
            }

            Sprite grassSprite = null;
            if (grassData != null && grassData.tilePalette != null && grassData.tilePalette.Count > 0)
            {
                grassSprite = grassData.tilePalette[0];
            }

            if (grassSprite != null)
            {
                cachedGrassTile = GetOrCreateTile(grassSprite, Color.white);
            }
        }

        if (cachedGrassTile == null)
        {
            return;
        }

        Vector3Int cell = new Vector3Int(gridPos.x, gridPos.y, 0);
        Tilemap floorLayer = targetTilemaps.Count > 3 ? targetTilemaps[3] : null;
        if (isBatching)
        {
            if (resolvedWalkable != null) GetBatchBuffer(resolvedWalkable)[cell] = cachedGrassTile;
            if (floorLayer != null && floorLayer != resolvedWalkable) GetBatchBuffer(floorLayer)[cell] = cachedGrassTile;
            if (surfaceLayer != null) GetBatchBuffer(surfaceLayer)[cell] = cachedGrassTile;
        }
        else
        {
            if (resolvedWalkable != null) resolvedWalkable.SetTile(cell, cachedGrassTile);
            if (floorLayer != null && floorLayer != resolvedWalkable) floorLayer.SetTile(cell, cachedGrassTile);
            if (surfaceLayer != null) surfaceLayer.SetTile(cell, cachedGrassTile);
        }
    }

    /// <summary>
    /// Clears painted structure tiles at a single grid cell across all elevated layers (+1..+N),
    /// preserving recessed base layers (-3..-1) and the walkable Floor Layer.
    /// </summary>
    public void ClearStructureTilesAt(Vector2Int gridPos)
    {
        if (targetTilemaps == null || targetTilemaps.Count <= 4)
        {
            return;
        }

        Tilemap resolvedWalkable = walkableTilemap != null
            ? walkableTilemap
            : (targetTilemaps.Count > 3 ? targetTilemaps[3] : null);

        // Clear any projected wall shadow on FloorDecal (layer 2) at this cell.
        if (targetTilemaps.Count > 2 && targetTilemaps[2] != null && targetTilemaps[2] != resolvedWalkable)
        {
            targetTilemaps[2].SetTile(new Vector3Int(gridPos.x, gridPos.y, 0), null);
        }

        for (int i = 4; i < targetTilemaps.Count; i++)
        {
            Tilemap currentMap = targetTilemaps[i];
            if (currentMap == null || currentMap == resolvedWalkable)
            {
                continue;
            }

            currentMap.SetTile(new Vector3Int(gridPos.x, gridPos.y, 0), null);

            if (i <= 4)
            {
                continue;
            }

            int heightStep = i - 3;
            int diagFloor = heightStep / 2;
            int diagCeil = (heightStep + 1) / 2;
            if (diagFloor > 0)
            {
                currentMap.SetTile(new Vector3Int(gridPos.x + diagFloor, gridPos.y + diagFloor, 0), null);
            }
            if (diagCeil > diagFloor)
            {
                currentMap.SetTile(new Vector3Int(gridPos.x + diagCeil, gridPos.y + diagCeil, 0), null);
            }
        }
    }

    /// <summary>
    /// Clears tiles previously painted by a StructureData at the given origin across targetTilemaps.
    /// </summary>
    public void ClearStructureFootprint(StructureData structure, Vector3Int origin)
    {
        if (structure == null || targetTilemaps == null)
        {
            return;
        }

        int layerCount = Mathf.Min(structure.layers.Count, targetTilemaps.Count);
        for (int i = 0; i < layerCount; i++)
        {
            Tilemap currentMap = targetTilemaps[i];
            if (currentMap == null) continue;

            LayerData layerData = structure.layers[i];
            for (int x = 0; x < layerData.columns.Count; x++)
            {
                ColumnData columnData = layerData.columns[x];
                for (int y = 0; y < columnData.rows.Count; y++)
                {
                    if (columnData.rows[y] != -1)
                    {
                        currentMap.SetTile(new Vector3Int(origin.x + x, origin.y + y, 0), null);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Places a baked structure onto a scene's tilemaps, optionally clearing or populating the walkable layer underneath its footprint.
    /// </summary>
    public void PlaceStructure(StructureData structure, Vector3Int origin, bool clearWalkableLayer, bool populateWalkableLayer = false)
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
            if (currentMap == null) continue;

            Color layerTint = GetLayerHeightTint(currentMap);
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
                        Tile tileToPlace = GetOrCreateTile(sprite, layerTint);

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
        else if (populateWalkableLayer)
        {
            PopulateWalkableTiles(structure, origin);
        }
    }

    /// <summary>
    /// Ensures every cell in the structure's footprint has a tile on the walkable layer,
    /// using the structure's walkable/floor sprite if layer 3 was left blank.
    /// </summary>
    public void PopulateWalkableTiles(StructureData structure, Vector3Int origin)
    {
        Tilemap walkable = ResolveWalkableTilemap();
        if (walkable == null || structure == null) return;

        int w = Mathf.Max(1, Mathf.RoundToInt(structure.footprint.x));
        int h = Mathf.Max(1, Mathf.RoundToInt(structure.footprint.y));

        Sprite fallbackSprite = null;
        if (structure.tilePalette != null)
        {
            foreach (Sprite s in structure.tilePalette)
            {
                if (s != null)
                {
                    fallbackSprite = s;
                    break;
                }
            }
        }

        for (int x = 0; x < w; x++)
        {
            for (int y = 0; y < h; y++)
            {
                Vector3Int targetPos = new Vector3Int(origin.x + x, origin.y + y, 0);
                Sprite tileSprite = FindStructureSpriteAt(structure, x, y, fallbackSprite);
                if (tileSprite == null) continue;

                Tile tileToPlace = GetOrCreateTile(tileSprite);
                if (isBatching)
                {
                    Dictionary<Vector3Int, TileBase> buffer = GetBatchBuffer(walkable);
                    if (!buffer.TryGetValue(targetPos, out TileBase existing) || existing == null)
                    {
                        buffer[targetPos] = tileToPlace;
                    }
                }
                else if (!walkable.HasTile(targetPos))
                {
                    walkable.SetTile(targetPos, tileToPlace);
                }
            }
        }

#if UNITY_EDITOR
        if (!isBatching && !Application.isPlaying)
        {
            UnityEditor.EditorUtility.SetDirty(walkable);
        }
#endif
    }

    private static Sprite FindStructureSpriteAt(StructureData structure, int localX, int localY, Sprite fallback)
    {
        if (structure.layers != null && structure.tilePalette != null)
        {
            // Prefer layer 3 (WalkableLayer) down to layer 0
            int maxLayer = Mathf.Min(3, structure.layers.Count - 1);
            for (int layerIdx = maxLayer; layerIdx >= 0; layerIdx--)
            {
                LayerData layer = structure.layers[layerIdx];
                if (layer.columns == null || localX >= layer.columns.Count) continue;
                ColumnData col = layer.columns[localX];
                if (col.rows == null || localY >= col.rows.Count) continue;
                int paletteIdx = col.rows[localY];
                if (paletteIdx >= 0 && paletteIdx < structure.tilePalette.Count && structure.tilePalette[paletteIdx] != null)
                {
                    return structure.tilePalette[paletteIdx];
                }
            }
        }
        return fallback;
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

    // Optional explicit reference to FloorDecal tilemap (auto-resolved by name or index 5).
    private Tilemap cachedFloorDecalMap;
    private Tile cachedShadowTile;
    private Color cachedShadowColor;

    public Tilemap ResolveFloorDecalTilemap()
    {
        if (cachedFloorDecalMap != null) return cachedFloorDecalMap;
        if (targetTilemaps == null) return null;

        foreach (Tilemap tm in targetTilemaps)
        {
            if (tm != null && tm.gameObject.name.IndexOf("FloorDecal", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                cachedFloorDecalMap = tm;
                return cachedFloorDecalMap;
            }
        }

        if (targetTilemaps.Count > 5 && targetTilemaps[5] != null)
        {
            cachedFloorDecalMap = targetTilemaps[5];
        }
        return cachedFloorDecalMap;
    }

    /// <summary>
    /// Places a batchable isometric diamond shadow tile onto FloorDecal if no decal is already present.
    /// </summary>
    public void PlaceShadowTile(Vector3Int position, Color shadowColor)
    {
        Tilemap decalMap = ResolveFloorDecalTilemap();
        if (decalMap == null) return;

        Tile shadowTile = GetOrCreateShadowTile(shadowColor);
        if (isBatching)
        {
            Dictionary<Vector3Int, TileBase> buffer = GetBatchBuffer(decalMap);
            if (!buffer.ContainsKey(position))
            {
                buffer[position] = shadowTile;
            }
        }
        else if (!decalMap.HasTile(position))
        {
            decalMap.SetTile(position, shadowTile);
        }
    }

    private Tile GetOrCreateShadowTile(Color shadowColor)
    {
        if (cachedShadowTile != null && cachedShadowColor == shadowColor)
        {
            return cachedShadowTile;
        }

        const int w = 32;
        const int h = 16;
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };

        float cx = (w - 1) * 0.5f;
        float cy = (h - 1) * 0.5f;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float normDist = Mathf.Abs(x - cx) / (w * 0.5f) + Mathf.Abs(y - cy) / (h * 0.5f);
                tex.SetPixel(x, y, normDist <= 1.0f ? Color.white : Color.clear);
            }
        }
        tex.Apply();

        Sprite diamond = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 32f);
        cachedShadowTile = ScriptableObject.CreateInstance<Tile>();
        cachedShadowTile.sprite = diamond;
        cachedShadowTile.color = shadowColor;
        cachedShadowColor = shadowColor;
        return cachedShadowTile;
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
    private Color GetLayerHeightTint(Tilemap tilemap)
    {
        if (!enableLayerHeightShading || tilemap == null) return Color.white;

        string trimmed = tilemap.gameObject.name.Trim();
        if (!(trimmed.StartsWith("+") || trimmed.StartsWith("-")) || !int.TryParse(trimmed, out int height))
        {
            return Color.white;
        }

        if (height < 0)
        {
            float shade = Mathf.Clamp(1f + height * recessedLayerDarkenPerStep, 0.65f, 1f);
            return new Color(shade * 0.96f, shade * 0.97f, shade, 1f);
        }

        if (height > 0)
        {
            float boost = Mathf.Min(maxElevationBrighten, height * elevatedLayerBrightenPerStep);
            float c = 1f + boost;
            return new Color(c, c, c * 0.98f, 1f);
        }

        return Color.white;
    }

    private Tile GetOrCreateTile(Sprite sprite)
    {
        return GetOrCreateTile(sprite, Color.white);
    }

    private Tile GetOrCreateTile(Sprite sprite, Color tint)
    {
        if (sprite == null) return null;

        Color32 keyColor = tint;
        var cacheKey = (sprite, keyColor);

        // If we've already generated a tile for this (sprite, tint), return it instantly
        if (tileCache.TryGetValue(cacheKey, out Tile existingTile) && existingTile != null)
        {
            return existingTile;
        }

#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            // Persist editor-placed tiles as real assets so saving/reopening a prefab does not serialize dangling in-memory references.
            const string folderPath = "Assets/GeneratedTiles";
            if (!UnityEditor.AssetDatabase.IsValidFolder(folderPath))
            {
                UnityEditor.AssetDatabase.CreateFolder("Assets", "GeneratedTiles");
            }

            string safeName = string.Join("_", sprite.name.Split(System.IO.Path.GetInvalidFileNameChars()));
            UnityEditor.AssetDatabase.TryGetGUIDAndLocalFileIdentifier(sprite, out string spriteGuid, out long localId);
            string colorTag = keyColor.r == 255 && keyColor.g == 255 && keyColor.b == 255 && keyColor.a == 255
                ? string.Empty
                : $"_{keyColor.r:X2}{keyColor.g:X2}{keyColor.b:X2}";
            string tilePath = $"{folderPath}/{safeName}_{spriteGuid}_{localId}{colorTag}.asset";

            Tile persistedTile = UnityEditor.AssetDatabase.LoadAssetAtPath<Tile>(tilePath);
            if (persistedTile == null)
            {
                persistedTile = ScriptableObject.CreateInstance<Tile>();
                persistedTile.sprite = sprite;
                persistedTile.color = tint;
                UnityEditor.AssetDatabase.CreateAsset(persistedTile, tilePath);
            }

            tileCache[cacheKey] = persistedTile;
            return persistedTile;
        }
#endif

        // Or create a new lightweight tile in memory at runtime
        Tile newTile = ScriptableObject.CreateInstance<Tile>();
        newTile.sprite = sprite;
        newTile.color = tint;

        tileCache[cacheKey] = newTile;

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
#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            UnityEditor.AssetDatabase.SaveAssets();
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(gameObject.scene);
        }
#endif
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