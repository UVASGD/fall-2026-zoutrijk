using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

public class MouseController : MonoBehaviour
{
    #region fields
    public static MouseController i;
    private PathFinder pathFinder;
    public Vector2 CurrentMousePos => Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;

    private OverlayTile hoveredTile; //the tile that the mouse is currently hovering over
    [SerializeField] private OverlayTile clickedTile; //the last tile that was left clicked
    public event Action<BattleState> updateBattleState;
    public event Action<OverlayTile> deploymentTileClicked;
    private readonly List<OverlayTile> formationPreviewTiles = new List<OverlayTile>();
    private readonly List<OverlayTile> deploymentPreviewTiles = new List<OverlayTile>();
    private readonly List<OverlayTile> rangedSplashPreviewTiles = new List<OverlayTile>();
    private OverlayTile rangedSplashPreviewOrigin;
    private int rangedSplashPreviewRadius = -1;
    private readonly TileRadiusOverlay rangedRangeOverlay = new TileRadiusOverlay("Ranged Range", Color.red);
    private readonly TileRadiusOverlay generalAuraOverlay = new TileRadiusOverlay("General Aura", new Color(1f, 0.41f, 0.71f, 1f));
    private bool isRightDraggingFormation;
    private bool suppressRegularRightClickThisFrame;
    private OverlayTile formationDragOrigin;
    private Vector2 formationDragStartScreen;
    [SerializeField] private float formationDragDeadZonePixels = 16f;
    [SerializeField] private float selectionDragDeadZonePixels = 8f;
    private OverlayTile deploymentDragOrigin;
    private Vector2 deploymentDragStartScreen;
    private float deploymentInputBlockedUntil;

    //unit movement fields
    public List<FieldCharacter> selectedCharacters; //the list of selected fieldCharacters. Right clicking a tile will move the formation.
    private OverlayTile characterToMoveSource; //the tile which the characterToMove resides.
    private bool isSelecting;
    private readonly Queue<IEnumerator> movementQueue = new Queue<IEnumerator>();
    private bool isProcessingMovementQueue;
    public bool MovementPaused => BattleManager.i != null && BattleManager.i.battleSpeed == 0;
    private bool IsRangedAttackModifierHeld => Keyboard.current != null
        && (Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed);
    #endregion

    void Awake()
    {
        i = this;
        pathFinder = new PathFinder();

        selectedCharacters = new List<FieldCharacter>();
    }

    private void Update()
    {
        if (isSelecting)
        {
            BattleUI.i.UpdateSelectorCorner();
        }

        if (Mouse.current == null)
        {
            return;
        }

        if (Mouse.current.leftButton.wasPressedThisFrame)
        {
            OverlayTile.HideAllVisibleTiles();
        }

        if (Mouse.current.rightButton.wasPressedThisFrame && selectedCharacters.Count > 1 && hoveredTile != null)
        {
            formationDragOrigin = hoveredTile;
            formationDragStartScreen = Mouse.current.position.ReadValue();
            isRightDraggingFormation = false;
            ClearFormationPreview();
        }
        else if (Mouse.current.rightButton.isPressed && formationDragOrigin != null && selectedCharacters.Count > 1)
        {
            float dragDistance = Vector2.Distance(Mouse.current.position.ReadValue(), formationDragStartScreen);
            isRightDraggingFormation = dragDistance > formationDragDeadZonePixels;

            if (isRightDraggingFormation)
            {
                UpdateFormationPreview(formationDragOrigin, hoveredTile);
            }
            else
            {
                ClearFormationPreview();
            }
        }
        else if (Mouse.current.rightButton.wasReleasedThisFrame)
        {
            suppressRegularRightClickThisFrame = false;

            if (formationDragOrigin != null && selectedCharacters.Count > 1)
            {
                float dragDistance = Vector2.Distance(Mouse.current.position.ReadValue(), formationDragStartScreen);
                if (dragDistance > formationDragDeadZonePixels)
                {
                    suppressRegularRightClickThisFrame = true;
                    QueueMovement(MoveFormation(selectedCharacters, formationDragOrigin, hoveredTile));
                }
                else
                {
                    HandleRegularRightClick();
                }
            }
            else if (hoveredTile != null)
            {
                HandleRegularRightClick();
            }

            formationDragOrigin = null;
            formationDragStartScreen = Vector2.zero;
            isRightDraggingFormation = false;
            ClearFormationPreview();
        }
    }

    private static bool IsDeploymentPhaseActive()
    {
        return BattleManager.i != null && BattleManager.i.battleState == BattleState.Deployment;
    }

    public void BeginSelection()
    {
        if (IsDeploymentPhaseActive())
        {
            return;
        }

        isSelecting = true;
        BattleUI.i.SetSelecting(true);
    }

    public void EndSelection()
    {
        if (!isSelecting)
        {
            return;
        }

        isSelecting = false;
        BattleUI.i.SetSelecting(false);

        if (IsDeploymentPhaseActive())
        {
            return;
        }

        Vector2 origin = BattleUI.i != null ? BattleUI.i.SelectorOrigin : CurrentMousePos;
        float dragDistance = Vector2.Distance(origin, CurrentMousePos);
        bool addToSelection = IsAddToSelectionHeld;

        if (dragDistance > selectionDragDeadZonePixels)
        {
            List<FieldCharacter> highlightedUnits = HighlightAllUnitsInRegion(origin, CurrentMousePos);
            SelectUnits(highlightedUnits, addToSelection);
            return;
        }

        clickedTile = hoveredTile;
        clickedTile?.ShowTile();

        FieldCharacter clickedCharacter = GetFieldCharacterAtMousePosition();
        MapObject clickedObject = clickedCharacter != null
            ? clickedCharacter
            : clickedTile != null ? clickedTile.RestingObject : null;

        if (clickedObject != null)
        {
            if (clickedCharacter != null && clickedCharacter.PlayerControlled)
            {
                SelectUnits(new List<FieldCharacter> { clickedCharacter }, addToSelection);
            }
            else if (!addToSelection)
            {
                updateBattleState?.Invoke(BattleState.UnitSelected);
                ClearSelectedUnits();
            }
        }
    }

    public void HandleUpdate(BattleState battleState)
    {
        if (Mouse.current == null || MainCam == null)
        {
            return;
        }

        OverlayTile focusedTile = GetOverlayTileFromMousePos();

        if (focusedTile != null)
        {
            transform.position = focusedTile.transform.position;
        }

        UpdateUnitRadiusOverlays(battleState);
        UpdateRangedSplashPreview(battleState);
        HandleFocusedTile(battleState);
    }

    private void UpdateUnitRadiusOverlays(BattleState battleState)
    {
        if (battleState != BattleState.UnitSelected || selectedCharacters == null || selectedCharacters.Count == 0)
        {
            rangedRangeOverlay.Update(false, null, -1);
            generalAuraOverlay.Update(false, null, -1);
            return;
        }

        FieldCharacter selectedRangedUnit = null;
        FieldCharacter selectedGeneral = null;
        for (int i = 0; i < selectedCharacters.Count; i++)
        {
            FieldCharacter unit = selectedCharacters[i];
            if (unit == null || unit.IsDead)
            {
                continue;
            }

            if (selectedRangedUnit == null && unit.IsRanged)
            {
                selectedRangedUnit = unit;
            }

            if (selectedGeneral == null && unit.IsGeneral)
            {
                selectedGeneral = unit;
            }

            if (selectedRangedUnit != null && selectedGeneral != null)
            {
                break;
            }
        }

        int rangedRadius = selectedRangedUnit != null ? selectedRangedUnit.MaximumRangedRange : -1;
        rangedRangeOverlay.Update(true, selectedRangedUnit, rangedRadius);

        int generalRadius = selectedGeneral != null ? selectedGeneral.GeneralAuraRadius : -1;
        generalAuraOverlay.Update(true, selectedGeneral, generalRadius);
    }

    private void UpdateRangedSplashPreview(BattleState battleState)
    {
        if (battleState != BattleState.UnitSelected
            || hoveredTile == null
            || !IsRangedAttackModifierHeld
            || selectedCharacters == null
            || selectedCharacters.Count == 0)
        {
            ClearRangedSplashPreview();
            return;
        }

        int splashRadius = -1;
        for (int i = 0; i < selectedCharacters.Count; i++)
        {
            FieldCharacter unit = selectedCharacters[i];
            if (unit != null && !unit.IsDead && unit.IsRanged && unit.RangedProjectile != null)
            {
                int effective = BattleManager.GetEffectiveSplashRadius(unit, selectedCharacters);
                if (effective > splashRadius)
                {
                    splashRadius = effective;
                }
            }
        }

        if (splashRadius < 0)
        {
            ClearRangedSplashPreview();
            return;
        }

        if (rangedSplashPreviewOrigin == hoveredTile && rangedSplashPreviewRadius == splashRadius)
        {
            return;
        }

        ClearRangedSplashPreview();
        rangedSplashPreviewOrigin = hoveredTile;
        rangedSplashPreviewRadius = splashRadius;

        if (MapManager.i == null || MapManager.i.map == null)
        {
            return;
        }

        Vector2Int origin = hoveredTile.gridLocation;
        for (int dx = -splashRadius; dx <= splashRadius; dx++)
        {
            for (int dy = -splashRadius; dy <= splashRadius; dy++)
            {
                if (MapManager.i.TryGetOverlayTile(new Vector2Int(origin.x + dx, origin.y + dy), out OverlayTile tile) && tile != null)
                {
                    tile.ShowTile();
                    rangedSplashPreviewTiles.Add(tile);
                }
            }
        }
    }

    private void ClearRangedSplashPreview()
    {
        foreach (OverlayTile tile in rangedSplashPreviewTiles)
        {
            if (tile != null)
            {
                tile.HideTile();
            }
        }

        rangedSplashPreviewTiles.Clear();
        rangedSplashPreviewOrigin = null;
        rangedSplashPreviewRadius = -1;

        if (selectedCharacters != null)
        {
            selectedCharacters.ForEach(unit => unit.TargetTile?.ShowTile());
        }

        clickedTile?.ShowTile();
    }
    private void HandleFocusedTile(BattleState battleState)
    {
        if (battleState == BattleState.Deployment)
        {
            if (Time.unscaledTime < deploymentInputBlockedUntil)
            {
                CancelDeploymentInput();
                return;
            }

            if (Mouse.current.leftButton.wasPressedThisFrame)
            {
                if (IsPointerOverUI())
                {
                    CancelDeploymentInput();
                    return;
                }

                deploymentDragOrigin = hoveredTile;
                deploymentDragStartScreen = Mouse.current.position.ReadValue();
                ClearDeploymentPreview();
            }
            else if (Mouse.current.leftButton.isPressed && deploymentDragOrigin != null)
            {
                float dragDistance = Vector2.Distance(Mouse.current.position.ReadValue(), deploymentDragStartScreen);
                if (dragDistance > formationDragDeadZonePixels)
                {
                    UpdateDeploymentPreview(deploymentDragOrigin, hoveredTile);
                }
            }
            else if (Mouse.current.leftButton.wasReleasedThisFrame)
            {
                if (IsPointerOverUI())
                {
                    CancelDeploymentInput();
                    return;
                }

                if (deploymentDragOrigin != null)
                {
                    float dragDistance = Vector2.Distance(Mouse.current.position.ReadValue(), deploymentDragStartScreen);
                    if (dragDistance > formationDragDeadZonePixels)
                    {
                        if (BattleSetup.i != null)
                        {
                            BattleSetup.i.DeploySelectedUnits(deploymentPreviewTiles);
                        }
                        else
                        {
                            foreach (OverlayTile tile in deploymentPreviewTiles)
                            {
                                deploymentTileClicked?.Invoke(tile);
                            }
                        }
                    }
                    else
                    {
                        TryDeployOnTile(deploymentDragOrigin);
                    }
                }

                deploymentDragOrigin = null;
                deploymentDragStartScreen = Vector2.zero;
                ClearDeploymentPreview();
            }

            return;
        }

        if (battleState == BattleState.CheckingLOS && clickedTile != null && hoveredTile != null)
        {
            MapManager.i.UpdateLOSIndicator(clickedTile, hoveredTile);
        }
        else if (Keyboard.current.rKey.wasPressedThisFrame && battleState == BattleState.UnitSelected)
        {
            updateBattleState?.Invoke(BattleState.CheckingLOS);
        }
    }

    public void SuppressDeploymentInput(float duration)
    {
        deploymentInputBlockedUntil = Mathf.Max(
            deploymentInputBlockedUntil,
            Time.unscaledTime + Mathf.Max(0f, duration));
        CancelDeploymentInput();
    }

    private void CancelDeploymentInput()
    {
        deploymentDragOrigin = null;
        deploymentDragStartScreen = Vector2.zero;
        ClearDeploymentPreview();
    }

    private bool IsPointerOverUI()
    {
        return DeploymentPhaseUI.i != null && DeploymentPhaseUI.i.IsPointerOverDeploymentUI();
    }

    private void TryDeployOnTile(OverlayTile tile)
    {
        if (tile == null || tile.RestingObject != null)
        {
            AudioManager.Instance?.PlaySfx(AudioId.clickError);
            return;
        }

        if (BattleSetup.i != null && !BattleSetup.i.IsTileInPlayerDeploymentZone(tile))
        {
            AudioManager.Instance?.PlaySfx(AudioId.clickError);
            return;
        }

        deploymentTileClicked?.Invoke(tile);
    }

    private void UpdateDeploymentPreview(OverlayTile origin, OverlayTile destination)
    {
        ClearDeploymentPreview();

        if (origin == null || destination == null)
        {
            return;
        }

        if (BattleSetup.i != null && !BattleSetup.i.IsTileInPlayerDeploymentZone(origin))
        {
            return;
        }

        int unitCount = BattleSetup.i != null ? BattleSetup.i.SelectedUnitCount : 0;
        if (unitCount <= 0)
        {
            return;
        }

        Vector2Int dragDelta = destination.gridLocation - origin.gridLocation;
        Vector2Int rotatedDelta = new Vector2Int(-dragDelta.x - dragDelta.y, -dragDelta.x + dragDelta.y);
        bool useHorizontalAxis = Mathf.Abs(rotatedDelta.x) > Mathf.Abs(rotatedDelta.y)
            || (Mathf.Abs(rotatedDelta.x) == Mathf.Abs(rotatedDelta.y)
                && rotatedDelta.x * rotatedDelta.y >= 0);
        Vector2Int axis = useHorizontalAxis
            ? new Vector2Int((int)Mathf.Sign(rotatedDelta.x), 0)
            : new Vector2Int(0, (int)Mathf.Sign(rotatedDelta.y));

        if (axis == Vector2Int.zero)
        {
            axis = new Vector2Int(0, 1);
        }

        int depth = Mathf.Clamp(Mathf.Max(Mathf.Abs(rotatedDelta.x), Mathf.Abs(rotatedDelta.y)), 1, unitCount);
        int width = Mathf.Max(1, Mathf.CeilToInt((float)unitCount / depth));
        int spacing = BattleSetup.i != null ? BattleSetup.i.SelectedUnitFormationFootprint : 1;
        Vector2Int side = new Vector2Int(axis.y, -axis.x);
        int index = 0;

        for (int rank = 0; rank < depth && index < unitCount; rank++)
        {
            for (int file = 0; file < width && index < unitCount; file++)
            {
                Vector2Int location = origin.gridLocation + (axis * (rank * spacing)) + (side * (file * spacing));
                if (MapManager.i != null
                    && MapManager.i.TryGetOverlayTile(location, out OverlayTile tile)
                    && tile != null
                    && tile.RestingObject == null
                    && (BattleSetup.i == null || BattleSetup.i.IsTileInPlayerDeploymentZone(tile)))
                {
                    tile.ShowTile();
                    deploymentPreviewTiles.Add(tile);
                }

                index++;
            }
        }
    }

    private void ClearDeploymentPreview()
    {
        foreach (OverlayTile tile in deploymentPreviewTiles)
        {
            if (tile != null)
            {
                tile.HideTile();
            }
        }

        deploymentPreviewTiles.Clear();
    }

    private void HandleRegularRightClick()
    {
        if (hoveredTile == null)
        {
            if (selectedCharacters.Count > 0)
            {
                AudioManager.Instance?.PlaySfx(AudioId.clickError);
            }
            return;
        }

        bool isWallOrGate = hoveredTile.cityCellType == ProceduralCityGenerator.CellType.Wall
            || hoveredTile.cityCellType == ProceduralCityGenerator.CellType.Gate;
        bool isWoodenWall = hoveredTile.cityCellType == ProceduralCityGenerator.CellType.Wall && hoveredTile.wallMaxHp <= 100;
        bool allSelectedAreRanged = selectedCharacters.Count > 0
            && selectedCharacters.All(unit => unit == null || unit.IsRanged);
        bool targetInaccessibleToRanged = allSelectedAreRanged
            && hoveredTile.RestingObject == null
            && MapManager.i != null
            && selectedCharacters.Any(unit => unit != null && unit.TilePosition != null && !MapManager.i.IsTileAccessibleFrom(unit.TilePosition, hoveredTile));

        if ((IsRangedAttackModifierHeld || (isWallOrGate && HasSelectedSiegeUnit()) || (isWoodenWall && allSelectedAreRanged) || targetInaccessibleToRanged)
            && selectedCharacters.Count > 0
            && HasSelectedRangedUnit())
        {
            if (IssueGroundRangedOrder(hoveredTile))
            {
                AudioManager.Instance?.PlaySfx(AudioId.commandSound);
            }
            else
            {
                AudioManager.Instance?.PlaySfx(AudioId.clickError);
            }
            return;
        }

        if (hoveredTile.RestingObject == null)
        {
            foreach (FieldCharacter unit in selectedCharacters)
            {
                if (unit != null && !unit.IsDead && !unit.IsShattered)
                {
                    unit.BeginExplicitMoveOrder();
                }
            }

            if (selectedCharacters.Count > 1)
            {
                QueueMovement(MoveFormation(selectedCharacters, hoveredTile));
            }
            if (selectedCharacters.Count == 1)
            {
                QueueMovement(MoveCharacter(selectedCharacters[0], hoveredTile));
            }
        }
        else if (hoveredTile.RestingObject is FieldCharacter restingCharacter && selectedCharacters.Count > 0)
        {
            if (!restingCharacter.PlayerControlled)
            {
                List<FieldCharacter> nearbyEnemies = GatherFormationAroundEnemy(restingCharacter, 6);
                if (!IssueFormationAttackOrder(nearbyEnemies, restingCharacter))
                {
                    AudioManager.Instance?.PlaySfx(AudioId.clickError);
                }
            }
            else
            {
                AudioManager.Instance?.PlaySfx(AudioId.clickError);
            }
        }
        else if (selectedCharacters.Count > 0)
        {
            AudioManager.Instance?.PlaySfx(AudioId.clickError);
        }
    }

    private bool HasSelectedSiegeUnit()
    {
        if (selectedCharacters == null) return false;
        foreach (FieldCharacter unit in selectedCharacters)
        {
            if (unit != null
                && !unit.IsDead
                && !unit.IsShattered
                && unit.IsRanged
                && unit.RangedProjectile != null
                && unit.RangedProjectile.LeaveCraterOnImpact)
            {
                return true;
            }
        }
        return false;
    }

    private bool HasSelectedRangedUnit()
    {
        if (selectedCharacters == null) return false;
        foreach (FieldCharacter unit in selectedCharacters)
        {
            if (unit != null && !unit.IsDead && !unit.IsShattered && unit.IsRanged)
            {
                return true;
            }
        }
        return false;
    }

    private bool IssueGroundRangedOrder(OverlayTile targetTile)
    {
        if (targetTile == null || selectedCharacters == null)
        {
            return false;
        }

        bool anyFired = false;
        foreach (FieldCharacter unit in selectedCharacters)
        {
            if (unit != null && !unit.IsDead && !unit.IsShattered && unit.IsRanged)
            {
                if (unit.SetGroundAttackTarget(targetTile))
                {
                    anyFired = true;
                }
            }
        }
        return anyFired;
    }

    /// <summary>
    /// Issues rank-matched lateral attack orders so formations clash across their frontlines
    /// rather than piling onto a single enemy tile.
    /// </summary>
    public bool IssueFormationAttackOrder(List<FieldCharacter> targetFormation, FieldCharacter primaryTarget = null)
    {
        if (selectedCharacters == null || selectedCharacters.Count == 0)
        {
            return false;
        }

        List<FieldCharacter> livingTargets = new List<FieldCharacter>();
        if (targetFormation != null)
        {
            foreach (FieldCharacter t in targetFormation)
            {
                if (t != null && !t.IsDead && !t.PlayerControlled && t.TilePosition != null)
                {
                    livingTargets.Add(t);
                }
            }
        }

        if (livingTargets.Count == 0 && primaryTarget != null && !primaryTarget.IsDead && !primaryTarget.PlayerControlled)
        {
            livingTargets.Add(primaryTarget);
        }

        if (livingTargets.Count == 0)
        {
            return false;
        }

        bool allSelectedAreRanged = selectedCharacters.All(unit => unit == null || unit.IsRanged);
        List<FieldCharacter> eligibleAttackers = new List<FieldCharacter>();
        foreach (FieldCharacter attacker in selectedCharacters)
        {
            if (attacker == null || attacker.IsDead || attacker.IsShattered)
            {
                continue;
            }

            if (attacker.IsRanged && !IsRangedAttackModifierHeld && !allSelectedAreRanged)
            {
                continue;
            }

            eligibleAttackers.Add(attacker);
        }

        if (eligibleAttackers.Count == 0)
        {
            return false;
        }

        if (eligibleAttackers.Count == 1)
        {
            FieldCharacter soloTarget = primaryTarget != null && !primaryTarget.IsDead
                ? primaryTarget
                : livingTargets.OrderBy(t => eligibleAttackers[0].GetTileDistanceTo(t)).First();
            eligibleAttackers[0].SetAttackTarget(soloTarget);
            return true;
        }

        Vector2 attackerCenter = ComputeGridCenter(eligibleAttackers);
        Vector2 targetCenter = ComputeGridCenter(livingTargets);
        Vector2 attackDir = (targetCenter - attackerCenter).normalized;
        if (attackDir.sqrMagnitude < 0.0001f)
        {
            attackDir = Vector2.up;
        }
        Vector2 sideDir = new Vector2(-attackDir.y, attackDir.x);

        eligibleAttackers.Sort((a, b) => CompareLateralThenDepth(a, b, sideDir, attackDir));
        livingTargets.Sort((a, b) => CompareLateralThenDepth(a, b, sideDir, -attackDir));

        for (int i = 0; i < eligibleAttackers.Count; i++)
        {
            int laneIndex = livingTargets.Count == 1
                ? 0
                : Mathf.RoundToInt((float)i / (eligibleAttackers.Count - 1) * (livingTargets.Count - 1));
            laneIndex = Mathf.Clamp(laneIndex, 0, livingTargets.Count - 1);
            eligibleAttackers[i].SetAttackTarget(livingTargets[laneIndex]);
        }

        return true;
    }

    private static List<FieldCharacter> GatherFormationAroundEnemy(FieldCharacter centerEnemy, int maxRadius)
    {
        List<FieldCharacter> group = new List<FieldCharacter>();
        if (centerEnemy == null) return group;

        foreach (FieldCharacter character in FieldCharacter.ActiveCharacters)
        {
            if (character == null || character.IsDead || character.PlayerControlled || character.TilePosition == null)
            {
                continue;
            }

            if (centerEnemy.GetTileDistanceTo(character) <= maxRadius)
            {
                group.Add(character);
            }
        }

        return group;
    }

    private static Vector2 ComputeGridCenter(List<FieldCharacter> units)
    {
        Vector2 sum = Vector2.zero;
        int count = 0;
        foreach (FieldCharacter u in units)
        {
            if (u != null && u.TilePosition != null)
            {
                sum += (Vector2)u.TilePosition.gridLocation;
                count++;
            }
        }
        return count > 0 ? sum / count : Vector2.zero;
    }

    private static int CompareLateralThenDepth(FieldCharacter a, FieldCharacter b, Vector2 sideDir, Vector2 forwardDir)
    {
        Vector2 posA = a.TilePosition != null ? (Vector2)a.TilePosition.gridLocation : (Vector2)a.transform.position;
        Vector2 posB = b.TilePosition != null ? (Vector2)b.TilePosition.gridLocation : (Vector2)b.transform.position;

        float latA = Vector2.Dot(posA, sideDir);
        float latB = Vector2.Dot(posB, sideDir);
        int latCmp = latA.CompareTo(latB);
        if (latCmp != 0) return latCmp;

        // Front-most units first
        float depthA = Vector2.Dot(posA, forwardDir);
        float depthB = Vector2.Dot(posB, forwardDir);
        return depthB.CompareTo(depthA);
    }

    private List<FieldCharacter> HighlightAllUnitsInRegion(Vector2 origin, Vector2 destination)
    {
        List<FieldCharacter> highlightedUnits = new List<FieldCharacter>();
        Vector2 min = Vector2.Min(origin, destination);
        Rect selectionRect = new Rect(min, Vector2.Max(origin, destination) - min);

        foreach (FieldCharacter character in FieldCharacter.ActiveCharacters)
        {
            if (character == null || character.IsDead || !character.gameObject.activeInHierarchy) continue;
            if (character == null || !character.gameObject.activeInHierarchy || !character.PlayerControlled)
            {
                continue;
            }

            if (GetCharacterScreenRect(character).Overlaps(selectionRect))
            {
                character.TargetTile?.ShowTile();
                highlightedUnits.Add(character);
            }
        }

        return highlightedUnits;
    }

    private FieldCharacter GetFieldCharacterAtMousePosition()
    {
        if (MainCam == null || Mouse.current == null)
        {
            return null;
        }

        Vector2 worldPosition = MainCam.ScreenToWorldPoint(Mouse.current.position.ReadValue());
        FieldCharacter selectedCharacter = null;
        int highestSortingOrder = int.MinValue;

        foreach (FieldCharacter character in FieldCharacter.ActiveCharacters)
        {
            if (character == null || character.IsDead || !character.gameObject.activeInHierarchy) continue;
            if (character == null || !character.gameObject.activeInHierarchy)
            {
                continue;
            }

            if (!character.CollisionBounds.Contains(worldPosition))
            {
                continue;
            }

            SpriteRenderer renderer = character.SpriteHandler != null
                ? character.SpriteHandler.CharacterRenderer
                : null;
            int sortingOrder = renderer != null ? renderer.sortingOrder : 0;
            if (sortingOrder >= highestSortingOrder)
            {
                highestSortingOrder = sortingOrder;
                selectedCharacter = character;
            }
        }

        return selectedCharacter;
    }

    private Rect GetCharacterScreenRect(FieldCharacter character)
    {
        if (MainCam == null)
        {
            return Rect.zero;
        }

        Bounds bounds = character.CollisionBounds;
        Vector3 min = MainCam.WorldToScreenPoint(bounds.min);
        Vector3 max = MainCam.WorldToScreenPoint(bounds.max);
        return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }

    private Camera cachedMainCamera;
    private Camera MainCam => cachedMainCamera != null ? cachedMainCamera : (cachedMainCamera = Camera.main);

    public OverlayTile GetOverlayTileFromMousePos()
    {
        if (Mouse.current == null || MainCam == null)
        {
            hoveredTile = null;
            return null;
        }

        Vector2 mousePosition = MainCam.ScreenToWorldPoint(Mouse.current.position.ReadValue());
        hoveredTile = GetOverlayTileFromPosition(mousePosition);
        return hoveredTile;
    }

    public OverlayTile GetOverlayTileFromPosition(Vector2 position)
    {
        if (MapManager.i != null && MapManager.i.WalkableMap != null && MapManager.i.WalkableMap.layoutGrid != null)
        {
            Vector3Int cell = MapManager.i.WalkableMap.layoutGrid.WorldToCell(position);
            if (MapManager.i.TryGetOverlayTile(new Vector2Int(cell.x, cell.y), out OverlayTile gridTile))
            {
                hoveredTile = gridTile;
                return gridTile;
            }
            return null;
        }

        var focusedTileHit = GetTileFromPos(position);
        if (focusedTileHit.HasValue)
        {
            GameObject overlayTile = focusedTileHit.Value.collider.gameObject;
            hoveredTile = overlayTile.GetComponent<OverlayTile>();
            return hoveredTile;
        }

        return null;
    }
    public RaycastHit2D? GetFocusedOnTile()
    {
        if (MainCam == null || Mouse.current == null)
        {
            return null;
        }

        Vector2 mousePosition = MainCam.ScreenToWorldPoint(Mouse.current.position.ReadValue());

        return GetTileFromPos(mousePosition);
    }

    /// <summary>
    /// Helper function for GetFocusedOnTile.
    /// </summary>
    /// <param name="mousePos"></param>
    /// <returns></returns>
    private RaycastHit2D? GetTileFromPos(Vector2 mousePos)
    {
        RaycastHit2D[] hits = Physics2D.RaycastAll(mousePos, Vector2.zero);

        if (hits.Length > 0)
        {
            return hits.OrderByDescending(i => i.collider.transform.position.z).First();
        }

        return null;
    }

    /// <summary>
    /// Moves a field character on the grid. Uses a coroutine to display the A* pathfinding arrows correctly. Adding parameters allows for multiple movements simultaneously.
    /// </summary>
    /// <returns></returns>
    public void QueueMovement(IEnumerator movementRoutine)
    {
        if (movementRoutine == null)
        {
            return;
        }

        StartCoroutine(movementRoutine);
    }

    private IEnumerator MoveCharacter(FieldCharacter toMove, OverlayTile destination)
    {
        List<OverlayTile> path = pathFinder.FindPath(toMove.TilePosition, destination);
        if (path == null || (path.Count == 0 && toMove.TilePosition != destination))
        {
            AudioManager.Instance?.PlaySfx(AudioId.clickError);
            yield break;
        }

        if (path.Count > 0)
        {
            AudioManager.Instance?.PlaySfx(AudioId.commandSound);
        }

        while (MovementPaused)
        {
            yield return null;
        }

        yield return MoveCharacterAlongPath(toMove, destination, path, true, null);
    }

    private IEnumerator MoveCharacterAlongPath(FieldCharacter toMove, OverlayTile destination, List<OverlayTile> path, bool drawPathArrows, Action onComplete)
    {
        if (path == null)
        {
            yield break;
        }

        bool isStationaryMove = path.Count == 0 && toMove.TilePosition == destination;
        if (path.Count == 0 && !isStationaryMove)
        {
            yield break;
        }

        if (drawPathArrows && path.Count > 0)
        {
            MapManager.i.DestroyPathfindingArrows();
        }

        try
        {
            OverlayTile previousTarget = toMove.TargetTile;
            if (previousTarget != null && previousTarget != destination)
            {
                previousTarget.HideTile();
            }

            if (toMove.TilePosition != null)
            {
                toMove.TilePosition.HideTile();
                toMove.TilePosition.ClearRestingObject();
            }

            if (path.Count > 0)
            {
                destination?.ShowTile();
                int requestVersion = toMove.SetMoveOrders(path);
                yield return toMove.FollowPath(requestVersion);

                if (!toMove.IsMovementRequestCurrent(requestVersion))
                {
                    yield break;
                }
            }

            if (destination != null)
            {
                destination.SetRestingObject(toMove);
                destination.ShowTile();
            }
        }
        finally
        {
            if (drawPathArrows && path.Count > 0)
            {
                MapManager.i.DestroyPathfindingArrows();
            }

            onComplete?.Invoke();
        }
    }

    private IEnumerator MoveFormation(List<FieldCharacter> units, OverlayTile destination)
    {
        if (!TryBuildFormationMovePlan(units, destination, out List<FormationMovePlan> movePlan))
        {
            AudioManager.Instance?.PlaySfx(AudioId.clickError);
            yield break;
        }

        if (movePlan != null && movePlan.Count > 0)
        {
            AudioManager.Instance?.PlaySfx(AudioId.commandSound);
        }

        yield return MoveFormationInternal(units, movePlan);
    }

    private IEnumerator MoveFormation(List<FieldCharacter> units, OverlayTile origin, OverlayTile dragTarget)
    {
        if (!TryBuildFormationMovePlan(units, origin, dragTarget, out List<FormationMovePlan> movePlan))
        {
            AudioManager.Instance?.PlaySfx(AudioId.clickError);
            yield break;
        }

        if (movePlan != null && movePlan.Count > 0)
        {
            AudioManager.Instance?.PlaySfx(AudioId.commandSound);
        }

        yield return MoveFormationInternal(units, movePlan);
    }

    private IEnumerator MoveFormationInternal(List<FieldCharacter> units, List<FormationMovePlan> movePlan)
    {
        if (movePlan == null || movePlan.Count == 0)
        {
            yield break;
        }

        float formationSpeed = units
            .Where(unit => unit != null)
            .Select(unit => unit.MoveSpeedForFormation(units))
            .DefaultIfEmpty(0f)
            .Min();

        foreach (var unit in units)
        {
            if (unit != null && !unit.IsDead && !unit.IsShattered)
            {
                unit.BeginExplicitMoveOrder();
                unit.SetFormationMoveSpeed(formationSpeed);
            }

            if (unit != null && unit.TilePosition != null)
            {
                unit.TilePosition.ClearRestingObject();
            }
        }

        List<Coroutine> moveCoroutines = new List<Coroutine>();

        foreach (var move in movePlan)
        {
            if (move.Unit == null || move.TargetTile == null)
            {
                continue;
            }

            while (MovementPaused)
            {
                yield return null;
            }

            moveCoroutines.Add(StartCoroutine(MoveCharacterAlongPath(move.Unit, move.TargetTile, move.Path, false, null)));
        }

        foreach (var moveCoroutine in moveCoroutines)
        {
            if (moveCoroutine != null)
            {
                yield return moveCoroutine;
            }
        }

        foreach (var unit in units)
        {
            if (unit != null)
            {
                unit.ClearFormationMoveSpeed();
            }
        }
    }

    private bool TryBuildFormationMovePlan(List<FieldCharacter> units, OverlayTile destination, out List<FormationMovePlan> movePlan)
    {
        movePlan = new List<FormationMovePlan>();

        if (units == null || units.Count == 0 || destination == null || MapManager.i == null)
        {
            return false;
        }

        List<FieldCharacter> activeUnits = units
            .Where(unit => unit != null && unit.TilePosition != null)
            .Distinct()
            .ToList();
        if (activeUnits.Count == 0)
        {
            return false;
        }

        return TryBuildFormationMovePlan(activeUnits, destination, destination, out movePlan);
    }

    private bool TryBuildFormationMovePlan(List<FieldCharacter> units, OverlayTile origin, OverlayTile dragTarget, out List<FormationMovePlan> movePlan)
    {
        movePlan = new List<FormationMovePlan>();

        if (units == null || units.Count == 0 || origin == null || dragTarget == null || MapManager.i == null)
        {
            return false;
        }

        List<FieldCharacter> activeUnits = units
            .Where(unit => unit != null && unit.TilePosition != null)
            .Distinct()
            .ToList();
        if (activeUnits.Count == 0)
        {
            return false;
        }

        List<Vector2Int> targetLocations = GetFormationTargetLocations(activeUnits, origin, dragTarget);
        if (targetLocations.Count < activeUnits.Count)
        {
            return false;
        }

        HashSet<OverlayTile> selectedTiles = new HashSet<OverlayTile>(activeUnits.Select(unit => unit.TilePosition));
        HashSet<OverlayTile> reservedTargetTiles = new HashSet<OverlayTile>();

        for (int i = 0; i < activeUnits.Count; i++)
        {
            if (i >= targetLocations.Count)
            {
                return false;
            }

            FieldCharacter unit = activeUnits[i];
            Vector2Int targetLocation = targetLocations[i];

            MapManager.i.TryGetOverlayTile(targetLocation, out OverlayTile targetTile);
            if (!IsFormationTargetAvailable(targetTile, selectedTiles)
                || reservedTargetTiles.Contains(targetTile))
            {
                targetTile = GetNearestFreeFormationTile(
                    targetLocation,
                    selectedTiles,
                    reservedTargetTiles);
            }

            if (targetTile == null || reservedTargetTiles.Contains(targetTile))
            {
                return false;
            }

            if (!MapManager.i.IsTileAccessibleFrom(unit.TilePosition, targetTile))
            {
                return false;
            }

            List<OverlayTile> path = pathFinder.FindPath(unit.TilePosition, targetTile, selectedTiles);
            if (path.Count == 0 && unit.TilePosition != targetTile)
            {
                targetTile = GetNearestReachableFormationTile(
                    unit,
                    targetLocation,
                    selectedTiles,
                    reservedTargetTiles);
                if (targetTile == null)
                {
                    return false;
                }

                path = pathFinder.FindPath(unit.TilePosition, targetTile, selectedTiles);
            }

            reservedTargetTiles.Add(targetTile);
            movePlan.Add(new FormationMovePlan
            {
                Unit = unit,
                TargetTile = targetTile,
                Path = path
            });
        }

        return true;
    }

    private List<Vector2Int> GetFormationTargetLocations(List<FieldCharacter> units, OverlayTile origin, OverlayTile dragTarget)
    {
        List<Vector2Int> targetLocations = new List<Vector2Int>();

        if (units == null || units.Count == 0 || origin == null || dragTarget == null)
        {
            return targetLocations;
        }

        Vector2Int dragDelta = dragTarget.gridLocation - origin.gridLocation;
        if (dragDelta == Vector2Int.zero)
        {
            Vector2Int formationAnchor = Vector2Int.zero;
            foreach (FieldCharacter unit in units)
            {
                if (unit != null && unit.TilePosition != null)
                {
                    formationAnchor += unit.TilePosition.gridLocation;
                }
            }

            if (units.Count > 0)
            {
                formationAnchor /= units.Count;
            }

            foreach (FieldCharacter unit in units)
            {
                if (unit == null || unit.TilePosition == null)
                {
                    continue;
                }

                Vector2Int relativeOffset = unit.TilePosition.gridLocation - formationAnchor;
                targetLocations.Add(dragTarget.gridLocation + relativeOffset);
            }

            return targetLocations;
        }

        Vector2Int axis = SnapToEightWayGridAxis(dragDelta);
        int dragMagnitude = Mathf.Max(1, Mathf.RoundToInt(Vector2.Dot(dragDelta, axis) / (float)axis.sqrMagnitude));
        int deepCount = Mathf.Clamp(dragMagnitude, 1, units.Count);
        int wideCount = Mathf.Max(1, Mathf.CeilToInt((float)units.Count / deepCount));

        Vector2Int side = new Vector2Int(axis.y, -axis.x);
        int spacing = 1;
        foreach (FieldCharacter u in units)
        {
            if (u != null && u.FormationFootprint > spacing)
            {
                spacing = u.FormationFootprint;
            }
        }

        int index = 0;
        for (int rank = 0; rank < deepCount && index < units.Count; rank++)
        {
            int rowSize = Mathf.Max(1, units.Count - (rank * wideCount));
            rowSize = Mathf.Min(rowSize, wideCount);

            for (int file = 0; file < rowSize && index < units.Count; file++)
            {
                Vector2Int offset = (axis * (rank * spacing)) + (side * (file * spacing));
                targetLocations.Add(origin.gridLocation + offset);
                index++;
            }
        }

        return targetLocations;
    }

    private static Vector2Int SnapToEightWayGridAxis(Vector2Int dragDelta)
    {
        if (dragDelta == Vector2Int.zero)
        {
            return new Vector2Int(0, 1);
        }

        float angle = Mathf.Atan2(dragDelta.y, dragDelta.x);
        int octant = Mathf.RoundToInt(angle / (Mathf.PI * 0.25f));
        float snappedAngle = octant * (Mathf.PI * 0.25f);
        return new Vector2Int(
            Mathf.RoundToInt(Mathf.Cos(snappedAngle)),
            Mathf.RoundToInt(Mathf.Sin(snappedAngle)));
    }

    private OverlayTile GetNearestFreeFormationTile(
        Vector2Int desiredLocation,
        HashSet<OverlayTile> selectedTiles,
        HashSet<OverlayTile> reservedTargetTiles)
    {
        if (MapManager.i == null || MapManager.i.map == null)
        {
            return null;
        }

        OverlayTile nearestTile = null;
        int nearestDistance = int.MaxValue;
        foreach (OverlayTile tile in MapManager.i.map.Values)
        {
            if (!IsFormationTargetAvailable(tile, selectedTiles)
                || reservedTargetTiles.Contains(tile))
            {
                continue;
            }

            int distance = Mathf.Max(
                Mathf.Abs(tile.gridLocation.x - desiredLocation.x),
                Mathf.Abs(tile.gridLocation.y - desiredLocation.y));
            if (distance < nearestDistance)
            {
                nearestTile = tile;
                nearestDistance = distance;
            }
        }

        return nearestTile;
    }

    private OverlayTile GetNearestReachableFormationTile(
        FieldCharacter unit,
        Vector2Int desiredLocation,
        HashSet<OverlayTile> selectedTiles,
        HashSet<OverlayTile> reservedTargetTiles)
    {
        if (unit == null || MapManager.i == null || MapManager.i.map == null)
        {
            return null;
        }

        OverlayTile nearestTile = null;
        int nearestDistance = int.MaxValue;
        foreach (OverlayTile tile in MapManager.i.map.Values)
        {
            if (!IsFormationTargetAvailable(tile, selectedTiles)
                || reservedTargetTiles.Contains(tile))
            {
                continue;
            }

            int distance = Mathf.Max(
                Mathf.Abs(tile.gridLocation.x - desiredLocation.x),
                Mathf.Abs(tile.gridLocation.y - desiredLocation.y));
            if (distance >= nearestDistance)
            {
                continue;
            }

            List<OverlayTile> path = pathFinder.FindPath(unit.TilePosition, tile, selectedTiles);
            if (path.Count == 0 && unit.TilePosition != tile)
            {
                continue;
            }

            nearestTile = tile;
            nearestDistance = distance;
        }

        return nearestTile;
    }

    private void UpdateFormationPreview(OverlayTile origin, OverlayTile destination)
    {
        ClearFormationPreview();

        if (origin == null || selectedCharacters == null || selectedCharacters.Count <= 1)
        {
            return;
        }

        List<FieldCharacter> activeUnits = selectedCharacters.Where(unit => unit != null && unit.TilePosition != null).ToList();
        if (activeUnits.Count <= 1)
        {
            return;
        }

        List<Vector2Int> targetLocations = GetFormationTargetLocations(activeUnits, origin, destination ?? origin);

        foreach (Vector2Int targetLocation in targetLocations)
        {
            if (MapManager.i != null && MapManager.i.TryGetOverlayTile(targetLocation, out OverlayTile tile) && tile != null)
            {
                tile.ShowTile();
                formationPreviewTiles.Add(tile);
            }
        }
    }

    private void ClearFormationPreview()
    {
        foreach (OverlayTile tile in formationPreviewTiles)
        {
            if (tile != null)
            {
                tile.HideTile();
            }
        }

        formationPreviewTiles.Clear();
    }

    private OverlayTile GetNearestFreeAdjacentTile(OverlayTile destination, HashSet<OverlayTile> selectedTiles, HashSet<OverlayTile> reservedTargetTiles)
    {
        if (destination == null || MapManager.i == null || MapManager.i.map == null)
        {
            return null;
        }

        Vector2Int[] directions = new[]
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

        List<OverlayTile> candidates = new List<OverlayTile>();

        foreach (Vector2Int direction in directions)
        {
            Vector2Int adjacentLocation = destination.gridLocation + direction;
            if (!MapManager.i.TryGetOverlayTile(adjacentLocation, out OverlayTile tile))
            {
                continue;
            }

            if (tile.isBlocked || reservedTargetTiles.Contains(tile))
            {
                continue;
            }

            if (tile.RestingObject == null)
            {
                candidates.Add(tile);
                continue;
            }

            if (tile.RestingObject is FieldCharacter restingCharacter && selectedTiles.Contains(tile) && restingCharacter == selectedCharacters.FirstOrDefault(unit => unit != null && unit.TilePosition == tile))
            {
                candidates.Add(tile);
            }
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        return candidates
            .OrderBy(tile => Mathf.Abs(tile.gridLocation.x - destination.gridLocation.x) + Mathf.Abs(tile.gridLocation.y - destination.gridLocation.y))
            .First();
    }

    private bool IsFormationTargetAvailable(OverlayTile tile, HashSet<OverlayTile> selectedTiles)
    {
        if (tile == null || tile.isBlocked)
        {
            return false;
        }

        if (tile.RestingObject == null)
        {
            return true;
        }

        if (tile.RestingObject is FieldCharacter restingCharacter)
        {
            return selectedCharacters.Contains(restingCharacter) && selectedTiles.Contains(tile);
        }

        return false;
    }

    /// <summary>
    /// Unused utility at the moment, might delete later.
    /// </summary>
    /// <param name="source"></param>
    /// <param name="destination"></param>
    /// <returns></returns>
    private int GetTileDistance(OverlayTile source, OverlayTile destination)
    {
        Vector2Int delta = source.gridLocation - destination.gridLocation;
        return Mathf.Abs(delta.x) + Mathf.Abs(delta.y);
    }


    /// <summary>
    /// Checks a square from clickdrag selection and returns the list of all overlay tiles.
    /// </summary>
    /// <param name="origin"></param>
    /// <param name="destination"></param>
    /// <returns></returns>
    public List<OverlayTile> HandleDragRange(Vector2 origin, Vector2 destination)
    {
        if (MapManager.i == null || MapManager.i.map == null)
        {
            return null;
        }

        Vector2 min = Vector2.Min(origin, destination);
        Vector2 max = Vector2.Max(origin, destination);

        List<OverlayTile> rectangleTiles = new List<OverlayTile>();

        foreach (OverlayTile tile in MapManager.i.map.Values)
        {
            Vector3 tileScreenPosition = Camera.main.WorldToScreenPoint(tile.transform.position);

            if (tileScreenPosition.x < min.x || tileScreenPosition.x > max.x)
            {
                continue;
            }

            if (tileScreenPosition.y < min.y || tileScreenPosition.y > max.y)
            {
                continue;
            }

            rectangleTiles.Add(tile);
        }

        return rectangleTiles; //returns the tiles that were highlighted that can be then filtered quickly using LINQ or something
    }

    public bool IsAddToSelectionHeld => BattleKeyboardManager.i != null
        ? BattleKeyboardManager.i.IsCtrlModifierHeld()
        : Keyboard.current != null && Keyboard.current.leftCtrlKey.isPressed;

    /// <summary>
    /// Unified unit selection entry point used by box-drag/click selection, group unit cards, and formation banners.
    /// </summary>
    public void SelectUnits(IReadOnlyList<FieldCharacter> units, bool? addToSelectionOverride = null)
    {
        if (IsDeploymentPhaseActive())
        {
            return;
        }

        bool addToSelection = addToSelectionOverride ?? IsAddToSelectionHeld;

        List<FieldCharacter> validUnits = new List<FieldCharacter>();
        if (units != null)
        {
            for (int i = 0; i < units.Count; i++)
            {
                FieldCharacter unit = units[i];
                if (unit != null
                    && !unit.IsDead
                    && unit.gameObject.activeInHierarchy
                    && unit.PlayerControlled
                    && !validUnits.Contains(unit))
                {
                    validUnits.Add(unit);
                }
            }
        }

        if (!addToSelection)
        {
            OverlayTile.HideAllVisibleTiles();
        }

        if (validUnits.Count > 0)
        {
            updateBattleState?.Invoke(BattleState.UnitSelected);
        }

        if (addToSelection)
        {
            AddToSelection(validUnits);
        }
        else
        {
            ApplySelection(validUnits);
        }
    }

    public void AddToSelection(List<FieldCharacter> units)
    {
        if (IsDeploymentPhaseActive() || units == null || units.Count == 0)
        {
            return;
        }

        List<FieldCharacter> mergedUnits = selectedCharacters
            .Concat(units)
            .Where(unit => unit != null)
            .Distinct()
            .ToList();

        if (mergedUnits.Count == 0)
        {
            ClearSelectedUnits();
            return;
        }

        SetSelectedUnits(mergedUnits);
    }

    public void ApplySelection(List<FieldCharacter> units)
    {
        if (IsDeploymentPhaseActive())
        {
            return;
        }

        if (units == null || units.Count == 0)
        {
            ClearSelectedUnits();
            return;
        }

        if (units.Count == 1)
        {
            SetSelectedUnits(new List<FieldCharacter> { units[0] });
            return;
        }

        SetSelectedUnits(units);
    }

    public void SetSelectedUnits(List<FieldCharacter> units)
    {
        if (IsDeploymentPhaseActive())
        {
            return;
        }

        selectedCharacters.Clear();
        if (units != null)
        {
            selectedCharacters.AddRange(
                units
                    .Where(unit => unit != null && !unit.IsDead && unit.gameObject.activeInHierarchy)
                    .Distinct()
            );
        }

        foreach (FieldCharacter unit in selectedCharacters)
        {
            unit.TargetTile?.ShowTile();
        }

        characterToMoveSource = selectedCharacters.Count > 0 ? selectedCharacters[0].TilePosition : null;
        BattleUI.i?.SetHighlightedUnits(selectedCharacters);

        if (GroupUI.i != null)
        {
            if (selectedCharacters.Count > 0)
            {
                GroupUI.i.UpdateNumberOfSelectedUnits(selectedCharacters.Count);
            }
            else
            {
                GroupUI.i.UpdateNumberOfSelectedUnits(0, true);
            }
        }
    }

    public void ClearSelectedUnits()
    {
        selectedCharacters.Clear();
        characterToMoveSource = null;
        BattleUI.i?.ClearHighlightedUnits();
        GroupUI.i?.UpdateNumberOfSelectedUnits(0, true);
    }

    private struct FormationMovePlan
    {
        public FieldCharacter Unit;
        public OverlayTile TargetTile;
        public List<OverlayTile> Path;
    }
}