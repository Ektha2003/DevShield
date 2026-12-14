namespace DevShield.Application.Scanning;

public static class ScanFileSelection
{
    private static readonly HashSet<string> Ignored = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "node_modules", "bin", "obj", "build", "dist", "generated", ".next",
        ".nuget", "coverage", "secrets", "credentials", ".ssh", ".aws", ".azure"
    };

    public static bool SafePath(string path) =>
        path.Length is > 0 and <= 1000 && System.Text.Encoding.UTF8.GetByteCount(path) <= 1000 &&
        !path.Contains('\\') && !path.Contains(':') &&
        !path.Any(char.IsControl) && path.Split('/').All(part => part is not ("" or "." or ".."));

    public static bool ExcludedDirectory(string path, ScanLimits limits) =>
        !SafePath(path) || path.Split('/').Any(part => Ignored.Contains(part) ||
            limits.ExcludedDirectories.Contains(part, StringComparer.OrdinalIgnoreCase));

    public static bool Excluded(string path, ScanLimits limits)
    {
        if (!SafePath(path) || ExcludedDirectory(path, limits))
        {
            return true;
        }

        var name = path.Split('/')[^1].ToLowerInvariant();
        if (name.StartsWith(".env", StringComparison.Ordinal) || name.Contains("secret", StringComparison.Ordinal) ||
            name.Contains("credential", StringComparison.Ordinal) || name.Contains("privatekey", StringComparison.Ordinal) ||
            name.Contains(".generated.", StringComparison.Ordinal) || name.Contains(".designer.", StringComparison.Ordinal) ||
            name.Contains(".g.", StringComparison.Ordinal) || name.EndsWith(".g.i.cs", StringComparison.Ordinal) ||
            name.EndsWith(".min.js", StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }

    public static string? Kind(string path, ScanLimits limits)
    {
        if (Excluded(path, limits)) return null;
        var name = path.Split('/')[^1].ToLowerInvariant();
        return name switch
        {
            "package.json" => "PackageManifest",
            "tsconfig.json" => "TypeScriptConfiguration",
            _ when name.EndsWith(".csproj", StringComparison.Ordinal) => "Project",
            _ when name.EndsWith(".sln", StringComparison.Ordinal) || name.EndsWith(".slnx", StringComparison.Ordinal) => "Solution",
            _ when name.EndsWith(".cs", StringComparison.Ordinal) &&
                path.Split('/').Contains("Migrations", StringComparer.OrdinalIgnoreCase) &&
                !name.EndsWith("modelsnapshot.cs", StringComparison.Ordinal) => "EfMigration",
            _ when name.EndsWith(".cs", StringComparison.Ordinal) => "CSharp",
            _ when name.EndsWith(".ts", StringComparison.Ordinal) || name.EndsWith(".tsx", StringComparison.Ordinal) => "TypeScript",
            _ when name.EndsWith(".js", StringComparison.Ordinal) || name.EndsWith(".jsx", StringComparison.Ordinal) => "JavaScript",
            _ when (name.Contains("openapi", StringComparison.Ordinal) || name.Contains("swagger", StringComparison.Ordinal)) &&
                (name.EndsWith(".json", StringComparison.Ordinal) || name.EndsWith(".yaml", StringComparison.Ordinal) ||
                    name.EndsWith(".yml", StringComparison.Ordinal)) => "OpenApi",
            _ => null
        };
    }
}
