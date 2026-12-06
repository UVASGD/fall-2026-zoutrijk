using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

public enum WheatPlotState
{
    Intact,
    Burning,
    Charred
}

/// <summary>
/// Manages dynamic wheat field fires: ignites 4x4 wheat chunks using PixelFireEffect,
/// spreads fire to neighboring wheat chunks, and replaces charred chunks with burnt wheat.
/// </summary>
public class WheatFireManager : MonoBehaviour
{
    public static WheatFireManager i;

    public class WheatPlot
    {
        public Vector2Int Origin;
        public int Width;
        public int Height;
        public StructureData IntactStructure;
        public bool IsBuilding;
        public WheatPlotState State;
        public float BurnTimer;
        public float SpreadTimer;
        public PixelFireEffect FireEffect;

        public bool ContainsGridPosition(Vector2Int pos)
        {
            return pos.x >= Origin.x && pos.x < Origin.x + Width &&
                   pos.y >= Origin.y && pos.y < Origin.y + Height;
        }
    }

    [Header("Fire Timing")]
    [SerializeField] private float burnDurationSeconds = 10f;
    [SerializeField] private float spreadIntervalSeconds = 3.5f;
    [SerializeField] private float fireIntensity = 1.15f;

    [Header("Burnt Structure")]
    [SerializeField] private StructureData burntWheatChunk;
    [SerializeField] private TileBase burntPlotTile;
    [SerializeField] private StructureData burntPlotStructure;

    private Tile fallbackBurntPlotTile;
    private Texture2D fallbackBurntPlotTexture;

    private readonly List<WheatPlot> plots = new List<WheatPlot>();
    public IReadOnlyList<WheatPlot> Plots => plots;

    private void Awake()
    {
        if (i == null)
        {
            i = this;
        }
    }

    private void OnDestroy()
    {
        if (i == this)
        {
            i = null;
        }
        if (fallbackBurntPlotTexture != null)
        {
            Destroy(fallbackBurntPlotTexture);
        }
        if (fallbackBurntPlotTile != null)
        {
            Destroy(fallbackBurntPlotTile);
        }
    }

    public void Configure(StructureData burntChunkOverride = null, TileBase burntPlotTileOverride = null, StructureData burntPlotStructureOverride = null)
    {
        if (burntChunkOverride != null)
        {
            burntWheatChunk = burntChunkOverride;
        }
        else if (burntWheatChunk == null)
        {
            burntWheatChunk = Resources.Load<StructureData>("StructureData/burntwheatchunk_Data");
        }

        if (burntPlotTileOverride != null)
        {
            burntPlotTile = burntPlotTileOverride;
        }

        if (burntPlotStructureOverride != null)
        {
            burntPlotStructure = burntPlotStructureOverride;
        }
    }

    public void ClearPlots()
    {
        foreach (WheatPlot plot in plots)
        {
            if (plot.FireEffect != null)
            {
                plot.FireEffect.StopFire(true);
                Destroy(plot.FireEffect.gameObject);
            }
        }
        plots.Clear();
    }

    public WheatPlot RegisterWheatPlot(Vector2Int origin, int width, int height, StructureData intactStructure)
    {
        WheatPlot plot = new WheatPlot
        {
            Origin = origin,
            Width = Mathf.Max(1, width),
            Height = Mathf.Max(1, height),
            IntactStructure = intactStructure,
            IsBuilding = false,
            State = WheatPlotState.Intact
        };
        plots.Add(plot);
        return plot;
    }

    public WheatPlot RegisterBuildingPlot(Vector2Int origin, int width, int height, StructureData intactStructure)
    {
        WheatPlot plot = new WheatPlot
        {
            Origin = origin,
            Width = Mathf.Max(1, width),
            Height = Mathf.Max(1, height),
            IntactStructure = intactStructure,
            IsBuilding = true,
            State = WheatPlotState.Intact
        };
        plots.Add(plot);
        return plot;
    }

    public bool TryIgniteAtGridPosition(Vector2Int gridPos)
    {
        for (int idx = 0; idx < plots.Count; idx++)
        {
            WheatPlot plot = plots[idx];
            if (plot.State == WheatPlotState.Intact && plot.ContainsGridPosition(gridPos))
            {
                return IgnitePlot(plot);
            }
        }

        return false;
    }

    public bool TryIgniteNearGridPosition(Vector2Int gridPos, int radius = 1)
    {
        int clampedRadius = Mathf.Max(0, radius);
        bool ignitedAny = false;
        for (int idx = 0; idx < plots.Count; idx++)
        {
            WheatPlot plot = plots[idx];
            if (plot.State != WheatPlotState.Intact)
            {
                continue;
            }

            bool withinX = gridPos.x >= plot.Origin.x - clampedRadius && gridPos.x < plot.Origin.x + plot.Width + clampedRadius;
            bool withinY = gridPos.y >= plot.Origin.y - clampedRadius && gridPos.y < plot.Origin.y + plot.Height + clampedRadius;
            if (withinX && withinY && IgnitePlot(plot))
            {
                ignitedAny = true;
            }
        }

        return ignitedAny;
    }

    public bool IgnitePlot(WheatPlot plot)
    {
        if (plot == null || plot.State != WheatPlotState.Intact)
        {
            return false;
        }

        plot.State = WheatPlotState.Burning;
        plot.BurnTimer = burnDurationSeconds;
        plot.SpreadTimer = spreadIntervalSeconds;

        Vector3 centerWorld = ResolvePlotWorldCenter(plot);
        float radius = plot.IsBuilding
            ? Mathf.Max(0.75f, Mathf.Max(plot.Width, plot.Height) * 0.4f)
            : 1.15f;
        plot.FireEffect = PixelFireEffect.SpawnAt(centerWorld, fireIntensity, -1f, transform, radius);
        return true;
    }

    private void Update()
    {
        if (plots.Count == 0)
        {
            return;
        }

        if (MouseController.i != null && MouseController.i.MovementPaused)
        {
            return;
        }

        if (BattleManager.i != null && BattleManager.i.battleSpeed <= 0)
        {
            return;
        }

        float timeScale = BattleManager.i != null ? BattleManager.i.TimeScaleMultiplier : 1f;
        AdvanceFires(Time.deltaTime * Mathf.Max(1f, timeScale));
    }

    /// <summary>
    /// Advances burn and spread timers for all active wheat fires.
    /// </summary>
    public void AdvanceFires(float scaledDeltaTime)
    {
        if (scaledDeltaTime <= 0f || plots.Count == 0)
        {
            return;
        }

        List<WheatPlot> newlyIgnited = null;

        for (int idx = 0; idx < plots.Count; idx++)
        {
            WheatPlot plot = plots[idx];
            if (plot.State != WheatPlotState.Burning)
            {
                continue;
            }

            plot.SpreadTimer -= scaledDeltaTime;
            if (plot.SpreadTimer <= 0f)
            {
                plot.SpreadTimer = spreadIntervalSeconds;
                WheatPlot neighbor = FindAdjacentIntactPlot(plot);
                if (neighbor != null)
                {
                    newlyIgnited ??= new List<WheatPlot>();
                    newlyIgnited.Add(neighbor);
                }
            }

            plot.BurnTimer -= scaledDeltaTime;
            if (plot.BurnTimer <= 0f)
            {
                CharPlot(plot);
            }
        }

        if (newlyIgnited != null)
        {
            foreach (WheatPlot neighbor in newlyIgnited)
            {
                IgnitePlot(neighbor);
            }
        }
    }

    private WheatPlot FindAdjacentIntactPlot(WheatPlot source)
    {
        int spreadGap = source.IsBuilding ? 2 : 1;
        for (int idx = 0; idx < plots.Count; idx++)
        {
            WheatPlot candidate = plots[idx];
            if (candidate.State != WheatPlotState.Intact)
            {
                continue;
            }

            bool overlapOrAdjacentX = candidate.Origin.x <= source.Origin.x + source.Width + spreadGap &&
                                      candidate.Origin.x + candidate.Width + spreadGap >= source.Origin.x;
            bool overlapOrAdjacentY = candidate.Origin.y <= source.Origin.y + source.Height + spreadGap &&
                                      candidate.Origin.y + candidate.Height + spreadGap >= source.Origin.y;
            if (overlapOrAdjacentX && overlapOrAdjacentY)
            {
                return candidate;
            }
        }

        return null;
    }

    private void CharPlot(WheatPlot plot)
    {
        plot.State = WheatPlotState.Charred;

        if (plot.FireEffect != null)
        {
            plot.FireEffect.StopFire(false);
        }

        Configure();
        Vector3Int origin = new Vector3Int(plot.Origin.x, plot.Origin.y, 0);

        if (plot.IsBuilding)
        {
            if (StructurePlacer.i != null && plot.IntactStructure != null)
            {
                StructurePlacer.i.ClearStructureFootprint(plot.IntactStructure, origin);
            }

            TileBase resolvedBurntTile = ResolveBurntPlotTile();
            for (int dx = 0; dx < plot.Width; dx++)
            {
                for (int dy = 0; dy < plot.Height; dy++)
                {
                    Vector2Int cell = new Vector2Int(plot.Origin.x + dx, plot.Origin.y + dy);
                    if (StructurePlacer.i != null && burntPlotStructure != null)
                    {
                        StructurePlacer.i.PlaceStructure(burntPlotStructure, new Vector3Int(cell.x, cell.y, 0), false, false);
                    }
                    else if (MapManager.i != null && resolvedBurntTile != null)
                    {
                        MapManager.i.SetGroundTile(cell, resolvedBurntTile);
                    }

                    if (MapManager.i != null && MapManager.i.TryGetOverlayTile(cell, out OverlayTile overlayTile) && overlayTile != null)
                    {
                        overlayTile.isBlocked = false;
                    }
                }
            }
            return;
        }

        if (StructurePlacer.i != null)
        {
            if (plot.IntactStructure != null)
            {
                StructurePlacer.i.ClearStructureFootprint(plot.IntactStructure, origin);
            }

            if (burntWheatChunk != null)
            {
                StructurePlacer.i.PlaceStructure(burntWheatChunk, origin, false, false);
            }
        }
    }

    private TileBase ResolveBurntPlotTile()
    {
        if (burntPlotTile != null)
        {
            return burntPlotTile;
        }

        if (fallbackBurntPlotTile == null)
        {
            fallbackBurntPlotTile = CreateFallbackBurntPlotTile();
        }
        return fallbackBurntPlotTile;
    }

    private Tile CreateFallbackBurntPlotTile()
    {
        const int width = 32;
        const int height = 16;
        fallbackBurntPlotTexture = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };

        float halfW = (width - 1) * 0.5f;
        float halfH = (height - 1) * 0.5f;
        for (int y = 0; y < height; y++)
        {
            float dy = Mathf.Abs(y - halfH) / halfH;
            for (int x = 0; x < width; x++)
            {
                float dx = Mathf.Abs(x - halfW) / halfW;
                if (dx + dy <= 1.02f)
                {
                    float noise = Mathf.PerlinNoise(x * 0.45f, y * 0.45f);
                    Color col = Color.Lerp(new Color(0.11f, 0.09f, 0.08f, 1f), new Color(0.24f, 0.19f, 0.16f, 1f), noise);
                    fallbackBurntPlotTexture.SetPixel(x, y, col);
                }
                else
                {
                    fallbackBurntPlotTexture.SetPixel(x, y, Color.clear);
                }
            }
        }
        fallbackBurntPlotTexture.Apply();

        Sprite sprite = Sprite.Create(fallbackBurntPlotTexture, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), 32f);
        Tile tile = ScriptableObject.CreateInstance<Tile>();
        tile.sprite = sprite;
        return tile;
    }

    private Vector3 ResolvePlotWorldCenter(WheatPlot plot)
    {
        Vector2Int centerGrid = new Vector2Int(
            plot.Origin.x + (plot.Width / 2),
            plot.Origin.y + (plot.Height / 2));

        if (MapManager.i != null && MapManager.i.TryGetOverlayTile(centerGrid, out OverlayTile centerTile) && centerTile != null)
        {
            return centerTile.transform.position;
        }

        if (StructurePlacer.i != null && StructurePlacer.i.targetTilemaps != null && StructurePlacer.i.targetTilemaps.Count > 0 && StructurePlacer.i.targetTilemaps[0] != null)
        {
            return StructurePlacer.i.targetTilemaps[0].CellToWorld(new Vector3Int(centerGrid.x, centerGrid.y, 0));
        }

        return new Vector3(centerGrid.x, centerGrid.y, 0f);
    }
}
