using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DevShield.Application.Scanning;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace DevShield.Analysis.Scanning;

public sealed class OpenApiIndexer
{
    private static readonly HashSet<string> Methods = new(StringComparer.Ordinal)
        { "get", "put", "post", "delete", "patch", "head", "options", "trace" };

    public void Index(ScanSourceFile file, ScanGraphBuilder graph, CancellationToken cancellationToken)
    {
        if (file.Text is not { } text)
        {
            return;
        }

        var format = file.Path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? "JSON" : "YAML";
        try
        {
            var operations = format == "JSON" ? ReadJson(text) : ReadYaml(text, cancellationToken);
            if (operations is null)
            {
                graph.Issue("unsupported-openapi", file.Path, fatal: true);
                return;
            }

            graph.Contracts.Add(new IndexedContract(file.Path, format,
                Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))));
            foreach (var (route, method) in operations)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (route.StartsWith('/') && !route.StartsWith("//", StringComparison.Ordinal) &&
                    !route.Contains('?') && !route.Contains('#') && !route.Any(char.IsControl))
                {
                    graph.Endpoint(new IndexedEndpoint(file.Path, method.ToUpperInvariant(), route, "Contract"),
                        ScanGraphBuilder.File(file.Path));
                }
            }

            if (text.Contains("$ref", StringComparison.Ordinal))
            {
                graph.Limitations.Add("openapi-references-not-expanded");
            }
        }
        catch (Exception exception) when (exception is JsonException or YamlException or InvalidOperationException or ArgumentException)
        {
            graph.Issue("invalid-openapi", file.Path, fatal: true);
        }
    }

    private static List<(string Route, string Method)>? ReadJson(string text)
    {
        using var document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 32 });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("openapi", out var version) ||
            version.ValueKind != JsonValueKind.String || !Supported(version.GetString()) ||
            !root.TryGetProperty("paths", out var paths) || paths.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return paths.EnumerateObject().Where(path => path.Value.ValueKind == JsonValueKind.Object)
            .SelectMany(path => path.Value.EnumerateObject().Where(method =>
                Methods.Contains(method.Name) && method.Value.ValueKind == JsonValueKind.Object)
                .Select(method => (path.Name, method.Name))).ToList();
    }

    private static List<(string Route, string Method)>? ReadYaml(string text, CancellationToken token)
    {
        var parser = new Parser(new StringReader(text));
        var depth = 0;
        var count = 0;
        while (parser.MoveNext())
        {
            token.ThrowIfCancellationRequested();
            var value = parser.Current;
            if (++count > 100_000 || value is AnchorAlias)
            {
                return null;
            }

            if (value is MappingStart or SequenceStart && ++depth > 32)
            {
                return null;
            }

            if (value is MappingEnd or SequenceEnd)
            {
                depth--;
            }
        }

        var stream = new YamlStream();
        stream.Load(new StringReader(text));
        if (stream.Documents.Count != 1 || stream.Documents[0].RootNode is not YamlMappingNode root ||
            !root.Children.TryGetValue(new YamlScalarNode("openapi"), out var version) ||
            version is not YamlScalarNode scalar || !Supported(scalar.Value) ||
            !root.Children.TryGetValue(new YamlScalarNode("paths"), out var paths) || paths is not YamlMappingNode mapping)
        {
            return null;
        }

        return mapping.Children.SelectMany(path => path.Key is YamlScalarNode { Value: { } route } &&
            path.Value is YamlMappingNode methods
            ? methods.Children.Where(method => method.Key is YamlScalarNode { Value: { } name } &&
                Methods.Contains(name) && method.Value is YamlMappingNode)
                .Select(method => (route, ((YamlScalarNode)method.Key).Value!))
            : []).ToList();
    }

    private static bool Supported(string? version) => version?.StartsWith("3.0.", StringComparison.Ordinal) == true;
}
