using DevShield.Analysis.CodeRipple;
using DevShield.Application.CodeRipple;
using DevShield.Application.IntentLock;
using DevShield.Application.Scanning;
using DevShield.Domain;

namespace DevShield.Infrastructure.CodeRipple;

public sealed class RippleEngine(RippleSnapshotReader snapshots, ICodeRippleSource git)
{
    public async Task<RippleResult> EvaluateAsync(AnalysisRun run, RippleInputs inputs, IntentWork comparison,
        long installation, long repository, string fullName, string[] initialCoverage, CancellationToken token)
    {
        var coverage = new HashSet<string>(initialCoverage, StringComparer.Ordinal);
        if (!comparison.Complete)
        {
            coverage.Add("pinned-file-comparison-incomplete");
        }

        if (!comparison.Complete && comparison.Files.Count == 0)
        {
            return new RippleResult([], [MissingContract()], [], new RippleGraph([], [], [], false), coverage.Order().ToArray());
        }

        var baseline = await snapshots.ReadLocalAsync(run.WorkspaceId, run.RepositoryId, installation, repository,
            comparison.MergeBaseSha, "Base", coverage, token);
        var head = await snapshots.ReadLocalAsync(run.WorkspaceId, run.RepositoryId, installation, repository,
            comparison.HeadSha, "Head", coverage, token);

        var files = comparison.Files.Where(file => IntentValidation.CanonicalPath(file.Path) &&
            (file.Status != "renamed" || IntentValidation.CanonicalPath(file.PreviousPath))).ToArray();
        if (files.Length != comparison.Files.Count)
        {
            coverage.Add("changed-path-unavailable");
        }

        var contracts = ContractPairs(inputs.ContractPaths, baseline.ContractPaths, head.ContractPaths, files).ToArray();
        if (contracts.Length > 24)
        {
            coverage.Add("contract-document-limit");
            contracts = contracts.Take(24).ToArray();
        }

        var sourcePairs = files.Where(file => SyntaxPath(file.Path) || file.PreviousPath is { } previous && SyntaxPath(previous))
            .Select(Pair).Distinct().ToArray();
        if (sourcePairs.Length > 76)
        {
            coverage.Add("changed-source-limit");
        }

        var desired = contracts.Concat(sourcePairs.Take(76)).Distinct().ToArray();
        var artifacts = new Dictionary<RippleArtifactPair, CheckedFile>();
        var missing = new List<RippleArtifactPair>();
        var beforeText = IndexFiles(baseline);
        var afterText = IndexFiles(head);
        foreach (var pair in desired)
        {
            var before = Lookup(pair.BeforePath, beforeText);
            var after = Lookup(pair.AfterPath, afterText);
            if (before is not null && after is not null)
            {
                artifacts.Add(pair, new CheckedFile(before, after));
            }
            else
            {
                missing.Add(pair);
            }
        }

        if (missing.Count > 0)
        {
            try
            {
                var loaded = await git.ReadPairsAsync(installation, repository, fullName, comparison, missing, token);
                foreach (var pair in loaded)
                {
                    artifacts[pair.Key] = pair.Value;
                }
            }
            catch (DevShield.Application.GitHubUnavailableException)
            {
                coverage.Add("artifact-retrieval-incomplete");
            }
        }

        var structure = new SourceComparer();
        var migration = new EfMigrationComparer();
        var changes = new List<SourceChange>();
        var schema = new List<SchemaChange>();
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            changes.Add(new SourceChange(file.Status switch
            {
                "added" => "FileAdded", "removed" => "FileDeleted", "renamed" => "FileRenamed", _ => "FileModified"
            }, file.Path, file.PreviousPath, null, null, "GitHub reports this file change in the pinned comparison."));
            if (artifacts.TryGetValue(Pair(file), out var artifact))
            {
                changes.AddRange(structure.Compare(file, artifact, coverage, token));
                if (MigrationPath(file.Path) || file.PreviousPath is { } old && MigrationPath(old))
                {
                    schema.AddRange(migration.Compare(file, artifact, coverage, token));
                }
            }
            else if (SyntaxPath(file.Path) || file.PreviousPath is { } previous && SyntaxPath(previous))
            {
                coverage.Add("changed-source-unavailable");
            }

            if (ReferencePath(file.Path) || file.PreviousPath is { } oldPath && ReferencePath(oldPath))
            {
                var oldRefs = References(baseline, file.Status == "added" ? null : file.PreviousPath ?? file.Path);
                var newRefs = References(head, file.Status == "removed" ? null : file.Path);
                if (oldRefs is not null && newRefs is not null && !oldRefs.SequenceEqual(newRefs) &&
                    !changes.Any(change => change.Path == file.Path && change.Kind == "DependencyReferencesChanged"))
                {
                    changes.Add(new SourceChange("DependencyReferencesChanged", file.Path, file.PreviousPath,
                        null, null, "Supported indexed source dependency relationships changed."));
                }
            }
        }

        var comparer = new OpenApiCompatibilityComparer();
        var api = contracts.Length == 0 ? [MissingContract()] :
            contracts.SelectMany(path => comparer.Compare(path, artifacts.GetValueOrDefault(path), token)).ToArray();
        if (api.Any(item => item.Compatibility == ApiCompatibility.Unknown))
        {
            coverage.Add("contract-verification-incomplete");
        }

        if (api.Length > 500 || schema.Count > 500 || changes.Count > 1500)
        {
            coverage.Add("change-result-limit");
        }

        var graph = await GraphAsync(run, inputs, comparison, baseline, head, changes.Take(1500).ToArray(),
            api.Take(500).ToArray(), coverage, token);
        return new RippleResult(changes.Take(1500).ToArray(), api.Take(500).ToArray(), schema.Take(500).ToArray(),
            graph, coverage.Order(StringComparer.Ordinal).ToArray(), baseline.Details, head.Details);
    }

    private async Task<RippleGraph> GraphAsync(AnalysisRun run, RippleInputs inputs, IntentWork comparison,
        RippleSnapshot baseline, RippleSnapshot head, SourceChange[] sourceChanges, ApiChange[] apiChanges,
        ISet<string> coverage, CancellationToken token)
    {
        var nodes = baseline.Nodes.Concat(head.Nodes).ToDictionary(node => node.Id, StringComparer.Ordinal);
        var edges = baseline.Edges.Concat(head.Edges).ToList();
        var roots = new HashSet<string>(StringComparer.Ordinal);
        var routeRoots = new Dictionary<string, (string Method, string Route)>(StringComparer.Ordinal);
        var byLocation = nodes.Values.Where(node => node.Path is not null).ToLookup(node => (node.Side, node.Path));
        var containment = edges.Where(edge => edge.Kind == "Contains").ToLookup(edge => edge.SourceId);

        foreach (var change in sourceChanges)
        {
            token.ThrowIfCancellationRequested();
            foreach (var side in new[] { "Base", "Head" })
            {
                if (side == "Base" && change.Kind == "FileAdded" || side == "Head" && change.Kind == "FileDeleted")
                {
                    continue;
                }

                var path = side == "Base" ? change.PreviousPath ?? change.Path : change.Path;
                var candidates = byLocation[(side, path)];
                var selected = change.Symbol is null ? candidates.Where(node => node.Kind is "File" or "Project").ToArray() :
                    candidates.Where(node => MatchesSymbol(node.Label, change.Symbol)).ToArray();
                if (selected.Length == 0 && change.Symbol is null)
                {
                    var key = $"{side}:{run.RepositoryId:N}:file:{path}";
                    nodes.TryAdd(key, new RippleNode(key, run.RepositoryId,
                        side == "Base" ? comparison.MergeBaseSha : comparison.HeadSha, side, "File", path, path, null));
                    roots.Add(key);
                }

                foreach (var node in selected)
                {
                    roots.Add(node.Id);
                    if (change.Kind is "ControllerRouteChanged" or "ControllerHttpMethodChanged")
                    {
                        foreach (var edge in containment[node.Id])
                        {
                            if (nodes.TryGetValue(edge.TargetId, out var target) && target.Kind == "ApiEndpoint" &&
                                Operation(target.Label) is { } operation)
                            {
                                roots.Add(target.Id);
                                routeRoots[target.Id] = operation;
                            }
                        }
                    }
                }
            }
        }

        var endpointNodes = nodes.Values.Where(node => node.Kind == "ApiEndpoint" && Operation(node.Label) is not null)
            .ToLookup(node => Operation(node.Label)!.Value);
        foreach (var api in apiChanges.Where(item => item.Compatibility is ApiCompatibility.Breaking or ApiCompatibility.PotentiallyBreaking &&
            item.Method is not null && item.Route is not null))
        {
            var operation = (api.Method!, api.Route!);
            var existing = endpointNodes[operation].ToArray();
            if (existing.Length == 0)
            {
                var key = $"Base:{run.RepositoryId:N}:operation:{operation.Item1}:{operation.Item2}";
                nodes.TryAdd(key, new RippleNode(key, run.RepositoryId, comparison.MergeBaseSha, "Base", "ApiEndpoint",
                    $"{operation.Item1} {operation.Item2}", api.PreviousPath ?? api.Path, null));
                roots.Add(key);
                routeRoots[key] = operation;
            }
            else
            {
                foreach (var node in existing)
                {
                    roots.Add(node.Id);
                    routeRoots[node.Id] = operation;
                }
            }
        }

        var consumers = new Dictionary<Guid, RippleSnapshot?>();
        foreach (var mapping in inputs.Mappings)
        {
            token.ThrowIfCancellationRequested();
            var spec = mapping.Mapping;
            var matches = routeRoots.Where(pair => pair.Value.Method == spec.Method &&
                (EndpointIdentity.Matches(spec.Route, pair.Value.Route) || EndpointIdentity.Matches(pair.Value.Route, spec.Route)))
                .Select(pair => pair.Key).ToArray();
            if (matches.Length == 0)
            {
                continue;
            }

            if (!consumers.TryGetValue(spec.ConsumerRepositoryId, out var consumer))
            {
                if (consumers.Count >= 8)
                {
                    coverage.Add("consumer-repository-limit");
                    continue;
                }

                consumer = await snapshots.ReadConsumerAsync(run.WorkspaceId, mapping, token);
                consumers.Add(spec.ConsumerRepositoryId, consumer);
                if (consumer is not null)
                {
                    foreach (var node in consumer.Nodes)
                    {
                        nodes.TryAdd(node.Id, node);
                    }

                    edges.AddRange(consumer.Edges);
                }
            }

            var candidates = consumer?.Nodes.Where(node => node.Kind == "HttpCall" &&
                (spec.ConsumerPath is null || spec.ConsumerPath == node.Path) && Operation(node.Label) is { } call &&
                call.Method == spec.Method && EndpointIdentity.Matches(spec.Route, call.Route)).ToArray() ?? [];
            if (candidates.Length > 0)
            {
                foreach (var call in candidates)
                {
                    AddMapping(call.Id, FindingConfidence.Medium,
                        "A literal indexed HTTP call matches the declared provider operation in this mapped consumer.");
                }
            }
            else if (spec.ConsumerPath is { } path && consumer?.Nodes.FirstOrDefault(node => node.Path == path && node.Kind == "File") is { } file)
            {
                AddMapping(file.Id, FindingConfidence.Medium,
                    "An explicit workspace mapping links this consumer file to the changed operation.");
            }
            else
            {
                coverage.Add("mapped-consumer-call-not-verified");
                var key = $"Consumer:{spec.ConsumerRepositoryId:N}:mapping:{spec.Id:N}";
                nodes.TryAdd(key, new RippleNode(key, spec.ConsumerRepositoryId, mapping.ConsumerCommit ?? "",
                    "Consumer", "MappedConsumer", "Declared consumer", spec.ConsumerPath, null));
                AddMapping(key, FindingConfidence.Low,
                    "A workspace mapping declares this relationship. The consumer call could not be verified.");
            }

            if (consumer?.Partial == true)
            {
                coverage.Add("mapped-consumer-graph-partial");
            }

            void AddMapping(string from, FindingConfidence confidence, string explanation)
            {
                foreach (var to in matches)
                {
                    edges.Add(new RippleEdge(from, to, "ConsumesApi", confidence, explanation));
                }
            }
        }

        var graph = RippleTraversal.Trace(nodes.Values.ToArray(), edges, roots, inputs.Depth, 500);
        if (graph.Truncated)
        {
            coverage.Add("impact-traversal-limit");
        }

        return graph;
    }

    private static string[]? References(RippleSnapshot snapshot, string? path)
    {
        if (path is null)
        {
            return [];
        }

        var source = snapshot.Nodes.Where(node => node.Path == path).ToArray();
        if (!source.Any(node => node.Kind == "File"))
        {
            return null;
        }

        var ids = source.Select(node => node.Id).ToHashSet(StringComparer.Ordinal);
        var targets = snapshot.Edges.Where(edge => ids.Contains(edge.SourceId) && edge.Kind is
            "Imports" or "Exports" or "References" or "Calls" or "Implements" or "Inherits").ToLookup(edge => edge.TargetId);
        return snapshot.Nodes.Where(node => node.Path is not null && targets.Contains(node.Id))
            .SelectMany(node => targets[node.Id].Select(edge => $"{edge.Kind}:{node.Path}:{node.Label}"))
            .Distinct().Order(StringComparer.Ordinal).ToArray();
    }

    private static Dictionary<string, string> IndexFiles(RippleSnapshot snapshot) =>
        snapshot.Source?.Files.Where(file => file.Text is not null)
            .ToDictionary(file => file.Path, file => file.Text!, StringComparer.Ordinal) ?? new(StringComparer.Ordinal);

    private static RuleArtifact? Lookup(string? path, Dictionary<string, string> source) => path is null
        ? new RuleArtifact(ArtifactState.Missing) : source.TryGetValue(path, out var text)
            ? new RuleArtifact(ArtifactState.Present, text) : null;

    private static IEnumerable<RippleArtifactPair> ContractPairs(string[] configured, string[] before, string[] after,
        ChangedPath[] changes)
    {
        var paths = configured.Length > 0 ? configured : before.Concat(after).Concat(changes.Select(file => file.Path)
            .Concat(changes.Select(file => file.PreviousPath).OfType<string>()).Where(path =>
                ScanFileSelection.Kind(path, new ScanLimits()) == "OpenApi"));
        var renames = changes.Where(file => file.Status == "renamed" && file.PreviousPath is not null).ToArray();
        return paths.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select(path => renames.FirstOrDefault(file => file.Path == path || file.PreviousPath == path) is { } rename
                ? new RippleArtifactPair(rename.PreviousPath, rename.Path) : new RippleArtifactPair(path, path)).Distinct();
    }

    private static RippleArtifactPair Pair(ChangedPath file) => new(
        file.Status == "added" ? null : file.PreviousPath ?? file.Path,
        file.Status == "removed" ? null : file.Path);

    private static ApiChange MissingContract() => new("ContractVerificationIncomplete", ApiCompatibility.Unknown, "", null,
        null, "contract", "No checked-in OpenAPI document could be identified. Configure its repository path.");
    private static bool SyntaxPath(string path) => ScanFileSelection.Kind(path, new ScanLimits()) is
        "CSharp" or "EfMigration" or "Project" or "PackageManifest";
    private static bool MigrationPath(string path) => ScanFileSelection.Kind(path, new ScanLimits()) == "EfMigration";
    private static bool ReferencePath(string path) => ScanFileSelection.Kind(path, new ScanLimits()) is
        "TypeScript" or "JavaScript" or "CSharp";
    private static bool MatchesSymbol(string label, string symbol) => label == symbol ||
        label.StartsWith(symbol + "(", StringComparison.Ordinal) || label.StartsWith(symbol + "<", StringComparison.Ordinal);
    private static (string Method, string Route)? Operation(string label)
    {
        var index = label.IndexOf(' ');
        return index > 0 && EndpointIdentity.Method(label[..index]) is { } method &&
            EndpointIdentity.Route(label[(index + 1)..]) is { } route ? (method, route) : null;
    }
}
