using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ToolBox.Friends;

/// <summary>A card key that import ignored, as a path like <c>data.extensions.toolbox.toolAllowlist</c>, and why.</summary>
public sealed record DroppedField(string Path, string Reason);

public sealed record ImportResult(Character Character, IReadOnlyList<DroppedField> Dropped);

/// <summary>
/// Character Card V3 JSON to and from <see cref="Character"/> (https://github.com/kwaroran/character-card-spec-v3).
/// No disk. Fields we model are mapped; Tool_Box's own fields live under <c>data.extensions.toolbox</c>; everything else is
/// kept verbatim in <see cref="Character.Unknown"/> at the same place, so a card comes back with its values unchanged
/// (key order is not guaranteed; compare with <see cref="JsonNode.DeepEquals"/>).
/// </summary>
public static class CharacterCardMapper
{
    public const string Spec = "chara_card_v3";
    public const string SpecVersion = "3.0";
    public const string ToolboxKey = "toolbox";

    private const string Start = "<START>";

    // Keys we model under data; anything else under data stays in Unknown.
    private static readonly string[] ModeledData =
        ["name", "description", "personality", "scenario", "first_mes", "mes_example", "system_prompt", "post_history_instructions", "tags"];

    // The only keys import keeps under extensions.toolbox (presentation only). An allow-list, not a block-list:
    // a capability field invented later is dropped by default.
    // Every key under extensions.toolbox that Tool_Box itself writes from a Character field.
    private static readonly string[] ToolboxOwned = ["provenance", "trustedBy", "defaultModelId", "avatar", "voice"];

    private static readonly string[] ImportAllowedToolbox = ["avatar", "voice"];

    /// <summary>Card to Character. <paramref name="id"/> comes from the file name (a card has no id). On failure: false and a plain error.</summary>
    public static bool TryFromCard(JsonNode? card, string id, out Character? character, out string? error) =>
        Read(card, id, forImport: false, out character, out _, out error);

    /// <summary>
    /// Import of a card from outside. Forces <see cref="Provenance.Imported"/> and no TrustedBy, keeps only avatar and voice
    /// under <c>extensions.toolbox</c>, and reports everything else it dropped there. NOTE: the card's prompt *text*
    /// (system_prompt, description, ...) is still untrusted and is NOT sanitized here; F4 handles that via Provenance.
    /// </summary>
    public static bool TryImport(JsonNode? card, string id, out ImportResult? result, out string? error)
    {
        bool ok = Read(card, id, forImport: true, out var c, out var dropped, out error);
        result = ok ? new ImportResult(c!, dropped) : null;
        return ok;
    }

    private static bool Read(JsonNode? card, string id, bool forImport, out Character? character, out List<DroppedField> dropped, out string? error)
    {
        character = null;
        dropped = [];
        error = null;

        if (!FriendsIds.IsValid(id)) { error = "the character id must be 1 to 64 characters: lowercase letters, digits and '-'"; return false; }
        if (card is not JsonObject root) { error = "a character card must be a JSON object"; return false; }
        if (root["spec"]?.GetValueKind() != JsonValueKind.String || root["spec"]!.GetValue<string>() != Spec)
        { error = $"not a Character Card V3 file: \"spec\" must be \"{Spec}\""; return false; }
        if (root["data"] is not JsonObject data) { error = "the card has no \"data\" object"; return false; }

        // Work on a copy: Unknown is what's left after we remove what we model.
        var unknownRoot = (JsonObject)root.DeepClone();
        unknownRoot.Remove("spec");
        var unknownData = (JsonObject)unknownRoot["data"]!;
        unknownRoot.Remove("data");

        if (!TryText(data, "name", required: true, out string name, out error)) return false;
        if (name.Trim().Length == 0) { error = "the card's \"name\" is empty"; return false; }
        if (!TryText(data, "description", false, out string description, out error)) return false;
        if (!TryText(data, "personality", false, out string personality, out error)) return false;
        if (!TryText(data, "scenario", false, out string scenario, out error)) return false;
        if (!TryText(data, "first_mes", false, out string greeting, out error)) return false;
        if (!TryText(data, "mes_example", false, out string mesExample, out error)) return false;
        if (!TryText(data, "system_prompt", false, out string system, out error)) return false;
        if (!TryText(data, "post_history_instructions", false, out string post, out error)) return false;

        var tags = new List<string>();
        if (data["tags"] is { } t)
        {
            if (t is not JsonArray arr || arr.Any(e => e?.GetValueKind() != JsonValueKind.String))
            { error = "\"tags\" must be a list of text"; return false; }
            tags.AddRange(arr.Select(e => e!.GetValue<string>()));
        }

        foreach (string k in ModeledData) unknownData.Remove(k);

        // mes_example: parsed turns when the text survives a lossless round trip, otherwise the raw text stays in Unknown.
        var turns = ParseExamples(mesExample);
        if (turns is null) unknownData["mes_example"] = mesExample;
        turns ??= [];

        // Tool_Box's own fields.
        var provenance = Provenance.Authored;
        string? trustedBy = null, defaultModel = null;
        AvatarRef? avatar = null;
        VoiceRef? voice = null;

        if (unknownData["extensions"] is JsonObject ext && ext[ToolboxKey] is JsonObject tb)
        {
            if (forImport)
            {
                foreach (var (key, _) in tb.ToList())
                {
                    string path = $"data.extensions.{ToolboxKey}.{key}";
                    if (!ImportAllowedToolbox.Contains(key))
                    {
                        tb.Remove(key);
                        dropped.Add(new(path, key is "provenance" or "trustedBy"
                            ? "an imported card cannot set its own provenance or trust"
                            : "not on the import allow-list (only avatar and voice are kept)"));
                    }
                }
                avatar = TakeObject<AvatarRef>(tb, "avatar", dropped);
                voice = TakeObject<VoiceRef>(tb, "voice", dropped);
                provenance = Provenance.Imported;
            }
            else
            {
                if (tb.TryGetPropertyValue("provenance", out var pn))
                {
                    // Only the two names count. Enum.TryParse would also accept "1" or "7" (numbers), so match names by hand.
                    // Anything else makes the file "bad": the store skips and reports it rather than guess a provenance.
                    string? ps = pn is JsonValue pv && pv.TryGetValue(out string? s0) ? s0 : null;
                    string? match = ps is null ? null : Enum.GetNames<Provenance>().FirstOrDefault(n => n.Equals(ps, StringComparison.OrdinalIgnoreCase));
                    if (match is null)
                    { error = "\"provenance\" must be \"authored\" or \"imported\""; return false; }
                    provenance = Enum.Parse<Provenance>(match);
                    tb.Remove("provenance");
                }
                trustedBy = TakeString(tb, "trustedBy");
                defaultModel = TakeString(tb, "defaultModelId");
                if (defaultModel is not null && !FriendsIds.IsValid(defaultModel)) defaultModel = null;
                avatar = TakeObject<AvatarRef>(tb, "avatar", null);
                voice = TakeObject<VoiceRef>(tb, "voice", null);
            }
            // Whatever is left under toolbox (non-import) stays in Unknown; empty containers are tidied away.
            if (tb.Count == 0) ext.Remove(ToolboxKey);
            if (ext.Count == 0) unknownData.Remove("extensions");
        }
        else if (forImport) provenance = Provenance.Imported;

        if (unknownData.Count > 0) unknownRoot["data"] = unknownData;

        character = new Character(
            id, name, description, personality, scenario, greeting, turns,
            system.Length == 0 ? null : system, post.Length == 0 ? null : post,
            defaultModel, tags, provenance, trustedBy, avatar, voice,
            unknownRoot.Count == 0 ? null : unknownRoot);
        return true;
    }

    /// <summary>Character to card. When ExampleDialogue is non-empty its turns win and any raw mes_example kept in Unknown is dropped.</summary>
    public static JsonNode ToCard(Character c)
    {
        var root = c.Unknown is null ? new JsonObject() : (JsonObject)c.Unknown.DeepClone();
        root["spec"] = Spec;
        if (!root.ContainsKey("spec_version")) root["spec_version"] = SpecVersion;

        var data = root["data"] as JsonObject ?? new JsonObject();
        data["name"] = c.Name;
        data["description"] = c.Description;
        data["personality"] = c.Personality;
        data["scenario"] = c.Scenario;
        data["first_mes"] = c.Greeting;
        if (c.ExampleDialogue.Count > 0) data["mes_example"] = FormatExamples(c.ExampleDialogue);
        else if (!data.ContainsKey("mes_example")) data["mes_example"] = "";
        data["system_prompt"] = c.SystemTemplate ?? "";
        data["post_history_instructions"] = c.PostHistory ?? "";
        data["tags"] = new JsonArray(c.Tags.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray());

        var ext = data["extensions"] as JsonObject ?? new JsonObject();
        var tb = ext[ToolboxKey] as JsonObject ?? new JsonObject();
        // Unknown can never set a Tool_Box-owned field: drop them from the copy, then write the Character's own values below.
        foreach (string owned in ToolboxOwned) tb.Remove(owned);
        // Authored is the default and is left out; Imported is always written, so the mark survives a save and an export.
        if (c.Provenance == Provenance.Imported) tb["provenance"] = "imported";
        if (c.TrustedBy is not null) tb["trustedBy"] = c.TrustedBy;
        if (c.DefaultModelId is not null) tb["defaultModelId"] = c.DefaultModelId;
        if (c.Avatar is not null) tb["avatar"] = JsonSerializer.SerializeToNode(c.Avatar, FriendsJson.Options);
        if (c.Voice is not null) tb["voice"] = JsonSerializer.SerializeToNode(c.Voice, FriendsJson.Options);
        if (tb.Count > 0) ext[ToolboxKey] = tb;
        if (ext.Count > 0) data["extensions"] = ext;

        root["data"] = data;
        return root;
    }

    // ---- mes_example: "<START>" blocks of "{{user}}: ..." / "{{char}}: ..." lines ----

    /// <summary>Canonical text for a list of turns: one <c>&lt;START&gt;</c> block.</summary>
    internal static string FormatExamples(IReadOnlyList<Turn> turns)
    {
        if (turns.Count == 0) return "";
        var sb = new StringBuilder(Start);
        foreach (var t in turns)
            sb.Append('\n').Append(t.Role == "user" ? "{{user}}: " : "{{char}}: ").Append(t.Text);
        return sb.ToString();
    }

    /// <summary>Turns, or null if the text is not in the canonical shape (then the caller keeps it raw, never guessing).</summary>
    internal static List<Turn>? ParseExamples(string text)
    {
        if (text.Trim().Length == 0) return text.Length == 0 ? [] : null;
        var turns = new List<Turn>();
        string? role = null;
        var current = new StringBuilder();
        void Flush() { if (role is not null) turns.Add(new(role, current.ToString())); role = null; current.Clear(); }

        string[] lines = text.Replace("\r\n", "\n").Split('\n');
        if (lines[0] != Start) return null;
        foreach (string line in lines.Skip(1))
        {
            if (line.StartsWith("{{user}}: ", StringComparison.Ordinal)) { Flush(); role = "user"; current.Append(line["{{user}}: ".Length..]); }
            else if (line.StartsWith("{{char}}: ", StringComparison.Ordinal)) { Flush(); role = "assistant"; current.Append(line["{{char}}: ".Length..]); }
            else if (role is not null) current.Append('\n').Append(line);
            else return null;
        }
        Flush();
        // Lossless or nothing: if writing the turns back doesn't give the original text, don't pretend we understood it.
        return FormatExamples(turns) == text.Replace("\r\n", "\n") && !text.Contains('\r') ? turns : null;
    }

    private static bool TryText(JsonObject data, string key, bool required, out string value, out string? error)
    {
        value = "";
        error = null;
        if (!data.TryGetPropertyValue(key, out var n) || n is null)
        {
            if (!required) return true;
            error = $"the card has no \"{key}\"";
            return false;
        }
        if (n.GetValueKind() != JsonValueKind.String) { error = $"\"{key}\" must be text"; return false; }
        value = n.GetValue<string>();
        return true;
    }

    private static string? TakeString(JsonObject o, string key)
    {
        if (o[key] is JsonValue v && v.TryGetValue(out string? s)) { o.Remove(key); return s; }
        return null;
    }

    private static T? TakeObject<T>(JsonObject o, string key, List<DroppedField>? dropped) where T : class
    {
        if (!o.TryGetPropertyValue(key, out var n)) return null;
        o.Remove(key);
        if (n is JsonObject)
        {
            try { return n.Deserialize<T>(FriendsJson.Options); }
            catch (JsonException) { }
        }
        dropped?.Add(new($"data.extensions.{ToolboxKey}.{key}", "not a valid object"));
        return null;
    }
}
