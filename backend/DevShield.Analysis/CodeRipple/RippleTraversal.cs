using DevShield.Application.CodeRipple;
using DevShield.Domain;

namespace DevShield.Analysis.CodeRipple;

public static class RippleTraversal
{
    public static RippleGraph Trace(IReadOnlyList<RippleNode> nodes, IReadOnlyList<RippleEdge> edges,
        IEnumerable<string> roots, int maxDepth, int maxNodes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxDepth);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxNodes, 1);
        var byId = nodes.ToDictionary(node => node.Id, StringComparer.Ordinal);
        var incoming = edges.Where(edge => edge.Kind != "Contains" && edge.SourceId != edge.TargetId)
            .OrderBy(edge => edge.SourceId, StringComparer.Ordinal).ThenBy(edge => edge.Kind, StringComparer.Ordinal)
            .ToLookup(edge => edge.TargetId, StringComparer.Ordinal);
        var queue = new Queue<ImpactPath>();
        var selected = new Dictionary<string, ImpactPath>(StringComparer.Ordinal);
        var truncated = false;
        foreach (var id in roots.Distinct().Where(byId.ContainsKey).Order(StringComparer.Ordinal))
        {
            if (selected.Count == maxNodes)
            {
                truncated = true;
                break;
            }

            var path = new ImpactPath(id, id, 0, FindingConfidence.Confirmed, []);
            selected.Add(id, path);
            queue.Enqueue(path);
        }

        while (queue.TryDequeue(out var prior))
        {
            foreach (var edge in incoming[prior.NodeId])
            {
                if (selected.ContainsKey(edge.SourceId) || !byId.ContainsKey(edge.SourceId))
                {
                    continue;
                }

                if (prior.Distance >= maxDepth || selected.Count >= maxNodes)
                {
                    truncated = true;
                    continue;
                }

                var confidence = (FindingConfidence)Math.Min((int)FindingConfidence.High,
                    Math.Min((int)prior.Confidence, (int)edge.Confidence));
                var path = new ImpactPath(prior.RootId, edge.SourceId, prior.Distance + 1, confidence, [..prior.Steps, edge]);
                selected.Add(edge.SourceId, path);
                queue.Enqueue(path);
            }
        }

        var graphEdges = edges.Where(edge => selected.ContainsKey(edge.SourceId) && selected.ContainsKey(edge.TargetId))
            .Distinct().OrderBy(edge => edge.SourceId, StringComparer.Ordinal).ThenBy(edge => edge.TargetId, StringComparer.Ordinal)
            .ThenBy(edge => edge.Kind, StringComparer.Ordinal).Take(2501).ToArray();
        return new RippleGraph(selected.Keys.Select(id => byId[id]).ToArray(), graphEdges.Take(2500).ToArray(),
            selected.Values.ToArray(), truncated || graphEdges.Length > 2500);
    }
}
