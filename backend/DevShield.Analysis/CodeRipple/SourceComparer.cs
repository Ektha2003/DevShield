using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using DevShield.Application.CodeRipple;
using DevShield.Application.IntentLock;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DevShield.Analysis.CodeRipple;

public sealed class SourceComparer
{
    public IReadOnlyList<SourceChange> Compare(ChangedPath file, CheckedFile pair, ISet<string> gaps,
        CancellationToken token)
    {
        if (pair.Base.State == ArtifactState.Unavailable || pair.Head.State == ArtifactState.Unavailable ||
            pair.Base.State == ArtifactState.Missing && file.Status != "added" ||
            pair.Head.State == ArtifactState.Missing && file.Status != "removed")
        {
            gaps.Add("changed-source-unavailable");
            return [];
        }

        var changes = new List<SourceChange>();
        var path = file.Path;
        if (path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            var before = ParseCSharp(pair.Base.Text, token);
            var after = ParseCSharp(pair.Head.Text, token);
            if (before is null || after is null)
            {
                gaps.Add("csharp-comparison-incomplete");
                return [];
            }

            CompareDeclarations(before, after, file, changes);
            CompareRoutes(before, after, file, changes);
            ChangedRefs(before.Usings, after.Usings, file, changes);
        }
        else if (path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith("package.json", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var read = path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                    ? (Func<string?, string[]>)ProjectReferences : PackageReferences;
                ChangedRefs(read(pair.Base.Text), read(pair.Head.Text), file, changes);
            }
            catch (Exception error) when (error is XmlException or JsonException or InvalidOperationException)
            {
                gaps.Add("dependency-manifest-incomplete");
            }
        }

        return changes;
    }

    private static void CompareDeclarations(CSharpFile before, CSharpFile after, ChangedPath file, List<SourceChange> output)
    {
        foreach (var key in before.Declarations.Keys.Union(after.Declarations.Keys).Order(StringComparer.Ordinal))
        {
            var old = before.Declarations.GetValueOrDefault(key) ?? [];
            var current = after.Declarations.GetValueOrDefault(key) ?? [];
            var kind = (old.FirstOrDefault() ?? current[0]).Kind;
            if (kind != "Method")
            {
                if (old.Length == 0 || current.Length == 0)
                {
                    var present = old.Length > 0 ? old[0] : current[0];
                    Add(kind + (old.Length == 0 ? "Added" : "Removed"), present,
                        old.Length == 0 ? "A supported declaration was added." : "A supported declaration was removed.");
                }
                else if (kind == "DtoProperty" && !old.Select(item => item.Shape).SequenceEqual(current.Select(item => item.Shape)))
                {
                    Add("DtoPropertyChanged", current[0], "A DTO property declaration changed.");
                }

                continue;
            }

            var unchanged = old.Join(current, item => item.Shape, item => item.Shape, (left, right) => (left, right)).ToArray();
            foreach (var (left, right) in unchanged.Where(pair => pair.left.Body != pair.right.Body))
            {
                Add("MethodImplementationChanged", right, "A method body changed in the pinned source.");
            }

            var removed = old.Where(item => !unchanged.Any(pair => pair.left == item)).ToArray();
            var added = current.Where(item => !unchanged.Any(pair => pair.right == item)).ToArray();
            if (removed.Length == 1 && added.Length == 1)
            {
                Add("MethodSignatureChanged", added[0], "A supported method signature changed.");
            }
            else
            {
                foreach (var member in removed)
                {
                    Add("MethodRemoved", member, "A supported method overload was removed.");
                }

                foreach (var member in added)
                {
                    Add("MethodAdded", member, "A supported method overload was added.");
                }
            }
        }

        void Add(string kind, Declaration declaration, string explanation) =>
            output.Add(new SourceChange(kind, file.Path, file.PreviousPath, declaration.Name, declaration.Line, explanation));
    }

    private static void CompareRoutes(CSharpFile before, CSharpFile after, ChangedPath file, List<SourceChange> output)
    {
        foreach (var name in before.Routes.Keys.Union(after.Routes.Keys).Order(StringComparer.Ordinal))
        {
            var old = before.Routes.GetValueOrDefault(name) ?? [];
            var current = after.Routes.GetValueOrDefault(name) ?? [];
            if (old.SequenceEqual(current))
            {
                continue;
            }

            var oldMethods = old.Select(item => item.Split(' ', 2)[0]).Distinct().Order(StringComparer.Ordinal);
            var methods = current.Select(item => item.Split(' ', 2)[0]).Distinct().Order(StringComparer.Ordinal);
            var kind = old.Length != 0 && current.Length != 0 && !oldMethods.SequenceEqual(methods)
                ? "ControllerHttpMethodChanged" : "ControllerRouteChanged";
            output.Add(new SourceChange(kind, file.Path, file.PreviousPath, name, null,
                "Literal ASP.NET controller route or HTTP method attributes changed."));
        }
    }

    private static CSharpFile? ParseCSharp(string? text, CancellationToken token)
    {
        var tree = CSharpSyntaxTree.ParseText(text ?? "", cancellationToken: token);
        if (tree.GetDiagnostics(token).Any(item => item.Severity == DiagnosticSeverity.Error))
        {
            return null;
        }

        var root = tree.GetRoot(token);
        var members = new List<Declaration>();
        var routes = new List<(string Key, string Route)>();
        foreach (var node in root.DescendantNodes())
        {
            token.ThrowIfCancellationRequested();
            var line = node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
            if (node is ClassDeclarationSyntax or RecordDeclarationSyntax)
            {
                members.Add(new Declaration("Class", FullName(node), "", "", line));
            }
            else if (node is PropertyDeclarationSyntax property &&
                property.Parent is TypeDeclarationSyntax type &&
                type.Identifier.ValueText.EndsWith("Dto", StringComparison.OrdinalIgnoreCase))
            {
                members.Add(new Declaration("DtoProperty", $"{FullName(type)}.{property.Identifier.ValueText}",
                    $"{Tokens(property.Type)}:{Tokens(property.AccessorList)}:{Modifiers(property.Modifiers)}", "", line));
            }
            else if (node is ParameterSyntax parameter && parameter.Parent?.Parent is RecordDeclarationSyntax record &&
                record.Identifier.ValueText.EndsWith("Dto", StringComparison.OrdinalIgnoreCase))
            {
                members.Add(new Declaration("DtoProperty", $"{FullName(record)}.{parameter.Identifier.ValueText}",
                    Tokens(parameter), "", line));
            }
            else if (node is MethodDeclarationSyntax method)
            {
                var name = $"{FullName(method)}.{method.Identifier.ValueText}";
                var signature = string.Join("|", Modifiers(method.Modifiers), Tokens(method.ReturnType),
                    Tokens(method.TypeParameterList), Tokens(method.ParameterList), Tokens(method.ExplicitInterfaceSpecifier),
                    string.Join(",", method.ConstraintClauses.Select(Tokens)));
                members.Add(new Declaration("Method", name, signature, Tokens(method.Body ?? (SyntaxNode?)method.ExpressionBody), line));
                foreach (var route in Routes(method))
                {
                    routes.Add((name, route));
                }
            }
        }

        return new CSharpFile(members.GroupBy(item => item.Kind + ":" + item.Name, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.OrderBy(item => item.Shape, StringComparer.Ordinal).ToArray()),
            routes.GroupBy(item => item.Key, StringComparer.Ordinal).ToDictionary(group => group.Key,
                group => group.Select(item => item.Route).Distinct().Order(StringComparer.Ordinal).ToArray()),
            root.DescendantNodes().OfType<UsingDirectiveSyntax>().Select(Tokens).Distinct().Order(StringComparer.Ordinal).ToArray());
    }

    private static IEnumerable<string> Routes(MethodDeclarationSyntax method)
    {
        if (method.Parent is not TypeDeclarationSyntax type)
        {
            yield break;
        }

        var prefix = type.AttributeLists.SelectMany(list => list.Attributes).FirstOrDefault(item => Attribute(item) == "Route");
        if (prefix is not null && Literal(prefix) is null)
        {
            yield break;
        }

        var attributes = method.AttributeLists.SelectMany(list => list.Attributes).ToArray();
        foreach (var attribute in attributes)
        {
            var name = Attribute(attribute);
            var verb = name.StartsWith("Http", StringComparison.Ordinal) ? EndpointIdentity.Method(name[4..]) : null;
            if (verb is null)
            {
                continue;
            }

            var routeAttribute = attributes.FirstOrDefault(item => Attribute(item) == "Route");
            var suffix = attribute.ArgumentList?.Arguments.Count > 0 ? Literal(attribute) :
                routeAttribute is null ? "" : Literal(routeAttribute);
            if (suffix is null)
            {
                continue;
            }

            var route = suffix.StartsWith('/') || suffix.StartsWith("~/", StringComparison.Ordinal)
                ? suffix.TrimStart('~') : "/" + string.Join("/", new[] { Literal(prefix)?.Trim('/'), suffix.Trim('/') }
                    .Where(item => !string.IsNullOrEmpty(item)));
            var controller = type.Identifier.ValueText;
            if (controller.EndsWith("Controller", StringComparison.Ordinal))
            {
                controller = controller[..^10];
            }

            route = route.Replace("[controller]", controller, StringComparison.OrdinalIgnoreCase)
                .Replace("[action]", method.Identifier.ValueText, StringComparison.OrdinalIgnoreCase);
            if (EndpointIdentity.Route(route) is { } normalized)
            {
                yield return $"{verb} {normalized}";
            }
        }
    }

    private static string Attribute(AttributeSyntax value) =>
        value.Name.ToString().Split('.')[^1].Replace("Attribute", "", StringComparison.Ordinal);

    private static string? Literal(AttributeSyntax? value) =>
        value?.ArgumentList?.Arguments.FirstOrDefault()?.Expression is LiteralExpressionSyntax literal &&
        literal.IsKind(SyntaxKind.StringLiteralExpression) ? literal.Token.ValueText : null;

    private static string FullName(SyntaxNode node) => string.Join(".", node.AncestorsAndSelf().Reverse()
        .Select(item => item switch
        {
            BaseNamespaceDeclarationSyntax ns => ns.Name.ToString(),
            TypeDeclarationSyntax type => type.Identifier.ValueText,
            _ => null
        }).OfType<string>());

    internal static string Tokens(SyntaxNode? node) => node is null ? "" :
        string.Join(";", node.DescendantTokens().Select(token => $"{token.RawKind}:{token.ValueText.Length}:{token.ValueText}"));

    private static string Modifiers(SyntaxTokenList modifiers) =>
        string.Join(",", modifiers.Select(item => item.ValueText).Order(StringComparer.Ordinal));

    private static void ChangedRefs(string[] before, string[] after, ChangedPath file, List<SourceChange> output)
    {
        if (!before.SequenceEqual(after))
        {
            output.Add(new SourceChange("DependencyReferencesChanged", file.Path, file.PreviousPath, null, null,
                "Supported source imports or project/package references changed."));
        }
    }

    private static string[] ProjectReferences(string? text)
    {
        if (text is null)
        {
            return [];
        }

        using var reader = XmlReader.Create(new StringReader(text),
            new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1_048_576 });
        return XDocument.Load(reader).Descendants().Where(item => item.Name.LocalName is "ProjectReference" or "PackageReference" or "Reference")
            .Select(item => $"{item.Name.LocalName}:{(string?)item.Attribute("Include")}:{(string?)item.Attribute("Version") ?? item.Elements().FirstOrDefault(value => value.Name.LocalName == "Version")?.Value}")
            .Order(StringComparer.Ordinal).ToArray();
    }

    private static string[] PackageReferences(string? text)
    {
        if (text is null)
        {
            return [];
        }

        using var parsed = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 32 });
        return new[] { "dependencies", "devDependencies", "peerDependencies", "optionalDependencies" }
            .Where(kind => parsed.RootElement.TryGetProperty(kind, out var values) && values.ValueKind == JsonValueKind.Object)
            .SelectMany(kind => parsed.RootElement.GetProperty(kind).EnumerateObject()
                .Select(pair => $"{kind}:{pair.Name}:{pair.Value.GetRawText()}")).Order(StringComparer.Ordinal).ToArray();
    }

    private sealed record Declaration(string Kind, string Name, string Shape, string Body, int Line);
    private sealed record CSharpFile(Dictionary<string, Declaration[]> Declarations, Dictionary<string, string[]> Routes, string[] Usings);
}
