using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public partial class FieldCharacter
{
    private const int moveSpeedConstant = 10;
    private static float lastAlliedShatterAnnouncementTime = -10f;
    private static float lastEnemyShatterAnnouncementTime = -10f;
    private const float ShatterAnnouncementCooldown = 1.5f;

    private Vector3 GetPositionOnPath(List<Vector3> points, float normalizedTime)
    {
        if (points == null || points.Count == 0)
        {
            return transform.position;
        }

        if (points.Count == 1)
        {
            return points[0];
        }

        float totalDistance = 0f;
        for (int i = 1; i < points.Count; i++)
        {
            totalDistance += Vector3.Distance(points[i - 1], points[i]);
        }

        if (totalDistance <= 0f)
        {
            return points[points.Count - 1];
        }

        float targetDistance = Mathf.Clamp01(normalizedTime) * totalDistance;
        float travelled = 0f;
        for (int i = 1; i < points.Count; i++)
        {
            Vector3 start = points[i - 1];
            Vector3 end = points[i];
            float segmentDistance = Vector3.Distance(start, end);
            if (targetDistance <= travelled + segmentDistance)
            {
                float segmentTime = segmentDistance <= 0f ? 0f : (targetDistance - travelled) / segmentDistance;
                return Vector3.Lerp(start, end, segmentTime);
            }
            travelled += segmentDistance;
        }

        return points[points.Count - 1];
    }

    private void SetCurrentTile(OverlayTile tile)
    {
        if (tile == null)
        {
            return;
        }

        if (tilePosition != null && tilePosition != tile && ReferenceEquals(tilePosition.RestingObject, this))
        {
            tilePosition.ClearRestingObject();
        }

        if (tilePosition != null)
        {
            if (attackTarget != null && !attackTarget.IsDead && attackTarget.TilePosition != null && GetTileDistanceTo(attackTarget) <= 3)
            {
                FaceTile(attackTarget.TilePosition);
            }
            else
            {
                Vector2Int movementDirection = tile.gridLocation - tilePosition.gridLocation;
                if (movementDirection != Vector2Int.zero)
                {
                    SetFacingDirectionFromGrid(movementDirection);
                }
            }
        }

        tilePosition = tile;
        if (tile.RestingObject == null || ReferenceEquals(tile.RestingObject, this))
        {
            tile.SetRestingObject(this);
        }

        if (!isDead && !IsRangedUnit && WheatFireManager.i != null)
        {
            WheatFireManager.i.TryIgniteNearGridPosition(tile.gridLocation, 1);
        }
    }

    private void UpdateMovementFacing(List<OverlayTile> path, int segmentIndex, OverlayTile sourceTile)
    {
        if (attackTarget != null && !attackTarget.IsDead && attackTarget.TilePosition != null && GetTileDistanceTo(attackTarget) <= 3)
        {
            FaceTile(attackTarget.TilePosition);
            return;
        }

        if (segmentIndex < 0 || segmentIndex >= path.Count || path[segmentIndex] == null)
        {
            return;
        }

        Vector2Int segmentStart = segmentIndex == 0 && sourceTile != null
            ? sourceTile.gridLocation
            : segmentIndex > 0 && path[segmentIndex - 1] != null
                ? path[segmentIndex - 1].gridLocation
                : path[segmentIndex].gridLocation;
        Vector2Int segmentDirection = path[segmentIndex].gridLocation - segmentStart;
        if (segmentDirection != Vector2Int.zero)
        {
            SetFacingDirectionFromGrid(segmentDirection);
        }
    }

    public void BeginExplicitMoveOrder()
    {
        InterruptUnit();
        IsExecutingMoveOrder = true;
    }

    public void InterruptUnit()
    {
        FieldCharacter interruptedTarget = attackTarget;
        if (attackRoutine != null)
        {
            StopCoroutine(attackRoutine);
            attackRoutine = null;
        }
        if (interruptedTarget != null)
        {
            ReleaseAttackSlot(interruptedTarget);
            ReleaseAttackTile(interruptedTarget);
        }
        attackTarget = null;
        InterruptMovement();
    }

    public void InterruptMovement()
    {
        IsExecutingMoveOrder = false;
        movementRequestVersion++;
        movementOrders?.Clear();
        wasWalking = false;
        spriteHandler?.ResetWalkingAnimation();
        StartIdleAnimation();

        if (tilePosition != null)
        {
            if (tilePosition.RestingObject == null)
            {
                tilePosition.SetRestingObject(this);
            }
            targetTile = tilePosition;
        }

        CurrentBehavior = BehaviorState.Idle;
    }

    public void LimboState()
    {
        CurrentBehavior = BehaviorState.Limbo;
    }

    public IEnumerator FollowPath(int requestVersion, OverlayTile trackedTargetTile = null)
    {
        if (!IsMovementRequestCurrent(requestVersion) || movementOrders == null || movementOrders.Count == 0)
        {
            yield break;
        }

        List<OverlayTile> activeMovementOrders = new List<OverlayTile>(movementOrders);
        if (!IsMovementRequestCurrent(requestVersion) || activeMovementOrders.Count == 0)
        {
            yield break;
        }

        CurrentBehavior = BehaviorState.Moving;
        OverlayTile sourceTile = tilePosition;
        UpdateMovementFacing(activeMovementOrders, 0, sourceTile);
        StopIdleAnimation();
        spriteHandler?.ResetWalkingAnimation();
        targetTile = activeMovementOrders[activeMovementOrders.Count - 1];

        if (sourceTile != null && sourceTile != targetTile)
        {
            sourceTile.ClearRestingObject();
        }

        List<Vector3> pathPoints = new List<Vector3> { transform.position };
        foreach (OverlayTile tile in activeMovementOrders)
        {
            if (tile != null)
            {
                pathPoints.Add(tile.transform.position + (Vector3)positionalOffset);
            }
        }

        if (pathPoints.Count <= 1)
        {
            if (sourceTile != null && sourceTile != targetTile)
            {
                sourceTile.SetRestingObject(this);
            }

            movementOrders.Clear();
            CurrentBehavior = BehaviorState.Idle;
            StartIdleAnimation();
            yield break;
        }

        float[] cumulativeDistances = new float[pathPoints.Count];
        cumulativeDistances[0] = 0f;
        for (int i = 1; i < pathPoints.Count; i++)
        {
            cumulativeDistances[i] = cumulativeDistances[i - 1] + Vector3.Distance(pathPoints[i - 1], pathPoints[i]);
        }

        float totalDistance = cumulativeDistances[pathPoints.Count - 1];
        float totalDuration = totalDistance <= 0f ? 0.01f : (totalDistance / CurrentMoveSpeed) * moveSpeedConstant;
        float elapsedTime = 0f;
        int pathIndex = -1;
        int segmentCursor = 1;

        while (elapsedTime < totalDuration)
        {
            if (!IsMovementRequestCurrent(requestVersion))
            {
                StartIdleAnimation();
                yield break;
            }

            while (MouseController.i != null && MouseController.i.MovementPaused)
            {
                yield return null;
            }

            if (!IsMovementRequestCurrent(requestVersion))
            {
                StartIdleAnimation();
                yield break;
            }

            float normalizedTime = Mathf.Clamp01(elapsedTime / totalDuration);
            if (totalDistance <= 0f)
            {
                transform.position = pathPoints[pathPoints.Count - 1];
            }
            else
            {
                float targetDistance = normalizedTime * totalDistance;
                while (segmentCursor < pathPoints.Count - 1 && targetDistance > cumulativeDistances[segmentCursor])
                {
                    segmentCursor++;
                }

                float segStartDist = cumulativeDistances[segmentCursor - 1];
                float segLen = cumulativeDistances[segmentCursor] - segStartDist;
                float segT = segLen <= 0f ? 0f : (targetDistance - segStartDist) / segLen;
                transform.position = Vector3.Lerp(pathPoints[segmentCursor - 1], pathPoints[segmentCursor], segT);
            }

            int closestStep = Mathf.Clamp(Mathf.RoundToInt(normalizedTime * activeMovementOrders.Count), 0, activeMovementOrders.Count);
            int facingIndex = Mathf.Clamp(closestStep > 0 ? closestStep - 1 : 0, 0, activeMovementOrders.Count - 1);
            UpdateMovementFacing(activeMovementOrders, facingIndex, sourceTile);
            if (closestStep != pathIndex)
            {
                OverlayTile closestTile = closestStep == 0 ? sourceTile : activeMovementOrders[closestStep - 1];
                if (closestTile != null && closestTile != tilePosition)
                {
                    SetCurrentTile(closestTile);
                }
                pathIndex = closestStep;

                if (attackTarget != null && !attackTarget.IsDead)
                {
                    if (IsTargetInWeaponRange(attackTarget))
                    {
                        movementOrders.Clear();
                        if (elapsedTime <= 0f) yield return null;
                        yield break;
                    }

                    if (!IsRangedUnit && tilePosition != null)
                    {
                        FieldCharacter blockingEnemy = FindAdjacentEnemy(GetAttackRange());
                        if (blockingEnemy != null && blockingEnemy != attackTarget)
                        {
                            if (elapsedTime <= 0f) yield return null;
                            SetAttackTarget(blockingEnemy);
                            yield break;
                        }
                    }

                    if (trackedTargetTile != null && attackTarget.TilePosition != trackedTargetTile)
                    {
                        movementOrders.Clear();
                        if (elapsedTime <= 0f) yield return null;
                        yield break;
                    }
                }

                // Prevent back-rank units from walking through stopped/engaged front-rank allies or enemies.
                OverlayTile upcomingTile = closestStep < activeMovementOrders.Count ? activeMovementOrders[closestStep] : null;
                if (upcomingTile != null && upcomingTile.RestingObject is FieldCharacter upcomingOccupant && upcomingOccupant != this && !upcomingOccupant.IsDead)
                {
                    if (upcomingOccupant.PlayerControlled != PlayerControlled)
                    {
                        if (elapsedTime <= 0f) yield return null;
                        if (!IsRangedUnit)
                        {
                            SetAttackTarget(upcomingOccupant);
                        }
                        movementOrders.Clear();
                        yield break;
                    }
                    else if (upcomingOccupant.CurrentBehavior != BehaviorState.Moving)
                    {
                        bool allowFriendlyPassthrough = (IsExecutingMoveOrder || IsAIFormationControlled) && upcomingTile != targetTile;
                        if (!allowFriendlyPassthrough)
                        {
                            movementOrders.Clear();
                            if (elapsedTime <= 0f) yield return null;
                            yield break;
                        }
                    }
                }
            }

            float timeScale = BattleManager.i != null ? BattleManager.i.TimeScaleMultiplier : 1f;
            elapsedTime += Time.deltaTime * Mathf.Max(1f, timeScale);
            yield return null;
        }

        if (isDead || !gameObject.activeInHierarchy || !IsMovementRequestCurrent(requestVersion))
        {
            StartIdleAnimation();
            yield break;
        }

        transform.position = pathPoints[pathPoints.Count - 1];
        if (sourceTile != null && sourceTile != targetTile)
        {
            sourceTile.ClearRestingObject();
        }

        SetCurrentTile(targetTile);
        movementOrders.Clear();
        IsExecutingMoveOrder = false;
        CurrentBehavior = BehaviorState.Idle;
        StartIdleAnimation();
    }

    public void TriggerMoraleShatter(Vector2Int? threatGridLocation = null)
    {
        if (isDead || IsShattered || !gameObject.activeInHierarchy)
        {
            return;
        }

        if (BattleManager.i != null && BattleManager.i.battleState == BattleState.BattleEnded)
        {
            return;
        }

        IsShattered = true;
        AnnounceMoraleShatter();
        InterruptUnit();
        if (routRoutine != null)
        {
            StopCoroutine(routRoutine);
        }
        routRoutine = StartCoroutine(FleeAndRegroupRoutine(threatGridLocation));
    }

    private void TrySeparateFromStackedTile()
    {
        if (tilePosition == null || isDead)
        {
            return;
        }

        if (tilePosition.RestingObject == null)
        {
            tilePosition.SetRestingObject(this);
            return;
        }

        if (ReferenceEquals(tilePosition.RestingObject, this))
        {
            return;
        }

        idleSeparationTimer -= Time.deltaTime;
        if (idleSeparationTimer > 0f)
        {
            return;
        }
        idleSeparationTimer = IdleSeparationInterval;

        if (TryFindOpenNeighborTile(out List<OverlayTile> stepPath))
        {
            StartCoroutine(FollowPath(SetMoveOrders(stepPath)));
        }
    }

    private bool TryFindOpenNeighborTile(out List<OverlayTile> path)
    {
        path = null;
        if (tilePosition == null || MapManager.i == null || MapManager.i.map == null)
        {
            return false;
        }

        Vector2Int origin = tilePosition.gridLocation;
        for (int radius = 1; radius <= 3; radius++)
        {
            for (int dx = -radius; dx <= radius; dx++)
            {
                for (int dy = -radius; dy <= radius; dy++)
                {
                    if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != radius)
                    {
                        continue;
                    }

                    if (!MapManager.i.TryGetOverlayTile(origin + new Vector2Int(dx, dy), out OverlayTile candidate)
                        || candidate == null
                        || candidate.isBlocked
                        || candidate.RestingObject != null
                        || IsTileReservedByOther(candidate, this))
                    {
                        continue;
                    }

                    if (radius == 1)
                    {
                        path = new List<OverlayTile> { candidate };
                        return true;
                    }

                    List<OverlayTile> found = combatPathFinder.FindPath(tilePosition, candidate, null, 400);
                    if (found != null && found.Count > 0)
                    {
                        path = found;
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private void AnnounceMoraleShatter()
    {
        if (BattlefieldAnnouncer.i == null)
        {
            return;
        }

        float now = Time.unscaledTime;
        if (PlayerControlled)
        {
            if (now - lastAlliedShatterAnnouncementTime < ShatterAnnouncementCooldown) return;
            lastAlliedShatterAnnouncementTime = now;
        }
        else
        {
            if (now - lastEnemyShatterAnnouncementTime < ShatterAnnouncementCooldown) return;
            lastEnemyShatterAnnouncementTime = now;
        }

        string side = PlayerControlled ? "Allied" : "Enemy";
        string unitName = string.IsNullOrEmpty(internalCharacterName) ? "Unit" : internalCharacterName;
        BattlefieldAnnouncer.i.BattlefieldAnnouncement($"{side} {unitName} has shattered!");
    }

    private IEnumerator FleeAndRegroupRoutine(Vector2Int? threatGridLocation)
    {
        Vector2Int threatPos = ResolveThreatGridLocation(threatGridLocation);
        if (TilePosition != null && FindFleeDestinationTile(threatPos, out List<OverlayTile> fleePath))
        {
            SetFormationMoveSpeed(BaseMoveSpeed * 1.25f);
            yield return FollowPath(SetMoveOrders(fleePath));
            ClearFormationMoveSpeed();
        }

        while (IsShattered && !isDead && gameObject.activeInHierarchy)
        {
            while (MouseController.i != null && MouseController.i.MovementPaused)
            {
                yield return null;
            }

            float timeScale = BattleManager.i != null ? BattleManager.i.TimeScaleMultiplier : 1f;
            UpdateShatteredMoraleRecovery(Time.deltaTime * Mathf.Max(1f, timeScale));
            yield return null;
        }

        routRoutine = null;
    }

    private Vector2Int ResolveThreatGridLocation(Vector2Int? explicitThreat)
    {
        if (explicitThreat.HasValue)
        {
            return explicitThreat.Value;
        }

        if (TilePosition == null)
        {
            return Vector2Int.zero;
        }

        FieldCharacter nearestEnemy = null;
        int nearestDist = int.MaxValue;
        foreach (FieldCharacter other in activeCharacters)
        {
            if (other == null || other == this || other.IsDead || other.PlayerControlled == PlayerControlled || other.TilePosition == null)
            {
                continue;
            }

            int dist = GetTileDistanceTo(other);
            if (dist < nearestDist)
            {
                nearestDist = dist;
                nearestEnemy = other;
            }
        }

        return nearestEnemy != null
            ? nearestEnemy.TilePosition.gridLocation
            : TilePosition.gridLocation + Vector2Int.right;
    }

    private bool FindFleeDestinationTile(Vector2Int threatLocation, out List<OverlayTile> fleePath)
    {
        fleePath = null;
        if (TilePosition == null || MapManager.i == null || MapManager.i.map == null)
        {
            return false;
        }

        Vector2Int origin = TilePosition.gridLocation;
        Vector2 fleeDir = ((Vector2)(origin - threatLocation)).normalized;
        if (fleeDir.sqrMagnitude < 0.001f)
        {
            fleeDir = PlayerControlled ? Vector2.left : Vector2.right;
        }

        int[] fleeDistances = { 12, 10, 8, 6 };
        float[] angleOffsets = { 0f, 30f, -30f, 60f, -60f, 90f, -90f };
        PathFinder pathFinder = new PathFinder();

        foreach (int dist in fleeDistances)
        {
            foreach (float angle in angleOffsets)
            {
                Vector2 rotated = Quaternion.Euler(0f, 0f, angle) * fleeDir;
                Vector2Int candidatePos = origin + new Vector2Int(
                    Mathf.RoundToInt(rotated.x * dist),
                    Mathf.RoundToInt(rotated.y * dist));

                if (!MapManager.i.TryGetOverlayTile(candidatePos, out OverlayTile candidateTile)
                    || candidateTile == null
                    || candidateTile == TilePosition
                    || candidateTile.isBlocked
                    || candidateTile.RestingObject != null)
                {
                    continue;
                }

                List<OverlayTile> path = pathFinder.FindPath(TilePosition, candidateTile, null, 3000);
                if (path != null && path.Count > 0)
                {
                    fleePath = path;
                    return true;
                }
            }
        }

        return false;
    }
}
