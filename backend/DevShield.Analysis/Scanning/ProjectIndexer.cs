using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using DevShield.Application.Scanning;

namespace DevShield.Analysis.Scanning;

public static class ProjectIndexer
{
    private static readonly Regex SolutionProject = new(
        """^Project\("[^"]+"\)\s*=\s*"[^"]+",\s*"([^"]+)" """.TrimEnd(),
        RegexOptions.Multiline | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking,
        TimeSpan.FromMilliseconds(250));

    public static void Index(IEnumerable<ScanSourceFile> files, ScanGraphBuilder graph, CancellationToken token)
    {
        foreach (var file in files.Where(file => file.Text is not null && file.Kind is "Project" or "Solution"))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                foreach (var reference in GetReferences(file))
                {
                    token.ThrowIfCancellationRequested();
                    var target = Resolve(file.Path, reference);
                    var destination = target is null ? "" : ScanGraphBuilder.Project(target);
                    if (graph.Nodes.ContainsKey(destination))
                    {
                        var source = file.Kind == "Project" ? ScanGraphBuilder.Project(file.Path) :
                            ScanGraphBuilder.File(file.Path);
                        graph.Edge(source, destination, file.Kind == "Project" ? "References" : "Contains", "Static");
                    }
                    else
                    {
                        graph.Limitations.Add("unresolved-project-reference");
                    }
                }
            }
            catch (Exception error) when (error is XmlException or RegexMatchTimeoutException)
            {
                graph.Issue("invalid-project-metadata", file.Path, fatal: true);
            }
        }
    }

    private static IEnumerable<string> GetReferences(ScanSourceFile file)
    {
        if (file.Path.EndsWith(".sln", StringComparison.OrdinalIgnoreCase))
        {
            return SolutionProject.Matches(file.Text!).Select(match => match.Groups[1].Value)
                .Where(value => value.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase));
        }

        using var reader = XmlReader.Create(new StringReader(file.Text!),
            new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1_048_576 });
        var document = XDocument.Load(reader);
        var element = file.Kind == "Project" ? "ProjectReference" : "Project";
        var attribute = file.Kind == "Project" ? "Include" : "Path";
        return document.Descendants().Where(item => item.Name.LocalName == element)
            .Select(item => (string?)item.Attribute(attribute)).OfType<string>().ToArray();
    }

    private static string? Resolve(string path, string reference)
    {
        reference = reference.Replace('\\', '/');
        if (reference.StartsWith('/') || reference.Contains(':') || reference.Contains('$') || reference.Contains('*'))
        {
            return null;
        }

        var parts = path.Split('/').SkipLast(1).ToList();
        foreach (var part in reference.Split('/'))
        {
            if (part is "" or ".")
            {
                continue;
            }

            if (part == "..")
            {
                if (parts.Count == 0)
                {
                    return null;
                }

                parts.RemoveAt(parts.Count - 1);
            }
            else
            {
                parts.Add(part);
            }
        }

        return string.Join('/', parts);
    }
}
