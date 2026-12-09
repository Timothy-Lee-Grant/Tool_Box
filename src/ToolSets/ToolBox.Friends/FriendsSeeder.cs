namespace ToolBox.Friends;

/// <summary>
/// First-start seeding: two sample characters, three model profiles and the default system template, once per storage folder.
/// Every file is create-new only (nothing is ever overwritten), and the <c>.seeded</c> marker is written LAST: a crash in
/// between just seeds again next start and converges. With the marker present nothing is seeded, so a sample you
/// deleted stays deleted. Called by <see cref="FriendsLifecycle.StartAsync"/> only; reads never write (ADR-034).
/// </summary>
public sealed class FriendsSeeder(FriendsFiles files)
{
    public const string MarkerContent = "1";

    public Task EnsureSeededAsync(CancellationToken ct = default)
    {
        if (File.Exists(files.SeedMarkerPath)) return Task.CompletedTask;

        foreach (var c in FriendsSeedData.Characters)
        {
            ct.ThrowIfCancellationRequested();
            files.WriteNewOnly(Path.Combine(files.CharactersDir, c.Id + ".json"),
                FriendsFiles.ToPrettyJson(CharacterCardMapper.ToCard(c)) + "\n");
        }
        files.WriteNewOnly(files.ModelsPath, FriendsFiles.ToPrettyJson(ModelProfileStore.ToFile(FriendsSeedData.Profiles)) + "\n");
        files.WriteNewOnly(files.TemplatePath, FriendsSeedData.DefaultSystemTemplate + "\n");

        files.WriteTextAtomic(files.SeedMarkerPath, MarkerContent);   // last
        return Task.CompletedTask;
    }
}
