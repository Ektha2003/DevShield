using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DevShield.Application.IntentLock;
using DevShield.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace DevShield.Analysis.IntentLock;

internal static class ArtifactChecks
{
    private sealed record Element(bool Exists, string? Digest, int? Line = null, string? Context = null);

    public static IntentFinding? Evaluate(PolicyRule rule, CheckedFile? files, CancellationToken token)
    {
        var spec = rule.Spec;
        var path = spec.Path;
        if (files is null || files.Head.State == ArtifactState.Unavailable ||
            spec.Type != ProtectionRuleType.BehaviourAssertion && files.Base.State == ArtifactState.Unavailable)
        {
            return Unknown(rule, "The required pinned artifact was unavailable.");
        }

        try
        {
            var head = Select(spec, files.Head, token);
            if (spec.Type == ProtectionRuleType.BehaviourAssertion)
            {
                var passed = spec.Assertion == "openapi-operation" ? head.Exists :
                    head.Exists && head.Digest == CanonicalHash(JsonNode.Parse(spec.Expected!.Value.GetRawText()), null);
                return passed ? null : IntentEvaluator.Confirmed(rule.Id, spec.Severity, path, head.Line,
                    "The configured behaviour assertion failed.",
                    $"Assertion: {spec.Assertion}; expected condition was not satisfied at the pinned head.",
                    "Correct the asserted condition or request a reviewed, head-specific exception.");
            }

            var baseline = Select(spec, files.Base, token);
            if (!baseline.Exists)
            {
                return Unknown(rule, "The configured protected element does not exist at the merge base.");
            }

            if (!head.Exists || baseline.Digest != head.Digest)
            {
                var change = head.Exists ? "changed" : "was removed";
                return IntentEvaluator.Confirmed(rule.Id, spec.Severity, path, head.Line,
                    $"The configured protected element {change}.",
                    $"Check: {spec.Type}; base digest: {baseline.Digest}; head digest: {head.Digest ?? "absent"}.",
                    "Restore the protected element or request a reviewed, head-specific exception.");
            }

            if (spec.Type == ProtectionRuleType.ProtectedMethodSignature && baseline.Context != head.Context)
            {
                return new IntentFinding(rule.Id, FindingCategory.PotentialImpact, spec.Severity, path, head.Line,
                    "C# imports changed around the protected declaration.",
                    "The signature syntax is unchanged. Import changes may affect type resolution.",
                    "Verify the effective method signature with the repository's build or tests.");
            }

            return null;
        }
        catch (Exception error) when (error is JsonException or YamlException or InvalidOperationException or ArgumentException)
        {
            return Unknown(rule, "The pinned artifact has invalid or unsupported syntax, references or structure.");
        }
    }

    private static IntentFinding Unknown(PolicyRule rule, string evidence) =>
        IntentEvaluator.Unknown(rule.Id, rule.Spec.Severity, rule.Spec.Path,
            "The configured artifact rule could not be verified.", evidence,
            "Provide supported pinned inputs and verify that the configured selector exists.");

    private static Element Select(IntentRuleSpec spec, RuleArtifact artifact, CancellationToken token)
    {
        if (artifact.State == ArtifactState.Missing)
        {
            return new Element(false, null);
        }

        var value = artifact.Text ?? throw new InvalidOperationException();
        if (spec.Type == ProtectionRuleType.ProtectedMethodSignature)
        {
            return SelectMethod(value, spec.Selector!, token);
        }

        var root = Parse(value, spec.Path!, token);
        if (spec.Type == ProtectionRuleType.ProtectedApiContract || spec.Assertion == "openapi-operation")
        {
            if (root is not JsonObject document ||
                document["openapi"]?.GetValue<string>()?.StartsWith("3.0.", StringComparison.Ordinal) != true ||
                document["paths"] is not JsonObject paths)
            {
                throw new InvalidOperationException();
            }

            if (!paths.TryGetPropertyValue(spec.Selector!, out var routeNode))
            {
                return new Element(false, null);
            }

            var route = routeNode as JsonObject ?? throw new InvalidOperationException();
            if (route.ContainsKey("$ref"))
            {
                throw new InvalidOperationException();
            }

            if (!route.TryGetPropertyValue(spec.Method!.ToLowerInvariant(), out var operation))
            {
                return new Element(false, null);
            }

            if (operation is not JsonObject)
            {
                throw new InvalidOperationException();
            }

            return spec.Assertion == "openapi-operation" ? new Element(true, null) :
                new Element(true, Hash(CanonicalHash(operation, document) + ":" +
                    CanonicalHash(route["parameters"], document) + ":" + CanonicalHash(document["security"], document)));
        }

        var (found, selected) = Pointer(root, spec.Selector!);
        return found ? new Element(true, CanonicalHash(selected, null)) : new Element(false, null);
    }

    private static Element SelectMethod(string source, string selector, CancellationToken token)
    {
        var tree = CSharpSyntaxTree.ParseText(source, cancellationToken: token);
        if (tree.GetDiagnostics(token).Any(item => item.Severity == DiagnosticSeverity.Error))
        {
            throw new InvalidOperationException();
        }

        var root = tree.GetRoot(token);
        var methods = root.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(method =>
        {
            var types = method.Ancestors().OfType<TypeDeclarationSyntax>().Reverse().Select(type => type.Identifier.ValueText);
            var namespaces = method.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse()
                .Select(value => value.Name.ToString());
            return string.Join(".", namespaces.Concat(types)) + "::" + method.Identifier.ValueText == selector;
        }).ToArray();

        if (methods.Length == 0)
        {
            return new Element(false, null);
        }

        var signatures = methods.Select(method => string.Join("|",
                string.Join(",", method.Modifiers.Select(modifier => modifier.ValueText).Order(StringComparer.Ordinal)),
                Normalize(method.ReturnType), Normalize(method.ExplicitInterfaceSpecifier), Normalize(method.TypeParameterList),
                Normalize(method.ParameterList), string.Join(",", method.ConstraintClauses.Select(Normalize))))
            .Order(StringComparer.Ordinal);
        var imports = root.DescendantNodes().OfType<UsingDirectiveSyntax>().Select(item => Normalize(item))
            .Order(StringComparer.Ordinal);
        return new Element(true, Hash(string.Join("\n", signatures)),
            methods[0].GetLocation().GetLineSpan().StartLinePosition.Line + 1, Hash(string.Join("\n", imports)));
    }

    private static string Normalize(SyntaxNode? node) =>
        node is null ? "" : string.Join(";", node.DescendantTokens().Select(token =>
            $"{token.RawKind}:{token.ValueText.Length}:{token.ValueText}"));

    internal static JsonNode? Parse(string value, string path, CancellationToken token)
    {
        if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            return JsonNode.Parse(value, documentOptions: new JsonDocumentOptions { MaxDepth = 32 });
        }

        var parser = new Parser(new StringReader(value));
        var depth = 0;
        var events = 0;
        while (parser.MoveNext())
        {
            token.ThrowIfCancellationRequested();
            if (++events > 50_000 || parser.Current is AnchorAlias)
            {
                throw new InvalidOperationException();
            }

            if (parser.Current is MappingStart or SequenceStart && ++depth > 32)
            {
                throw new InvalidOperationException();
            }

            if (parser.Current is MappingEnd or SequenceEnd)
            {
                depth--;
            }
        }

        var stream = new YamlStream();
        stream.Load(new StringReader(value));
        if (stream.Documents.Count != 1)
        {
            throw new InvalidOperationException();
        }

        return ConvertYaml(stream.Documents[0].RootNode);
    }

    private static JsonNode? ConvertYaml(YamlNode value) => value switch
    {
        YamlMappingNode mapping => new JsonObject(mapping.Children.Select(item =>
            new KeyValuePair<string, JsonNode?>((item.Key as YamlScalarNode)?.Value ??
                throw new InvalidOperationException(), ConvertYaml(item.Value)))),
        YamlSequenceNode sequence => new JsonArray(sequence.Children.Select(ConvertYaml).ToArray()),
        YamlScalarNode { Style: ScalarStyle.Plain, Value: "true" } => JsonValue.Create(true),
        YamlScalarNode { Style: ScalarStyle.Plain, Value: "false" } => JsonValue.Create(false),
        YamlScalarNode { Style: ScalarStyle.Plain, Value: "null" or "~" } => null,
        YamlScalarNode { Style: ScalarStyle.Plain } scalar when decimal.TryParse(scalar.Value,
            System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number)
            => JsonValue.Create(number),
        YamlScalarNode scalar => JsonValue.Create(scalar.Value),
        _ => throw new InvalidOperationException()
    };

    private static (bool Found, JsonNode? Value) Pointer(JsonNode? source, string pointer)
    {
        if (pointer.Length == 0)
        {
            return (true, source);
        }

        foreach (var token in pointer[1..].Split('/'))
        {
            var name = token.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
            if (source is JsonObject objectNode && objectNode.TryGetPropertyValue(name, out var child))
            {
                source = child;
            }
            else if (source is JsonArray array && int.TryParse(name, out var index) && index >= 0 && index < array.Count)
            {
                source = array[index];
            }
            else
            {
                return (false, null);
            }
        }

        return (true, source);
    }

    private static string CanonicalHash(JsonNode? value, JsonObject? root)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            var remaining = 10_000;
            WriteCanonical(writer, value, root, 0, ref remaining);
        }

        return Convert.ToHexStringLower(SHA256.HashData(stream.ToArray()));
    }

    private static void WriteCanonical(Utf8JsonWriter writer, JsonNode? node, JsonObject? root, int depth, ref int remaining)
    {
        if (depth > 32 || --remaining < 0)
        {
            throw new InvalidOperationException();
        }

        if (node is JsonObject obj)
        {
            if (root is not null && obj.TryGetPropertyValue("$ref", out var reference))
            {
                var pointer = reference?.GetValue<string>();
                if (obj.Count != 1 || pointer is null || !pointer.StartsWith("#/", StringComparison.Ordinal) ||
                    Pointer(root, pointer[1..]) is not (true, { } target))
                {
                    throw new InvalidOperationException();
                }

                WriteCanonical(writer, target, root, depth + 1, ref remaining);
                return;
            }

            writer.WriteStartObject();
            foreach (var property in obj.OrderBy(item => item.Key, StringComparer.Ordinal))
            {
                writer.WritePropertyName(property.Key);
                WriteCanonical(writer, property.Value, root, depth + 1, ref remaining);
            }

            writer.WriteEndObject();
        }
        else if (node is JsonArray array)
        {
            writer.WriteStartArray();
            foreach (var item in array)
            {
                WriteCanonical(writer, item, root, depth + 1, ref remaining);
            }

            writer.WriteEndArray();
        }
        else if (node is null)
        {
            writer.WriteNullValue();
        }
        else if (node is JsonValue scalar && scalar.TryGetValue<decimal>(out var number))
        {
            writer.WriteRawValue(number.ToString("G29", System.Globalization.CultureInfo.InvariantCulture));
        }
        else
        {
            node.WriteTo(writer);
        }
    }

    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
