namespace DevShield.Application.Scanning;

public static class GraphTraversal
{
    public static (IReadOnlySet<Guid> Nodes, bool Truncated) Impact(
        Guid root, IReadOnlyList<ScanGraphEdge> edges, int maxDepth, int maxNodes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxDepth);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxNodes, 1);
        var incoming = edges.Where(edge => edge.Kind != "Contains").ToLookup(edge => edge.TargetId);
        var visited = new HashSet<Guid> { root };
        var pending = new Queue<(Guid Node, int Depth)>();
        pending.Enqueue((root, 0));
        var truncated = false;
        while (pending.TryDequeue(out var next))
        {
            foreach (var edge in incoming[next.Node])
            {
                if (visited.Contains(edge.SourceId))
                {
                    continue;
                }

                if (next.Depth >= maxDepth || visited.Count >= maxNodes)
                {
                    truncated = true;
                    continue;
                }

                visited.Add(edge.SourceId);
                pending.Enqueue((edge.SourceId, next.Depth + 1));
            }
        }

        return (visited, truncated);
    }
}
