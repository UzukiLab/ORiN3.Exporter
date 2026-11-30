using System.Text.Json;
using System.Text.Json.Nodes;
using Azemichi.ORiN3.Exporter.Core.Metrics;
using Azemichi.ORiN3.Exporter.Core.Values;

namespace Azemichi.ORiN3.Exporter.Core.Configuration;

/// <summary>
/// Reads the JSON configuration (comments and trailing commas allowed), resolves <c>{"fromFile": "…"}</c> option values
/// relative to the configuration file, and checks everything at once: <see cref="ConfigException"/> lists all problems.
/// </summary>
public static class ConfigLoader
{
    public static readonly TimeSpan MinimumWriteInterval = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan MinimumReadInterval = TimeSpan.FromSeconds(1);

    private static readonly JsonDocumentOptions DocOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static ExporterConfig Load(string path)
    {
        var full = Path.GetFullPath(path);
        return Parse(File.ReadAllText(full), Path.GetDirectoryName(full)!);
    }

    public static ExporterConfig Parse(string json, string baseDirectory)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json, documentOptions: DocOptions);
        }
        catch (JsonException ex)
        {
            throw new ConfigException([$"(file): not valid JSON: {ex.Message}"]);
        }
        var r = new Reader(baseDirectory);
        var cfg = r.Root(root as JsonObject ?? new JsonObject());
        if (r.Errors.Count > 0) throw new ConfigException(r.Errors);
        return cfg;
    }

    private sealed class Reader(string baseDirectory)
    {
        public List<string> Errors { get; } = [];

        private void Error(string path, string message) => Errors.Add($"{path}: {message}");

        public ExporterConfig Root(JsonObject o)
        {
            var remote = Str(o, "remoteEngine", "$") ?? "http://127.0.0.1:7103";
            if (!Uri.TryCreate(remote, UriKind.Absolute, out var remoteUri)) Error("remoteEngine", $"not an absolute URI: '{remote}'");
            var listen = Str(o, "listen", "$") ?? "http://0.0.0.0:9464";
            var stale = Dur(o, "staleAfter", "staleAfter", TimeSpan.FromMinutes(15), TimeSpan.FromSeconds(1));
            var providers = new List<ProviderConfig>();
            var arr = Arr(o, "providers", "providers");
            if (arr.Count == 0) Error("providers", "at least one provider is required");
            var names = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < arr.Count; i++)
            {
                var p = $"providers[{i}]";
                var po = arr[i] as JsonObject ?? new JsonObject();
                var name = Required(po, "name", p);
                if (name is not null && !names.Add(name)) Error($"{p}.name", $"'{name}' is used twice");
                var idText = Required(po, "id", p);
                var id = Guid.Empty;
                if (idText is not null && !Guid.TryParse(idText, out id)) Error($"{p}.id", $"not a GUID: '{idText}'");
                var version = Required(po, "version", p);
                var objects = Objects(Arr(po, "objects", $"{p}.objects"), $"{p}.objects");
                if (objects.Count == 0) Error($"{p}.objects", "at least one object is required");
                providers.Add(new ProviderConfig(name ?? "", id, version ?? "", objects));
            }
            return new ExporterConfig(remoteUri ?? new Uri("http://127.0.0.1:7103"), listen, stale, providers);
        }

        private List<ObjectConfig> Objects(JsonArray arr, string path)
        {
            var list = new List<ObjectConfig>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < arr.Count; i++)
            {
                var p = $"{path}[{i}]";
                var o = arr[i] as JsonObject ?? new JsonObject();
                var controller = Required(o, "controller", p);
                if (controller is not null && !names.Add(controller)) Error($"{p}.controller", $"'{controller}' is used twice under the same parent");
                var type = Required(o, "type", p);
                var option = Option(o, p);
                var connect = o["connect"] is JsonValue c && c.GetValueKind() == JsonValueKind.True;
                var labels = LabelMap(o, p);
                var children = Objects(Arr(o, "children", $"{p}.children"), $"{p}.children");
                var variables = Variables(Arr(o, "variables", $"{p}.variables"), $"{p}.variables");
                var events = Events(Arr(o, "events", $"{p}.events"), $"{p}.events");
                var writes = Writes(Arr(o, "writes", $"{p}.writes"), $"{p}.writes");
                list.Add(new ObjectConfig(controller ?? "", type ?? "", option, connect, labels, children, variables, events, writes));
            }
            return list;
        }

        private List<VariableConfig> Variables(JsonArray arr, string path)
        {
            var list = new List<VariableConfig>();
            for (var i = 0; i < arr.Count; i++)
            {
                var p = $"{path}[{i}]";
                var o = arr[i] as JsonObject ?? new JsonObject();
                var name = Required(o, "name", p);
                var type = Required(o, "type", p);
                var option = Option(o, p);
                var every = Dur(o, "every", $"{p}.every", TimeSpan.FromSeconds(30), MinimumReadInterval);
                var metric = Str(o, "metric", p);
                var mappings = Mappings(Arr(o, "metrics", $"{p}.metrics"), $"{p}.metrics", needPath: false);
                if (metric is null && mappings.Count == 0) Error($"{p}.metric", "give 'metric' or 'metrics'");
                if (metric is not null) MetricName(metric, $"{p}.metric");
                var convert = Convert(o, p);
                var valueType = Str(o, "valueType", p) ?? VariableValueTypes.Object;
                if (!VariableValueTypes.All.Contains(valueType))
                    Error($"{p}.valueType", $"must be one of {string.Join(", ", VariableValueTypes.All)}");
                list.Add(new VariableConfig(name ?? "", type ?? "", option, every, metric, Str(o, "help", p), convert, LabelMap(o, p), mappings, valueType));
            }
            return list;
        }

        private List<EventConfig> Events(JsonArray arr, string path)
        {
            var list = new List<EventConfig>();
            for (var i = 0; i < arr.Count; i++)
            {
                var p = $"{path}[{i}]";
                var o = arr[i] as JsonObject ?? new JsonObject();
                var name = Required(o, "name", p);
                var type = Required(o, "type", p);
                var option = Option(o, p);
                var po = o["payload"] as JsonObject ?? new JsonObject();
                var format = Str(po, "format", $"{p}.payload") ?? "value";
                if (format is not ("value" or "json")) Error($"{p}.payload.format", $"'{format}' is not 'value' or 'json'");
                var field = Str(po, "field", $"{p}.payload");
                if (format == "json" && field is null) Error($"{p}.payload.field", "the notification item holding the JSON text is required for format 'json'");
                var merge = po["merge"] is JsonValue m && m.GetValueKind() == JsonValueKind.True;
                var mappings = Mappings(Arr(o, "metrics", $"{p}.metrics"), $"{p}.metrics", needPath: format == "json");
                if (mappings.Count == 0) Error($"{p}.metrics", "at least one metric is required");
                list.Add(new EventConfig(name ?? "", type ?? "", option, new PayloadConfig(field, format, merge), mappings));
            }
            return list;
        }

        private List<WriteConfig> Writes(JsonArray arr, string path)
        {
            var list = new List<WriteConfig>();
            for (var i = 0; i < arr.Count; i++)
            {
                var p = $"{path}[{i}]";
                var o = arr[i] as JsonObject ?? new JsonObject();
                var name = Required(o, "name", p);
                var type = Required(o, "type", p);
                var option = Option(o, p);
                var message = Required(o, "message", p);
                var every = Dur(o, "every", $"{p}.every", TimeSpan.FromMinutes(10), MinimumWriteInterval);
                list.Add(new WriteConfig(name ?? "", type ?? "", option, message ?? "", every));
            }
            return list;
        }

        private List<MetricMappingConfig> Mappings(JsonArray arr, string path, bool needPath)
        {
            var list = new List<MetricMappingConfig>();
            for (var i = 0; i < arr.Count; i++)
            {
                var p = $"{path}[{i}]";
                var o = arr[i] as JsonObject ?? new JsonObject();
                var metric = Required(o, "metric", p);
                if (metric is not null) MetricName(metric, $"{p}.metric");
                var jsonPath = Str(o, "path", p);
                if (jsonPath is null && needPath) Error($"{p}.path", "a JSON path is required for format 'json'");
                if (jsonPath is not null)
                {
                    try { JsonPath.Compile(jsonPath); }
                    catch (FormatException ex) { Error($"{p}.path", ex.Message); }
                }
                list.Add(new MetricMappingConfig(metric ?? "", jsonPath, Str(o, "field", p), Str(o, "help", p), Convert(o, p), LabelMap(o, p)));
            }
            return list;
        }

        private ConvertConfig? Convert(JsonObject parent, string path)
        {
            if (parent["convert"] is not JsonObject o) return null;
            var p = $"{path}.convert";
            var regex = Str(o, "regex", p);
            if (regex is not null)
            {
                try { _ = new ValueConverter(regex, null, 1, null); }
                catch (FormatException ex) { Error($"{p}.regex", ex.Message); }
            }
            List<string>? states = null;
            if (o["stateSet"] is JsonArray sa)
            {
                states = sa.Select(s => s?.ToString() ?? "").ToList();
                if (states.Count == 0) Error($"{p}.stateSet", "list at least one state");
                if (states.Distinct(StringComparer.Ordinal).Count() != states.Count) Error($"{p}.stateSet", "a state is listed twice");
            }
            var multiply = 1.0;
            if (o["multiply"] is JsonValue mv)
            {
                if (!mv.TryGetValue(out multiply) || multiply == 0 || !double.IsFinite(multiply)) Error($"{p}.multiply", "must be a non-zero number");
            }
            return new ConvertConfig(regex, states, multiply, Str(o, "equals", p));
        }

        private JsonObject Option(JsonObject parent, string path)
        {
            if (parent["option"] is not JsonObject o)
            {
                Error($"{path}.option", "an option object with \"@Version\" is required");
                return new JsonObject();
            }
            var copy = (JsonObject)o.DeepClone();
            if (!copy.ContainsKey("@Version")) Error($"{path}.option", "\"@Version\" is required (ORiN3 checks it against the provider)");
            foreach (var key in copy.Select(kv => kv.Key).ToList())
            {
                if (copy[key] is JsonObject ref1 && ref1.Count == 1 && ref1["fromFile"] is JsonValue f && f.TryGetValue<string>(out var file))
                {
                    var full = Path.IsPathRooted(file) ? file : Path.Combine(baseDirectory, file);
                    if (File.Exists(full)) copy[key] = File.ReadAllText(full).Trim();
                    else Error($"{path}.option.{key}", $"file not found: {file}");
                }
            }
            return copy;
        }

        private Dictionary<string, string> LabelMap(JsonObject parent, string path)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            if (parent["labels"] is not JsonObject o) return map;
            foreach (var (k, v) in o)
            {
                try { Labels.Of((k, "")); }
                catch (ArgumentException) { Error($"{path}.labels.{k}", "invalid label name"); continue; }
                map[k] = v?.ToString() ?? "";
            }
            return map;
        }

        private void MetricName(string name, string path)
        {
            if (!MetricRegistry.IsValidName(name)) Error(path, $"invalid metric name '{name}'");
        }

        private TimeSpan Dur(JsonObject o, string key, string path, TimeSpan fallback, TimeSpan minimum)
        {
            var text = Str(o, key, path);
            if (text is null) return fallback;
            try
            {
                var d = Duration.Parse(text);
                if (d < minimum) Error(path, $"must be at least {minimum}");
                return d;
            }
            catch (FormatException ex)
            {
                Error(path, ex.Message);
                return fallback;
            }
        }

        private static JsonArray Arr(JsonObject o, string key, string _) => o[key] as JsonArray ?? [];

        private static string? Str(JsonObject o, string key, string _)
        {
            var v = o[key];
            if (v is null) return null;
            if (v is JsonValue jv && jv.TryGetValue<string>(out var s)) return s;
            return v.ToJsonString();
        }

        private string? Required(JsonObject o, string key, string path)
        {
            var s = Str(o, key, path);
            if (string.IsNullOrWhiteSpace(s))
            {
                Error($"{path}.{key}", "is required");
                return null;
            }
            return s;
        }
    }
}
