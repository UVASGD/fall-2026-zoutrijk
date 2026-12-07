using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public partial class FieldCharacter
{
    private bool IsRangedUnit => unit != null && unit._base.UnitType == UnitType.Ranged;
    public bool IsRanged => IsRangedUnit;
    private static float lastPreClashSfxTime = -10f;
    private const float PreClashSfxCooldown = 3.0f;
    private const int PreClashAudioRangeTiles = 3;

    public static void ResetCombatAudioState()
    {
        lastPreClashSfxTime = -10f;
    }

    public void CheckForCloseTargetClash()
    {
        if (attackTarget == null
            || attackTarget == this
            || attackTarget.IsDead
            || attackTarget.PlayerControlled == PlayerControlled)
        {
            return;
        }

        int targetDist = GetTileDistanceTo(attackTarget);
        if (!IsRangedUnit && targetDist <= PreClashAudioRangeTiles)
        {
            TryPlayPreClashAudio();
        }

        int clashRange = IsRangedUnit ? 1 : GetAttackRange();
        if (targetDist <= clashRange)
        {
            if (CurrentBehavior == BehaviorState.Moving)
            {
                InterruptMovement();
            }

            if (attackTarget.CurrentBehavior == BehaviorState.Moving)
            {
                attackTarget.InterruptMovement();
            }

            if (attackTarget.AttackTarget == null
                && !attackTarget.IsShattered
                && !attackTarget.IsRangedUnit
                && attackTarget.IsTargetInWeaponRange(this))
            {
                attackTarget.SetAttackTarget(this);
            }
            return;
        }

        // Prevent melee units from walking past adjacent enemies to reach a deeper target.
        if (!IsRangedUnit && CurrentBehavior == BehaviorState.Moving && TilePosition != null)
        {
            FieldCharacter blockingEnemy = FindAdjacentEnemy(clashRange);
            if (blockingEnemy != null && blockingEnemy != attackTarget)
            {
                SetAttackTarget(blockingEnemy);
            }
        }
    }

    private void TryPlayPreClashAudio()
    {
        if (AudioManager.Instance == null)
        {
            return;
        }

        float now = Time.unscaledTime;
        if (now - lastPreClashSfxTime < PreClashSfxCooldown)
        {
            return;
        }

        lastPreClashSfxTime = now;
        AudioManager.Instance.PlaySfx(AudioId.swordClash);
    }

    private FieldCharacter FindAdjacentEnemy(int range)
    {
        if (TilePosition == null) return null;

        FieldCharacter closest = null;
        int bestDist = int.MaxValue;
        foreach (FieldCharacter other in activeCharacters)
        {
            if (other == null || other == this || other.IsDead || other.PlayerControlled == PlayerControlled || other.TilePosition == null)
            {
                continue;
            }

            int dist = GetTileDistanceTo(other);
            if (dist <= range && dist < bestDist)
            {
                bestDist = dist;
                closest = other;
            }
        }

        return closest;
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
        if (target == null || target.TilePosition == null || TilePosition == null)
        {
            return false;
        }

        if (!IsRangedUnit && UnitWeapon == null)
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

    private const int TacticalMaxSearchNodes = 2500;
    private const int SupportMaxSearchNodes = 1500;
    private const int MaxAttackTilePathChecks = 4;
    private const int MaxRangedAttackTilePathChecks = 2;
    private const float RangedPathFailCooldownSeconds = 1.25f;
    private const int MaxSupportTilePathChecks = 3;

    private struct CandidateTile
    {
        public OverlayTile tile;
        public int primaryOrder;
        public int secondaryOrder;
        public int approxSteps;
    }

    private readonly PathFinder combatPathFinder = new PathFinder();
    private static readonly List<CandidateTile> candidateScratch = new List<CandidateTile>(64);

    public bool TryFindNearestAttackTile(FieldCharacter target, out OverlayTile nearestTile)
    {
        return TryFindNearestAttackTile(target, out nearestTile, out _);
    }

    private bool TryFindNearestAttackTile(FieldCharacter target, out OverlayTile nearestTile, out List<OverlayTile> bestPath)
    {
        nearestTile = null;
        bestPath = null;

        if (target == null || target.TilePosition == null || TilePosition == null || UnitWeapon == null || MapManager.i == null || MapManager.i.map == null)
        {
            return false;
        }

        Vector2Int targetLocation = target.TilePosition.gridLocation;
        Vector2Int selfLocation = TilePosition.gridLocation;
        int attackRange = GetAttackRange();
        int range = Mathf.Max(1, attackRange);

        reservedAttackTilesByTarget.TryGetValue(target, out HashSet<OverlayTile> reservedTiles);
        reservedAttackTileByAttacker.TryGetValue(this, out OverlayTile currentTile);

        candidateScratch.Clear();
        int minX = targetLocation.x - range;
        int maxX = targetLocation.x + range;
        int minY = targetLocation.y - range;
        int maxY = targetLocation.y + range;

        // For ranged units (especially archers/bombards), clamp the search box to a local window around the unit
        // or along the approach vector so we don't scan hundreds/thousands of tiles.
        if (IsRangedUnit && range > 5)
        {
            const int localSearchRadius = 5;
            int currentDist = Mathf.Max(Mathf.Abs(selfLocation.x - targetLocation.x), Mathf.Abs(selfLocation.y - targetLocation.y));
            Vector2Int windowCenter = currentDist <= range
                ? selfLocation
                : Vector2Int.RoundToInt(Vector2.MoveTowards(targetLocation, selfLocation, range - 2));

            minX = Mathf.Max(minX, windowCenter.x - localSearchRadius);
            maxX = Mathf.Min(maxX, windowCenter.x + localSearchRadius);
            minY = Mathf.Max(minY, windowCenter.y - localSearchRadius);
            maxY = Mathf.Min(maxY, windowCenter.y + localSearchRadius);
        }

        for (int x = minX; x <= maxX; x++)
        {
            for (int y = minY; y <= maxY; y++)
            {
                if (!MapManager.i.TryGetOverlayTile(new Vector2Int(x, y), out OverlayTile tile)
                    || tile == null
                    || tile.isBlocked
                    || tile == target.TilePosition
                    || !MapManager.i.IsTileAccessibleFrom(TilePosition, tile))
                {
                    continue;
                }

                if (tile.RestingObject != null && !ReferenceEquals(tile.RestingObject, this) && !ReferenceEquals(tile.RestingObject, target))
                {
                    continue;
                }

                if ((reservedTiles != null
                        && reservedTiles.Contains(tile)
                        && currentTile != tile)
                    || IsTileReservedByOther(tile, this))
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

                int approxSteps = Mathf.Max(
                    Mathf.Abs(tile.gridLocation.x - selfLocation.x),
                    Mathf.Abs(tile.gridLocation.y - selfLocation.y));

                int dx = tile.gridLocation.x - targetLocation.x;
                int dy = tile.gridLocation.y - targetLocation.y;
                Vector2Int selfToTarget = selfLocation - targetLocation;
                bool sameSide = dx * selfToTarget.x + dy * selfToTarget.y >= 0;

                if (!IsRangedUnit && !sameSide)
                {
                    continue;
                }

                candidateScratch.Add(new CandidateTile
                {
                    tile = tile,
                    // Ranged units move the fewest steps needed to enter range (preferring max range);
                    // melee units prefer tiles on their own side of the target to keep lines solid.
                    primaryOrder = IsRangedUnit ? approxSteps : tileDistanceToTarget,
                    secondaryOrder = IsRangedUnit ? -tileDistanceToTarget : approxSteps,
                    approxSteps = approxSteps
                });
            }
        }

        if (candidateScratch.Count == 0)
        {
            return false;
        }

        candidateScratch.Sort((a, b) =>
        {
            int cmp = a.primaryOrder.CompareTo(b.primaryOrder);
            return cmp != 0 ? cmp : a.secondaryOrder.CompareTo(b.secondaryOrder);
        });

        int maxChecks = IsRangedUnit ? MaxRangedAttackTilePathChecks : MaxAttackTilePathChecks;
        int checks = Mathf.Min(maxChecks, candidateScratch.Count);
        for (int i = 0; i < checks; i++)
        {
            OverlayTile candidate = candidateScratch[i].tile;
            if (candidate == TilePosition)
            {
                nearestTile = candidate;
                bestPath = new List<OverlayTile>();
                ReserveAttackTile(target, nearestTile);
                return true;
            }

            List<OverlayTile> path = combatPathFinder.FindPath(TilePosition, candidate, null, TacticalMaxSearchNodes);
            if (path != null && path.Count > 0)
            {
                if (!IsRangedUnit && path.Count > candidateScratch[i].approxSteps + 3)
                {
                    continue;
                }

                nearestTile = candidate;
                bestPath = path;
                ReserveAttackTile(target, nearestTile);
                return true;
            }
        }

        return false;
    }

    private bool TryFindSupportTileBehindAlly(FieldCharacter target, out OverlayTile supportTile, out List<OverlayTile> bestPath)
    {
        supportTile = null;
        bestPath = null;

        if (target == null || target.TilePosition == null || TilePosition == null || MapManager.i == null || MapManager.i.map == null)
        {
            return false;
        }

        Vector2Int targetPos = target.TilePosition.gridLocation;
        Vector2Int selfPos = TilePosition.gridLocation;
        Vector2Int selfToTarget = selfPos - targetPos;

        reservedAttackTilesByTarget.TryGetValue(target, out HashSet<OverlayTile> reservedTiles);
        reservedAttackTileByAttacker.TryGetValue(this, out OverlayTile currentReservedTile);

        candidateScratch.Clear();
        const int maxRingRadius = 4;
        for (int ring = 2; ring <= maxRingRadius; ring++)
        {
            for (int dx = -ring; dx <= ring; dx++)
            {
                for (int dy = -ring; dy <= ring; dy++)
                {
                    if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != ring)
                    {
                        continue;
                    }

                    Vector2Int candidateLocation = targetPos + new Vector2Int(dx, dy);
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

                    if ((reservedTiles != null
                            && reservedTiles.Contains(tile)
                            && currentReservedTile != tile)
                        || IsTileReservedByOther(tile, this))
                    {
                        continue;
                    }

                    bool sameSide = dx * selfToTarget.x + dy * selfToTarget.y >= 0;
                    if (!sameSide)
                    {
                        continue;
                    }

                    int approxSteps = Mathf.Max(
                        Mathf.Abs(tile.gridLocation.x - selfPos.x),
                        Mathf.Abs(tile.gridLocation.y - selfPos.y));

                    candidateScratch.Add(new CandidateTile
                    {
                        tile = tile,
                        primaryOrder = tile == TilePosition ? -1 : 0,
                        secondaryOrder = approxSteps,
                        approxSteps = approxSteps
                    });
                }
            }
        }

        if (candidateScratch.Count == 0)
        {
            return false;
        }

        candidateScratch.Sort((a, b) =>
        {
            int cmp = a.primaryOrder.CompareTo(b.primaryOrder);
            if (cmp != 0) return cmp;
            cmp = a.secondaryOrder.CompareTo(b.secondaryOrder);
            return cmp != 0 ? cmp : a.approxSteps.CompareTo(b.approxSteps);
        });

        int checks = Mathf.Min(MaxSupportTilePathChecks, candidateScratch.Count);
        for (int i = 0; i < checks; i++)
        {
            OverlayTile candidate = candidateScratch[i].tile;
            if (candidate == TilePosition)
            {
                supportTile = candidate;
                bestPath = new List<OverlayTile>();
                ReserveAttackTile(target, supportTile);
                return true;
            }

            List<OverlayTile> path = combatPathFinder.FindPath(TilePosition, candidate, null, SupportMaxSearchNodes);
            if (path != null && path.Count > 0)
            {
                supportTile = candidate;
                bestPath = path;
                ReserveAttackTile(target, supportTile);
                return true;
            }
        }

        return false;
    }

    public bool SetGroundAttackTarget(OverlayTile targetTile)
    {
        if (IsShattered || isDead || !IsRangedUnit || targetTile == null || TilePosition == null)
        {
            return false;
        }

        int dist = Mathf.Max(
            Mathf.Abs(TilePosition.gridLocation.x - targetTile.gridLocation.x),
            Mathf.Abs(TilePosition.gridLocation.y - targetTile.gridLocation.y));
        if (dist > MaximumRangedRange)
        {
            return false;
        }

        InterruptUnit();
        FaceTile(targetTile);
        CurrentBehavior = BehaviorState.RangeAttacking;
        attackRoutine = StartCoroutine(GroundAttackRoutine(targetTile));
        return true;
    }

    private IEnumerator GroundAttackRoutine(OverlayTile targetTile)
    {
        while (IsReloading)
        {
            if (isDead || IsShattered || targetTile == null)
            {
                attackRoutine = null;
                yield break;
            }
            yield return null;
        }

        bool isCannonball = RangedProjectile != null && RangedProjectile.LeaveCraterOnImpact;
        float aimDelay = isCannonball ? 0.10f : rangedAimDelay;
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

        if (isDead || IsShattered || targetTile == null)
        {
            attackRoutine = null;
            yield break;
        }

        while (IsReloading)
        {
            if (isDead || IsShattered || targetTile == null)
            {
                attackRoutine = null;
                yield break;
            }
            yield return null;
        }

        FaceTile(targetTile);
        PlayRangedAttackSfx();
        Coroutine rangedAnimRoutine = null;
        if (spriteHandler != null && spriteHandler.HasRangedAnimation)
        {
            if (isCannonball)
            {
                rangedAnimRoutine = StartCoroutine(spriteHandler.PlayRangedAnimation());
            }
            else
            {
                yield return StartCoroutine(spriteHandler.PlayRangedAnimation());
            }
        }

        if (BattleManager.i != null)
        {
            BattleManager.i.PerformGroundAttack(this, targetTile);
        }

        if (rangedAnimRoutine != null)
        {
            yield return rangedAnimRoutine;
        }

        if (unit != null && unit._base != null && (unit._base.ReloadTime > 0f || (spriteHandler != null && spriteHandler.HasReloadAnimation)))
        {
            yield return StartCoroutine(ReloadRangedWeapon());
        }

        CurrentBehavior = BehaviorState.Idle;
        attackRoutine = null;
    }

    public void SetAttackTarget(FieldCharacter target)
    {
        if (IsShattered && target != null)
        {
            return;
        }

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
        if (IsTargetInWeaponRange(target))
        {
            if (IsRangedUnit && IsSynchronizedAIVolleyUnit)
            {
                CurrentBehavior = BehaviorState.Idle;
                attackRoutine = null;
                return;
            }

            CurrentBehavior = IsRangedUnit ? BehaviorState.RangeAttacking : BehaviorState.MeleeAttacking;
            attackRoutine = StartCoroutine(AttackAfterDelay());
        }
        else
        {
            CurrentBehavior = BehaviorState.Moving;
            attackRoutine = StartCoroutine(MoveToNearestAttackTileAndAttack());
        }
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
            if (IsTargetInWeaponRange(attackTarget))
            {
                if (IsRangedUnit && IsSynchronizedAIVolleyUnit)
                {
                    CurrentBehavior = BehaviorState.Idle;
                    attackRoutine = null;
                    yield break;
                }

                CurrentBehavior = IsRangedUnit ? BehaviorState.RangeAttacking : BehaviorState.MeleeAttacking;
                attackRoutine = StartCoroutine(AttackAfterDelay());
                yield break;
            }

            if (!TryFindNearestAttackTile(attackTarget, out OverlayTile liveAttackTile, out List<OverlayTile> path))
            {
                if (IsRangedUnit || !TryFindSupportTileBehindAlly(attackTarget, out OverlayTile supportTile, out List<OverlayTile> supportPath))
                {
                    if (IsRangedUnit)
                    {
                        rangedPathFailCooldownUntil = Time.unscaledTime + RangedPathFailCooldownSeconds;
                    }
                    attackTarget = null;
                    CurrentBehavior = BehaviorState.Idle;
                    attackRoutine = null;
                    yield break;
                }

                if (supportTile != TilePosition && supportPath != null && supportPath.Count > 0)
                {
                    CurrentBehavior = BehaviorState.Moving;
                    yield return FollowPath(SetMoveOrders(supportPath));
                }

                if (attackTarget == null || !attackTarget.gameObject.activeInHierarchy || attackTarget.UnitHP <= 0)
                {
                    attackRoutine = null;
                    yield break;
                }

                FaceTile(attackTarget.TilePosition);
                CurrentBehavior = BehaviorState.Idle;

                float waitTimer = 0.30f + UnityEngine.Random.Range(0f, 0.25f);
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

            if (path != null && path.Count > 0)
            {
                CurrentBehavior = BehaviorState.Moving;
                OverlayTile trackedTargetTile = attackTarget.TilePosition;
                yield return FollowPath(SetMoveOrders(path), trackedTargetTile);
            }

            if (attackTarget == null || !attackTarget.gameObject.activeInHierarchy || attackTarget.UnitHP <= 0)
            {
                attackRoutine = null;
                yield break;
            }

            if (IsTargetInWeaponRange(attackTarget))
            {
                if (IsRangedUnit && IsSynchronizedAIVolleyUnit)
                {
                    CurrentBehavior = BehaviorState.Idle;
                    attackRoutine = null;
                    yield break;
                }

                CurrentBehavior = IsRangedUnit ? BehaviorState.RangeAttacking : BehaviorState.MeleeAttacking;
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
        bool isFirstSwing = true;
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
                yield return null;
                attackRoutine = StartCoroutine(MoveToNearestAttackTileAndAttack());
                yield break;
            }

            AttackType attackType = IsRangedUnit ? AttackType.Ranged : AttackType.Melee;
            if (attackType == AttackType.Ranged && IsReloading)
            {
                while (IsReloading)
                {
                    if (attackTarget != target || target == null || target.UnitHP <= 0 || target.IsDead || !target.gameObject.activeInHierarchy)
                    {
                        attackRoutine = null;
                        yield break;
                    }
                    yield return null;
                }

                if (!IsTargetInWeaponRange(target))
                {
                    CurrentBehavior = BehaviorState.Moving;
                    attackRoutine = StartCoroutine(MoveToNearestAttackTileAndAttack());
                    yield break;
                }
            }

            int attackSlot = AcquireAttackSlot(target);
            float delay = attackType == AttackType.Ranged
                ? attackSlot * 0.08f
                : (isFirstSwing ? 0.05f + attackSlot * 0.03f : Mathf.Max(0.05f, unit._base.AttackDelay) + attackSlot * 0.08f);
            isFirstSwing = false;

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

                bool isCannonball = RangedProjectile != null && RangedProjectile.LeaveCraterOnImpact;
                float aimDelay = isCannonball ? 0.10f : rangedAimDelay + attackSlot * 0.08f;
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

                if (IsReloading)
                {
                    ReleaseAttackSlot(target);
                    continue;
                }

                PlayRangedAttackSfx();
                Coroutine rangedAnimRoutine = null;
                if (spriteHandler != null && spriteHandler.HasRangedAnimation)
                {
                    if (isCannonball)
                    {
                        rangedAnimRoutine = StartCoroutine(spriteHandler.PlayRangedAnimation());
                    }
                    else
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

                if (IsReloading)
                {
                    ReleaseAttackSlot(target);
                    continue;
                }

                if (BattleManager.i != null)
                {
                    BattleManager.i.PerformAttack(this, target, attackType);
                }

                if (rangedAnimRoutine != null)
                {
                    yield return rangedAnimRoutine;
                }

                ReleaseAttackSlot(target);

                if (unit._base.ReloadTime > 0f || (spriteHandler != null && spriteHandler.HasReloadAnimation))
                {
                    yield return StartCoroutine(ReloadRangedWeapon());
                }

                if (target.UnitHP <= 0 || !target.gameObject.activeInHierarchy)
                {
                    attackTarget = null;
                    CurrentBehavior = BehaviorState.Idle;
                    attackRoutine = null;
                    yield break;
                }
                continue;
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

    public bool TryFireSynchronizedVolleyShot(FieldCharacter target)
    {
        if (isDead
            || IsShattered
            || !IsRangedUnit
            || IsReloading
            || target == null
            || target.IsDead
            || !target.gameObject.activeInHierarchy
            || attackRoutine != null
            || !IsTargetInWeaponRange(target))
        {
            return false;
        }

        if (CurrentBehavior == BehaviorState.Moving)
        {
            InterruptUnit();
        }

        attackTarget = target;
        FaceTile(target.TilePosition);
        CurrentBehavior = BehaviorState.RangeAttacking;
        attackRoutine = StartCoroutine(SynchronizedVolleyShotRoutine(target));
        return true;
    }

    private IEnumerator SynchronizedVolleyShotRoutine(FieldCharacter target)
    {
        bool isCannonball = RangedProjectile != null && RangedProjectile.LeaveCraterOnImpact;

        PlayRangedAttackSfx();
        Coroutine rangedAnimRoutine = null;
        if (spriteHandler != null && spriteHandler.HasRangedAnimation)
        {
            if (isCannonball)
            {
                rangedAnimRoutine = StartCoroutine(spriteHandler.PlayRangedAnimation());
            }
            else
            {
                yield return StartCoroutine(spriteHandler.PlayRangedAnimation());
            }
        }

        if (isDead
            || IsShattered
            || target == null
            || target.IsDead
            || !target.gameObject.activeInHierarchy
            || !IsTargetInWeaponRange(target))
        {
            CurrentBehavior = BehaviorState.Idle;
            attackRoutine = null;
            yield break;
        }

        if (!IsReloading && BattleManager.i != null)
        {
            BattleManager.i.PerformAttack(this, target, AttackType.Ranged);
        }

        if (rangedAnimRoutine != null)
        {
            yield return rangedAnimRoutine;
        }

        if (spriteHandler != null && spriteHandler.HasReloadAnimation)
        {
            yield return StartCoroutine(ReloadRangedWeapon());
        }

        if (target == null || target.UnitHP <= 0 || !target.gameObject.activeInHierarchy)
        {
            attackTarget = null;
        }

        CurrentBehavior = BehaviorState.Idle;
        attackRoutine = null;
    }

    private void PlayRangedAttackSfx()
    {
        if (AudioManager.Instance == null)
        {
            return;
        }

        if (RangedAttackSfx != null)
        {
            AudioManager.Instance.PlaySfxAt(RangedAttackSfx, transform.position);
            return;
        }

        bool isCatapult = RangedProjectile != null
            && RangedProjectile.name.IndexOf("Catapult", System.StringComparison.OrdinalIgnoreCase) >= 0;
        AudioManager.Instance.PlaySfxAt(isCatapult ? AudioId.catapultLaunch : AudioId.arrowFire, transform.position);
    }

    private IEnumerator ReloadRangedWeapon()
    {
        StartRangedReloadCooldown();

        Coroutine reloadAnimationRoutine = spriteHandler != null && spriteHandler.HasReloadAnimation
            ? StartCoroutine(spriteHandler.PlayReloadAnimation())
            : null;

        while (IsReloading)
        {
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
