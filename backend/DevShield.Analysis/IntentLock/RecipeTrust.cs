using DevShield.Application.IntentLock;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace DevShield.Analysis.IntentLock;

public static class RecipeTrust
{
    // Restrict verification to reviewed inline commands and immutable external actions.
    public static bool Supported(string recipe)
    {
        if (recipe.Length is 0 or > 128_000) return false;
        try
        {
            var parser = new Parser(new StringReader(recipe));
            int depth = 0, events = 0;
            while (parser.MoveNext())
            {
                if (++events > 12000 || parser.Current is AnchorAlias) return false;
                if (parser.Current is MappingStart or SequenceStart && ++depth > 32) return false;
                if (parser.Current is MappingEnd or SequenceEnd) depth--;
            }

            var yaml = new YamlStream();
            yaml.Load(new StringReader(recipe));
            return yaml.Documents.Count == 1 && yaml.Documents[0].RootNode is YamlMappingNode root &&
                root.Children.TryGetValue("jobs", out var jobs) && jobs is YamlMappingNode { Children.Count: > 0 } &&
                Safe(root);
        }
        catch (Exception error) when (error is YamlException or ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    private static bool Safe(YamlNode node)
    {
        if (node is YamlSequenceNode sequence) return sequence.Children.All(Safe);
        if (node is not YamlMappingNode mapping) return true;
        foreach (var (key, value) in mapping.Children)
        {
            if (key is not YamlScalarNode field || field.Value == "<<") return false;
            if (string.Equals(field.Value, "uses", StringComparison.OrdinalIgnoreCase))
            {
                if (value is not YamlScalarNode { Value: { } action }) return false;
                var parts = action.Split('@');
                if (parts.Length != 2 || parts[0].StartsWith('.') || !parts[0].Contains('/') ||
                    parts[1].Length != 40 || !parts[1].All(char.IsAsciiHexDigit)) return false;
            }
            if (!Safe(value)) return false;
        }
        return true;
    }

    public static bool ChangesVerification(IntentWork work) => !work.Complete ||
        work.Files.Any(file => Protected(file.Path) || file.PreviousPath is { } path && Protected(path));

    private static bool Protected(string path)
    {
        var lower = path.ToLowerInvariant();
        var name = lower.Split('/')[^1];
        return lower.Split('/').Any(segment => segment is ".github" or "scripts" or "tests" or "test" or "__tests__") ||
            name.Contains(".test.") || name.Contains(".spec.") || name.EndsWith("tests.cs") ||
            name is "package.json" or "package-lock.json" or "global.json" or "nuget.config" or "dockerfile" ||
            Path.GetExtension(lower) is ".csproj" or ".props" or ".targets" or ".sh" or ".cmd" or ".ps1" or ".bat";
    }
}
