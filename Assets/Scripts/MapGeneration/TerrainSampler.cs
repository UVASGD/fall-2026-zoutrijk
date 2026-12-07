using System.Collections.Generic;
using UnityEngine;

[ExecuteAlways]
public class TerrainSampler : MonoBehaviour
{
    public struct ReachableSpan
    {
        public float minX;
        public float maxX;
        public float minY;
        public float maxY;
    }
    [Header("Logic Texture")]
    [Tooltip("Readable texture containing every terrain color used by the campaign map.")]
    [SerializeField] private Texture2D logicLayerTexture;
    [Tooltip("World-space position of the texture's bottom-left pixel.")]
    [SerializeField] private Vector2 logicTextureWorldOrigin;
    [Tooltip("Flip the texture vertically when its source image uses a top-left origin.")]
    [SerializeField] private bool flipTextureY;
    [Min(0.001f)] [SerializeField] private float campaignPixelsPerUnit = 16f;

    [Tooltip("How much tolerance in an RGB value counts for terrain sampling.")]
    [SerializeField] private float colorTolerance = 15f;
    [SerializeField] private int testSampleSizeN;

    [Header("Map Seed")]
    [Tooltip("Biome stored with the next MapSeedObject created from this sampler.")]
    [SerializeField] private BiomePalette seedBiome;

    public bool showPixelGridLines = true;
    public bool showSampledDataOverlay = true;
    [Range(0.1f, 0.9f)] public float overlayOpacity = 0.45f;

    [Header("Cosmetic Bridge Crossings")]
    [SerializeField] private bool spawnBridgeVisualsOnStart = true;
    [SerializeField] private Color bridgeVisualColor = new Color(0.48f, 0.30f, 0.16f, 1f);
    [SerializeField] private string bridgeSortingLayer = "Default";
    [SerializeField] private int bridgeSortingOrder = 1;
    [SerializeField] private float bridgePaddingWorld = 0.02f;

    private static Sprite sharedBridgeSprite;

    private int[,] _lastSampledGrid;
    private Vector2 _lastSampledCenter;
    private int _lastSampledN;

    private byte[,] cachedLogicGrid;
    private int cachedTexWidth;
    private int cachedTexHeight;

    public float CampaignPixelsPerUnit => Mathf.Max(0.001f, campaignPixelsPerUnit);

    private void OnEnable()
    {
        if (spawnBridgeVisualsOnStart && transform.Find("BridgeVisuals") == null)
        {
            SpawnBridgeVisuals();
        }
    }

    private void Start()
    {
        if (spawnBridgeVisualsOnStart && Application.isPlaying && transform.Find("BridgeVisuals") == null)
        {
            SpawnBridgeVisuals();
        }
    }

    /// <summary>
    /// Scans the logic layer for connected pink bridge pixels (type 6) and spawns cosmetic brown
    /// rectangular overlays at each bridge crossing.
    /// </summary>
    [ContextMenu("Spawn Bridge Visuals")]
    public void SpawnBridgeVisuals()
    {
        if (!EnsureLogicGridCached()) return;

        Transform existingParent = transform.Find("BridgeVisuals");
        if (existingParent != null)
        {
            if (Application.isPlaying) Destroy(existingParent.gameObject);
            else DestroyImmediate(existingParent.gameObject);
        }

        GameObject parentObj = new GameObject("BridgeVisuals");
        parentObj.transform.SetParent(transform, false);
        if (!Application.isPlaying)
        {
            parentObj.hideFlags = HideFlags.DontSave;
        }

        if (sharedBridgeSprite == null)
        {
            Texture2D tex = new Texture2D(1, 1, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            tex.SetPixel(0, 0, Color.white);
            tex.Apply();
            sharedBridgeSprite = Sprite.Create(tex, new Rect(0f, 0f, 1f, 1f), new Vector2(0.5f, 0.5f), 1f);
        }

        bool[,] visited = new bool[cachedTexWidth, cachedTexHeight];
        float ppu = CampaignPixelsPerUnit;
        int bridgeIndex = 0;

        Vector2Int[] dirs =
        {
            new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1),
            new Vector2Int(1, 1), new Vector2Int(1, -1), new Vector2Int(-1, 1), new Vector2Int(-1, -1)
        };

        for (int sx = 0; sx < cachedTexWidth; sx++)
        {
            for (int sy = 0; sy < cachedTexHeight; sy++)
            {
                if (cachedLogicGrid[sx, sy] != 6 || visited[sx, sy]) continue;

                int minX = sx, maxX = sx, minY = sy, maxY = sy;
                Queue<Vector2Int> queue = new Queue<Vector2Int>();
                visited[sx, sy] = true;
                queue.Enqueue(new Vector2Int(sx, sy));

                while (queue.Count > 0)
                {
                    Vector2Int cur = queue.Dequeue();
                    if (cur.x < minX) minX = cur.x;
                    if (cur.x > maxX) maxX = cur.x;
                    if (cur.y < minY) minY = cur.y;
                    if (cur.y > maxY) maxY = cur.y;

                    foreach (Vector2Int dir in dirs)
                    {
                        int nx = cur.x + dir.x;
                        int ny = cur.y + dir.y;
                        if (!IsLogicPixelInBounds(nx, ny) || visited[nx, ny] || cachedLogicGrid[nx, ny] != 6) continue;
                        visited[nx, ny] = true;
                        queue.Enqueue(new Vector2Int(nx, ny));
                    }
                }

                float worldMinX = logicTextureWorldOrigin.x + minX / ppu - bridgePaddingWorld;
                float worldMaxX = logicTextureWorldOrigin.x + (maxX + 1) / ppu + bridgePaddingWorld;
                float worldMinY = logicTextureWorldOrigin.y + minY / ppu - bridgePaddingWorld;
                float worldMaxY = logicTextureWorldOrigin.y + (maxY + 1) / ppu + bridgePaddingWorld;

                GameObject bridgeObj = new GameObject($"BridgeCrossing_{bridgeIndex++}");
                bridgeObj.transform.SetParent(parentObj.transform, false);
                bridgeObj.transform.position = new Vector3((worldMinX + worldMaxX) * 0.5f, (worldMinY + worldMaxY) * 0.5f, 0f);
                bridgeObj.transform.localScale = new Vector3(worldMaxX - worldMinX, worldMaxY - worldMinY, 1f);

                SpriteRenderer sr = bridgeObj.AddComponent<SpriteRenderer>();
                sr.sprite = sharedBridgeSprite;
                sr.color = bridgeVisualColor;
                sr.sortingLayerName = bridgeSortingLayer;
                sr.sortingOrder = bridgeSortingOrder;
            }
        }
    }

    /// <summary>
    /// Lazily caches the classified terrain types from logicLayerTexture for fast campaign pathfinding.
    /// </summary>
    public bool EnsureLogicGridCached()
    {
        if (cachedLogicGrid != null) return true;
        if (logicLayerTexture == null || !logicLayerTexture.isReadable) return false;

        cachedTexWidth = logicLayerTexture.width;
        cachedTexHeight = logicLayerTexture.height;
        Color32[] pixels = logicLayerTexture.GetPixels32();
        cachedLogicGrid = new byte[cachedTexWidth, cachedTexHeight];

        for (int y = 0; y < cachedTexHeight; y++)
        {
            int rowOffset = y * cachedTexWidth;
            int logicalY = flipTextureY ? (cachedTexHeight - 1 - y) : y;
            for (int x = 0; x < cachedTexWidth; x++)
            {
                cachedLogicGrid[x, logicalY] = (byte)ClassifyPixel(pixels[rowOffset + x]);
            }
        }

        return true;
    }

    public Vector2Int WorldToLogicPixel(Vector2 worldPos)
    {
        float ppu = CampaignPixelsPerUnit;
        int tx = Mathf.FloorToInt((worldPos.x - logicTextureWorldOrigin.x) * ppu);
        int ty = Mathf.FloorToInt((worldPos.y - logicTextureWorldOrigin.y) * ppu);
        return new Vector2Int(tx, ty);
    }

    public Vector2 LogicPixelToWorld(int pixelX, int pixelY)
    {
        float ppu = CampaignPixelsPerUnit;
        return new Vector2(
            logicTextureWorldOrigin.x + (pixelX + 0.5f) / ppu,
            logicTextureWorldOrigin.y + (pixelY + 0.5f) / ppu);
    }

    public bool IsLogicPixelInBounds(int x, int y)
    {
        return x >= 0 && y >= 0 && x < cachedTexWidth && y < cachedTexHeight;
    }

    private static bool IsTerrainWalkable(byte terrainType)
    {
        return terrainType != 0 && terrainType != 5;
    }

    /// <summary>
    /// Returns true if the logic pixel is crossable (non-water, non-mountain terrain, plus pink bridges = 6).
    /// </summary>
    public bool IsLogicPixelWalkable(int x, int y)
    {
        if (!EnsureLogicGridCached() || !IsLogicPixelInBounds(x, y)) return false;
        return IsTerrainWalkable(cachedLogicGrid[x, y]);
    }

    public bool IsWorldPositionWalkable(Vector2 worldPos)
    {
        Vector2Int px = WorldToLogicPixel(worldPos);
        return IsLogicPixelWalkable(px.x, px.y);
    }

    /// <summary>
    /// Finds a walkable path on the campaign logic texture within maxPixelBudget.
    /// Lakes and rivers (terrainType == 0) cannot be crossed except at pink bridges (terrainType == 6).
    /// </summary>
    public List<Vector2> FindCampaignPath(Vector2 startWorld, Vector2 targetWorld, float maxPixelBudget, out float pixelCostUsed)
    {
        pixelCostUsed = 0f;
        if (!EnsureLogicGridCached() || maxPixelBudget <= 0f) return null;

        Vector2Int startPx = WorldToLogicPixel(startWorld);
        Vector2Int targetPx = WorldToLogicPixel(targetWorld);
        if (!IsLogicPixelInBounds(startPx.x, startPx.y) || !IsLogicPixelInBounds(targetPx.x, targetPx.y)) return null;
        if (!IsLogicPixelWalkable(targetPx.x, targetPx.y)) return null;

        // If the start pixel is slightly over water (e.g. coastal city edge), snap to nearest walkable neighbor.
        if (!IsLogicPixelWalkable(startPx.x, startPx.y))
        {
            if (!TryFindNearestWalkablePixel(startPx, 4, out startPx)) return null;
        }

        if (startPx == targetPx)
        {
            return new List<Vector2> { targetWorld };
        }

        // Fast straight-line check first: if the entire segment is walkable and within budget, no A* needed.
        float directDistPx = Vector2Int.Distance(startPx, targetPx);
        if (directDistPx <= maxPixelBudget && IsLineWalkableOnLogicGrid(startPx, targetPx))
        {
            pixelCostUsed = directDistPx;
            return new List<Vector2> { targetWorld };
        }

        // Exact 1-pixel A* on the logic grid so narrow rivers/lakes cannot be skipped and detour costs are exact.
        const int stride = 1;
        Vector2Int startCell = startPx;
        Vector2Int targetCell = targetPx;
        float maxCellBudget = maxPixelBudget;

        var heap = new List<(Vector2Int cell, float f)>();
        var gScore = new Dictionary<long, float>();
        var cameFrom = new Dictionary<long, Vector2Int>();
        var closed = new HashSet<long>();

        long Pack(Vector2Int c) => ((long)c.x << 32) ^ (uint)c.y;

        long startKey = Pack(startCell);
        gScore[startKey] = 0f;
        heap.Add((startCell, Vector2Int.Distance(startCell, targetCell)));

        Vector2Int[] dirs =
        {
            new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1),
            new Vector2Int(1, 1), new Vector2Int(1, -1), new Vector2Int(-1, 1), new Vector2Int(-1, -1)
        };

        int maxIterations = 60000;
        int iterations = 0;

        while (heap.Count > 0 && iterations < maxIterations)
        {
            iterations++;
            Vector2Int current = PopMin(heap);
            long currentKey = Pack(current);
            if (!closed.Add(currentKey)) continue;

            if (current == targetCell)
            {
                float finalCost = gScore[currentKey] * stride;
                if (finalCost > maxPixelBudget) return null;

                pixelCostUsed = finalCost;
                return ReconstructWorldPath(cameFrom, startCell, targetCell, stride, targetWorld);
            }

            float currentG = gScore[currentKey];
            foreach (Vector2Int dir in dirs)
            {
                Vector2Int next = current + dir;
                long nextKey = Pack(next);
                if (closed.Contains(nextKey)) continue;

                float stepCost = (dir.x != 0 && dir.y != 0) ? 1.4142135f : 1f;
                float nextG = currentG + stepCost;
                if (nextG > maxCellBudget) continue;

                if (!IsStrideCellWalkable(next.x, next.y, stride)) continue;

                if (!gScore.TryGetValue(nextKey, out float existingG) || nextG < existingG)
                {
                    gScore[nextKey] = nextG;
                    cameFrom[nextKey] = current;
                    float f = nextG + Vector2Int.Distance(next, targetCell);
                    PushHeap(heap, (next, f));
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Finds a walkable path toward targetWorld, advancing as far as possible within maxPixelBudget
    /// even if targetWorld itself is beyond this turn's movement budget.
    /// </summary>
    public List<Vector2> FindCampaignPathToward(Vector2 startWorld, Vector2 targetWorld, float maxPixelBudget, out float pixelCostUsed, out bool reachedTarget)
    {
        List<Vector2> directPath = FindCampaignPath(startWorld, targetWorld, maxPixelBudget, out pixelCostUsed);
        if (directPath != null && directPath.Count > 0)
        {
            reachedTarget = true;
            return directPath;
        }

        reachedTarget = false;
        pixelCostUsed = 0f;
        if (!EnsureLogicGridCached() || maxPixelBudget <= 0f) return null;

        Vector2Int startPx = WorldToLogicPixel(startWorld);
        Vector2Int targetPx = WorldToLogicPixel(targetWorld);
        if (!IsLogicPixelInBounds(startPx.x, startPx.y) || !IsLogicPixelInBounds(targetPx.x, targetPx.y)) return null;

        if (!IsLogicPixelWalkable(startPx.x, startPx.y) && !TryFindNearestWalkablePixel(startPx, 4, out startPx))
        {
            return null;
        }

        if (!IsLogicPixelWalkable(targetPx.x, targetPx.y) && !TryFindNearestWalkablePixel(targetPx, 4, out targetPx))
        {
            return null;
        }

        if (startPx == targetPx)
        {
            reachedTarget = true;
            return new List<Vector2> { targetWorld };
        }

        const int stride = 1;
        long Pack(Vector2Int c) => ((long)c.x << 32) ^ (uint)c.y;

        var heap = new List<(Vector2Int cell, float f)>();
        var gScore = new Dictionary<long, float>();
        var cameFrom = new Dictionary<long, Vector2Int>();
        var closed = new HashSet<long>();

        long startKey = Pack(startPx);
        gScore[startKey] = 0f;
        heap.Add((startPx, Vector2Int.Distance(startPx, targetPx)));

        Vector2Int bestBudgetCell = startPx;
        float bestBudgetDistToTarget = Vector2Int.Distance(startPx, targetPx);

        Vector2Int[] dirs =
        {
            new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1),
            new Vector2Int(1, 1), new Vector2Int(1, -1), new Vector2Int(-1, 1), new Vector2Int(-1, -1)
        };

        const int maxIterations = 80000;
        int iterations = 0;

        while (heap.Count > 0 && iterations < maxIterations)
        {
            iterations++;
            Vector2Int current = PopMin(heap);
            long currentKey = Pack(current);
            if (!closed.Add(currentKey)) continue;

            float currentG = gScore[currentKey];
            if (currentG <= maxPixelBudget)
            {
                float distToTarget = Vector2Int.Distance(current, targetPx);
                if (distToTarget < bestBudgetDistToTarget)
                {
                    bestBudgetDistToTarget = distToTarget;
                    bestBudgetCell = current;
                }
            }

            if (current == targetPx)
            {
                Vector2Int stepBack = targetPx;
                long stepKey = Pack(stepBack);
                while (stepBack != startPx && gScore.TryGetValue(stepKey, out float stepG) && stepG > maxPixelBudget)
                {
                    if (!cameFrom.TryGetValue(stepKey, out stepBack))
                    {
                        break;
                    }
                    stepKey = Pack(stepBack);
                }

                if (stepBack != startPx && gScore.TryGetValue(stepKey, out float finalG))
                {
                    pixelCostUsed = finalG;
                    reachedTarget = stepBack == targetPx && finalG <= maxPixelBudget;
                    Vector2 goalWorld = reachedTarget ? targetWorld : LogicPixelToWorld(stepBack.x, stepBack.y);
                    return ReconstructWorldPath(cameFrom, startPx, stepBack, stride, goalWorld);
                }

                break;
            }

            foreach (Vector2Int dir in dirs)
            {
                Vector2Int next = current + dir;
                long nextKey = Pack(next);
                if (closed.Contains(nextKey)) continue;
                if (!IsStrideCellWalkable(next.x, next.y, stride)) continue;

                float stepCost = (dir.x != 0 && dir.y != 0) ? 1.4142135f : 1f;
                float nextG = currentG + stepCost;

                if (!gScore.TryGetValue(nextKey, out float existingG) || nextG < existingG)
                {
                    gScore[nextKey] = nextG;
                    cameFrom[nextKey] = current;
                    float f = nextG + Vector2Int.Distance(next, targetPx);
                    PushHeap(heap, (next, f));
                }
            }
        }

        if (bestBudgetCell == startPx)
        {
            return null;
        }

        pixelCostUsed = gScore[Pack(bestBudgetCell)];
        Vector2 bestWorld = LogicPixelToWorld(bestBudgetCell.x, bestBudgetCell.y);
        return ReconstructWorldPath(cameFrom, startPx, bestBudgetCell, stride, bestWorld);
    }

    /// <summary>
    /// Computes merged horizontal spans (in world-space offsets relative to originWorld)
    /// representing all logic-layer pixels reachable within maxPixelBudget.
    /// </summary>
    public List<ReachableSpan> ComputeReachableSpans(Vector2 originWorld, float maxPixelBudget, out float maxWorldRadius)
    {
        List<ReachableSpan> spans = new List<ReachableSpan>();
        float ppu = CampaignPixelsPerUnit;
        maxWorldRadius = Mathf.Max(0.25f, maxPixelBudget / ppu);

        if (!EnsureLogicGridCached() || maxPixelBudget <= 0f) return spans;

        Vector2Int originPx = WorldToLogicPixel(originWorld);
        if (!IsLogicPixelInBounds(originPx.x, originPx.y)) return spans;

        if (!IsLogicPixelWalkable(originPx.x, originPx.y))
        {
            if (!TryFindNearestWalkablePixel(originPx, 12, out originPx)) return spans;
        }

        // Choose stride so the Dijkstra grid stays around <= ~140x140 cells for instant aura updates.
        int stride = Mathf.Max(2, Mathf.CeilToInt(maxPixelBudget / 64f));
        int gridRadius = Mathf.CeilToInt(maxPixelBudget / stride) + 1;
        int gridSize = gridRadius * 2 + 1;
        float maxCellBudget = maxPixelBudget / stride;

        Vector2Int originCell = new Vector2Int(originPx.x / stride, originPx.y / stride);
        float[,] dist = new float[gridSize, gridSize];
        bool[,] visited = new bool[gridSize, gridSize];
        for (int x = 0; x < gridSize; x++)
            for (int y = 0; y < gridSize; y++)
                dist[x, y] = float.MaxValue;

        var heap = new List<(Vector2Int local, float g)>();
        dist[gridRadius, gridRadius] = 0f;
        heap.Add((new Vector2Int(gridRadius, gridRadius), 0f));

        Vector2Int[] dirs =
        {
            new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1),
            new Vector2Int(1, 1), new Vector2Int(1, -1), new Vector2Int(-1, 1), new Vector2Int(-1, -1)
        };

        while (heap.Count > 0)
        {
            var top = PopMinLocal(heap);
            Vector2Int cur = top;
            if (visited[cur.x, cur.y]) continue;
            visited[cur.x, cur.y] = true;

            float curDist = dist[cur.x, cur.y];
            foreach (Vector2Int dir in dirs)
            {
                int nx = cur.x + dir.x;
                int ny = cur.y + dir.y;
                if (nx < 0 || ny < 0 || nx >= gridSize || ny >= gridSize || visited[nx, ny]) continue;

                float step = (dir.x != 0 && dir.y != 0) ? 1.4142135f : 1f;
                float nextG = curDist + step;
                if (nextG > maxCellBudget) continue;

                int worldCellX = originCell.x + (nx - gridRadius);
                int worldCellY = originCell.y + (ny - gridRadius);
                if (!IsStrideCellWalkable(worldCellX, worldCellY, stride)) continue;

                if (nextG < dist[nx, ny])
                {
                    dist[nx, ny] = nextG;
                    PushLocalHeap(heap, (new Vector2Int(nx, ny), nextG));
                }
            }
        }

        // Merge reachable cells row-by-row into horizontal spans in world-offset space.
        float cellWorldSize = stride / ppu;
        for (int ly = 0; ly < gridSize; ly++)
        {
            int lx = 0;
            while (lx < gridSize)
            {
                if (dist[lx, ly] > maxCellBudget)
                {
                    lx++;
                    continue;
                }

                int startX = lx;
                while (lx < gridSize && dist[lx, ly] <= maxCellBudget)
                {
                    lx++;
                }
                int endX = lx;

                float worldMinX = (originCell.x + (startX - gridRadius)) * cellWorldSize + logicTextureWorldOrigin.x - originWorld.x;
                float worldMaxX = (originCell.x + (endX - gridRadius)) * cellWorldSize + logicTextureWorldOrigin.x - originWorld.x;
                float worldMinY = (originCell.y + (ly - gridRadius)) * cellWorldSize + logicTextureWorldOrigin.y - originWorld.y;
                float worldMaxY = worldMinY + cellWorldSize;

                spans.Add(new ReachableSpan
                {
                    minX = Mathf.Clamp(worldMinX, -maxWorldRadius, maxWorldRadius),
                    maxX = Mathf.Clamp(worldMaxX, -maxWorldRadius, maxWorldRadius),
                    minY = Mathf.Clamp(worldMinY, -maxWorldRadius, maxWorldRadius),
                    maxY = Mathf.Clamp(worldMaxY, -maxWorldRadius, maxWorldRadius)
                });
            }
        }

        return spans;
    }

    private bool IsStrideCellWalkable(int cellX, int cellY, int stride)
    {
        int startX = cellX * stride;
        int startY = cellY * stride;
        if (!IsLogicPixelInBounds(startX, startY)) return false;

        if (stride == 1)
        {
            return IsTerrainWalkable(cachedLogicGrid[startX, startY]);
        }

        int maxX = Mathf.Min(cachedTexWidth, startX + stride);
        int maxY = Mathf.Min(cachedTexHeight, startY + stride);
        bool hasObstacle = false;

        for (int x = startX; x < maxX; x++)
        {
            for (int y = startY; y < maxY; y++)
            {
                byte val = cachedLogicGrid[x, y];
                if (val == 6) return true; // Pink bridge makes the cell crossable
                if (!IsTerrainWalkable(val)) hasObstacle = true;
            }
        }

        // Reject any strided cell that touches water or mountains unless a pink bridge spans it
        return !hasObstacle;
    }

    private bool TryFindNearestWalkablePixel(Vector2Int center, int maxRadius, out Vector2Int found)
    {
        for (int r = 1; r <= maxRadius; r++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    int nx = center.x + dx;
                    int ny = center.y + dy;
                    if (IsLogicPixelWalkable(nx, ny))
                    {
                        found = new Vector2Int(nx, ny);
                        return true;
                    }
                }
            }
        }
        found = center;
        return false;
    }

    private bool IsLineWalkableOnLogicGrid(Vector2Int a, Vector2Int b)
    {
        int x0 = a.x, y0 = a.y, x1 = b.x, y1 = b.y;
        int dx = Mathf.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
        int dy = -Mathf.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
        int err = dx + dy;

        while (true)
        {
            if (!IsLogicPixelWalkable(x0, y0)) return false;
            if (x0 == x1 && y0 == y1) break;
            int e2 = 2 * err;
            if (e2 >= dy) { err += dy; x0 += sx; }
            if (e2 <= dx) { err += dx; y0 += sy; }
        }
        return true;
    }

    private List<Vector2> ReconstructWorldPath(Dictionary<long, Vector2Int> cameFrom, Vector2Int start, Vector2Int goal, int stride, Vector2 targetWorld)
    {
        long Pack(Vector2Int c) => ((long)c.x << 32) ^ (uint)c.y;
        List<Vector2> waypoints = new List<Vector2>();
        Vector2Int current = goal;
        int safety = 0;

        while (current != start && safety < 10000)
        {
            safety++;
            if (current == goal)
            {
                waypoints.Add(targetWorld);
            }
            else
            {
                waypoints.Add(LogicPixelToWorld(current.x * stride + stride / 2, current.y * stride + stride / 2));
            }
            current = cameFrom[Pack(current)];
        }

        waypoints.Reverse();
        return waypoints;
    }

    private static void PushHeap(List<(Vector2Int cell, float f)> heap, (Vector2Int cell, float f) item)
    {
        heap.Add(item);
        int i = heap.Count - 1;
        while (i > 0)
        {
            int p = (i - 1) >> 1;
            if (heap[i].f >= heap[p].f) break;
            (heap[i], heap[p]) = (heap[p], heap[i]);
            i = p;
        }
    }

    private static Vector2Int PopMin(List<(Vector2Int cell, float f)> heap)
    {
        Vector2Int min = heap[0].cell;
        int last = heap.Count - 1;
        heap[0] = heap[last];
        heap.RemoveAt(last);
        int i = 0;
        int count = heap.Count;
        while (true)
        {
            int l = (i << 1) + 1;
            if (l >= count) break;
            int r = l + 1;
            int smallest = (r < count && heap[r].f < heap[l].f) ? r : l;
            if (heap[i].f <= heap[smallest].f) break;
            (heap[i], heap[smallest]) = (heap[smallest], heap[i]);
            i = smallest;
        }
        return min;
    }

    private static void PushLocalHeap(List<(Vector2Int local, float g)> heap, (Vector2Int local, float g) item)
    {
        heap.Add(item);
        int i = heap.Count - 1;
        while (i > 0)
        {
            int p = (i - 1) >> 1;
            if (heap[i].g >= heap[p].g) break;
            (heap[i], heap[p]) = (heap[p], heap[i]);
            i = p;
        }
    }

    private static Vector2Int PopMinLocal(List<(Vector2Int local, float g)> heap)
    {
        Vector2Int min = heap[0].local;
        int last = heap.Count - 1;
        heap[0] = heap[last];
        heap.RemoveAt(last);
        int i = 0;
        int count = heap.Count;
        while (true)
        {
            int l = (i << 1) + 1;
            if (l >= count) break;
            int r = l + 1;
            int smallest = (r < count && heap[r].g < heap[l].g) ? r : l;
            if (heap[i].g <= heap[smallest].g) break;
            (heap[i], heap[smallest]) = (heap[smallest], heap[i]);
            i = smallest;
        }
        return min;
    }

    [ContextMenu("Test Sample At Current Position")]
    public void TestSampleContextMenu()
    {
        _lastSampledGrid = SampleSquareToGrid(transform.position, testSampleSizeN);
        int landCount = 0;
        for (int y = 0; y < _lastSampledN; y++)
            for (int x = 0; x < _lastSampledN; x++)
                if (_lastSampledGrid[x, y] == 1) landCount++;

        Debug.Log($"[MapSampler] Sampled {_lastSampledN}x{_lastSampledN}: " +
                  $"{landCount} Land (1) pixels, " +
                  $"{(_lastSampledN * _lastSampledN) - landCount} other pixels.");
#if UNITY_EDITOR
        UnityEditor.SceneView.RepaintAll();
#endif
    }

    [ContextMenu("Clear Sampled Gizmo Overlay")]
    public void ClearSampledOverlay()
    {
        _lastSampledGrid = null;
#if UNITY_EDITOR
        UnityEditor.SceneView.RepaintAll();
#endif
    }

    [ContextMenu("Save Most Recent Sample As Map Seed")]
    private void SaveMostRecentSampleAsMapSeed()
    {
        if (_lastSampledGrid == null || _lastSampledN <= 0)
        {
            Debug.LogWarning("There is no recent terrain sample to save.");
            return;
        }
#if UNITY_EDITOR
        const string folderPath = "Assets/GeneratedMapSeeds";
        if (!UnityEditor.AssetDatabase.IsValidFolder(folderPath))
            UnityEditor.AssetDatabase.CreateFolder("Assets", "GeneratedMapSeeds");

        MapSeedObject mapSeed = ScriptableObject.CreateInstance<MapSeedObject>();
        mapSeed.SetSeedData(new BattleMapSeedData(_lastSampledGrid, seedBiome, null));
        string assetPath = UnityEditor.AssetDatabase.GenerateUniqueAssetPath(
            $"{folderPath}/MapSeed_{_lastSampledN}x{_lastSampledN}.asset");
        UnityEditor.AssetDatabase.CreateAsset(mapSeed, assetPath);
        UnityEditor.AssetDatabase.SaveAssets();
        UnityEditor.EditorUtility.FocusProjectWindow();
        UnityEditor.Selection.activeObject = mapSeed;
        Debug.Log($"Saved map seed as {assetPath}.");
#else
        Debug.LogWarning("Saving MapSeedObject assets is only available in the Unity Editor.");
#endif
    }

    private void OnDrawGizmos()
    {
        if (campaignPixelsPerUnit <= 0f || testSampleSizeN <= 0) return;

        float pixelSize = 1f / campaignPixelsPerUnit;
        float sampleSize = testSampleSizeN * pixelSize;
        Vector3 center = transform.position;
        Vector3 bottomLeft = center - new Vector3(sampleSize * 0.5f, sampleSize * 0.5f);

        Gizmos.color = Color.yellow;
        Gizmos.DrawWireCube(center, new Vector3(sampleSize, sampleSize, 0.01f));

        if (showPixelGridLines && testSampleSizeN <= 128)
        {
            Gizmos.color = new Color(1f, 1f, 1f, 0.2f);
            for (int i = 1; i < testSampleSizeN; i++)
            {
                float offset = i * pixelSize;
                Gizmos.DrawLine(bottomLeft + new Vector3(offset, 0f), bottomLeft + new Vector3(offset, sampleSize));
                Gizmos.DrawLine(bottomLeft + new Vector3(0f, offset), bottomLeft + new Vector3(sampleSize, offset));
            }
        }

        if (!showSampledDataOverlay || _lastSampledGrid == null || _lastSampledN <= 0) return;

        float sampledSize = _lastSampledN * pixelSize;
        Vector3 sampledBottomLeft = new Vector3(
            _lastSampledCenter.x - sampledSize * 0.5f,
            _lastSampledCenter.y - sampledSize * 0.5f,
            0f);
        Vector3 cellSize = new Vector3(pixelSize * 0.9f, pixelSize * 0.9f, 0.01f);

        for (int y = 0; y < _lastSampledN; y++)
        {
            for (int x = 0; x < _lastSampledN; x++)
            {
                Gizmos.color = GetOverlayColor(_lastSampledGrid[x, y]);
                Vector3 cellCenter = sampledBottomLeft + new Vector3(
                    (x + 0.5f) * pixelSize, (y + 0.5f) * pixelSize, 0f);
                Gizmos.DrawCube(cellCenter, cellSize);
            }
        }
    }

    public int[,] TestTerrainSampleAtPosition(Vector2 position, int sampleSize)
    {
        return SampleSquareToGrid(position, sampleSize);
    }

    public int[,] SampleSquareToGrid(Vector2 worldCenter, int n)
    {
        n = Mathf.Max(1, n);
        int[,] grid = new int[n, n];
        if (logicLayerTexture == null)
        {
            Debug.LogError("Assign a logicLayerTexture before sampling terrain.");
            return grid;
        }

        float pixelsPerUnit = Mathf.Max(0.001f, campaignPixelsPerUnit);
        int outOfBoundsPixels = 0;

        for (int y = 0; y < n; y++)
        {
            for (int x = 0; x < n; x++)
            {
                float worldX = worldCenter.x + (x - n * 0.5f + 0.5f) / pixelsPerUnit;
                float worldY = worldCenter.y + (y - n * 0.5f + 0.5f) / pixelsPerUnit;
                int textureX = Mathf.FloorToInt((worldX - logicTextureWorldOrigin.x) * pixelsPerUnit);
                int textureY = Mathf.FloorToInt((worldY - logicTextureWorldOrigin.y) * pixelsPerUnit);
                bool outsideTexture = textureX < 0 || textureY < 0 ||
                    textureX >= logicLayerTexture.width || textureY >= logicLayerTexture.height;
                if (outsideTexture)
                {
                    outOfBoundsPixels++;
                    grid[x, y] = 0;
                    continue;
                }

                if (flipTextureY) textureY = logicLayerTexture.height - 1 - textureY;
                grid[x, y] = ClassifyPixel(logicLayerTexture.GetPixel(textureX, textureY));
            }
        }

        if (outOfBoundsPixels > 0)
        {
            Debug.LogWarning($"[MapSampler] {outOfBoundsPixels}/{n * n} sampled pixels were outside " +
                             "logicLayerTexture and defaulted to water. Check logicTextureWorldOrigin.");
        }

        _lastSampledGrid = grid;
        _lastSampledCenter = worldCenter;
        _lastSampledN = n;
        return grid;
    }

    //determines what type of gen based on the color of the pixel
    private int ClassifyPixel(Color pixel)
    {
        float tolerance = colorTolerance / 255f;
        bool red = pixel.r >= 1f - tolerance && pixel.g <= tolerance && pixel.b <= tolerance;
        bool green = pixel.r <= tolerance && pixel.g >= 1f - tolerance && pixel.b <= tolerance;
        bool blue = pixel.r <= tolerance && pixel.g <= tolerance && pixel.b >= 1f - tolerance;
        bool white = pixel.r >= 1f - tolerance && pixel.g >= 1f - tolerance && pixel.b >= 1f - tolerance;
        bool black = pixel.r <= tolerance && pixel.g <= tolerance && pixel.b <= tolerance;
        bool yellow = pixel.r >= 1f - tolerance && pixel.g >= 1f - tolerance && pixel.b <= tolerance;
        bool pink = pixel.r >= 1f - tolerance && pixel.g <= tolerance && pixel.b >= 1f - tolerance;
        if (blue) return 0; //water
        if (white) return 1; //land
        if (black) return 2; //road
        if (red) return 3; //city origin
        if (green) return 4; //farm
        if (yellow) return 5; //mountain
        if (pink) return 6; //bridge
        return 1;
    }
    
    
    private Color GetOverlayColor(int terrainType)
    {
        Color color = terrainType switch
        {
            0 => new Color(0f, 0.5f, 1f),
            1 => new Color(0.1f, 0.9f, 0.2f),
            2 => Color.gray,
            3 => Color.red,
            4 => Color.green,
            5 => Color.yellow,
            6 => new Color(1f, 0f, 1f),
            _ => Color.white
        };
        color.a = overlayOpacity;
        return color;
    }
}
