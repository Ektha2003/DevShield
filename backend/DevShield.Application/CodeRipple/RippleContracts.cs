using DevShield.Application.IntentLock;
using DevShield.Application.Scanning;
using DevShield.Domain;

namespace DevShield.Application.CodeRipple;

public sealed record RippleRequest(int Depth = 3, string[]? ContractPaths = null);
public sealed record WriteConsumerMapping(Guid ConsumerRepositoryId, string Method, string Route, string? ConsumerPath);
public sealed record ConsumerMappingView(Guid Id, Guid ProviderRepositoryId, Guid ConsumerRepositoryId,
    string Method, string Route, string? ConsumerPath);
public sealed record RippleMapping(ConsumerMappingView Mapping, Guid? ConsumerScanId, string? ConsumerCommit);

public sealed record RippleInputs(int Depth, string[] ContractPaths, Guid RequestedBy, string? BaseBranch, RippleMapping[] Mappings);
public sealed record RippleArtifactPair(string? BeforePath, string? AfterPath);
public interface ICodeRippleSource
{
    Task<PinnedRepository> PinRevisionAsync(long installation, long repository, string commit, CancellationToken token);
    Task<IReadOnlyDictionary<RippleArtifactPair, CheckedFile>> ReadPairsAsync(long installation, long repository,
        string fullName, IntentWork comparison, IReadOnlyList<RippleArtifactPair> paths, CancellationToken token);
}

public sealed record SourceChange(string Kind, string Path, string? PreviousPath, string? Symbol, int? Line, string Explanation);
public enum ApiCompatibility { Breaking, PotentiallyBreaking, NonBreaking, Unknown }
public sealed record ApiChange(string Kind, ApiCompatibility Compatibility, string Path, string? Method, string? Route,
    string Element, string Explanation, string? PreviousPath = null);
public sealed record SchemaChange(string Operation, string Path, int Line, string? Schema, string? Table, string? Column,
    string? NewName, string? OldType, string? NewType, bool? OldNullable, bool? NewNullable,
    FindingConfidence Confidence, string Explanation);
public sealed record RippleNode(string Id, Guid RepositoryId, string Commit, string Side, string Kind, string Label,
    string? Path, string? Project);
public sealed record RippleEdge(string SourceId, string TargetId, string Kind, FindingConfidence Confidence, string Explanation);
public sealed record ImpactPath(string RootId, string NodeId, int Distance, FindingConfidence Confidence, RippleEdge[] Steps);
public sealed record RippleGraph(RippleNode[] Nodes, RippleEdge[] Edges, ImpactPath[] Paths, bool Truncated);
public sealed record RippleResult(SourceChange[] Changes, ApiChange[] ApiChanges, SchemaChange[] SchemaChanges,
    RippleGraph Graph, string[] Coverage, Scanning.FileCoverage? BaseFiles = null, Scanning.FileCoverage? HeadFiles = null);
public sealed record RippleRunView(Guid Id, Guid RepositoryId, Guid PullRequestId, AnalysisStatus Status,
    string BaseSha, string HeadSha, string? MergeBaseSha, DateTimeOffset? SupersededAtUtc);
public sealed record RippleSummary(RippleRunView Run, SourceChange[] Changes, string[] Coverage,
    Guid[] AffectedRepositories, string[] AffectedProjects, ImpactPath[] Paths, bool Truncated);
public sealed record RippleChanges<T>(RippleRunView Run, T[] Changes, string[] Coverage);
public sealed record RippleGraphView(RippleRunView Run, RippleGraph Graph);

public static class EndpointIdentity
{
    private static readonly HashSet<string> Methods = new(StringComparer.Ordinal)
        { "GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS", "TRACE" };

    public static string? Method(string? value)
    {
        var normalized = value?.Trim().ToUpperInvariant();
        return normalized is not null && Methods.Contains(normalized) ? normalized : null;
    }

    public static string? Route(string? value)
    {
        if (value is null || value.Length is < 1 or > 400 || !value.StartsWith('/') ||
            value.Contains("//", StringComparison.Ordinal) || value.Contains('\\') || value.Any(char.IsControl) ||
            value.Contains('?') || value.Contains('#') ||
            value.Split('/').Any(segment => segment is "." or ".."))
        {
            return null;
        }

        return value.Length == 1 ? value : value.TrimEnd('/');
    }

    public static bool Matches(string template, string actual)
    {
        var parts = template.Split('/');
        var literal = actual.Split('/');
        return parts.Length == literal.Length && parts.Zip(literal).All(pair => pair.First == pair.Second ||
            pair.First.Length >= 3 && pair.First.StartsWith('{') && pair.First.EndsWith('}') &&
            !pair.First.Contains(':') && !pair.First.Contains('*') && pair.Second.Length > 0);
    }
}
