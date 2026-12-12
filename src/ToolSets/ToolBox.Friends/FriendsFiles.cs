using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ToolBox.Core.Toolsets;

namespace ToolBox.Friends;

/// <summary>Items plus plain-language warnings about files that were skipped. Reads never move or change anything.</summary>
public sealed record Listed<T>(IReadOnlyList<T> Items, IReadOnlyList<string> Warnings);

/// <summary>One item (null when missing or unreadable) plus warnings.</summary>
public sealed record Loaded<T>(T? Value, IReadOnlyList<string> Warnings) where T : class;

/// <summary>
/// File plumbing shared by the Friends stores, under <c>IToolsetStorage.DirectoryFor("friends")</c> (ADR-034).
/// Rules: the folder is created lazily by a write, reads never create or change anything; JSON writes go to a temp file
/// in the same folder and are moved over the target (atomic, like PaintPersistence); a file that fails to parse is
/// copied to <c>&lt;name&gt;.bad-&lt;UTC&gt;</c> before any write replaces it.
/// </summary>
public sealed class FriendsFiles(IToolsetStorage storage, TimeProvider? time = null)
{
    public const string ToolsetId = "friends";

    public TimeProvider Time { get; } = time ?? TimeProvider.System;

    public string Root => storage.DirectoryFor(ToolsetId);
    public string CharactersDir => Path.Combine(Root, "characters");
    public string ConversationsDir => Path.Combine(Root, "conversations");
    public string TemplatesDir => Path.Combine(Root, "templates");
    public string ModelsPath => Path.Combine(Root, "models.json");
    public string UserPath => Path.Combine(Root, "user.json");
    public string TemplatePath => Path.Combine(TemplatesDir, "default-system.txt");
    public string SeedMarkerPath => Path.Combine(Root, ".seeded");

    // Files are for people to open too: keep apostrophes and accents readable.
    private static readonly JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    public enum FileState { Missing, Ok, Bad }

    /// <summary>Reads and parses a JSON file without touching anything.</summary>
    public static FileState ReadJson(string path, out JsonNode? node, out string? error)
    {
        node = null;
        error = null;
        if (!File.Exists(path)) return FileState.Missing;
        try
        {
            node = JsonNode.Parse(File.ReadAllText(path, Utf8));
            if (node is null) { error = "the file is empty or null"; return FileState.Bad; }
            return FileState.Ok;
        }
        catch (JsonException ex) { error = "not valid JSON: " + ex.Message; return FileState.Bad; }
    }

    public static string ToPrettyJson(JsonNode node) => node.ToJsonString(Pretty);

    public void WriteJsonAtomic(string path, JsonNode node) => WriteTextAtomic(path, ToPrettyJson(node) + "\n");

    /// <summary>Temp file next to the target, then move over it. A crash leaves the old file or the new one, never half of either.</summary>
    public void WriteTextAtomic(string path, string text)
    {
        string temp = PrepareTemp(path);
        try
        {
            File.WriteAllText(temp, text, Utf8);
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    /// <summary>Writes only if the file does not exist. Returns false when it was already there (nothing is overwritten).</summary>
    public bool WriteNewOnly(string path, string text)
    {
        string temp = PrepareTemp(path);
        try
        {
            File.WriteAllText(temp, text, Utf8);
            try { File.Move(temp, path, overwrite: false); return true; }
            catch (IOException) when (File.Exists(path)) { return false; }
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static string PrepareTemp(string path)
    {
        string dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp");
    }

    /// <summary>Copies a file that failed to parse to <c>&lt;path&gt;.bad-&lt;UTC&gt;</c> so a write that replaces it loses nothing.</summary>
    public string Backup(string path)
    {
        string stamp = Time.GetUtcNow().UtcDateTime.ToString("yyyyMMdd'T'HHmmssfff'Z'");
        string target = path + ".bad-" + stamp;
        for (int n = 2; File.Exists(target); n++) target = path + ".bad-" + stamp + "-" + n;
        File.Copy(path, target);
        return target;
    }

    /// <summary>The id a file name stands for, or null when it isn't a valid id (such a file is skipped and reported).</summary>
    public static string? IdOf(string path, string extension)
    {
        string name = Path.GetFileName(path);
        if (!name.EndsWith(extension, StringComparison.Ordinal)) return null;
        string id = name[..^extension.Length];
        return FriendsIds.IsValid(id) ? id : null;
    }

    public static void RequireValidId(string? id, string what)
    {
        if (!FriendsIds.IsValid(id)) throw new ArgumentException($"the {what} must be 1 to 64 characters: lowercase letters, digits and '-'", nameof(id));
    }
}
