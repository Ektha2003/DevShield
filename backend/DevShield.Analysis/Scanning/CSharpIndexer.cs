using DevShield.Application.Scanning;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DevShield.Analysis.Scanning;

public sealed class CSharpIndexer
{
    private static readonly MetadataReference Core = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
    private static readonly HashSet<string> MigrationOperations = new(StringComparer.Ordinal)
    {
        "CreateTable", "DropTable", "RenameTable", "AddColumn", "DropColumn", "RenameColumn",
        "AlterColumn", "CreateIndex", "DropIndex", "AddForeignKey", "DropForeignKey"
    };

    public void Index(IReadOnlyList<ScanSourceFile> files, ScanGraphBuilder graph, CancellationToken token)
    {
        var projects = files.Where(file => file.Kind == "Project").Select(file => file.Path).ToArray();
        foreach (var group in files.Where(file => file.Text is not null && file.Kind is "CSharp" or "EfMigration")
            .GroupBy(file => ProjectFor(file.Path, projects)))
        {
            var trees = group.Select(file => CSharpSyntaxTree.ParseText(file.Text!,
                CSharpParseOptions.Default.WithKind(SourceCodeKind.Regular), file.Path, cancellationToken: token)).ToArray();
            var compilation = CSharpCompilation.Create("DevShieldSourceIndex", trees, [Core],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            var models = trees.Select(tree => (Tree: tree, Model: compilation.GetSemanticModel(tree),
                Root: tree.GetRoot(token))).ToArray();
            var declarations = new Dictionary<SyntaxNode, string>();
            foreach (var (tree, model, root) in models)
            {
                if (tree.GetDiagnostics(token).Any(item => item.Severity == DiagnosticSeverity.Error))
                {
                    graph.Limitations.Add("csharp-syntax-errors");
                }

                foreach (var node in root.DescendantNodes())
                {
                    token.ThrowIfCancellationRequested();
                    var kind = DeclarationKind(node);
                    if (kind is null || model.GetDeclaredSymbol(node, token) is not { } symbol)
                    {
                        continue;
                    }

                    var key = Key(node);
                    var line = Line(node);
                    var name = symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
                    if (name.Length > 400)
                    {
                        name = name[..400];
                    }

                    graph.Node(new IndexedNode(key, kind, name, tree.FilePath, line, "Syntax"));
                    declarations[node] = key;
                    var owner = node.Ancestors().FirstOrDefault(declarations.ContainsKey);
                    graph.Edge(owner is null ? ScanGraphBuilder.File(tree.FilePath) : declarations[owner],
                        key, "Contains", "Syntax");

                    if (node is MethodDeclarationSyntax method)
                    {
                        IndexRoutes(method, key, graph);
                    }
                }
            }

            foreach (var (_, model, root) in models)
            {
                foreach (var node in root.DescendantNodes())
                {
                    token.ThrowIfCancellationRequested();
                    switch (node)
                    {
                        case BaseTypeSyntax baseType:
                            var type = model.GetTypeInfo(baseType.Type, token).Type;
                            Link(node, type, type?.TypeKind == TypeKind.Interface ? "Implements" : "Inherits",
                                declarations, graph);
                            break;
                        case ParameterSyntax { Type: { } parameterType }:
                            Link(node, model.GetTypeInfo(parameterType, token).Type, "References", declarations, graph);
                            break;
                        case PropertyDeclarationSyntax property:
                            Link(node, model.GetTypeInfo(property.Type, token).Type, "References", declarations, graph);
                            break;
                        case MethodDeclarationSyntax method:
                            Link(node, model.GetTypeInfo(method.ReturnType, token).Type, "References", declarations, graph);
                            break;
                        case InvocationExpressionSyntax invocation:
                            var target = model.GetSymbolInfo(invocation, token).Symbol;
                            Link(node, target, "Calls", declarations, graph);
                            if (target is null)
                            {
                                graph.Limitations.Add("csharp-unresolved-invocations");
                            }

                            IndexMigration(invocation, declarations, graph);
                            break;
                    }
                }
            }
        }
    }

    public static string? ProjectFor(string path, IEnumerable<string> projects) =>
        projects.Where(project => path.StartsWith(DirectoryPrefix(project), StringComparison.Ordinal))
            .OrderByDescending(project => DirectoryPrefix(project).Length).ThenBy(project => project, StringComparer.Ordinal)
            .FirstOrDefault();

    private static string DirectoryPrefix(string path) => path[..(path.LastIndexOf('/') + 1)];

    private static string? DeclarationKind(SyntaxNode node) => node switch
    {
        BaseNamespaceDeclarationSyntax => "Namespace",
        InterfaceDeclarationSyntax => "Interface",
        TypeDeclarationSyntax type when type.Identifier.ValueText.EndsWith("Dto", StringComparison.OrdinalIgnoreCase) => "Dto",
        ClassDeclarationSyntax or RecordDeclarationSyntax or StructDeclarationSyntax => "Class",
        MethodDeclarationSyntax or ConstructorDeclarationSyntax => "Method",
        PropertyDeclarationSyntax => "Property",
        _ => null
    };

    private static void Link(SyntaxNode source, ISymbol? target, string relation,
        Dictionary<SyntaxNode, string> declarations, ScanGraphBuilder graph)
    {
        var owner = source.AncestorsAndSelf().FirstOrDefault(declarations.ContainsKey);
        if (owner is null || target is null || target is IErrorTypeSymbol)
        {
            return;
        }

        foreach (var reference in target.OriginalDefinition.DeclaringSyntaxReferences)
        {
            var destination = Key(reference.SyntaxTree.FilePath, reference.Span.Start);
            graph.Edge(declarations[owner], destination, relation, "Semantic");
        }

        if (target is INamedTypeSymbol named)
        {
            foreach (var argument in named.TypeArguments.Where(item => item is not IErrorTypeSymbol))
            {
                foreach (var reference in argument.OriginalDefinition.DeclaringSyntaxReferences)
                {
                    graph.Edge(declarations[owner], Key(reference.SyntaxTree.FilePath, reference.Span.Start),
                        relation, "Semantic");
                }
            }
        }
    }

    private static void IndexRoutes(MethodDeclarationSyntax method, string key, ScanGraphBuilder graph)
    {
        if (method.Parent is not TypeDeclarationSyntax controller)
        {
            return;
        }

        var controllerName = controller.Identifier.ValueText;
        var routes = controller.AttributeLists.SelectMany(list => list.Attributes).Where(item => Name(item) == "Route").ToArray();
        if (routes.Length == 0 && !controllerName.EndsWith("Controller", StringComparison.Ordinal) &&
            !controller.AttributeLists.SelectMany(list => list.Attributes).Any(item => Name(item) == "ApiController"))
        {
            return;
        }

        var prefixes = routes.Length == 0 ? [""] : routes.Select(Literal).ToArray();
        var attributes = method.AttributeLists.SelectMany(list => list.Attributes).ToArray();
        foreach (var attribute in attributes)
        {
            var verb = Name(attribute) switch
            {
                "HttpGet" => "GET", "HttpPost" => "POST", "HttpPut" => "PUT", "HttpDelete" => "DELETE",
                "HttpPatch" => "PATCH", "HttpHead" => "HEAD", "HttpOptions" => "OPTIONS", _ => null
            };
            if (verb is null)
            {
                continue;
            }

            var separateRoute = attributes.FirstOrDefault(item => Name(item) == "Route");
            var suffix = attribute.ArgumentList?.Arguments.Count > 0 ? Literal(attribute) :
                separateRoute is null ? "" : Literal(separateRoute);
            foreach (var prefix in prefixes)
            {
                if (prefix is null || suffix is null)
                {
                    graph.Limitations.Add("csharp-dynamic-route");
                    continue;
                }

                var combined = suffix.StartsWith('/') || suffix.StartsWith("~/", StringComparison.Ordinal)
                    ? suffix.TrimStart('~') : $"{prefix.TrimEnd('/')}/{suffix.TrimStart('/')}";
                var route = "/" + combined.Trim('/');
                var controllerToken = controllerName.EndsWith("Controller", StringComparison.Ordinal)
                    ? controllerName[..^10] : controllerName;
                route = route.Replace("[controller]", controllerToken, StringComparison.OrdinalIgnoreCase)
                    .Replace("[action]", method.Identifier.ValueText, StringComparison.OrdinalIgnoreCase);
                if (route.Contains('?') || route.Contains('#') || route.Contains("[area]", StringComparison.OrdinalIgnoreCase))
                {
                    graph.Limitations.Add("csharp-unsupported-route");
                    continue;
                }

                graph.Endpoint(new IndexedEndpoint(method.SyntaxTree.FilePath, verb, route, "Syntax"), key);
            }
        }
    }

    private static void IndexMigration(InvocationExpressionSyntax invocation, Dictionary<SyntaxNode, string> declarations,
        ScanGraphBuilder graph)
    {
        var path = invocation.SyntaxTree.FilePath;
        if (!path.Split('/').Contains("Migrations", StringComparer.OrdinalIgnoreCase) ||
            invocation.Expression is not MemberAccessExpressionSyntax member ||
            invocation.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault() is not { } method ||
            method.Identifier.ValueText is not ("Up" or "Down") ||
            method.ParameterList.Parameters.FirstOrDefault() is not { } builder ||
            member.Expression is not IdentifierNameSyntax receiver ||
            receiver.Identifier.ValueText != builder.Identifier.ValueText ||
            !declarations.TryGetValue(method, out var owner))
        {
            return;
        }

        var name = member.Name.Identifier.ValueText;
        if (!MigrationOperations.Contains(name))
        {
            graph.Limitations.Add("unsupported-ef-migration-operation");
            return;
        }

        var key = $"migration:{path}:{invocation.SpanStart}";
        graph.Node(new IndexedNode(key, "MigrationOperation", name, path, Line(invocation), "Syntax"));
        graph.Edge(owner, key, "Contains", "Syntax");
    }

    private static string Name(AttributeSyntax attribute)
    {
        var name = attribute.Name.ToString().Split('.')[^1];
        return name.EndsWith("Attribute", StringComparison.Ordinal) ? name[..^9] : name;
    }

    private static string? Literal(AttributeSyntax attribute) =>
        attribute.ArgumentList?.Arguments.FirstOrDefault()?.Expression is LiteralExpressionSyntax expression &&
        expression.IsKind(SyntaxKind.StringLiteralExpression) ? expression.Token.ValueText : null;

    private static string Key(SyntaxNode node) => Key(node.SyntaxTree.FilePath, node.SpanStart);
    private static string Key(string path, int start) => $"cs:{path}:{start}";
    private static int Line(SyntaxNode node) => node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
}
