using System;
using System.Collections.Generic;
using UnityEngine;

public class PathFinder
{
    private const int DefaultMaxSearchNodes = 15000;

    private readonly List<OverlayTile> openHeap = new List<OverlayTile>(128);
    private readonly HashSet<OverlayTile> openSet = new HashSet<OverlayTile>();
    private readonly HashSet<OverlayTile> closedList = new HashSet<OverlayTile>();
    private readonly HashSet<OverlayTile> discoveredTiles = new HashSet<OverlayTile>();
    private readonly List<OverlayTile> searchedTiles = new List<OverlayTile>(128);
    private bool isSearching;

    private static readonly Vector2Int[] directions =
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

    //return a list of tiles a path must go through to reach a set target.
    public List<OverlayTile> FindPath(OverlayTile source, OverlayTile target)
    {
        return FindPath(source, target, null, DefaultMaxSearchNodes);
    }

    public List<OverlayTile> FindPath(OverlayTile source, OverlayTile target, HashSet<OverlayTile> ignoredTiles)
    {
        return FindPath(source, target, ignoredTiles, DefaultMaxSearchNodes);
    }

    public List<OverlayTile> FindPath(OverlayTile source, OverlayTile target, HashSet<OverlayTile> ignoredTiles, int maxSearchNodes)
    {
        if (source == null || target == null || MapManager.i == null || MapManager.i.map == null)
        {
            return new List<OverlayTile>();
        }

        if (source == target)
        {
            return new List<OverlayTile>();
        }

        bool targetIgnored = ignoredTiles != null && ignoredTiles.Contains(target);
        if (!targetIgnored && target.isBlocked)
        {
            return new List<OverlayTile>();
        }

        if (MapManager.i.HasAccessibilityRegions && !targetIgnored)
        {
            if (source.accessibilityRegionId == 0
                || target.accessibilityRegionId == 0
                || source.accessibilityRegionId != target.accessibilityRegionId)
            {
                return new List<OverlayTile>();
            }
        }

        bool usePooled = !isSearching;
        List<OverlayTile> heap = usePooled ? openHeap : new List<OverlayTile>();
        HashSet<OverlayTile> open = usePooled ? openSet : new HashSet<OverlayTile>();
        HashSet<OverlayTile> closed = usePooled ? closedList : new HashSet<OverlayTile>();
        HashSet<OverlayTile> discovered = usePooled ? discoveredTiles : new HashSet<OverlayTile>();
        List<OverlayTile> searched = usePooled ? searchedTiles : new List<OverlayTile>();

        if (usePooled)
        {
            isSearching = true;
        }

        try
        {
            int nodeBudget = maxSearchNodes > 0 ? maxSearchNodes : DefaultMaxSearchNodes;

            source.G = 0;
            source.H = GetDistance(target, source);
            source.previous = null;

            HeapPush(heap, source);
            open.Add(source);
            discovered.Add(source);
            searched.Add(source);

            int expandedNodes = 0;
            while (heap.Count > 0 && expandedNodes < nodeBudget)
            {
                OverlayTile currentOverlayTile = HeapPopMin(heap);
                open.Remove(currentOverlayTile);
                closed.Add(currentOverlayTile);
                expandedNodes++;

                if (currentOverlayTile == target)
                {
                    return GetFinishedList(source, target);
                }

                foreach (Vector2Int direction in directions)
                {
                    if (!MapManager.i.map.TryGetValue(currentOverlayTile.gridLocation + direction, out OverlayTile neighbor))
                    {
                        continue;
                    }

                    if (closed.Contains(neighbor))
                    {
                        continue;
                    }

                    bool isIgnoredTile = ignoredTiles != null && ignoredTiles.Contains(neighbor);
                    if (!isIgnoredTile && IsTileBlocked(neighbor, target))
                    {
                        continue;
                    }

                    int movementCost = GetMovementCost(currentOverlayTile, neighbor);
                    int newG = currentOverlayTile.G + movementCost;

                    if (!discovered.Contains(neighbor) || newG < neighbor.G)
                    {
                        if (discovered.Add(neighbor))
                        {
                            searched.Add(neighbor);
                        }

                        neighbor.G = newG;
                        neighbor.H = GetDistance(target, neighbor);
                        neighbor.previous = currentOverlayTile;

                        if (open.Add(neighbor))
                        {
                            HeapPush(heap, neighbor);
                        }
                        else if (neighbor.heapIndex >= 0)
                        {
                            HeapSiftUp(heap, neighbor.heapIndex);
                        }
                    }
                }
            }

            return new List<OverlayTile>();
        }
        finally
        {
            ResetSearchState(searched);
            if (usePooled)
            {
                heap.Clear();
                open.Clear();
                closed.Clear();
                discovered.Clear();
                searched.Clear();
                isSearching = false;
            }
        }
    }

    private static void HeapPush(List<OverlayTile> heap, OverlayTile tile)
    {
        tile.heapIndex = heap.Count;
        heap.Add(tile);
        HeapSiftUp(heap, tile.heapIndex);
    }

    private static OverlayTile HeapPopMin(List<OverlayTile> heap)
    {
        OverlayTile min = heap[0];
        min.heapIndex = -1;
        int lastIndex = heap.Count - 1;
        if (lastIndex > 0)
        {
            heap[0] = heap[lastIndex];
            heap[0].heapIndex = 0;
        }
        heap.RemoveAt(lastIndex);
        if (heap.Count > 0)
        {
            HeapSiftDown(heap, 0);
        }
        return min;
    }

    private static void HeapSiftUp(List<OverlayTile> heap, int index)
    {
        while (index > 0)
        {
            int parent = (index - 1) >> 1;
            if (heap[index].F >= heap[parent].F) break;
            HeapSwap(heap, index, parent);
            index = parent;
        }
    }

    private static void HeapSiftDown(List<OverlayTile> heap, int index)
    {
        int count = heap.Count;
        while (true)
        {
            int left = (index << 1) + 1;
            if (left >= count) break;

            int right = left + 1;
            int smallest = (right < count && heap[right].F < heap[left].F) ? right : left;
            if (heap[index].F <= heap[smallest].F) break;

            HeapSwap(heap, index, smallest);
            index = smallest;
        }
    }

    private static void HeapSwap(List<OverlayTile> heap, int a, int b)
    {
        (heap[a], heap[b]) = (heap[b], heap[a]);
        heap[a].heapIndex = a;
        heap[b].heapIndex = b;
    }

    private bool IsTileBlocked(OverlayTile tile, OverlayTile target)
    {
        if (tile == null)
        {
            return true;
        }

        if (tile.isBlocked)
        {
            return true;
        }

        if (tile.RestingObject == null)
        {
            return false;
        }

        if (tile == target)
        {
            return true;
        }

        if (tile.RestingObject is FieldCharacter movingCharacter)
        {
            return movingCharacter.CurrentBehavior != FieldCharacter.BehaviorState.Moving;
        }

        return true;
    }

    private List<OverlayTile> GetFinishedList(OverlayTile source, OverlayTile target)
    {
        List<OverlayTile> finishedList = new List<OverlayTile>();

        OverlayTile current = target;

        while(current != source)
        {
            finishedList.Add(current);
            current = current.previous; //traverse the nodes
        }

        finishedList.Reverse();
        return finishedList;
    }

    private void ResetSearchState(List<OverlayTile> searchedTiles)
    {
        if (searchedTiles == null)
        {
            return;
        }

        foreach (OverlayTile tile in searchedTiles)
        {
            if (tile == null)
            {
                continue;
            }

            tile.G = 0;
            tile.H = 0;
            tile.previous = null;
            tile.heapIndex = -1;
        }
    }

    private int GetDistance(OverlayTile source, OverlayTile neighbor)
    {
        int dx = Mathf.Abs(source.gridLocation.x - neighbor.gridLocation.x);
        int dy = Mathf.Abs(source.gridLocation.y - neighbor.gridLocation.y);

        return (14 * Mathf.Min(dx, dy) + 10 * Mathf.Abs(dx - dy));
    }

    private int GetMovementCost(OverlayTile source, OverlayTile neighbor)
    {
        int dx = Mathf.Abs(source.gridLocation.x - neighbor.gridLocation.x);
        int dy = Mathf.Abs(source.gridLocation.y - neighbor.gridLocation.y);

        int baseCost = dx == 1 && dy == 1 ? 14 : 10;
        int multiplier = neighbor != null && neighbor.movementCostMultiplier > 0 ? neighbor.movementCostMultiplier : 100;
        return Mathf.Max(1, Mathf.RoundToInt(baseCost * (multiplier / 100f)));
    }

}
