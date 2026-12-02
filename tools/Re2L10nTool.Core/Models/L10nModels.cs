using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Re2L10nTool.Models;

public static class L10nJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true,
    };

    public static T? Read<T>(string path) where T : class
    {
        if (!File.Exists(path)) return null;
        return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options);
    }

    public static void Write<T>(string path, T value)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllText(path, JsonSerializer.Serialize(value, Options) + "\n", new System.Text.UTF8Encoding(false));
    }
}

// --- TXR ---
public sealed class TxrFileJson
{
    [JsonPropertyName("file")] public string File { get; set; } = "";
    [JsonPropertyName("entries")] public List<TxrEntryJson> Entries { get; set; } = [];
}

public sealed class TxrEntryJson
{
    [JsonPropertyName("id")] public int Id { get; set; }
    [JsonPropertyName("section")] public string Section { get; set; } = "";
    [JsonPropertyName("subId")] public int SubId { get; set; }
    [JsonPropertyName("en")] public string En { get; set; } = "";
    [JsonPropertyName("zh")] public string Zh { get; set; } = "";
}

// --- HELP ---
public sealed class HelpFileJson
{
    [JsonPropertyName("file")] public string File { get; set; } = "";
    [JsonPropertyName("entries")] public List<HelpEntryJson> Entries { get; set; } = [];
}

public sealed class HelpEntryJson
{
    [JsonPropertyName("code")] public string Code { get; set; } = "";
    [JsonPropertyName("enTitle")] public string EnTitle { get; set; } = "";
    [JsonPropertyName("zhTitle")] public string ZhTitle { get; set; } = "";
    [JsonPropertyName("enDesc")] public string EnDesc { get; set; } = "";
    [JsonPropertyName("zhDesc")] public string ZhDesc { get; set; } = "";
}

// --- TUTORIAL ---
public sealed class TutorialFileJson
{
    [JsonPropertyName("file")] public string File { get; set; } = "";
    [JsonPropertyName("entries")] public List<TutorialEntryJson> Entries { get; set; } = [];
}

public sealed class TutorialEntryJson
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("tag")] public string Tag { get; set; } = "";
    [JsonPropertyName("en")] public string En { get; set; } = "";
    [JsonPropertyName("zh")] public string Zh { get; set; } = "";
}

// --- OPINION ---
public sealed class OpinionFileJson
{
    [JsonPropertyName("file")] public string File { get; set; } = "";
    [JsonPropertyName("maxBytes")] public int MaxBytes { get; set; } = 150;
    [JsonPropertyName("entries")] public List<OpinionEntryJson> Entries { get; set; } = [];
}

public sealed class OpinionEntryJson
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("level")] public int Level { get; set; }
    [JsonPropertyName("maxBytes")] public int MaxBytes { get; set; } = 150;
    [JsonPropertyName("en")] public string En { get; set; } = "";
    [JsonPropertyName("zh")] public string Zh { get; set; } = "";
}

// --- CREDITS ---
public sealed class CreditsFileJson
{
    [JsonPropertyName("file")] public string File { get; set; } = "";
    [JsonPropertyName("entries")] public List<CreditsEntryJson> Entries { get; set; } = [];
}

public sealed class CreditsEntryJson
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("en")] public string En { get; set; } = "";
    [JsonPropertyName("zh")] public string Zh { get; set; } = "";
}

// --- EXTRACTED_SCRIPT ---
public sealed class ExtractedScriptFileJson
{
    [JsonPropertyName("file")] public string File { get; set; } = "";
    [JsonPropertyName("maxBytes")] public int MaxBytes { get; set; } = 400;
    [JsonPropertyName("entries")] public List<DialogEntryJson> Entries { get; set; } = [];
    [JsonPropertyName("extraEntries")] public List<DialogEntryJson> ExtraEntries { get; set; } = [];
}

public sealed class DialogEntryJson
{
    [JsonPropertyName("idx")] public int Idx { get; set; }
    [JsonPropertyName("scripts")] public string Scripts { get; set; } = "";
    [JsonPropertyName("en")] public string En { get; set; } = "";
    [JsonPropertyName("zh")] public string Zh { get; set; } = "";

    [JsonPropertyName("keyHex")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? KeyHex { get; set; }
}

// --- STD.SET ---
public sealed class StdSetTableJson
{
    [JsonPropertyName("table")] public string Table { get; set; } = "";
    [JsonPropertyName("category")] public string Category { get; set; } = "";
    [JsonPropertyName("columns")] public Dictionary<string, StdSetColMetaJson> Columns { get; set; } = [];
    [JsonPropertyName("entries")] public List<StdSetEntryJson> Entries { get; set; } = [];
}

public sealed class StdSetColMetaJson
{
    [JsonPropertyName("maxBytes")] public int MaxBytes { get; set; }
}

public sealed class StdSetEntryJson
{
    [JsonPropertyName("row")] public int Row { get; set; }
    [JsonPropertyName("col")] public string Col { get; set; } = "";
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("maxBytes")] public int MaxBytes { get; set; }
    [JsonPropertyName("en")] public string En { get; set; } = "";
    [JsonPropertyName("zh")] public string Zh { get; set; } = "";
}
