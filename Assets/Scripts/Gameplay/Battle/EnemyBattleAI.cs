using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// Coordinates enemy units in battle: divides them into frontline melee and backline ranged
/// formations, forms a cohesive battle line, slowly advances toward the player, and commits
/// intentional attacks once within engagement range.
/// </summary>
public class EnemyBattleAI : MonoBehaviour
{
    public enum AIState
    {
        Inactive,
        FormingLine,
        Advancing,
        Engaging
    }

    [Header("Formation & Advance Tuning")]
    [SerializeField] private int maxFrontlineWidth = 10;
    [SerializeField] private int frontlineTileSpacing = 1;
    [SerializeField] private int rangedBacklineOffset = 3;
    [SerializeField] private int advanceStepTiles = 5;
    [SerializeField] private float advanceStepInterval = 1.8f;
    [SerializeField] [Range(0.5f, 1.5f)] private float formationAdvanceSpeedScale = 1.0f;
    [SerializeField] private int meleeEngageDistance = 4;
    [SerializeField] private int siegeDefenseTriggerDistance = 14;
    [SerializeField] [Min(0.1f)] private float rangedVolleyInterval = 0.9f;

    public AIState CurrentState { get; private set; } = AIState.Inactive;

    private Coroutine aiLoopRoutine;
    private readonly PathFinder pathFinder = new PathFinder();
    private readonly Dictionary<FieldCharacter, Coroutine> activeMoveRoutines = new Dictionary<FieldCharacter, Coroutine>();
    private Vector2 lineAnchor;
    private bool isSiegeDefense;
    private bool isSiegeAttack;

    public void BeginBattleAI()
    {
        StopBattleAI();

        BattleMapMessenger messenger = FindAnyObjectByType<BattleMapMessenger>();
        bool isSiege = messenger != null && messenger.seedData != null && messenger.seedData.isSiegeBattle;
        bool playerAttacking = messenger == null || messenger.battleContext == null || messenger.battleContext.playerAttacking;
        isSiegeDefense = isSiege && playerAttacking;
        isSiegeAttack = isSiege && !playerAttacking;

        CurrentState = AIState.FormingLine;
        aiLoopRoutine = StartCoroutine(RunBattleAILoop());
    }

    public void StopBattleAI()
    {
        if (aiLoopRoutine != null)
        {
            StopCoroutine(aiLoopRoutine);
            aiLoopRoutine = null;
        }

        foreach (KeyValuePair<FieldCharacter, Coroutine> entry in activeMoveRoutines)
        {
            if (entry.Value != null)
            {
                StopCoroutine(entry.Value);
            }

            if (entry.Key != null)
            {
                entry.Key.IsAIFormationControlled = false;
                entry.Key.IsSynchronizedAIVolleyUnit = false;
                entry.Key.ClearFormationMoveSpeed();
            }
        }

        foreach (FieldCharacter enemy in GetLivingUnits(playerControlled: false))
        {
            if (enemy != null)
            {
                enemy.IsSynchronizedAIVolleyUnit = false;
            }
        }

        activeMoveRoutines.Clear();
        CurrentState = AIState.Inactive;
    }

    private void OnDestroy()
    {
        StopBattleAI();
    }

    private IEnumerator RunBattleAILoop()
    {
        yield return null;

        List<FieldCharacter> enemies = GetLivingUnits(playerControlled: false);
        List<FieldCharacter> players = GetLivingUnits(playerControlled: true);
        if (enemies.Count == 0 || players.Count == 0)
        {
            CurrentState = AIState.Inactive;
            yield break;
        }

        Vector2 playerCenter = ComputeCentroid(players);
        Vector2 enemyCenter = ComputeCentroid(enemies);
        Vector2 initialAdvanceDir = GetAdvanceDirection(enemyCenter, playerCenter);
        lineAnchor = ComputeFrontAnchor(enemies, enemyCenter, initialAdvanceDir);

        CurrentState = AIState.FormingLine;
        IssueLineFormationOrders(enemies, lineAnchor, initialAdvanceDir);
        AssignRangedTargets(enemies, players);

        yield return WaitBattleSeconds(0.5f);

        float formationStepTimer = 0f;
        float rangedVolleyTimer = 0f;
        const float targetScanInterval = 0.45f;

        while (BattleManager.i != null && BattleManager.i.battleState != BattleState.BattleEnded)
        {
            enemies = GetLivingUnits(playerControlled: false);
            players = GetLivingUnits(playerControlled: true);
            if (enemies.Count == 0 || players.Count == 0)
            {
                break;
            }

            playerCenter = ComputeCentroid(players);
            List<FieldCharacter> formationUnits = enemies
                .Where(u => u != null && !u.IsDead && u.TilePosition != null && (u.AttackTarget == null || u.AttackTarget.IsDead))
                .ToList();
            Vector2 formationCenter = formationUnits.Count > 0 ? ComputeCentroid(formationUnits) : ComputeCentroid(enemies);
            Vector2 advanceDir = GetAdvanceDirection(formationCenter, playerCenter);
            int closestUnitDistance = GetMinimumUnitPairDistance(enemies, players);

            bool anyAccessible = AnyUnitPairAccessible(enemies, players);

            if (isSiegeAttack && !anyAccessible)
            {
                AssignSiegeWallBreachOrders(enemies, players);
            }

            AssignRangedTargets(enemies, players);

            if (rangedVolleyTimer <= 0f && FireSynchronizedRangedVolley(enemies))
            {
                rangedVolleyTimer = rangedVolleyInterval;
            }

            if (closestUnitDistance <= meleeEngageDistance && anyAccessible)
            {
                CurrentState = AIState.Engaging;
                CommitMeleeEngagement(enemies, players);
            }

            if (formationStepTimer <= 0f)
            {
                if (isSiegeDefense)
                {
                    if (anyAccessible && closestUnitDistance <= siegeDefenseTriggerDistance)
                    {
                        CurrentState = AIState.Engaging;
                        IssueLineFormationOrders(enemies, lineAnchor, advanceDir);
                        formationStepTimer = 1.2f;
                    }
                    else
                    {
                        CurrentState = AIState.FormingLine;
                        Vector2 campAnchor = FindWallCampAnchor(enemies, playerCenter, lineAnchor);
                        if (Vector2.Distance(campAnchor, lineAnchor) >= 3f)
                        {
                            lineAnchor = campAnchor;
                            IssueLineFormationOrders(enemies, lineAnchor, advanceDir);
                        }
                        formationStepTimer = 2.0f;
                    }
                }
                else if (isSiegeAttack && !anyAccessible)
                {
                    CurrentState = AIState.FormingLine;
                    formationStepTimer = 1.5f;
                }
                else
                {
                    if (closestUnitDistance > meleeEngageDistance)
                    {
                        CurrentState = AIState.Advancing;
                    }

                    Vector2 nextAnchor = Vector2.MoveTowards(lineAnchor, playerCenter, advanceStepTiles);
                    Vector2 frontAnchor = formationUnits.Count > 0
                        ? ComputeFrontAnchor(formationUnits, formationCenter, advanceDir)
                        : formationCenter;
                    float maxAnchorLead = advanceStepTiles * 1.5f;
                    if (Vector2.Distance(nextAnchor, frontAnchor) > maxAnchorLead)
                    {
                        nextAnchor = Vector2.MoveTowards(frontAnchor, playerCenter, maxAnchorLead);
                    }
                    lineAnchor = nextAnchor;
                    IssueLineFormationOrders(enemies, lineAnchor, advanceDir);
                    formationStepTimer = closestUnitDistance <= meleeEngageDistance ? 0.9f : advanceStepInterval;
                }
            }

            yield return WaitBattleSeconds(targetScanInterval);
            formationStepTimer -= targetScanInterval;
            rangedVolleyTimer = Mathf.Max(0f, rangedVolleyTimer - targetScanInterval);
        }

        CurrentState = AIState.Inactive;
    }

    private void IssueLineFormationOrders(
        List<FieldCharacter> enemies,
        Vector2 anchor,
        Vector2 advanceDir)
    {
        if (MapManager.i == null || enemies.Count == 0)
        {
            return;
        }

        DivideUnits(enemies, out List<FieldCharacter> frontline, out List<FieldCharacter> ranged);
        Vector2 sideDir = new Vector2(-advanceDir.y, advanceDir.x);

        List<FieldCharacter> formationMovers = new List<FieldCharacter>();
        foreach (FieldCharacter unit in enemies)
        {
            if (unit == null || unit.IsDead || unit.TilePosition == null) continue;
            if (unit.AttackTarget != null && !unit.AttackTarget.IsDead) continue;
            formationMovers.Add(unit);
        }

        if (formationMovers.Count == 0)
        {
            return;
        }

        float baseFormationSpeed = formationMovers
            .Select(u => u.MoveSpeedForFormation(formationMovers))
            .DefaultIfEmpty(1f)
            .Min();
        float deliberateSpeed = Mathf.Max(0.25f, baseFormationSpeed * formationAdvanceSpeedScale);

        HashSet<OverlayTile> reservedTiles = new HashSet<OverlayTile>();
        HashSet<OverlayTile> movingUnitTiles = new HashSet<OverlayTile>();
        foreach (FieldCharacter mover in formationMovers)
        {
            if (mover != null && mover.TilePosition != null)
            {
                movingUnitTiles.Add(mover.TilePosition);
            }
        }

        foreach (FieldCharacter unit in enemies)
        {
            if (unit != null && unit.TilePosition != null && unit.AttackTarget != null && !unit.AttackTarget.IsDead)
            {
                reservedTiles.Add(unit.TilePosition);
            }
        }

        AssignRankLinePositions(
            frontline,
            anchor,
            advanceDir,
            sideDir,
            rankDepthOffset: 0,
            deliberateSpeed,
            reservedTiles,
            movingUnitTiles);

        int frontlineWidth = Mathf.Clamp(frontline.Count, 1, Mathf.Max(1, maxFrontlineWidth));
        int frontlineRanks = frontline.Count > 0 ? Mathf.CeilToInt((float)frontline.Count / frontlineWidth) : 0;
        int rangedOffset = frontlineRanks > 0 ? (frontlineRanks - 1) * 2 + rangedBacklineOffset : 0;

        List<FieldCharacter> advancingRanged = new List<FieldCharacter>();
        List<FieldCharacter> players = GetLivingUnits(playerControlled: true);
        foreach (FieldCharacter rangedUnit in ranged)
        {
            if (rangedUnit == null || rangedUnit.IsDead) continue;

            if (HasAnyTargetInRangedRange(rangedUnit, players))
            {
                continue;
            }

            advancingRanged.Add(rangedUnit);
        }

        AssignRankLinePositions(
            advancingRanged,
            anchor,
            advanceDir,
            sideDir,
            rankDepthOffset: -rangedOffset,
            deliberateSpeed,
            reservedTiles,
            movingUnitTiles);
    }

    private static bool HasAnyTargetInRangedRange(FieldCharacter rangedUnit, List<FieldCharacter> players)
    {
        if (rangedUnit == null || rangedUnit.TilePosition == null || players == null) return false;
        int range = Mathf.Max(1, rangedUnit.MaximumRangedRange);
        foreach (FieldCharacter player in players)
        {
            if (player != null && !player.IsDead && player.TilePosition != null && rangedUnit.GetTileDistanceTo(player) <= range)
            {
                return true;
            }
        }
        return false;
    }

    private void AssignRankLinePositions(
        List<FieldCharacter> group,
        Vector2 anchor,
        Vector2 advanceDir,
        Vector2 sideDir,
        int rankDepthOffset,
        float deliberateSpeed,
        HashSet<OverlayTile> reservedTiles,
        HashSet<OverlayTile> movingUnitTiles)
    {
        if (group == null || group.Count == 0)
        {
            return;
        }

        List<FieldCharacter> depthOrdered = group
            .Where(u => u != null && !u.IsDead && u.TilePosition != null && (u.AttackTarget == null || u.AttackTarget.IsDead))
            .OrderByDescending(u => Vector2.Dot(u.TilePosition.gridLocation, advanceDir))
            .ToList();

        if (depthOrdered.Count == 0)
        {
            return;
        }

        int effectiveMaxWidth = Mathf.Max(maxFrontlineWidth, Mathf.CeilToInt(Mathf.Sqrt(depthOrdered.Count) * 1.5f));
        int width = Mathf.Clamp(depthOrdered.Count, 1, effectiveMaxWidth);
        int maxFootprint = depthOrdered.Max(u => u.FormationFootprint);
        int step = Mathf.Max(1, Mathf.Max(frontlineTileSpacing + 1, maxFootprint));
        int rankStep = Mathf.Max(2, maxFootprint);
        int totalRanks = Mathf.CeilToInt((float)depthOrdered.Count / width);

        for (int rank = 0; rank < totalRanks; rank++)
        {
            int startIndex = rank * width;
            int rowCount = Mathf.Min(width, depthOrdered.Count - startIndex);

            List<FieldCharacter> rankUnits = depthOrdered
                .GetRange(startIndex, rowCount)
                .OrderBy(u => Vector2.Dot(u.TilePosition.gridLocation, sideDir))
                .ToList();

            for (int file = 0; file < rankUnits.Count; file++)
            {
                FieldCharacter unit = rankUnits[file];
                float centeredFile = file - (rowCount - 1) * 0.5f;

                Vector2 targetFloat = anchor
                    + advanceDir * (rankDepthOffset - rank * rankStep)
                    + sideDir * (centeredFile * step);

                Vector2Int desiredCoord = ClampToMapBounds(new Vector2Int(
                    Mathf.RoundToInt(targetFloat.x),
                    Mathf.RoundToInt(targetFloat.y)));

                OverlayTile targetTile = FindNearestFreeLineTile(unit, desiredCoord, reservedTiles, movingUnitTiles);
                if (targetTile == null)
                {
                    continue;
                }

                reservedTiles.Add(targetTile);
                unit.IsAIFormationControlled = true;

                if (unit.TilePosition == targetTile)
                {
                    continue;
                }

                if (activeMoveRoutines.ContainsKey(unit)
                    && unit.TargetTile == targetTile
                    && unit.CurrentBehavior == FieldCharacter.BehaviorState.Moving)
                {
                    unit.SetFormationMoveSpeed(deliberateSpeed);
                    continue;
                }

                List<OverlayTile> path = pathFinder.FindPath(unit.TilePosition, targetTile, movingUnitTiles);
                if (path == null || path.Count == 0)
                {
                    continue;
                }

                if (activeMoveRoutines.TryGetValue(unit, out Coroutine existingRoutine) && existingRoutine != null)
                {
                    StopCoroutine(existingRoutine);
                }

                activeMoveRoutines[unit] = StartCoroutine(MoveAIUnitAlongPath(unit, targetTile, path, deliberateSpeed));
            }
        }
    }

    private IEnumerator MoveAIUnitAlongPath(
        FieldCharacter unit,
        OverlayTile destination,
        List<OverlayTile> path,
        float formationSpeed)
    {
        if (unit == null || unit.IsDead || destination == null || path == null || path.Count == 0)
        {
            yield break;
        }

        unit.SetFormationMoveSpeed(formationSpeed);
        if (unit.TilePosition != null)
        {
            unit.TilePosition.ClearRestingObject();
        }

        int requestVersion = unit.SetMoveOrders(path);
        yield return unit.FollowPath(requestVersion);

        if (unit != null && !unit.IsDead)
        {
            unit.ClearFormationMoveSpeed();
            if (unit.IsMovementRequestCurrent(requestVersion) && destination.RestingObject == null)
            {
                destination.SetRestingObject(unit);
            }
        }

        activeMoveRoutines.Remove(unit);
    }

    private void AssignRangedTargets(List<FieldCharacter> enemies, List<FieldCharacter> players)
    {
        foreach (FieldCharacter enemy in enemies)
        {
            if (enemy == null || enemy.IsDead || !enemy.IsRanged || enemy.TilePosition == null)
            {
                continue;
            }

            enemy.IsSynchronizedAIVolleyUnit = true;

            if (enemy.AttackTarget != null && !enemy.AttackTarget.IsDead && enemy.IsTargetInWeaponRange(enemy.AttackTarget))
            {
                continue;
            }

            if (enemy.IsOnRangedPathCooldown)
            {
                continue;
            }

            FieldCharacter bestTarget = null;
            int bestDistance = int.MaxValue;
            int range = Mathf.Max(1, enemy.MaximumRangedRange);

            foreach (FieldCharacter player in players)
            {
                if (player == null || player.IsDead || player.TilePosition == null) continue;
                int dist = enemy.GetTileDistanceTo(player);
                if (dist <= range && dist < bestDistance)
                {
                    bestDistance = dist;
                    bestTarget = player;
                }
            }

            if (bestTarget != null)
            {
                if (enemy.AttackTarget == bestTarget && enemy.CurrentBehavior == FieldCharacter.BehaviorState.Moving)
                {
                    continue;
                }

                StopUnitFormationMove(enemy);
                enemy.IsAIFormationControlled = false;
                enemy.SetAttackTarget(bestTarget);
            }
            else if (enemy.MaximumRangedRange >= 20
                && !isSiegeDefense
                && (enemy.AttackTarget == null || enemy.AttackTarget.IsDead)
                && enemy.CurrentBehavior == FieldCharacter.BehaviorState.Idle
                && !activeMoveRoutines.ContainsKey(enemy))
            {
                FieldCharacter nearestPlayer = FindNearestUnit(enemy, players);
                if (nearestPlayer != null && enemy.GetTileDistanceTo(nearestPlayer) <= range + 12)
                {
                    enemy.IsAIFormationControlled = false;
                    enemy.SetAttackTarget(nearestPlayer);
                }
            }
        }
    }

    private bool FireSynchronizedRangedVolley(List<FieldCharacter> enemies)
    {
        bool firedAny = false;
        foreach (FieldCharacter enemy in enemies)
        {
            if (enemy == null || enemy.IsDead || !enemy.IsRanged || enemy.TilePosition == null)
            {
                continue;
            }

            FieldCharacter target = enemy.AttackTarget;
            if (target == null || target.IsDead || !enemy.IsTargetInWeaponRange(target))
            {
                continue;
            }

            if (enemy.TryFireSynchronizedVolleyShot(target))
            {
                firedAny = true;
            }
        }

        return firedAny;
    }

    private void CommitMeleeEngagement(List<FieldCharacter> enemies, List<FieldCharacter> players)
    {
        foreach (FieldCharacter enemy in enemies)
        {
            if (enemy == null || enemy.IsDead || enemy.IsRanged || enemy.TilePosition == null)
            {
                continue;
            }

            if (enemy.AttackTarget != null && !enemy.AttackTarget.IsDead)
            {
                continue;
            }

            FieldCharacter nearestPlayer = FindNearestUnit(enemy, players);
            if (nearestPlayer != null
                && enemy.GetTileDistanceTo(nearestPlayer) <= meleeEngageDistance
                && (MapManager.i == null || MapManager.i.IsTileAccessibleFrom(enemy.TilePosition, nearestPlayer.TilePosition)))
            {
                StopUnitFormationMove(enemy);
                enemy.IsAIFormationControlled = false;
                enemy.SetAttackTarget(nearestPlayer);
            }
        }
    }

    private void StopUnitFormationMove(FieldCharacter unit)
    {
        if (unit == null) return;
        if (activeMoveRoutines.TryGetValue(unit, out Coroutine routine) && routine != null)
        {
            StopCoroutine(routine);
        }
        activeMoveRoutines.Remove(unit);
        unit.ClearFormationMoveSpeed();
    }

    private static Vector2 FindWallCampAnchor(List<FieldCharacter> defenders, Vector2 playerCenter, Vector2 fallbackAnchor)
    {
        if (MapManager.i == null || MapManager.i.map == null || defenders == null || defenders.Count == 0)
        {
            return fallbackAnchor;
        }

        int defenderRegionId = 0;
        for (int i = 0; i < defenders.Count; i++)
        {
            FieldCharacter d = defenders[i];
            if (d != null && !d.IsDead && d.TilePosition != null && d.TilePosition.accessibilityRegionId > 0)
            {
                defenderRegionId = d.TilePosition.accessibilityRegionId;
                break;
            }
        }

        OverlayTile nearestWall = null;
        float bestWallDist = float.MaxValue;
        foreach (OverlayTile tile in MapManager.i.map.Values)
        {
            if (tile == null) continue;
            if (tile.cityCellType != ProceduralCityGenerator.CellType.Wall
                && tile.cityCellType != ProceduralCityGenerator.CellType.Gate)
            {
                continue;
            }

            float dist = Vector2.SqrMagnitude((Vector2)tile.gridLocation - playerCenter);
            if (dist < bestWallDist)
            {
                bestWallDist = dist;
                nearestWall = tile;
            }
        }

        if (nearestWall == null)
        {
            return fallbackAnchor;
        }

        Vector2 inwardDir = ((Vector2)nearestWall.gridLocation - playerCenter).normalized;
        if (inwardDir.sqrMagnitude < 0.001f)
        {
            inwardDir = Vector2.up;
        }

        for (int step = 3; step <= 6; step++)
        {
            Vector2Int candidateCoord = Vector2Int.RoundToInt((Vector2)nearestWall.gridLocation + inwardDir * step);
            if (MapManager.i.TryGetOverlayTile(candidateCoord, out OverlayTile candidate)
                && candidate != null
                && !candidate.isBlocked
                && (defenderRegionId == 0 || candidate.accessibilityRegionId == defenderRegionId))
            {
                return candidateCoord;
            }
        }

        return fallbackAnchor;
    }

    private static bool AnyUnitPairAccessible(List<FieldCharacter> enemies, List<FieldCharacter> players)
    {
        if (MapManager.i == null || !MapManager.i.HasAccessibilityRegions)
        {
            return true;
        }

        for (int i = 0; i < enemies.Count; i++)
        {
            FieldCharacter e = enemies[i];
            if (e == null || e.IsDead || e.TilePosition == null) continue;
            for (int j = 0; j < players.Count; j++)
            {
                FieldCharacter p = players[j];
                if (p == null || p.IsDead || p.TilePosition == null) continue;
                if (MapManager.i.IsTileAccessibleFrom(e.TilePosition, p.TilePosition))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private void AssignSiegeWallBreachOrders(List<FieldCharacter> enemies, List<FieldCharacter> players)
    {
        if (MapManager.i == null || MapManager.i.map == null)
        {
            return;
        }

        Vector2 playerCenter = ComputeCentroid(players);
        for (int i = 0; i < enemies.Count; i++)
        {
            FieldCharacter enemy = enemies[i];
            if (enemy == null
                || enemy.IsDead
                || !enemy.IsRanged
                || enemy.RangedProjectile == null
                || !enemy.RangedProjectile.LeaveCraterOnImpact
                || enemy.TilePosition == null)
            {
                continue;
            }

            if (enemy.CurrentBehavior == FieldCharacter.BehaviorState.RangeAttacking || enemy.IsReloading)
            {
                continue;
            }

            OverlayTile targetWall = FindNearestBreachableWallOrGateTile(enemy, playerCenter);
            if (targetWall != null)
            {
                StopUnitFormationMove(enemy);
                enemy.IsAIFormationControlled = false;
                enemy.SetGroundAttackTarget(targetWall);
            }
        }
    }

    private static OverlayTile FindNearestBreachableWallOrGateTile(FieldCharacter siegeUnit, Vector2 playerCenter)
    {
        if (siegeUnit == null || siegeUnit.TilePosition == null || MapManager.i == null || MapManager.i.map == null)
        {
            return null;
        }

        int maxRange = Mathf.Max(1, siegeUnit.MaximumRangedRange);
        Vector2Int unitGrid = siegeUnit.TilePosition.gridLocation;
        OverlayTile bestTile = null;
        float bestScore = float.MaxValue;

        foreach (OverlayTile tile in MapManager.i.map.Values)
        {
            if (tile == null) continue;
            if (tile.cityCellType != ProceduralCityGenerator.CellType.Wall
                && tile.cityCellType != ProceduralCityGenerator.CellType.Gate)
            {
                continue;
            }

            int dist = Mathf.Max(
                Mathf.Abs(tile.gridLocation.x - unitGrid.x),
                Mathf.Abs(tile.gridLocation.y - unitGrid.y));
            if (dist > maxRange)
            {
                continue;
            }

            float distToPlayers = Vector2.Distance(tile.gridLocation, playerCenter);
            float score = dist + distToPlayers * 0.35f;
            if (score < bestScore)
            {
                bestScore = score;
                bestTile = tile;
            }
        }

        return bestTile;
    }

    private static void DivideUnits(
        List<FieldCharacter> enemies,
        out List<FieldCharacter> frontline,
        out List<FieldCharacter> ranged)
    {
        frontline = new List<FieldCharacter>();
        ranged = new List<FieldCharacter>();

        foreach (FieldCharacter unit in enemies)
        {
            if (unit == null || unit.IsDead) continue;
            if (unit.IsRanged)
            {
                ranged.Add(unit);
            }
            else
            {
                frontline.Add(unit);
            }
        }
    }

    private static Vector2Int ClampToMapBounds(Vector2Int coord)
    {
        if (MapManager.i == null || MapManager.i.map == null || MapManager.i.map.Count == 0)
        {
            return coord;
        }

        int minX = int.MaxValue;
        int maxX = int.MinValue;
        int minY = int.MaxValue;
        int maxY = int.MinValue;
        foreach (Vector2Int key in MapManager.i.map.Keys)
        {
            if (key.x < minX) minX = key.x;
            if (key.x > maxX) maxX = key.x;
            if (key.y < minY) minY = key.y;
            if (key.y > maxY) maxY = key.y;
        }

        return new Vector2Int(
            Mathf.Clamp(coord.x, minX + 1, Mathf.Max(minX + 1, maxX - 1)),
            Mathf.Clamp(coord.y, minY + 1, Mathf.Max(minY + 1, maxY - 1)));
    }

    private OverlayTile FindNearestFreeLineTile(
        FieldCharacter unit,
        Vector2Int desiredCoord,
        HashSet<OverlayTile> reservedTiles,
        HashSet<OverlayTile> movingUnitTiles)
    {
        if (MapManager.i == null) return null;

        for (int radius = 0; radius <= 12; radius++)
        {
            for (int dx = -radius; dx <= radius; dx++)
            {
                for (int dy = -radius; dy <= radius; dy++)
                {
                    if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != radius) continue;

                    Vector2Int pos = desiredCoord + new Vector2Int(dx, dy);
                    if (!MapManager.i.TryGetOverlayTile(pos, out OverlayTile tile)
                        || tile == null
                        || tile.isBlocked
                        || reservedTiles.Contains(tile))
                    {
                        continue;
                    }

                    bool occupiedByOther = tile.RestingObject != null && !ReferenceEquals(tile.RestingObject, unit);
                    if (occupiedByOther && (movingUnitTiles == null || !movingUnitTiles.Contains(tile)))
                    {
                        continue;
                    }

                    return tile;
                }
            }
        }

        return null;
    }

    private static List<FieldCharacter> GetLivingUnits(bool playerControlled)
    {
        List<FieldCharacter> result = new List<FieldCharacter>();
        foreach (FieldCharacter character in FieldCharacter.ActiveCharacters)
        {
            if (character == null
                || character.IsDead
                || character.IsShattered
                || !character.gameObject.activeInHierarchy
                || character.TilePosition == null
                || character.PlayerControlled != playerControlled)
            {
                continue;
            }

            result.Add(character);
        }
        return result;
    }

    private static Vector2 ComputeFrontAnchor(List<FieldCharacter> units, Vector2 center, Vector2 advanceDir)
    {
        if (units == null || units.Count == 0 || advanceDir.sqrMagnitude < 0.0001f)
        {
            return center;
        }

        float centerProj = Vector2.Dot(center, advanceDir);
        float maxProj = float.MinValue;
        foreach (FieldCharacter unit in units)
        {
            if (unit == null || unit.IsDead || unit.TilePosition == null)
            {
                continue;
            }

            float proj = Vector2.Dot(unit.TilePosition.gridLocation, advanceDir);
            if (proj > maxProj)
            {
                maxProj = proj;
            }
        }

        if (maxProj == float.MinValue)
        {
            return center;
        }

        return center + advanceDir * Mathf.Max(0f, maxProj - centerProj);
    }

    private static Vector2 ComputeCentroid(List<FieldCharacter> units)
    {
        if (units == null || units.Count == 0) return Vector2.zero;
        Vector2 sum = Vector2.zero;
        int count = 0;
        foreach (FieldCharacter unit in units)
        {
            if (unit == null || unit.TilePosition == null) continue;
            sum += unit.TilePosition.gridLocation;
            count++;
        }
        return count > 0 ? sum / count : Vector2.zero;
    }

    private static Vector2 GetAdvanceDirection(Vector2 from, Vector2 to)
    {
        Vector2 delta = to - from;
        if (delta.sqrMagnitude <= 0.001f)
        {
            return Vector2.down;
        }
        return delta.normalized;
    }

    private static int GetMinimumUnitPairDistance(List<FieldCharacter> a, List<FieldCharacter> b)
    {
        int minDistance = int.MaxValue;
        foreach (FieldCharacter ua in a)
        {
            if (ua == null || ua.TilePosition == null) continue;
            foreach (FieldCharacter ub in b)
            {
                if (ub == null || ub.TilePosition == null) continue;
                int dist = ua.GetTileDistanceTo(ub);
                if (dist < minDistance)
                {
                    minDistance = dist;
                }
            }
        }
        return minDistance;
    }

    private static FieldCharacter FindNearestUnit(FieldCharacter source, List<FieldCharacter> candidates)
    {
        FieldCharacter nearest = null;
        int nearestDist = int.MaxValue;
        foreach (FieldCharacter candidate in candidates)
        {
            if (candidate == null || candidate.IsDead || candidate.TilePosition == null) continue;
            int dist = source.GetTileDistanceTo(candidate);
            if (dist < nearestDist)
            {
                nearestDist = dist;
                nearest = candidate;
            }
        }
        return nearest;
    }

    private IEnumerator WaitBattleSeconds(float seconds)
    {
        float remaining = seconds;
        while (remaining > 0f)
        {
            if (BattleManager.i != null && BattleManager.i.battleState == BattleState.BattleEnded)
            {
                yield break;
            }

            while (MouseController.i != null && MouseController.i.MovementPaused)
            {
                yield return null;
            }

            float timeScale = BattleManager.i != null ? BattleManager.i.TimeScaleMultiplier : 1f;
            remaining -= Time.deltaTime * Mathf.Max(1f, timeScale);
            yield return null;
        }
    }
}
