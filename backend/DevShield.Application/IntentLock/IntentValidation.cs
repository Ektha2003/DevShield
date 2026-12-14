using System.IO.Enumeration;
using System.Text.RegularExpressions;
using DevShield.Application.Scanning;
using DevShield.Domain;

namespace DevShield.Application.IntentLock;

public static class IntentValidation
{
    public static void Validate(WriteIntent value)
    {
        RequireText(value.Title, 160);
        RequireText(value.Description, 4000);
        RequireText(value.TargetBranch, 255);
        if (value.PullRequestNumber is <= 0 || (value.PullRequestNumber.HasValue && value.PullRequestId.HasValue) ||
            value.IssueNumber is <= 0 || value.PullRequestId == Guid.Empty || value.Definition is null)
        {
            throw new IntentValidationException("Provide valid issue and pull request references and an intent definition.");
        }

        var definition = value.Definition;
        if (definition.AllowedPaths is null || definition.AllowedPaths.Length is < 1 or > 100)
        {
            throw new IntentValidationException("Configure 1–100 allowed path patterns.");
        }

        if (definition.ExpectedBehaviour?.Length > 4000 || definition.PreserveBehaviour?.Length > 4000)
            throw new IntentValidationException("Behaviour descriptions are limited to 4000 characters each.");
        ValidateCount(definition.ProtectedPaths?.Length, 100);
        if (definition.AllowedPaths.Intersect(definition.ProtectedPaths ?? [], StringComparer.Ordinal).Any())
            throw new IntentValidationException("Remove identical allowed and protected patterns. Protection takes precedence.");
        ValidateCount(definition.ProtectedContracts?.Length, 200);
        ValidateCount(definition.RequiredTests?.Length, 20);
        ValidateCount(definition.BehaviourAssertions?.Length, 20);
        foreach (var pattern in definition.AllowedPaths.Concat(definition.ProtectedPaths ?? []))
        {
            _ = Glob(pattern);
        }

        foreach (var rule in definition.ProtectedContracts ?? [])
        {
            if (rule is null || rule.Type != ProtectionRuleType.ProtectedApiContract)
            {
                throw new IntentValidationException("Protected contracts must use the protected API contract rule type.");
            }

            Validate(rule);
        }

        foreach (var rule in definition.BehaviourAssertions ?? [])
        {
            if (rule is null || rule.Type != ProtectionRuleType.BehaviourAssertion)
            {
                throw new IntentValidationException("Behaviour rules must specify an executable assertion.");
            }

            Validate(rule);
        }

        foreach (var test in definition.RequiredTests ?? [])
        {
            Validate(test);
        }

        if (definition.Severity is { } severity && (!Enum.IsDefined(severity.ScopeViolation) ||
            !Enum.IsDefined(severity.ContractViolation) || !Enum.IsDefined(severity.RegressionFailure)))
        {
            throw new IntentValidationException("Unknown severity.");
        }
    }

    public static void Validate(IntentRuleSpec rule)
    {
        if (!Enum.IsDefined(rule.Severity) || rule.Description?.Length > 1000)
        {
            throw new IntentValidationException("Invalid rule severity or description.");
        }

        switch (rule.Type)
        {
            case ProtectionRuleType.AllowedPath:
            case ProtectionRuleType.ProtectedPath:
                _ = Glob(rule.Path);
                return;
            case ProtectionRuleType.ProtectedMethodSignature:
                RequireArtifact(rule.Path, ".cs");
                RequireText(rule.Selector, 300);
                if (!rule.Selector!.Contains("::", StringComparison.Ordinal))
                {
                    throw new IntentValidationException("Use Namespace.Type::Method for C# method selectors.");
                }
                return;
            case ProtectionRuleType.ProtectedApiContract:
                RequireArtifact(rule.Path, ".json", ".yaml", ".yml");
                ValidateOperation(rule);
                return;
            case ProtectionRuleType.RequiredRegressionTest:
                Validate(rule.Test);
                return;
            case ProtectionRuleType.ProtectedConfiguration:
                RequireArtifact(rule.Path, ".json");
                ValidatePointer(rule.Selector);
                return;
            case ProtectionRuleType.BehaviourAssertion when rule.Assertion == "json-equals":
                RequireArtifact(rule.Path, ".json");
                ValidatePointer(rule.Selector);
                if (rule.Expected is null || rule.Expected.Value.ValueKind is not
                    (System.Text.Json.JsonValueKind.String or System.Text.Json.JsonValueKind.Number or
                     System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False or
                     System.Text.Json.JsonValueKind.Null) || rule.Expected.Value.GetRawText().Length > 512)
                {
                    throw new IntentValidationException("JSON equality checks require a bounded scalar value.");
                }
                return;
            case ProtectionRuleType.BehaviourAssertion when rule.Assertion == "openapi-operation":
                RequireArtifact(rule.Path, ".json", ".yaml", ".yml");
                ValidateOperation(rule);
                return;
            case ProtectionRuleType.BehaviourAssertion when rule.Assertion == "test":
                Validate(rule.Test);
                return;
            default:
                throw new IntentValidationException("Unsupported rule or behaviour assertion.");
        }
    }

    public static void Validate(TestSelector? test)
    {
        if (test is null || test.WorkflowId <= 0 || !Sha(test.RecipeSha256, 64) ||
            !CanonicalPath(test.WorkflowPath) || !test.WorkflowPath.StartsWith(".github/workflows/", StringComparison.Ordinal) ||
            test.WorkflowPath.Split('/').Length != 3 ||
            !(test.WorkflowPath.EndsWith(".yml", StringComparison.Ordinal) ||
                test.WorkflowPath.EndsWith(".yaml", StringComparison.Ordinal)))
        {
            throw new IntentValidationException("A numeric workflow ID, exact workflow path and trusted SHA-256 are required.");
        }

        RequireText(test.Job, 255);
        if (test.ArtifactName is { } artifact &&
            (artifact.Length is < 1 or > 80 || artifact.Any(character =>
                !(char.IsAsciiLetterOrDigit(character) || character is '-' or '_'))))
        {
            throw new IntentValidationException("Artifact names allow ASCII letters, digits, hyphens and underscores.");
        }
    }

    public static void RequireText(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > max || value.Contains('\0'))
        {
            throw new IntentValidationException($"A nonempty value of at most {max} characters is required.");
        }
    }

    public static bool Sha(string? value, int length) =>
        value?.Length == length && value.All(Uri.IsHexDigit);

    public static bool CanonicalPath(string? value) =>
        ScanFileSelection.SafePath(value ?? "") && !value!.StartsWith('/');

    public static PathGlob Glob(string? pattern)
    {
        if (!CanonicalPath(pattern) || pattern!.Length > 512 || pattern.Count(character => character is '*' or '?') > 48)
        {
            throw new IntentValidationException("Use a canonical repository-relative glob.");
        }

        var parts = pattern.Split('/');
        if (parts.Any(part => part != "**" && part.Contains("**", StringComparison.Ordinal)))
            throw new IntentValidationException("Double-star must occupy a complete path segment.");

        // A terminal slash-star-star selects descendants only. Mirror the browser preview.
        if (parts[^1] == "**" && parts.Any(part => part != "**"))
            parts = [.. parts[..^1], "?*", "**"];
        return new PathGlob(parts);
    }

    public sealed class PathGlob
    {
        private readonly string[] parts;
        internal PathGlob(string[] parts) => this.parts = parts;

        public bool IsMatch(string path)
        {
            if (path.Length is 0 or > 1000) return false;
            var segments = path.Split('/');
            int pattern = 0, segment = 0, fallback = -1, resume = 0;
            // Only the most recent recursive wildcard needs a retry position.
            while (segment < segments.Length)
            {
                if (pattern < parts.Length && parts[pattern] == "**")
                {
                    fallback = pattern++;
                    resume = segment;
                }
                else if (pattern < parts.Length &&
                    FileSystemName.MatchesSimpleExpression(parts[pattern], segments[segment], ignoreCase: false))
                {
                    pattern++;
                    segment++;
                }
                else if (fallback >= 0)
                {
                    pattern = fallback + 1;
                    segment = ++resume;
                }
                else return false;
            }
            while (pattern < parts.Length && parts[pattern] == "**") pattern++;
            return pattern == parts.Length;
        }
    }

    private static void RequireArtifact(string? path, params string[] extensions)
    {
        if (!CanonicalPath(path) || !extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase) ||
            path!.Split('/').Any(segment => segment.StartsWith(".env", StringComparison.OrdinalIgnoreCase) ||
                segment.Contains("credential", StringComparison.OrdinalIgnoreCase) ||
                segment.Contains("secret", StringComparison.OrdinalIgnoreCase)))
        {
            throw new IntentValidationException("Specify a supported nonsensitive repository file.");
        }
    }

    private static void ValidateOperation(IntentRuleSpec rule)
    {
        RequireText(rule.Selector, 500);
        if (!rule.Selector!.StartsWith('/') || rule.Selector.Contains('?') || rule.Selector.Contains('#') ||
            rule.Method is not ("GET" or "POST" or "PUT" or "DELETE" or "PATCH" or "HEAD" or "OPTIONS" or "TRACE"))
        {
            throw new IntentValidationException("Specify a literal OpenAPI route and an uppercase HTTP method.");
        }
    }

    private static void ValidatePointer(string? value)
    {
        if (value is null || value.Length > 300 ||
            (value.Length > 0 && !value.StartsWith('/')) || Regex.IsMatch(value, "~(?![01])"))
        {
            throw new IntentValidationException("Provide a JSON Pointer, such as /Checkout/DiscountEnabled.");
        }
    }

    private static void ValidateCount(int? count, int max)
    {
        if (count > max)
        {
            throw new IntentValidationException($"A rule collection cannot contain more than {max} entries.");
        }
    }
}
