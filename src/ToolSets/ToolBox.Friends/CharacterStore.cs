using System.Text.Json.Nodes;

namespace ToolBox.Friends;

public sealed record ImportOutcome(ImportResult? Result, string? Error)
{
    public bool Ok => Result is not null;
}

public interface ICharacterStore
{
    /// <summary>All readable characters. A file that won't parse is skipped and named in Warnings; nothing on disk changes.</summary>
    Task<Listed<Character>> ListAsync(CancellationToken ct = default);
    Task<Loaded<Character>> GetAsync(string id, CancellationToken ct = default);
    /// <summary>
    /// Create or edit. A new character is always Authored with no TrustedBy. An edit keeps the stored Provenance and
    /// TrustedBy (<see cref="Character.ApplyEdit"/>). Saving over a file that failed to parse copies it to .bad-&lt;UTC&gt; first.
    /// </summary>
    Task<Character> SaveAsync(Character character, CancellationToken ct = default);
    Task<bool> DeleteAsync(string id, CancellationToken ct = default);
    /// <summary>The untrusted path: id comes from the name (with -2, -3 on collision), nothing is overwritten.</summary>
    Task<ImportOutcome> ImportAsync(JsonNode? card, CancellationToken ct = default);
    /// <summary>The only way to change trust. Null clears it. Returns null when the character is missing or unreadable.</summary>
    Task<Character?> SetTrustedByAsync(string id, string? trustedBy, CancellationToken ct = default);
}

public sealed class CharacterStore(FriendsFiles files) : ICharacterStore
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    private string PathOf(string id) => Path.Combine(files.CharactersDir, id + ".json");

    public Task<Listed<Character>> ListAsync(CancellationToken ct = default)
    {
        var items = new List<Character>();
        var warnings = new List<string>();
        if (Directory.Exists(files.CharactersDir))
        {
            foreach (string path in Directory.EnumerateFiles(files.CharactersDir, "*.json").Order(StringComparer.Ordinal))
            {
                ct.ThrowIfCancellationRequested();
                string file = Path.GetFileName(path);
                string? id = FriendsFiles.IdOf(path, ".json");
                if (id is null) { warnings.Add($"characters/{file}: the file name is not a valid id, skipped"); continue; }
                var c = Load(path, id, out string? problem);
                if (c is not null) items.Add(c);
                else if (problem is not null) warnings.Add($"characters/{file}: {problem}, skipped");
            }
        }
        return Task.FromResult(new Listed<Character>(items, warnings));
    }

    public Task<Loaded<Character>> GetAsync(string id, CancellationToken ct = default)
    {
        FriendsFiles.RequireValidId(id, "character id");
        var c = Load(PathOf(id), id, out string? problem);
        return Task.FromResult(new Loaded<Character>(c, problem is null ? [] : [$"characters/{id}.json: {problem}"]));
    }

    // null + null problem = missing; null + problem = bad.
    private static Character? Load(string path, string id, out string? problem)
    {
        problem = null;
        var state = FriendsFiles.ReadJson(path, out var node, out string? error);
        if (state == FriendsFiles.FileState.Missing) return null;
        if (state == FriendsFiles.FileState.Bad) { problem = error; return null; }
        if (!CharacterCardMapper.TryFromCard(node, id, out var c, out string? mapError)) { problem = mapError; return null; }
        return c;
    }

    public async Task<Character> SaveAsync(Character character, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(character);
        FriendsFiles.RequireValidId(character.Id, "character id");
        if (string.IsNullOrWhiteSpace(character.Name)) throw new ArgumentException("a character needs a name", nameof(character));

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            string path = PathOf(character.Id);
            var existing = Load(path, character.Id, out string? problem);
            Character toWrite;
            if (existing is not null) toWrite = Character.ApplyEdit(existing, character);
            else
            {
                if (problem is not null) files.Backup(path);
                toWrite = character with { Provenance = Provenance.Authored, TrustedBy = null };
            }
            files.WriteJsonAtomic(path, CharacterCardMapper.ToCard(toWrite));
            return toWrite;
        }
        finally { _gate.Release(); }
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken ct = default)
    {
        FriendsFiles.RequireValidId(id, "character id");
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            string path = PathOf(id);
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }
        finally { _gate.Release(); }
    }

    public async Task<ImportOutcome> ImportAsync(JsonNode? card, CancellationToken ct = default)
    {
        string? name = card?["data"]?["name"] is JsonValue v && v.TryGetValue(out string? s) ? s : null;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            string id = FriendsIds.MakeUnique(FriendsIds.Slug(name), candidate => File.Exists(PathOf(candidate)));
            if (!CharacterCardMapper.TryImport(card, id, out var result, out string? error)) return new(null, error);
            files.WriteJsonAtomic(PathOf(id), CharacterCardMapper.ToCard(result!.Character));
            return new(result, null);
        }
        finally { _gate.Release(); }
    }

    public async Task<Character?> SetTrustedByAsync(string id, string? trustedBy, CancellationToken ct = default)
    {
        FriendsFiles.RequireValidId(id, "character id");
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            string path = PathOf(id);
            var existing = Load(path, id, out _);
            if (existing is null) return null;
            var updated = existing with { TrustedBy = string.IsNullOrWhiteSpace(trustedBy) ? null : trustedBy };
            files.WriteJsonAtomic(path, CharacterCardMapper.ToCard(updated));
            return updated;
        }
        finally { _gate.Release(); }
    }
}
