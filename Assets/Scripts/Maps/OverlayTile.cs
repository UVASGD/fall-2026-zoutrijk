using System.Collections.Generic;
using UnityEngine;

public class OverlayTile : MonoBehaviour
{
    private static readonly HashSet<OverlayTile> visibleTiles = new HashSet<OverlayTile>();

    //A* implementation
    public int G;
    public int H;
    public int F => G + H;
    [HideInInspector] public int heapIndex = -1;

    public Vector2Int gridLocation;

    public bool isBlocked;
    [HideInInspector] public int accessibilityRegionId;
    public int wallMaxHp = 200;
    public int wallCurrentHp = 200;
    [HideInInspector] public WorldspaceHealthbar wallHealthBar;
    private static readonly List<OverlayTile> damagedWallTiles = new List<OverlayTile>();
    public ProceduralCityGenerator.CellType cityCellType = ProceduralCityGenerator.CellType.Empty;
    [Tooltip("Percentage movement cost multiplier (e.g. 75 = 25% faster on roads, 100 = normal).")]
    public int movementCostMultiplier = 100;
    public int coverBonus;
    public bool blocksLineOfSight;

    public OverlayTile previous;
    private SpriteRenderer overlayRenderer;

    private MapObject restingObject; //an object resting on top of the tile
    public MapObject RestingObject => restingObject;

    void Awake()
    {
        overlayRenderer = GetComponent<SpriteRenderer>();
        if (overlayRenderer != null)
        {
            overlayRenderer.enabled = overlayRenderer.color.a > 0f;
        }
    }

    public void InitializeOverlay(Vector2Int gridLoc, int sortingLayerId)
    {
        gridLocation = gridLoc;
        if (overlayRenderer == null) overlayRenderer = GetComponent<SpriteRenderer>();
        if (overlayRenderer != null)
        {
            overlayRenderer.sortingLayerID = sortingLayerId;
            overlayRenderer.color = new Color(1, 1, 1, 0);
            overlayRenderer.enabled = false;
        }
    }

    public static void HideAllVisibleTiles()
    {
        if (visibleTiles.Count == 0) return;

        foreach (OverlayTile tile in new List<OverlayTile>(visibleTiles))
        {
            if (tile != null)
            {
                tile.HideTile();
            }
        }
        visibleTiles.Clear();
    }

    public void ShowTile()
    {
        if (overlayRenderer == null) overlayRenderer = GetComponent<SpriteRenderer>();
        if (overlayRenderer != null)
        {
            overlayRenderer.color = new Color(1, 1, 1, 1); //make it fully visible
            overlayRenderer.enabled = true;
        }
        visibleTiles.Add(this);
    }

    public void HideTile()
    {
        if (overlayRenderer == null) overlayRenderer = GetComponent<SpriteRenderer>();
        if (overlayRenderer != null)
        {
            overlayRenderer.color = new Color(1, 1, 1, 0); //disable its alpha component.
            overlayRenderer.enabled = false;
        }
        visibleTiles.Remove(this);
    }
    public void SetRestingObject(MapObject mObject)
    {
        restingObject = mObject;
    }
    public void ClearRestingObject()
    {
        restingObject = null;
    }

    public bool TakeWallDamage(int damage)
    {
        if (damage <= 0)
        {
            return false;
        }

        if (wallMaxHp <= 0)
        {
            wallMaxHp = 200;
            wallCurrentHp = 200;
        }

        wallCurrentHp = Mathf.Max(0, wallCurrentHp - damage);
        if (wallCurrentHp <= 0)
        {
            if (wallHealthBar != null)
            {
                wallHealthBar.CancelHealthbar();
                Destroy(wallHealthBar.gameObject);
                wallHealthBar = null;
            }
            damagedWallTiles.Remove(this);
            return true;
        }

        EnsureWallHealthBar();
        if (wallHealthBar != null)
        {
            if (!wallHealthBar.barPrompted)
            {
                wallHealthBar.PromptHealthbar();
                wallHealthBar.SetFillColor(new Color(0.85f, 0.55f, 0.25f, 1f));
            }
            wallHealthBar.UpdateBarFill((float)wallCurrentHp / wallMaxHp);
            wallHealthBar.UpdateBarPosition(transform.position);
        }

        if (!damagedWallTiles.Contains(this))
        {
            damagedWallTiles.Add(this);
        }

        return false;
    }

    private void EnsureWallHealthBar()
    {
        if (wallHealthBar != null || BattleUI.i == null)
        {
            return;
        }

        GameObject prefab = FieldCharacter.GetSharedHealthbarPrefab();
        if (prefab == null)
        {
            return;
        }

        GameObject barObj = Instantiate(prefab, BattleUI.i.transform);
        wallHealthBar = barObj.GetComponent<WorldspaceHealthbar>();
    }

    public static void UpdateAllWallHealthbars()
    {
        for (int i = damagedWallTiles.Count - 1; i >= 0; i--)
        {
            OverlayTile tile = damagedWallTiles[i];
            if (tile == null || tile.wallHealthBar == null || !tile.wallHealthBar.barPrompted)
            {
                damagedWallTiles.RemoveAt(i);
                continue;
            }

            tile.wallHealthBar.UpdateBarPosition(tile.transform.position);
        }
    }
}