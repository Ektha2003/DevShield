using DevShield.Application.CodeRipple;
using DevShield.Application.IntentLock;
using DevShield.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DevShield.Analysis.CodeRipple;

public sealed class EfMigrationComparer
{
    public IReadOnlyList<SchemaChange> Compare(ChangedPath file, CheckedFile snapshots, ISet<string> coverage,
        CancellationToken token)
    {
        if (snapshots.Base.State == ArtifactState.Unavailable || snapshots.Head.State == ArtifactState.Unavailable ||
            snapshots.Base.State == ArtifactState.Missing && file.Status != "added" ||
            snapshots.Head.State == ArtifactState.Missing && file.Status != "removed")
        {
            coverage.Add("ef-migration-source-unavailable");
            return [];
        }

        var old = Read(snapshots.Base.Text, file.Path, coverage, token);
        var next = Read(snapshots.Head.Text, file.Path, coverage, token);
        var oldOperations = old.GroupBy(item => item.Key).ToDictionary(group => group.Key, group => group.Count());
        var output = new List<SchemaChange>();
        foreach (var item in next)
        {
            if (oldOperations.GetValueOrDefault(item.Key) > 0)
            {
                oldOperations[item.Key]--;
                continue;
            }

            output.Add(item.Change);
        }

        if (oldOperations.Values.Any(count => count > 0))
        {
            coverage.Add("existing-migration-up-edited");
        }

        return output;
    }

    private static List<MigrationOperation> Read(string? text, string path, ISet<string> coverage, CancellationToken token)
    {
        if (text is null)
        {
            return [];
        }

        var tree = CSharpSyntaxTree.ParseText(text, cancellationToken: token);
        if (tree.GetDiagnostics(token).Any(item => item.Severity == DiagnosticSeverity.Error))
        {
            coverage.Add("ef-migration-parse-incomplete");
            return [];
        }

        var output = new List<MigrationOperation>();
        foreach (var method in tree.GetRoot(token).DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            token.ThrowIfCancellationRequested();
            if (method.Identifier.ValueText != "Up" || method.Parent is not ClassDeclarationSyntax type ||
                type.BaseList?.Types.Any(item => item.Type.ToString().Split('.').Last() == "Migration") != true ||
                method.ParameterList.Parameters.FirstOrDefault() is not { } builder ||
                builder.Type?.ToString().Split('.').Last() != "MigrationBuilder")
            {
                continue;
            }

            foreach (var call in method.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                token.ThrowIfCancellationRequested();
                if (call.Expression is not MemberAccessExpressionSyntax member ||
                    member.Expression is not IdentifierNameSyntax receiver ||
                    receiver.Identifier.ValueText != builder.Identifier.ValueText)
                {
                    continue;
                }

                var name = member.Name.Identifier.ValueText;
                if (name is not ("DropTable" or "DropColumn" or "RenameColumn" or "AlterColumn"))
                {
                    if (name == "Sql")
                    {
                        coverage.Add("ef-raw-sql-not-interpreted");
                    }
                    continue;
                }

                var table = StringArgument(call, name == "DropTable" ? "name" : "table", name == "DropTable" ? 0 : 1);
                var column = name == "DropTable" ? null : StringArgument(call, "name", 0);
                var rename = name == "RenameColumn" ? StringArgument(call, "newName", 2) : null;
                var explicitType = StringArgument(call, "type");
                var oldDbType = StringArgument(call, "oldType");
                var oldType = oldDbType ?? (Argument(call, "oldClrType") is TypeOfExpressionSyntax clr
                    ? clr.Type.ToString() : null);
                var newType = explicitType ?? (member.Name is GenericNameSyntax generic
                    ? generic.TypeArgumentList.Arguments.FirstOrDefault()?.ToString() : null);
                var oldNullable = BoolArgument(call, "oldNullable");
                var newNullable = BoolArgument(call, "nullable");
                var staticNames = table is not null && (name == "DropTable" || column is not null) &&
                    (name != "RenameColumn" || rename is not null);
                var unconditional = call.Parent is ExpressionStatementSyntax statement && statement.Parent == method.Body;
                var confirmed = unconditional && staticNames &&
                    (name != "AlterColumn" || oldNullable == true && newNullable == false ||
                        oldDbType is not null && explicitType is not null && oldDbType != explicitType);
                var explanation = name switch
                {
                    "DropTable" => "The migration declares a table drop.",
                    "DropColumn" => "The migration declares a column drop.",
                    "RenameColumn" => "The migration declares a column rename. Existing queries may still use the old column name.",
                    _ when oldNullable == true && newNullable == false =>
                        "The migration tightens a column from nullable to non-nullable.",
                    _ when oldDbType is not null && explicitType is not null && oldDbType != explicitType =>
                        "The migration specifies a different database column type.",
                    _ => "The migration declares a column alteration. Its compatibility depends on the deployed schema and data."
                };
                var line = call.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                var change = new SchemaChange(name, path, line, StringArgument(call, "schema"), table, column,
                    rename, oldType, newType, oldNullable, newNullable,
                    confirmed ? FindingConfidence.Confirmed : FindingConfidence.Medium, explanation);
                output.Add(new MigrationOperation($"{unconditional}:{SourceComparer.Tokens(call)}", change));
            }
        }

        return output;
    }

    private static ExpressionSyntax? Argument(InvocationExpressionSyntax call, string name, int? position = null)
    {
        var arguments = call.ArgumentList.Arguments;
        return arguments.FirstOrDefault(item => item.NameColon?.Name.Identifier.ValueText == name)?.Expression ??
            (position is int index && arguments.Count > index && arguments[index].NameColon is null
                ? arguments[index].Expression : null);
    }

    private static string? StringArgument(InvocationExpressionSyntax call, string name, int? position = null) =>
        Argument(call, name, position) is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression) &&
        literal.Token.ValueText.Length <= 200 ? literal.Token.ValueText : null;

    private static bool? BoolArgument(InvocationExpressionSyntax call, string name) =>
        Argument(call, name)?.Kind() switch
        {
            SyntaxKind.TrueLiteralExpression => true,
            SyntaxKind.FalseLiteralExpression => false,
            _ => null
        };

    private sealed record MigrationOperation(string Key, SchemaChange Change);
}
