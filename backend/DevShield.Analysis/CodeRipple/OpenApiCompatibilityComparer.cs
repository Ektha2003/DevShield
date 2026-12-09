using System.Text.Json;
using System.Text.Json.Nodes;
using DevShield.Analysis.IntentLock;
using DevShield.Application.CodeRipple;
using DevShield.Application.IntentLock;
using YamlDotNet.Core;

namespace DevShield.Analysis.CodeRipple;

public sealed class OpenApiCompatibilityComparer
{
    public IReadOnlyList<ApiChange> Compare(RippleArtifactPair path, CheckedFile? input, CancellationToken token)
    {
        var name = path.AfterPath ?? path.BeforePath ?? "";
        if (input?.Base.Text is not { } before || input.Head.Text is not { } after)
        {
            return [Unknown(name, "A checked-in contract is missing or unreadable at one or both pinned revisions.")];
        }

        try
        {
            var old = Read(before, path.BeforePath!, token);
            var current = Read(after, path.AfterPath!, token);
            var output = new List<ApiChange>();
            foreach (var pair in old.OrderBy(item => item.Key.Route).ThenBy(item => item.Key.Method))
            {
                token.ThrowIfCancellationRequested();
                var (method, route) = pair.Key;
                if (!current.TryGetValue(pair.Key, out var next))
                {
                    var verbChange = current.Keys.Any(key => key.Route == route && !old.ContainsKey(key));
                    output.Add(new ApiChange(verbChange ? "HttpMethodChanged" : "EndpointRemoved", ApiCompatibility.Breaking,
                        name, method, route, "operation", verbChange
                            ? "The previously supported HTTP method is absent and another method was added at the same path."
                            : "The declared endpoint was removed.", path.BeforePath));
                    continue;
                }

                CompareOperation(name, path.BeforePath, method, route, pair.Value, next, output, token);
            }

            foreach (var key in current.Keys.Except(old.Keys).OrderBy(item => item.Route).ThenBy(item => item.Method))
            {
                output.Add(new ApiChange("EndpointAdded", ApiCompatibility.NonBreaking, name, key.Method,
                    key.Route, "operation", "A declared endpoint was added.", path.BeforePath));
            }

            return output;
        }
        catch (Exception error) when (error is JsonException or YamlException or InvalidOperationException or ArgumentException)
        {
            return [Unknown(name, "OpenAPI verification could not be completed for an unsupported or invalid contract.")];
        }
    }

    private static void CompareOperation(string path, string? previousPath, string method, string route,
        Operation old, Operation next, List<ApiChange> changes, CancellationToken token)
    {
        foreach (var key in old.Parameters.Keys.Union(next.Parameters.Keys).Order(StringComparer.Ordinal))
        {
            var previous = old.Parameters.GetValueOrDefault(key);
            var current = next.Parameters.GetValueOrDefault(key);
            if (current is null)
            {
                Add("RequestParameterRemoved", ApiCompatibility.PotentiallyBreaking, key,
                    "A previously declared request parameter is no longer described.");
            }
            else if (previous is null || previous.Required != current.Required)
            {
                Add(current.Required ? "RequestParameterRequired" : "RequestParameterOptional",
                    current.Required ? ApiCompatibility.Breaking : ApiCompatibility.NonBreaking, key,
                    current.Required ? "The request now requires this parameter." :
                        "The parameter was added as optional or is no longer required.");
            }

            if (previous?.Schema is { } left && current?.Schema is { } right)
            {
                CompareSchema(left, right, key, request: true, Add, token);
            }
        }

        if (old.BodyRequired != next.BodyRequired)
        {
            Add("RequestBodyRequirednessChanged", next.BodyRequired ? ApiCompatibility.Breaking : ApiCompatibility.NonBreaking,
                "requestBody", next.BodyRequired ? "The request body is now required." : "The request body is no longer required.");
        }

        CompareMedia(old.Request, next.Request, "requestBody", true, Add, token);
        foreach (var code in old.Responses.Keys.Union(next.Responses.Keys).Order(StringComparer.Ordinal))
        {
            if (!next.Responses.TryGetValue(code, out var current))
            {
                Add("ResponseCodeRemoved", ApiCompatibility.Breaking, $"response:{code}", "A supported response code was removed.");
            }
            else if (!old.Responses.TryGetValue(code, out var previous))
            {
                Add("ResponseCodeAdded", ApiCompatibility.PotentiallyBreaking, $"response:{code}",
                    "The operation may return a response code existing clients do not handle.");
            }
            else
            {
                CompareMedia(previous, current, $"response:{code}", false, Add, token);
            }
        }

        void Add(string kind, ApiCompatibility compatibility, string element, string explanation) =>
            changes.Add(new ApiChange(kind, compatibility, path, method, route,
                element.Length > 1200 ? element[..1200] : element, explanation, previousPath));
    }

    private static void CompareMedia(Dictionary<string, Schema> old, Dictionary<string, Schema> next, string location,
        bool request, Action<string, ApiCompatibility, string, string> add, CancellationToken token)
    {
        foreach (var media in old.Keys.Union(next.Keys).Order(StringComparer.Ordinal))
        {
            if (!next.TryGetValue(media, out var current))
            {
                add("MediaTypeRemoved", ApiCompatibility.Breaking, $"{location}:{media}",
                    "A supported media type or its declared schema was removed.");
            }
            else if (!old.TryGetValue(media, out var previous))
            {
                add("MediaTypeAdded", request ? ApiCompatibility.NonBreaking : ApiCompatibility.PotentiallyBreaking,
                    $"{location}:{media}", "A media type or its declared schema was added.");
            }
            else
            {
                CompareSchema(previous, current, $"{location}:{media}", request, add, token);
            }
        }
    }

    private static void CompareSchema(Schema old, Schema next, string location, bool request,
        Action<string, ApiCompatibility, string, string> add, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (old.Unsupported || next.Unsupported)
        {
            add("SchemaVerificationIncomplete", ApiCompatibility.Unknown, location,
                "Schema composition or a reference could not be compared at this location.");
            return;
        }

        if (old.Type != next.Type)
        {
            add("PropertyTypeChanged", old.Type is null || next.Type is null
                ? ApiCompatibility.PotentiallyBreaking : ApiCompatibility.Breaking, location,
                "The declared schema type changed.");
        }

        if (old.Nullable != next.Nullable)
        {
            add("NullabilityChanged", request == old.Nullable ? ApiCompatibility.Breaking : ApiCompatibility.NonBreaking,
                location, "The declared nullability changed.");
        }

        var narrowed = next.EnumValues.Length > 0 &&
            (old.EnumValues.Length == 0 || old.EnumValues.Except(next.EnumValues).Any());
        var widened = old.EnumValues.Length > 0 &&
            (next.EnumValues.Length == 0 || next.EnumValues.Except(old.EnumValues).Any());
        if (narrowed)
        {
            add("EnumNarrowed", request ? ApiCompatibility.Breaking : ApiCompatibility.NonBreaking,
                location, "The allowed enum values narrowed.");
        }

        if (widened)
        {
            add("EnumWidened", request ? ApiCompatibility.NonBreaking : ApiCompatibility.PotentiallyBreaking,
                location, "The schema permits additional enum values.");
        }

        if (old.Constraints != next.Constraints)
        {
            add("SchemaConstraintsChanged", ApiCompatibility.PotentiallyBreaking, location,
                "A format, bound or additional-properties constraint changed.");
        }

        foreach (var key in old.Properties.Keys.Union(next.Properties.Keys).Order(StringComparer.Ordinal))
        {
            var oldRequired = old.Required.Contains(key);
            var newRequired = next.Required.Contains(key);
            var propertyPath = $"{location}/{key.Replace("~", "~0").Replace("/", "~1")}";
            if (!next.Properties.TryGetValue(key, out var right))
            {
                add("PropertyRemoved", request ? ApiCompatibility.PotentiallyBreaking : ApiCompatibility.Breaking,
                    propertyPath, "A declared property was removed.");
            }
            else if (!old.Properties.TryGetValue(key, out var left))
            {
                add(newRequired ? "RequiredPropertyAdded" : "OptionalPropertyAdded",
                    request && newRequired ? ApiCompatibility.Breaking : ApiCompatibility.NonBreaking,
                    propertyPath, "A declared property was added.");
            }
            else
            {
                if (oldRequired != newRequired)
                {
                    add("PropertyRequirednessChanged", request == newRequired ? ApiCompatibility.Breaking : ApiCompatibility.NonBreaking,
                        propertyPath, request ? "Request property requiredness changed." :
                            "The guarantee that a response property is present changed.");
                }

                CompareSchema(left, right, propertyPath, request, add, token);
            }
        }

        // Required names can be declared without a corresponding properties entry.
        foreach (var name in old.Required.Union(next.Required).Except(old.Properties.Keys).Except(next.Properties.Keys))
        {
            var required = next.Required.Contains(name);
            if (required != old.Required.Contains(name))
            {
                add("PropertyRequirednessChanged", request == required ? ApiCompatibility.Breaking : ApiCompatibility.NonBreaking,
                    $"{location}/{name}", "A required field declaration changed.");
            }
        }

        if (old.Items is not null && next.Items is not null)
        {
            CompareSchema(old.Items, next.Items, location + "/items", request, add, token);
        }
        else if (old.Items is not null || next.Items is not null)
        {
            add("ArrayItemsChanged", ApiCompatibility.PotentiallyBreaking, location, "Array item constraints changed.");
        }
    }

    private static Dictionary<(string Method, string Route), Operation> Read(string text, string path, CancellationToken token)
    {
        var root = ArtifactChecks.Parse(text, path, token) as JsonObject ?? throw new InvalidOperationException();
        if (root["openapi"]?.GetValue<string>()?.StartsWith("3.0.", StringComparison.Ordinal) != true ||
            root["paths"] is not JsonObject paths)
        {
            throw new InvalidOperationException();
        }

        var operations = new Dictionary<(string Method, string Route), Operation>();
        var reader = new ModelReader(root, token);
        foreach (var (route, rawPath) in paths)
        {
            token.ThrowIfCancellationRequested();
            var normalized = EndpointIdentity.Route(route) ?? throw new InvalidOperationException();
            var item = reader.Resolve(rawPath) ?? throw new InvalidOperationException();
            foreach (var (verb, rawOperation) in item)
            {
                if (EndpointIdentity.Method(verb) is not { } method)
                {
                    continue;
                }
                var op = rawOperation as JsonObject ?? throw new InvalidOperationException();
                var parameters = new Dictionary<string, Parameter>(StringComparer.Ordinal);
                foreach (var parameter in reader.Parameters(item["parameters"]).Concat(reader.Parameters(op["parameters"])))
                {
                    parameters[parameter.Key] = parameter.Value;
                }

                var body = reader.Resolve(op["requestBody"]);
                var responses = op["responses"] as JsonObject ?? throw new InvalidOperationException();
                var codes = responses.ToDictionary(pair => pair.Key, pair =>
                    reader.Media(reader.Resolve(pair.Value)?["content"]), StringComparer.Ordinal);
                operations.Add((method, normalized), new Operation(parameters, reader.Media(body?["content"]),
                    body?["required"]?.GetValue<bool>() == true, codes));
            }
        }

        return operations;
    }

    private static ApiChange Unknown(string path, string explanation) =>
        new("ContractVerificationIncomplete", ApiCompatibility.Unknown, path, null, null, "contract", explanation);

    private sealed record Parameter(bool Required, Schema? Schema);
    private sealed record Operation(Dictionary<string, Parameter> Parameters, Dictionary<string, Schema> Request,
        bool BodyRequired, Dictionary<string, Dictionary<string, Schema>> Responses);
    private sealed record Schema(string? Type, bool Nullable, string[] EnumValues, HashSet<string> Required,
        Dictionary<string, Schema> Properties, Schema? Items, string Constraints, bool Unsupported);

    private sealed class ModelReader(JsonObject root, CancellationToken token)
    {
        private int remaining = 20_000;

        public JsonObject? Resolve(JsonNode? node)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            while (node is JsonObject obj && obj.TryGetPropertyValue("$ref", out var reference))
            {
                var pointer = reference?.GetValue<string>() ?? throw new InvalidOperationException();
                if (obj.Count != 1 || !pointer.StartsWith("#/", StringComparison.Ordinal) || !seen.Add(pointer) || seen.Count > 16)
                {
                    throw new InvalidOperationException();
                }

                node = root;
                foreach (var segment in pointer[2..].Split('/'))
                {
                    node = (node as JsonObject)?[segment.Replace("~1", "/").Replace("~0", "~")];
                }
                if (node is null)
                {
                    throw new InvalidOperationException();
                }
            }

            return node as JsonObject;
        }

        public IEnumerable<KeyValuePair<string, Parameter>> Parameters(JsonNode? node)
        {
            if (node is not JsonArray entries)
            {
                yield break;
            }

            foreach (var item in entries)
            {
                var parameter = Resolve(item) ?? throw new InvalidOperationException();
                var name = parameter["name"]?.GetValue<string>() ?? throw new InvalidOperationException();
                var place = parameter["in"]?.GetValue<string>() ?? throw new InvalidOperationException();
                if (name.Length > 256 || place.Length > 32)
                {
                    throw new InvalidOperationException();
                }
                yield return new KeyValuePair<string, Parameter>($"parameter:{place}:{name}",
                    new Parameter(place == "path" || parameter["required"]?.GetValue<bool>() == true,
                        parameter["schema"] is { } schema ? ReadSchema(schema, 0) : null));
            }
        }

        public Dictionary<string, Schema> Media(JsonNode? node) => node is JsonObject media
            ? media.ToDictionary(pair => pair.Key, pair => pair.Value?["schema"] is { } schema
                ? ReadSchema(schema, 0) : Empty(false), StringComparer.Ordinal)
            : new Dictionary<string, Schema>(StringComparer.Ordinal);

        private Schema ReadSchema(JsonNode node, int depth)
        {
            token.ThrowIfCancellationRequested();
            if (depth > 12 || --remaining < 0)
            {
                return Empty(true);
            }

            JsonObject? schema;
            try
            {
                schema = Resolve(node);
            }
            catch (InvalidOperationException)
            {
                return Empty(true);
            }

            if (schema is null || schema.ContainsKey("allOf") || schema.ContainsKey("anyOf") ||
                schema.ContainsKey("oneOf") || schema.ContainsKey("not") ||
                schema["properties"] is JsonObject longNames && longNames.Any(pair => pair.Key.Length > 256))
            {
                return Empty(true);
            }

            var properties = (schema["properties"] as JsonObject ?? new JsonObject()).ToDictionary(pair => pair.Key,
                pair => pair.Value is { } value ? ReadSchema(value, depth + 1) : Empty(true), StringComparer.Ordinal);
            return new Schema(schema["type"]?.GetValue<string>(), schema["nullable"]?.GetValue<bool>() == true,
                (schema["enum"] as JsonArray)?.Select(value => value?.ToJsonString() ?? "null").Distinct().ToArray() ?? [],
                (schema["required"] as JsonArray)?.Select(value => value?.GetValue<string>() ?? throw new InvalidOperationException())
                    .ToHashSet(StringComparer.Ordinal) ?? [], properties,
                schema["items"] is { } items ? ReadSchema(items, depth + 1) : null,
                string.Join("|", new[] { "format", "minimum", "maximum", "exclusiveMinimum", "exclusiveMaximum",
                    "minLength", "maxLength", "minItems", "maxItems", "pattern", "additionalProperties" }
                    .Select(key => schema[key]?.ToJsonString() ?? "")), false);
        }

        private static Schema Empty(bool unsupported) =>
            new(null, false, [], [], new Dictionary<string, Schema>(StringComparer.Ordinal), null, "", unsupported);
    }
}
