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
        public bool IsWoodenWall;
        public WheatPlotState State;
        public float BurnTimer;
        public float SpreadTimer;
        public PixelFireEffect FireEffect;
        public bool? IgnitedByPlayer;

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

    [Header("Unit Fire Damage")]
    [SerializeField] private int fireDamagePerTick = 15;
    [SerializeField] private float fireDamageIntervalSeconds = 0.75f;

    [Header("Burnt Structure")]
    [SerializeField] private StructureData burntWheatChunk;
    [SerializeField] private TileBase burntPlotTile;
    [SerializeField] private StructureData burntPlotStructure;

    private Tile fallbackBurntPlotTile;
    private Texture2D fallbackBurntPlotTexture;

    private readonly List<WheatPlot> plots = new List<WheatPlot>();
    private readonly Dictionary<FieldCharacter, float> unitFireDamageTimers = new Dictionary<FieldCharacter, float>();
    private readonly List<FieldCharacter> fireTimerKeysScratch = new List<FieldCharacter>();
    private readonly List<FieldCharacter> activeUnitsScratch = new List<FieldCharacter>();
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
        unitFireDamageTimers.Clear();
    }

    public int CountBurntFields(bool? byPlayer = null)
    {
        return CountBurntPlots(isBuilding: false, byPlayer: byPlayer);
    }

    public int CountBurntBuildings(bool? byPlayer = null)
    {
        return CountBurntPlots(isBuilding: true, byPlayer: byPlayer);
    }

    private int CountBurntPlots(bool isBuilding, bool? byPlayer)
    {
        int count = 0;
        for (int i = 0; i < plots.Count; i++)
        {
            WheatPlot plot = plots[i];
            if (plot == null || plot.IsWoodenWall || plot.IsBuilding != isBuilding || plot.State != WheatPlotState.Charred)
            {
                continue;
            }

            if (byPlayer.HasValue && plot.IgnitedByPlayer != byPlayer.Value)
            {
                continue;
            }

            count++;
        }
        return count;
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

    public WheatPlot RegisterWoodenWallPlot(Vector2Int origin, StructureData intactStructure)
    {
        WheatPlot plot = new WheatPlot
        {
            Origin = origin,
            Width = 1,
            Height = 1,
            IntactStructure = intactStructure,
            IsBuilding = false,
            IsWoodenWall = true,
            State = WheatPlotState.Intact
        };
        plots.Add(plot);
        return plot;
    }

    public bool TryIgniteAtGridPosition(Vector2Int gridPos, bool? ignitedByPlayer = null)
    {
        for (int idx = 0; idx < plots.Count; idx++)
        {
            WheatPlot plot = plots[idx];
            if (plot.State == WheatPlotState.Intact && plot.ContainsGridPosition(gridPos))
            {
                return IgnitePlot(plot, ignitedByPlayer);
            }
        }

        return false;
    }

    public bool TryIgniteNearGridPosition(Vector2Int gridPos, int radius = 1, bool? ignitedByPlayer = null)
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
            if (withinX && withinY && IgnitePlot(plot, ignitedByPlayer))
            {
                ignitedAny = true;
            }
        }

        return ignitedAny;
    }

    public bool IgnitePlot(WheatPlot plot, bool? ignitedByPlayer = null)
    {
        if (plot == null || plot.State != WheatPlotState.Intact)
        {
            return false;
        }

        plot.State = WheatPlotState.Burning;
        plot.BurnTimer = burnDurationSeconds;
        plot.SpreadTimer = spreadIntervalSeconds;
        plot.IgnitedByPlayer = ignitedByPlayer;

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

        List<(WheatPlot neighbor, bool? ignitedByPlayer)> newlyIgnited = null;
        bool isRaining = BattleWeatherController.i != null
            && BattleWeatherController.i.ActiveWeather == BattleWeatherController.WeatherType.Rain;

        for (int idx = 0; idx < plots.Count; idx++)
        {
            WheatPlot plot = plots[idx];
            if (plot.State != WheatPlotState.Burning)
            {
                continue;
            }

            if (!isRaining)
            {
                plot.SpreadTimer -= scaledDeltaTime;
                if (plot.SpreadTimer <= 0f)
                {
                    plot.SpreadTimer = spreadIntervalSeconds;
                    WheatPlot neighbor = FindAdjacentIntactPlot(plot);
                    if (neighbor != null)
                    {
                        newlyIgnited ??= new List<(WheatPlot, bool?)>();
                        newlyIgnited.Add((neighbor, plot.IgnitedByPlayer));
                    }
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
            foreach ((WheatPlot neighbor, bool? ignitedByPlayer) entry in newlyIgnited)
            {
                IgnitePlot(entry.neighbor, entry.ignitedByPlayer);
            }
        }

        ApplyBurningFieldDamage(scaledDeltaTime);
    }

    public bool IsGridPositionBurning(Vector2Int gridPos, bool fieldsOnly = true)
    {
        for (int idx = 0; idx < plots.Count; idx++)
        {
            WheatPlot plot = plots[idx];
            if (plot == null || plot.State != WheatPlotState.Burning)
            {
                continue;
            }

            if (fieldsOnly && (plot.IsBuilding || plot.IsWoodenWall))
            {
                continue;
            }

            if (plot.ContainsGridPosition(gridPos))
            {
                return true;
            }
        }

        return false;
    }

    private bool HasAnyBurningField()
    {
        for (int idx = 0; idx < plots.Count; idx++)
        {
            WheatPlot plot = plots[idx];
            if (plot != null && !plot.IsBuilding && !plot.IsWoodenWall && plot.State == WheatPlotState.Burning)
            {
                return true;
            }
        }

        return false;
    }

    private void ApplyBurningFieldDamage(float scaledDeltaTime)
    {
        if (unitFireDamageTimers.Count > 0)
        {
            fireTimerKeysScratch.Clear();
            foreach (FieldCharacter key in unitFireDamageTimers.Keys)
            {
                fireTimerKeysScratch.Add(key);
            }

            for (int idx = 0; idx < fireTimerKeysScratch.Count; idx++)
            {
                FieldCharacter unit = fireTimerKeysScratch[idx];
                if (unit == null || unit.IsDead)
                {
                    unitFireDamageTimers.Remove(unit);
                    continue;
                }

                float remaining = unitFireDamageTimers[unit] - scaledDeltaTime;
                if (remaining <= 0f)
                {
                    unitFireDamageTimers.Remove(unit);
                }
                else
                {
                    unitFireDamageTimers[unit] = remaining;
                }
            }

            fireTimerKeysScratch.Clear();
        }

        if (fireDamagePerTick <= 0 || !HasAnyBurningField())
        {
            return;
        }

        if (BattleManager.i != null
            && (BattleManager.i.battleState == BattleState.Deployment || BattleManager.i.battleState == BattleState.BattleEnded))
        {
            return;
        }

        activeUnitsScratch.Clear();
        foreach (FieldCharacter character in FieldCharacter.ActiveCharacters)
        {
            if (character != null && !character.IsDead && character.TilePosition != null)
            {
                activeUnitsScratch.Add(character);
            }
        }

        for (int idx = 0; idx < activeUnitsScratch.Count; idx++)
        {
            FieldCharacter unit = activeUnitsScratch[idx];
            if (unit == null || unit.IsDead || unit.TilePosition == null)
            {
                continue;
            }

            if (unitFireDamageTimers.ContainsKey(unit))
            {
                continue;
            }

            if (IsGridPositionBurning(unit.TilePosition.gridLocation, fieldsOnly: true))
            {
                unitFireDamageTimers[unit] = Mathf.Max(0.1f, fireDamageIntervalSeconds);
                unit.TakeDamage(fireDamagePerTick, DamageType.Blunt);
            }
        }

        activeUnitsScratch.Clear();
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

        if (plot.IsWoodenWall)
        {
            ProceduralCityGenerator cityGenerator = FindAnyObjectByType<ProceduralCityGenerator>();
            int width = Mathf.Max(1, plot.Width);
            int height = Mathf.Max(1, plot.Height);

            for (int dx = 0; dx < width; dx++)
            {
                for (int dy = 0; dy < height; dy++)
                {
                    Vector2Int cell = new Vector2Int(plot.Origin.x + dx, plot.Origin.y + dy);
                    StructurePlacer.i?.ClearStructureTilesAt(cell);
                    StructurePlacer.i?.SetWalkableGrassAt(cell);
                    if (MapManager.i != null && MapManager.i.TryGetOverlayTile(cell, out OverlayTile wallTile) && wallTile != null)
                    {
                        if (wallTile.wallHealthBar != null)
                        {
                            wallTile.wallHealthBar.CancelHealthbar();
                            Destroy(wallTile.wallHealthBar.gameObject);
                            wallTile.wallHealthBar = null;
                        }
                        wallTile.wallCurrentHp = 0;
                        wallTile.isBlocked = false;
                        wallTile.blocksLineOfSight = false;
                        wallTile.cityCellType = ProceduralCityGenerator.CellType.Empty;
                    }
                    cityGenerator?.ClearCityWallOrGateCell(cell);
                }
            }
            MapManager.i?.RebuildAccessibilityRegions();
            return;
        }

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
