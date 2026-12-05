using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

// Standard four-way A*: https://www.redblobgames.com/pathfinding/a-star/introduction.html
public sealed class GridPathfinder
{
    private static readonly Vector3Int[] Neighbours =
    {
        Vector3Int.up, Vector3Int.right, Vector3Int.down, Vector3Int.left
    };

    private readonly Tilemap floor;
    private readonly List<RaycastHit2D> hits = new();
    private readonly ContactFilter2D filter = new() { useTriggers = false };

    public GridPathfinder(Tilemap floor)
    {
        this.floor = floor;
    }

    /// <summary>Returns the combat map's floor, never the duplicate floor carried by an attached ship.</summary>
    public static Tilemap FindSceneFloor(Scene scene)
    {
        int floorLayer = LayerMask.NameToLayer("Floor");
        Tilemap nameFallback = null;
        foreach (Tilemap tilemap in Object.FindObjectsByType<Tilemap>(FindObjectsInactive.Include))
        {
            if (tilemap == null || tilemap.gameObject.scene != scene) continue;
            if (tilemap.GetComponentInParent<AttachableHomeShip>(true) != null) continue;
            if (tilemap.gameObject.layer == floorLayer) return tilemap;
            if (nameFallback == null &&
                tilemap.name.Equals("floor", System.StringComparison.OrdinalIgnoreCase))
                nameFallback = tilemap;
        }
        return nameFallback;
    }

    public bool CanTravel(Vector2 from, Vector2 to, Vector2 bodySize, Collider2D ignoredCollider = null)
        => CanTravelInternal(from, to, bodySize, ignoredCollider, requireCornerClearance: false);

    /// <summary>
    /// Strict straight-line shortcut check with positive margin over the real collider so mobs never
    /// abandon A* early and snag their BoxCollider2D on a wall corner.
    /// </summary>
    public bool CanTravelDirect(Vector2 from, Vector2 to, Vector2 bodySize, Collider2D ignoredCollider = null)
        => CanTravelInternal(from, to, bodySize, ignoredCollider, requireCornerClearance: true);

    private bool CanTravelInternal(Vector2 from, Vector2 to, Vector2 bodySize,
        Collider2D ignoredCollider, bool requireCornerClearance)
    {
        if (floor == null) return false;
        Vector2 delta = to - from;
        // Sample floor as well as walls so shortcuts cannot cross gaps in the station.
        float cellSize = Mathf.Min(floor.layoutGrid.cellSize.x * floor.transform.lossyScale.x,
            floor.layoutGrid.cellSize.y * floor.transform.lossyScale.y);
        int steps = Mathf.Max(1, Mathf.CeilToInt(delta.magnitude / (cellSize * 0.25f)));
        bool startOnFloor = floor.HasTile(floor.WorldToCell(from));
        int firstStep = startOnFloor || delta.sqrMagnitude <= 1e-6f ? 0 : 1;
        for (int i = firstStep; i <= steps; i++)
        {
            Vector2 point = Vector2.Lerp(from, to, (float)i / steps);
            if (!floor.HasTile(floor.WorldToCell(point))) return false;
        }

        // Direct shortcuts require extra clearance over the real collider so mobs do not cut corners
        // and hook on wall edges. Grid pathing and local steps use an inset probe capped within one
        // cell so grazing a wall or being cell-sized (Flesh Golem) never freezes A*.
        Vector2 querySize = requireCornerClearance
            ? bodySize + Vector2.one * 0.04f
            : new Vector2(
                Mathf.Max(0.12f, Mathf.Min(bodySize.x - 0.04f, cellSize - 0.08f)),
                Mathf.Max(0.12f, Mathf.Min(bodySize.y - 0.04f, cellSize - 0.08f)));

        float distance = delta.magnitude;
        Vector2 direction = distance > 1e-5f ? delta / distance : Vector2.zero;
        Physics2D.BoxCast(from, querySize, 0f, direction, filter, hits, distance);
        foreach (RaycastHit2D hit in hits)
        {
            Collider2D obstacle = hit.collider;
            if (obstacle == null || obstacle == ignoredCollider) continue;
            if (obstacle.gameObject.layer == floor.gameObject.layer) continue;
            // Actors and movable items remain physics interactions, not permanent walls.
            if (obstacle.attachedRigidbody == null ||
                obstacle.attachedRigidbody.bodyType == RigidbodyType2D.Static)
            {
                // Allow moving away from a wall we are already touching/grazing during local/A* steps.
                if (!requireCornerClearance && distance > 1e-5f && hit.distance <= 0.001f &&
                    hit.normal.sqrMagnitude > 0.01f && Vector2.Dot(direction, hit.normal) > 0.05f)
                    continue;
                return false;
            }
        }
        return true;
    }

    public bool FindPath(Vector2 from, Vector2 to, Vector2 bodySize, List<Vector2> path,
        Collider2D ignoredCollider = null)
    {
        path.Clear();
        if (floor == null) return false;
        // Doorways and attached-ship deck edges can put an actor just outside the map tilemap.
        // TryNearestCell deliberately searches the surrounding cells, so do not reject those
        // positions before it gets a chance to reconnect them to the navigable floor.
        if (!TryNearestCell(from, bodySize, true, ignoredCollider, out Vector3Int start) &&
            !TryNearestCell(from, bodySize, false, ignoredCollider, out start)) return false;
        if (!TryNearestCell(to, bodySize, false, ignoredCollider, out Vector3Int goal)) return false;

        var frontier = new List<Vector3Int> { start };
        var costs = new Dictionary<Vector3Int, int> { [start] = 0 };
        var previous = new Dictionary<Vector3Int, Vector3Int>();
        var walkable = new Dictionary<Vector3Int, bool>();

        while (frontier.Count > 0)
        {
            int best = 0;
            for (int i = 1; i < frontier.Count; i++)
            {
                if (costs[frontier[i]] + Distance(frontier[i], goal) <
                    costs[frontier[best]] + Distance(frontier[best], goal)) best = i;
            }
            Vector3Int current = frontier[best];
            frontier.RemoveAt(best);
            if (current == goal)
            {
                path.Add(floor.GetCellCenterWorld(current));
                while (previous.TryGetValue(current, out Vector3Int parent))
                {
                    current = parent;
                    path.Add(floor.GetCellCenterWorld(current));
                }
                path.Reverse();
                return true;
            }

            foreach (Vector3Int direction in Neighbours)
            {
                Vector3Int next = current + direction;
                int cost = costs[current] + 1;
                if (costs.TryGetValue(next, out int oldCost) && cost >= oldCost) continue;
                if (!walkable.TryGetValue(next, out bool canStand))
                {
                    Vector2 point = floor.GetCellCenterWorld(next);
                    canStand = floor.HasTile(next) && CanTravel(point, point, bodySize, ignoredCollider);
                    walkable[next] = canStand;
                }
                if (!canStand || !CanTravel(floor.GetCellCenterWorld(current),
                    floor.GetCellCenterWorld(next), bodySize, ignoredCollider)) continue;

                costs[next] = cost;
                previous[next] = current;
                if (!frontier.Contains(next)) frontier.Add(next);
            }
        }
        return false;
    }

    private bool TryNearestCell(Vector2 position, Vector2 size, bool requireConnection,
        Collider2D ignoredCollider, out Vector3Int nearest)
    {
        Vector3Int origin = floor.WorldToCell(position);
        nearest = origin;
        float best = float.PositiveInfinity;
        for (int x = -1; x <= 1; x++)
        for (int y = -1; y <= 1; y++)
        {
            Vector3Int cell = origin + new Vector3Int(x, y, 0);
            Vector2 centre = floor.GetCellCenterWorld(cell);
            float distance = (centre - position).sqrMagnitude;
            if (distance >= best || !floor.HasTile(cell) || !CanTravel(centre, centre, size, ignoredCollider)) continue;
            if (requireConnection && !CanTravel(position, centre, size, ignoredCollider)) continue;
            nearest = cell;
            best = distance;
        }
        return !float.IsPositiveInfinity(best);
    }

    private static int Distance(Vector3Int a, Vector3Int b)
    {
        return Mathf.Abs(a.x - b.x) + Mathf.Abs(a.y - b.y);
    }
}
