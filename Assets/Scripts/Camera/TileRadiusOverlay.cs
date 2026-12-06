using UnityEngine;

/// <summary>
/// Manages a grid-aligned <see cref="LineRenderer"/> boundary around a <see cref="FieldCharacter"/>
/// for visualizing radii such as ranged attack range or a general's command aura.
/// </summary>
public class TileRadiusOverlay
{
    private readonly string labelSuffix;
    private readonly Color boundaryColor;
    private LineRenderer boundaryRenderer;
    private FieldCharacter trackedUnit;
    private int trackedRadius = -1;
    private Vector3 trackedCenter;

    public LineRenderer BoundaryRenderer => boundaryRenderer;

    public TileRadiusOverlay(string labelSuffix, Color boundaryColor)
    {
        this.labelSuffix = labelSuffix;
        this.boundaryColor = boundaryColor;
    }

    public void Update(bool shouldShow, FieldCharacter unit, int radius)
    {
        if (!shouldShow || unit == null || unit.TilePosition == null || radius < 0)
        {
            Clear();
            return;
        }

        Vector3 center = unit.GroundWorldPosition;
        if (boundaryRenderer != null && trackedUnit == unit && trackedRadius == radius)
        {
            if ((center - trackedCenter).sqrMagnitude <= 0.000001f)
            {
                return;
            }

            if (TryGetGridAxisSteps(unit.TilePosition, out Vector3 existingXStep, out Vector3 existingYStep))
            {
                SetBoundaryPositions(center, existingXStep, existingYStep, radius);
            }
            return;
        }

        Clear();

        if (MapManager.i == null || MapManager.i.map == null)
        {
            return;
        }

        if (!TryGetGridAxisSteps(unit.TilePosition, out Vector3 xStep, out Vector3 yStep))
        {
            return;
        }

        GameObject boundaryObject = new GameObject($"{unit.name} {labelSuffix}");
        boundaryRenderer = boundaryObject.AddComponent<LineRenderer>();
        boundaryRenderer.useWorldSpace = true;
        boundaryRenderer.loop = true;
        boundaryRenderer.positionCount = 4;
        boundaryRenderer.startWidth = 0.08f;
        boundaryRenderer.endWidth = 0.08f;
        boundaryRenderer.startColor = boundaryColor;
        boundaryRenderer.endColor = boundaryColor;
        boundaryRenderer.sortingLayerName = "Floor Highlight";
        boundaryRenderer.sortingOrder = 5;
        boundaryRenderer.material = new Material(Shader.Find("Sprites/Default"));
        SetBoundaryPositions(center, xStep, yStep, radius);

        trackedUnit = unit;
        trackedRadius = radius;
    }

    public void Clear()
    {
        if (boundaryRenderer != null)
        {
            Object.Destroy(boundaryRenderer.gameObject);
            boundaryRenderer = null;
        }

        trackedUnit = null;
        trackedRadius = -1;
        trackedCenter = default;
    }

    private void SetBoundaryPositions(Vector3 center, Vector3 xStep, Vector3 yStep, int radius)
    {
        float boundaryDistance = radius + 0.5f;
        boundaryRenderer.SetPositions(new[]
        {
            center + (xStep + yStep) * boundaryDistance,
            center + (xStep - yStep) * boundaryDistance,
            center - (xStep + yStep) * boundaryDistance,
            center + (-xStep + yStep) * boundaryDistance
        });
        trackedCenter = center;
    }

    public static bool TryGetGridAxisSteps(OverlayTile origin, out Vector3 xStep, out Vector3 yStep)
    {
        xStep = Vector3.zero;
        yStep = Vector3.zero;
        if (origin == null || MapManager.i == null)
        {
            return false;
        }

        Vector3 originPos = origin.transform.position;
        if (MapManager.i.TryGetOverlayTile(origin.gridLocation + Vector2Int.right, out OverlayTile rightTile) && rightTile != null)
        {
            xStep = rightTile.transform.position - originPos;
        }
        else if (MapManager.i.TryGetOverlayTile(origin.gridLocation + Vector2Int.left, out OverlayTile leftTile) && leftTile != null)
        {
            xStep = originPos - leftTile.transform.position;
        }
        else
        {
            return false;
        }

        if (MapManager.i.TryGetOverlayTile(origin.gridLocation + Vector2Int.up, out OverlayTile upTile) && upTile != null)
        {
            yStep = upTile.transform.position - originPos;
        }
        else if (MapManager.i.TryGetOverlayTile(origin.gridLocation + Vector2Int.down, out OverlayTile downTile) && downTile != null)
        {
            yStep = originPos - downTile.transform.position;
        }
        else
        {
            return false;
        }

        return true;
    }
}
