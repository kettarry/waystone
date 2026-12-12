using System.Text.Json;
using System.Text.Json.Nodes;

namespace Sidekick;

internal static class Store
{
    public static readonly string Root = AppContext.BaseDirectory;
    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Waystone");
    public static void ImportChecklist()
    {
        string old = Path.Combine(Folder, "..", "Poe2Sidekick", "state.json");
        if (Directory.Exists(Folder) || !File.Exists(old)) return;
        Directory.CreateDirectory(Folder);
        File.Copy(old, Path.Combine(Folder, "state.json"));
    }
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static readonly bool Demo = Environment.GetEnvironmentVariable("POE2_SIDEKICK_DEMO") == "1";
    public static readonly string Log = FindLog();
    public static readonly JsonNode Plan = Data("plan");
    private static readonly JsonNode Zones = Data("zones");
    private static JsonNode Data(string name) => JsonNode.Parse(File.ReadAllText(Path.Combine(Root, "data", name + ".json")))!;

    public static T? Load<T>(string name) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(Folder, name)), Json); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public static void Save(string name, object value)
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, name);
        string temp = path + $".{Environment.ProcessId}.tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(value, Json));
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    private sealed record Config(string? LogPath);
    private static string FindLog()
    {
        if (Environment.GetEnvironmentVariable("POE2_LOG") is { Length: > 0 } env) return env;
        if (Load<Config>(Path.Combine(Root, "config.json"))?.LogPath is { Length: > 0 } log) return log;
        string[] paths = [
            @"D:\Games\Steam\steamapps\common\Path of Exile 2\logs\Client.txt",
            @"C:\Program Files (x86)\Steam\steamapps\common\Path of Exile 2\logs\Client.txt",
            @"C:\Program Files (x86)\Grinding Gear Games\Path of Exile 2\logs\Client.txt",
            @"C:\Program Files\Grinding Gear Games\Path of Exile 2\logs\Client.txt"
        ];
        return paths.FirstOrDefault(File.Exists) ?? paths[0];
    }

    public static object Payload(Area area)
    {
        var info = area.Zone == null ? null : Zones[area.Zone] as JsonObject;
        return new { area.Zone, area.Code, area.Level, act = (int?)info?["a"] ?? area.Act,
            town = (bool?)info?["town"] ?? false, known = info != null, tips = info?["tips"] ?? new JsonArray(), logFile = Log };
    }
}
