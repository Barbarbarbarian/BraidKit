using System.Text.Json;

namespace BraidKit.Core.Core;

public static class BraidKitConfig
{
    private static readonly Lock _lock = new();
    private static Dictionary<string, long>? _merged;

    public const int DefaultMcpOutputMaxLength = 500 * 1024;
    public const int DefaultMcpMaxResults = 200;

    public static int McpOutputMaxLength =>
        GetInt32("mcp.outputMaxLength") ?? DefaultMcpOutputMaxLength;

    public static int McpMaxResults =>
        GetInt32("mcp.maxResults") ?? DefaultMcpMaxResults;

    private static int? GetInt32(string key)
    {
        EnsureLoaded();
        if (_merged!.TryGetValue(key, out var val) && val <= int.MaxValue && val >= int.MinValue)
            return (int)val;
        return null;
    }

    private static long? GetInt64(string key)
    {
        EnsureLoaded();
        if (_merged!.TryGetValue(key, out var val))
            return val;
        return null;
    }

    private static void EnsureLoaded()
    {
        if (_merged is not null) return;
        lock (_lock)
        {
            if (_merged is not null) return;
            _merged = LoadMerged();
        }
    }

    private static Dictionary<string, long> LoadMerged()
    {
        var result = new Dictionary<string, long>();
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        MergeFile(result, Path.Combine(home, ".braidkit", "config.json"));
        MergeFile(result, Path.Combine(Environment.CurrentDirectory, ".braidkit", "config.json"));
        return result;
    }

    private static void MergeFile(Dictionary<string, long> target, string path)
    {
        if (!File.Exists(path)) return;
        try
        {
            using var stream = File.OpenRead(path);
            using var doc = JsonDocument.Parse(stream);
            Flatten(target, doc.RootElement, "");
        }
        catch { }
    }

    private static void Flatten(Dictionary<string, long> target, JsonElement element, string prefix)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in element.EnumerateObject())
            {
                var key = string.IsNullOrEmpty(prefix) ? prop.Name : $"{prefix}.{prop.Name}";
                Flatten(target, prop.Value, key);
            }
        }
        else if (element.ValueKind == JsonValueKind.Number)
        {
            target[prefix] = element.GetInt64();
        }
    }

    public static void Reset() { lock (_lock) { _merged = null; } }
}
