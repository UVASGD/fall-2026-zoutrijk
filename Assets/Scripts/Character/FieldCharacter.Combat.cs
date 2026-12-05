using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public partial class FieldCharacter
{
    private bool IsRangedUnit => unit != null && unit._base.UnitType == UnitType.Ranged;
    public bool IsRanged => IsRangedUnit;

    public void CheckForCloseTargetClash()
    {
        if (attackTarget == null
            || attackTarget == this
            || attackTarget.IsDead
            || attackTarget.PlayerControlled == PlayerControlled)
        {
            return;
        }

        int clashRange = IsRangedUnit ? 1 : GetAttackRange();
        if (GetTileDistanceTo(attackTarget) > clashRange)
        {
            return;
        }

        if (CurrentBehavior == BehaviorState.Moving)
        {
            InterruptMovement();
        }

        if (attackTarget.CurrentBehavior == BehaviorState.Moving)
        {
            attackTarget.InterruptMovement();
        }
    }

    private int GetAttackRange()
    {
        if (IsRangedUnit)
        {
            return MaximumRangedRange;
        }

        return UnitWeapon != null ? Mathf.Max(1, UnitWeapon.Range) : 1;
    }

    public bool IsTargetInWeaponRange(FieldCharacter target)
    {
        if (target == null || target.TilePosition == null || TilePosition == null || UnitWeapon == null)
        {
            return false;
        }

        Vector2Int attackerTile = TilePosition.gridLocation;
        Vector2Int targetTile = target.TilePosition.gridLocation;
        int attackRange = GetAttackRange();
        int distance = Mathf.Max(Mathf.Abs(attackerTile.x - targetTile.x), Mathf.Abs(attackerTile.y - targetTile.y));
        if (distance > attackRange)
        {
            return false;
        }

        if (!IsRangedUnit && MapManager.i != null && MapManager.i.TryGetOverlayTile(attackerTile + new Vector2Int(1, -1), out OverlayTile stepTile) && stepTile != null)
        {
            float oneTileWorldWidth = Vector2.Distance(TilePosition.transform.position, stepTile.transform.position);
            float maxWorldRange = oneTileWorldWidth * (attackRange + 0.35f);
            if (Vector2.Distance(transform.position, target.transform.position) > maxWorldRange)
            {
                return false;
            }
        }

        return true;
    }

    public bool TryFindNearestAttackTile(FieldCharacter target, out OverlayTile nearestTile)
    {
        nearestTile = null;

        if (target == null || target.TilePosition == null || TilePosition == null || UnitWeapon == null || MapManager.i == null || MapManager.i.map == null)
        {
            return false;
        }

        PathFinder pathFinder = new PathFinder();
        OverlayTile bestTile = null;
        int bestTargetDistance = int.MaxValue;
        int bestPathLength = int.MaxValue;

        Vector2Int targetLocation = target.TilePosition.gridLocation;
        int attackRange = GetAttackRange();
        int range = Mathf.Max(1, attackRange);
        for (int x = targetLocation.x - range; x <= targetLocation.x + range; x++)
        {
            for (int y = targetLocation.y - range; y <= targetLocation.y + range; y++)
            {
                if (!MapManager.i.TryGetOverlayTile(new Vector2Int(x, y), out OverlayTile tile)
                    || tile == null
                    || tile.isBlocked
                    || tile == target.TilePosition)
                {
                    continue;
                }

                if (tile.RestingObject != null && !ReferenceEquals(tile.RestingObject, this) && !ReferenceEquals(tile.RestingObject, target))
                {
                    continue;
                }

                if (reservedAttackTilesByTarget.TryGetValue(target, out HashSet<OverlayTile> reservedTiles)
                    && reservedTiles.Contains(tile)
                    && (!reservedAttackTileByAttacker.TryGetValue(this, out OverlayTile currentTile) || currentTile != tile))
                {
                    continue;
                }

                int tileDistanceToTarget = Mathf.Max(
                    Mathf.Abs(tile.gridLocation.x - targetLocation.x),
                    Mathf.Abs(tile.gridLocation.y - targetLocation.y));
                if (tileDistanceToTarget > attackRange || (attackRange <= 1 && tileDistanceToTarget != 1))
                {
                    continue;
                }

                if (tileDistanceToTarget > bestTargetDistance)
                {
                    continue;
                }

                int approxSteps = Mathf.Max(
                    Mathf.Abs(tile.gridLocation.x - TilePosition.gridLocation.x),
                    Mathf.Abs(tile.gridLocation.y - TilePosition.gridLocation.y));
                if (tileDistanceToTarget == bestTargetDistance && approxSteps >= bestPathLength)
                {
                    continue;
                }

                List<OverlayTile> path = pathFinder.FindPath(TilePosition, tile);
                if (path == null || (path.Count == 0 && tile != TilePosition))
                {
                    continue;
                }

                if (tileDistanceToTarget < bestTargetDistance || (tileDistanceToTarget == bestTargetDistance && path.Count < bestPathLength))
                {
                    bestTile = tile;
                    bestTargetDistance = tileDistanceToTarget;
                    bestPathLength = path.Count;
                }
            }
        }

        nearestTile = bestTile;
        if (nearestTile != null)
        {
            ReserveAttackTile(target, nearestTile);
        }

        return nearestTile != null;
    }

    private bool TryFindSupportTileBehindAlly(FieldCharacter target, out OverlayTile supportTile)
    {
        supportTile = null;

        if (target == null || target.TilePosition == null || TilePosition == null || MapManager.i == null || MapManager.i.map == null)
        {
            return false;
        }

        Vector2Int targetPos = target.TilePosition.gridLocation;
        Vector2Int selfToTarget = TilePosition.gridLocation - targetPos;
        PathFinder pathFinder = new PathFinder();

        reservedAttackTilesByTarget.TryGetValue(target, out HashSet<OverlayTile> reservedTiles);
        reservedAttackTileByAttacker.TryGetValue(this, out OverlayTile currentReservedTile);

        OverlayTile bestTile = null;
        bool bestSameSide = false;
        int bestRank = int.MaxValue;
        int bestPathLength = int.MaxValue;

        const int maxFileDepth = 6;
        foreach (FieldCharacter ally in activeCharacters)
        {
            if (ally == null
                || ally == this
                || ally.IsDead
                || ally.PlayerControlled != PlayerControlled
                || ally.TilePosition == null)
            {
                continue;
            }

            if (ally.AttackTarget != target && ally.GetTileDistanceTo(target) > 1)
            {
                continue;
            }

            Vector2Int allyPos = reservedAttackTileByAttacker.TryGetValue(ally, out OverlayTile allyReservedTile) && allyReservedTile != null
                ? allyReservedTile.gridLocation
                : ally.TilePosition.gridLocation;

            Vector2Int delta = allyPos - targetPos;
            Vector2Int outwardDir = new Vector2Int(
                delta.x == 0 ? 0 : (int)Mathf.Sign(delta.x),
                delta.y == 0 ? 0 : (int)Mathf.Sign(delta.y));
            if (outwardDir == Vector2Int.zero)
            {
                continue;
            }

            for (int rank = 1; rank <= maxFileDepth; rank++)
            {
                Vector2Int candidateLocation = allyPos + outwardDir * rank;
                if (!MapManager.i.TryGetOverlayTile(candidateLocation, out OverlayTile tile)
                    || tile == null
                    || tile.isBlocked
                    || tile == target.TilePosition)
                {
                    continue;
                }

                if (tile.RestingObject != null && !ReferenceEquals(tile.RestingObject, this))
                {
                    continue;
                }

                if (reservedTiles != null
                    && reservedTiles.Contains(tile)
                    && currentReservedTile != tile)
                {
                    continue;
                }

                bool sameSide = (candidateLocation.x - targetPos.x) * selfToTarget.x
                    + (candidateLocation.y - targetPos.y) * selfToTarget.y >= 0;

                if (bestTile != null)
                {
                    if (bestSameSide && !sameSide)
                    {
                        continue;
                    }

                    if (bestSameSide == sameSide && rank > bestRank)
                    {
                        continue;
                    }
                }

                int pathLength = 0;
                if (tile != TilePosition)
                {
                    List<OverlayTile> path = pathFinder.FindPath(TilePosition, tile);
                    if (path == null || path.Count == 0)
                    {
                        continue;
                    }
                    pathLength = path.Count;
                }

                bool isBetter = bestTile == null
                    || (sameSide && !bestSameSide)
                    || (sameSide == bestSameSide && (rank < bestRank || (rank == bestRank && pathLength < bestPathLength)));

                if (isBetter)
                {
                    bestTile = tile;
                    bestSameSide = sameSide;
                    bestRank = rank;
                    bestPathLength = pathLength;
                }
            }
        }

        supportTile = bestTile;
        if (supportTile != null)
        {
            ReserveAttackTile(target, supportTile);
        }

        return supportTile != null;
    }

    public void SetAttackTarget(FieldCharacter target)
    {
        if (target == attackTarget && attackRoutine != null)
        {
            return;
        }

        if (attackTarget != null && attackTarget != target)
        {
            ReleaseAttackTile(attackTarget);
        }

        if (target == null)
        {
            if (attackRoutine != null)
            {
                StopCoroutine(attackRoutine);
                attackRoutine = null;
            }

            attackTarget = null;
            CurrentBehavior = BehaviorState.Idle;
            return;
        }

        if (CurrentBehavior == BehaviorState.Moving)
        {
            InterruptUnit();
        }

        if (attackRoutine != null)
        {
            StopCoroutine(attackRoutine);
        }

        attackTarget = target;
        FaceTile(target.TilePosition);
        CurrentBehavior = BehaviorState.Moving;
        attackRoutine = StartCoroutine(MoveToNearestAttackTileAndAttack());
    }

    private IEnumerator MoveToNearestAttackTileAndAttack()
    {
        if (attackTarget == null || TilePosition == null)
        {
            attackRoutine = null;
            yield break;
        }

        while (attackTarget != null && attackTarget.gameObject.activeInHierarchy && attackTarget.UnitHP > 0)
        {
            if (GetTileDistanceTo(attackTarget) <= GetAttackRange())
            {
                CurrentBehavior = BehaviorState.MeleeAttacking;
                attackRoutine = StartCoroutine(AttackAfterDelay());
                yield break;
            }

            if (!TryFindNearestAttackTile(attackTarget, out OverlayTile liveAttackTile))
            {
                if (!TryFindSupportTileBehindAlly(attackTarget, out OverlayTile supportTile))
                {
                    attackTarget = null;
                    CurrentBehavior = BehaviorState.Idle;
                    attackRoutine = null;
                    yield break;
                }

                if (supportTile != TilePosition)
                {
                    List<OverlayTile> supportPath = new PathFinder().FindPath(TilePosition, supportTile);
                    if (supportPath != null && supportPath.Count > 0)
                    {
                        CurrentBehavior = BehaviorState.Moving;
                        yield return FollowPath(SetMoveOrders(supportPath));
                    }
                }

                if (attackTarget == null || !attackTarget.gameObject.activeInHierarchy || attackTarget.UnitHP <= 0)
                {
                    attackRoutine = null;
                    yield break;
                }

                FaceTile(attackTarget.TilePosition);
                CurrentBehavior = BehaviorState.Idle;

                float waitTimer = 0.15f;
                while (waitTimer > 0f && attackTarget != null && attackTarget.gameObject.activeInHierarchy && attackTarget.UnitHP > 0)
                {
                    while (MouseController.i != null && MouseController.i.MovementPaused)
                    {
                        yield return null;
                    }

                    float timeScale = BattleManager.i != null ? BattleManager.i.TimeScaleMultiplier : 1f;
                    waitTimer -= Time.deltaTime * Mathf.Max(1f, timeScale);
                    yield return null;
                }

                continue;
            }

            List<OverlayTile> path = new PathFinder().FindPath(TilePosition, liveAttackTile);
            if (path != null && path.Count > 0)
            {
                CurrentBehavior = BehaviorState.Moving;
                yield return FollowPath(SetMoveOrders(path));
            }

            if (attackTarget == null || !attackTarget.gameObject.activeInHierarchy || attackTarget.UnitHP <= 0)
            {
                attackRoutine = null;
                yield break;
            }

            if (GetTileDistanceTo(attackTarget) <= GetAttackRange())
            {
                CurrentBehavior = BehaviorState.MeleeAttacking;
                attackRoutine = StartCoroutine(AttackAfterDelay());
                yield break;
            }

            yield return null;
        }

        CurrentBehavior = BehaviorState.Idle;
        attackRoutine = null;
    }

    private IEnumerator AttackAfterDelay()
    {
        while (unit != null && unit._base != null && attackTarget != null)
        {
            FieldCharacter target = attackTarget;
            if (target.IsDead || !target.gameObject.activeInHierarchy)
            {
                ReleaseAttackTile(target);
                attackTarget = null;
                CurrentBehavior = BehaviorState.Idle;
                attackRoutine = null;
                yield break;
            }

            if (!IsTargetInWeaponRange(target))
            {
                CurrentBehavior = BehaviorState.Moving;
                attackRoutine = StartCoroutine(MoveToNearestAttackTileAndAttack());
                yield break;
            }

            AttackType attackType = IsRangedUnit ? AttackType.Ranged : AttackType.Melee;
            int attackSlot = AcquireAttackSlot(target);
            float delay = attackType == AttackType.Ranged
                ? attackSlot * 0.08f
                : Mathf.Max(0f, unit._base.AttackDelay) + attackSlot * 0.08f;

            while (delay > 0f)
            {
                while (MouseController.i != null && MouseController.i.MovementPaused)
                {
                    yield return null;
                }

                float timeScale = BattleManager.i != null ? BattleManager.i.TimeScaleMultiplier : 1f;
                delay -= Time.deltaTime * Mathf.Max(1f, timeScale);
                yield return null;
            }

            if (attackTarget != target || target == null || target.UnitHP <= 0)
            {
                ReleaseAttackSlot(target);
                attackRoutine = null;
                yield break;
            }

            if (!IsTargetInWeaponRange(target))
            {
                ReleaseAttackSlot(target);
                CurrentBehavior = BehaviorState.Moving;
                attackRoutine = StartCoroutine(MoveToNearestAttackTileAndAttack());
                yield break;
            }

            if (attackType == AttackType.Melee)
            {
                CurrentBehavior = BehaviorState.MeleeAttacking;
                FaceTile(target.TilePosition);
                if (spriteHandler != null && spriteHandler.HasMeleeAnimation)
                {
                    yield return StartCoroutine(spriteHandler.PlayMeleeAnimation());
                }
                else
                {
                    yield return StartCoroutine(BopTowardsTarget(target));
                }
            }
            else
            {
                CurrentBehavior = BehaviorState.RangeAttacking;
                FaceTile(target.TilePosition);

                float aimDelay = rangedAimDelay + attackSlot * 0.08f;
                while (aimDelay > 0f)
                {
                    while (MouseController.i != null && MouseController.i.MovementPaused)
                    {
                        yield return null;
                    }

                    float timeScale = BattleManager.i != null ? BattleManager.i.TimeScaleMultiplier : 1f;
                    aimDelay -= Time.deltaTime * Mathf.Max(1f, timeScale);
                    yield return null;
                }

                if (attackTarget != target || target == null || target.UnitHP <= 0)
                {
                    ReleaseAttackSlot(target);
                    attackRoutine = null;
                    yield break;
                }

                if (!IsTargetInWeaponRange(target))
                {
                    ReleaseAttackSlot(target);
                    CurrentBehavior = BehaviorState.Moving;
                    attackRoutine = StartCoroutine(MoveToNearestAttackTileAndAttack());
                    yield break;
                }

                AudioManager.Instance?.PlaySfx(RangedAttackSfx);
                if (spriteHandler != null && spriteHandler.HasRangedAnimation)
                {
                    yield return StartCoroutine(spriteHandler.PlayRangedAnimation());
                }
            }

            if (attackTarget != target || target == null || target.UnitHP <= 0 || !target.gameObject.activeInHierarchy)
            {
                ReleaseAttackSlot(target);
                attackRoutine = null;
                yield break;
            }

            if (!IsTargetInWeaponRange(target))
            {
                ReleaseAttackSlot(target);
                CurrentBehavior = BehaviorState.Moving;
                attackRoutine = StartCoroutine(MoveToNearestAttackTileAndAttack());
                yield break;
            }

            if (BattleManager.i != null)
            {
                BattleManager.i.PerformAttack(this, target, attackType);
            }

            ReleaseAttackSlot(target);

            if (attackType == AttackType.Ranged
                && (unit._base.ReloadTime > 0f || (spriteHandler != null && spriteHandler.HasReloadAnimation)))
            {
                yield return StartCoroutine(ReloadRangedWeapon());
            }

            if (target.UnitHP <= 0 || !target.gameObject.activeInHierarchy)
            {
                ReleaseAttackTile(target);
                attackTarget = null;
                CurrentBehavior = BehaviorState.Idle;
                attackRoutine = null;
                yield break;
            }

            yield return null;
        }

        attackRoutine = null;
    }

    private IEnumerator ReloadRangedWeapon()
    {
        float reloadAnimationDuration = spriteHandler != null && spriteHandler.HasReloadAnimation
            ? spriteHandler.ReloadAnimationDuration
            : 0f;
        reloadTimer = Mathf.Max(0.01f, unit._base.ReloadTime, reloadAnimationDuration);
        Coroutine reloadAnimationRoutine = spriteHandler != null && spriteHandler.HasReloadAnimation
            ? StartCoroutine(spriteHandler.PlayReloadAnimation())
            : null;

        while (reloadTimer > 0f)
        {
            while (MouseController.i != null && MouseController.i.MovementPaused)
            {
                yield return null;
            }

            float timeScale = BattleManager.i != null ? BattleManager.i.TimeScaleMultiplier : 1f;
            reloadTimer -= Time.deltaTime * Mathf.Max(1f, timeScale);
            yield return null;
        }

        if (reloadAnimationRoutine != null)
        {
            StopCoroutine(reloadAnimationRoutine);
        }
    }

    private IEnumerator BopTowardsTarget(FieldCharacter target)
    {
        if (target == null)
        {
            yield break;
        }

        FaceTile(target.TilePosition);
        Vector3 startPosition = transform.position;
        Vector3 targetDirection = target.transform.position - transform.position;
        if (targetDirection.sqrMagnitude < 0.001f)
        {
            yield break;
        }

        Vector3 strikePosition = startPosition + targetDirection.normalized * 0.18f;
        float duration = 0.12f;
        float elapsed = 0f;
        float timeScale = BattleManager.i != null ? BattleManager.i.TimeScaleMultiplier : 1f;

        while (elapsed < duration / 2f)
        {
            float t = Mathf.Clamp01(elapsed / (duration / 2f));
            transform.position = Vector3.Lerp(startPosition, strikePosition, t);
            elapsed += Time.deltaTime * Mathf.Max(1f, timeScale);
            yield return null;
        }

        elapsed = 0f;
        while (elapsed < duration / 2f)
        {
            float t = Mathf.Clamp01(elapsed / (duration / 2f));
            transform.position = Vector3.Lerp(strikePosition, startPosition, t);
            elapsed += Time.deltaTime * Mathf.Max(1f, timeScale);
            yield return null;
        }

        transform.position = startPosition;
    }
}
