using System.Text.Json;
using System.Text.Json.Nodes;

namespace ToolBox.Friends;

public interface IModelProfileStore
{
    Task<Listed<ModelProfile>> ListAsync(CancellationToken ct = default);
    Task<Loaded<ModelProfile>> GetAsync(string id, CancellationToken ct = default);
    /// <summary>Create or replace by id. A models.json that failed to parse is copied to .bad-&lt;UTC&gt; first.</summary>
    Task<ModelProfile> SaveAsync(ModelProfile profile, CancellationToken ct = default);
    Task<bool> DeleteAsync(string id, CancellationToken ct = default);
}

public interface IUserProfileStore
{
    /// <summary>The saved profile, or an empty one when there is none (or it is unreadable; then Warnings says so).</summary>
    Task<Loaded<UserProfile>> GetAsync(CancellationToken ct = default);
    Task<UserProfile> SaveAsync(UserProfile profile, CancellationToken ct = default);
}

/// <summary><c>models.json</c> = <c>{ "version": 1, "models": [ ... ] }</c>.</summary>
public sealed class ModelProfileStore(FriendsFiles files) : IModelProfileStore
{
    public const int Version = 1;
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>The JSON for a profile list, used by the store and by seeding.</summary>
    internal static JsonNode ToFile(IEnumerable<ModelProfile> models) => new JsonObject
    {
        ["version"] = Version,
        ["models"] = new JsonArray(models.Select(m => JsonSerializer.SerializeToNode(m, FriendsJson.Options)).ToArray()),
    };

    // Missing: Items empty, problem null. Bad: Items empty, problem set.
    private List<ModelProfile> Load(out string? problem)
    {
        problem = null;
        var state = FriendsFiles.ReadJson(files.ModelsPath, out var node, out string? error);
        if (state == FriendsFiles.FileState.Missing) return [];
        if (state == FriendsFiles.FileState.Bad) { problem = error; return []; }
        try
        {
            if (node is not JsonObject o || o["version"]?.GetValue<int>() != Version || o["models"] is not JsonArray arr)
            { problem = $"expected {{ \"version\": {Version}, \"models\": [...] }}"; return []; }
            var list = new List<ModelProfile>();
            foreach (var e in arr)
            {
                var p = e.Deserialize<ModelProfile>(FriendsJson.Options);
                if (p is null || !FriendsIds.IsValid(p.Id) || p.Options is null) { problem = "a model profile is malformed"; return []; }
                list.Add(p);
            }
            return list;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        { problem = "a model profile is malformed"; return []; }
    }

    public Task<Listed<ModelProfile>> ListAsync(CancellationToken ct = default)
    {
        var list = Load(out string? problem);
        return Task.FromResult(new Listed<ModelProfile>(list, problem is null ? [] : [$"models.json: {problem}, skipped"]));
    }

    public Task<Loaded<ModelProfile>> GetAsync(string id, CancellationToken ct = default)
    {
        FriendsFiles.RequireValidId(id, "model profile id");
        var list = Load(out string? problem);
        return Task.FromResult(new Loaded<ModelProfile>(list.FirstOrDefault(m => m.Id == id),
            problem is null ? [] : [$"models.json: {problem}"]));
    }

    public async Task<ModelProfile> SaveAsync(ModelProfile profile, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        FriendsFiles.RequireValidId(profile.Id, "model profile id");
        if (string.IsNullOrWhiteSpace(profile.Provider) || string.IsNullOrWhiteSpace(profile.Model))
            throw new ArgumentException("a model profile needs a provider and a model", nameof(profile));
        if (profile.Options is null || profile.Options.NumCtx <= 0)
            throw new ArgumentException("num_ctx must be a positive number", nameof(profile));

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var list = Load(out string? problem);
            if (problem is not null) files.Backup(files.ModelsPath);
            int i = list.FindIndex(m => m.Id == profile.Id);
            if (i >= 0) list[i] = profile; else list.Add(profile);
            files.WriteJsonAtomic(files.ModelsPath, ToFile(list));
            return profile;
        }
        finally { _gate.Release(); }
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken ct = default)
    {
        FriendsFiles.RequireValidId(id, "model profile id");
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var list = Load(out string? problem);
            // An unreadable file has nothing we can safely remove from; leave it for the user.
            if (problem is not null || list.RemoveAll(m => m.Id == id) == 0) return false;
            files.WriteJsonAtomic(files.ModelsPath, ToFile(list));
            return true;
        }
        finally { _gate.Release(); }
    }
}

public sealed class UserProfileStore(FriendsFiles files) : IUserProfileStore
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private static readonly UserProfile Empty = new("", "");

    private UserProfile? Load(out string? problem)
    {
        problem = null;
        var state = FriendsFiles.ReadJson(files.UserPath, out var node, out string? error);
        if (state == FriendsFiles.FileState.Missing) return null;
        if (state == FriendsFiles.FileState.Bad) { problem = error; return null; }
        try
        {
            var p = node.Deserialize<UserProfile>(FriendsJson.Options);
            if (p is not null && p.Name is not null && p.About is not null) return p;
        }
        catch (JsonException) { }
        problem = "not a user profile";
        return null;
    }

    public Task<Loaded<UserProfile>> GetAsync(CancellationToken ct = default)
    {
        var p = Load(out string? problem);
        return Task.FromResult(new Loaded<UserProfile>(p ?? Empty, problem is null ? [] : [$"user.json: {problem}"]));
    }

    public async Task<UserProfile> SaveAsync(UserProfile profile, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var clean = new UserProfile(profile.Name ?? "", profile.About ?? "");
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Load(out string? problem);
            if (problem is not null) files.Backup(files.UserPath);
            files.WriteJsonAtomic(files.UserPath, JsonSerializer.SerializeToNode(clean, FriendsJson.Options)!);
            return clean;
        }
        finally { _gate.Release(); }
    }
}
