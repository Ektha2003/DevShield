using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using DevShield.Application.CodeRipple;
using DevShield.Application.Scanning;

namespace DevShield.Analysis.Scanning;

public sealed class TypeScriptIndexer(string? toolPath)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task IndexAsync(IReadOnlyList<ScanSourceFile> files, ScanGraphBuilder graph, ScanLimits limits,
        CancellationToken cancellationToken)
    {
        var source = files.Where(file => file.Text is not null && file.Kind is "TypeScript" or "JavaScript")
            .Select(file => new { path = file.Path, text = file.Text }).ToArray();
        if (source.Length == 0)
        {
            return;
        }

        var entry = toolPath is null ? LocateTool() : Path.GetFullPath(toolPath);
        if (entry is null || !File.Exists(entry))
        {
            foreach (var file in source) graph.Issue("typescript-tool-unavailable", file.path, fatal: true);
            return;
        }

        var folder = Path.GetDirectoryName(entry)!;
        var start = new ProcessStartInfo("node")
        {
            WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8
        };
        start.Environment.Clear();
        if (OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("SystemRoot") is { } systemRoot)
        {
            start.Environment["SystemRoot"] = systemRoot;
        }

        start.ArgumentList.Add("--permission");
        start.ArgumentList.Add($"--allow-fs-read={folder}");
        start.ArgumentList.Add("--max-old-space-size=256");
        start.ArgumentList.Add("--disallow-code-generation-from-strings");
        start.ArgumentList.Add(entry);
        using var process = new Process { StartInfo = start };
        var started = false;
        try
        {
            started = process.Start();
            var output = ReadBoundedAsync(process.StandardOutput, 32 * 1024 * 1024, cancellationToken);
            var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, cancellationToken);
            try
            {
                await JsonSerializer.SerializeAsync(process.StandardInput.BaseStream,
                    new { files = source, maxNodes = limits.MaxNodes, maxEdges = limits.MaxEdges }, Json, cancellationToken);
            }
            finally
            {
                process.StandardInput.Close();
            }

            var result = await output;
            await process.WaitForExitAsync(cancellationToken);
            await errors;
            if (process.ExitCode != 0 || JsonSerializer.Deserialize<ToolResult>(result, Json) is not { } parsed)
            {
                foreach (var file in source) graph.Issue("typescript-tool-failed", file.path, fatal: true);
                return;
            }

            foreach (var node in parsed.Nodes)
            {
                graph.Node(node);
            }

            foreach (var edge in parsed.Edges)
            {
                graph.Edge(edge.Source, edge.Target, edge.Kind, edge.Evidence);
            }

            foreach (var call in parsed.Calls)
            {
                IntegrateCall(call, graph);
            }

            foreach (var path in parsed.SyntaxErrors ?? [])
                graph.Issue("typescript-syntax-errors", path, fatal: true);
            graph.Limitations.UnionWith(parsed.Limitations);
        }
        catch (Exception error) when (error is IOException or Win32Exception or JsonException)
        {
            foreach (var file in source) graph.Issue("typescript-tool-failed", file.path, fatal: true);
        }
        finally
        {
            if (started && !process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
            }
        }
    }

    private static void IntegrateCall(ToolCall call, ScanGraphBuilder graph)
    {
        if (call.Target.Length is < 1 or >= 500 || call.Target.Any(char.IsControl))
        {
            graph.Limitations.Add("unsupported-api-target");
            return;
        }

        if (call.Target.StartsWith('/') && !call.Target.StartsWith("//", StringComparison.Ordinal))
        {
            var route = EndpointIdentity.Route(call.Target.Split('?', '#')[0]);
            if (route is null)
            {
                graph.Limitations.Add("unsupported-api-target");
                return;
            }

            var callKey = $"http-call:{call.Path}:{call.Method}:{route}";
            graph.Node(new IndexedNode(callKey, "HttpCall", $"{call.Method} {route}", call.Path, 0, "Syntax"));
            graph.Edge(call.Source, callKey, "CallsApi", "Syntax");
            var matching = graph.Endpoints.Where(endpoint => endpoint.Route == route && endpoint.Method == call.Method)
                .ToArray();
            // One declaration plus its description gives two static matches for a single operation.
            if (matching.Length == 1 || matching.Length == 2 &&
                matching.Any(e => e.Evidence == "Syntax") && matching.Any(e => e.Evidence == "Contract"))
            {
                foreach (var endpoint in matching)
                    graph.Edge(call.Source, $"endpoint:{call.Method}:{route}:{endpoint.Path}", "ConsumesApi", "Static");
                return;
            }

            graph.Limitations.Add(matching.Length > 1 ? "ambiguous-local-api-target" : "unresolved-local-api-target");
            return;
        }

        if (!Uri.TryCreate(call.Target, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
            uri.UserInfo.Length > 0)
        {
            graph.Limitations.Add("unsupported-api-target");
            return;
        }

        // Store only the origin for external URLs. Paths and query strings can contain credentials.
        var origin = uri.GetLeftPart(UriPartial.Authority);
        var key = $"external:{call.Path}:{origin}";
        graph.Node(new IndexedNode(key, "ExternalApiConsumer", origin, call.Path, 0, "Syntax"));
        graph.Edge(call.Source, key, "ConsumesApi", "Syntax");
    }

    private static async Task<string> ReadBoundedAsync(StreamReader reader, int limit, CancellationToken token)
    {
        var result = new StringBuilder();
        var buffer = new char[4096];
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), token)) > 0)
        {
            if (result.Length + count > limit)
            {
                throw new IOException("Analyzer output limit exceeded.");
            }

            result.Append(buffer, 0, count);
        }

        return result.ToString();
    }

    private static string? LocateTool()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "tools", "typescript-analyzer", "index.mjs");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private sealed record ToolCall(string Source, string Path, string Method, string Target);
    private sealed record ToolResult(IndexedNode[] Nodes, IndexedEdge[] Edges, ToolCall[] Calls, string[] Limitations, string[]? SyntaxErrors);
}
