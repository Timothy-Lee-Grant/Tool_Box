using System.Text.Json.Nodes;

namespace ToolBox.Friends.Tests;

public sealed class SeedingTests
{
    private static async Task Seed(TempStorage t) => await new FriendsSeeder(t.Files()).EnsureSeededAsync();

    [Fact]
    public async Task First_start_writes_two_characters_three_profiles_the_template_and_the_marker()
    {
        using var t = new TempStorage();
        await Seed(t);

        var chars = await new CharacterStore(t.Files()).ListAsync();
        Assert.Equal(["ferris", "juniper"], chars.Items.Select(c => c.Id));
        Assert.Empty(chars.Warnings);
        Assert.Equal(["llama-3b", "qwen-4b", "gemma-4b"], (await new ModelProfileStore(t.Files()).ListAsync()).Items.Select(m => m.Id));
        Assert.True(File.Exists(Path.Combine(t.Friends, "templates", "default-system.txt")));
        Assert.Equal("1", File.ReadAllText(Path.Combine(t.Friends, ".seeded")));
        Assert.Empty(Directory.EnumerateFiles(t.Friends, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task A_deleted_sample_does_not_come_back()
    {
        using var t = new TempStorage();
        await Seed(t);
        await new CharacterStore(t.Files()).DeleteAsync("juniper");
        await new ModelProfileStore(t.Files()).DeleteAsync("gemma-4b");

        await Seed(t);   // a fresh seeder, like a restart

        Assert.DoesNotContain(await IdsAsync(t), id => id == "juniper");
        Assert.DoesNotContain((await new ModelProfileStore(t.Files()).ListAsync()).Items, m => m.Id == "gemma-4b");
    }

    private static async Task<string[]> IdsAsync(TempStorage t) =>
        (await new CharacterStore(t.Files()).ListAsync()).Items.Select(c => c.Id).ToArray();

    [Fact]
    public async Task Without_the_marker_seeding_runs_again_but_never_overwrites_an_edited_file()
    {
        using var t = new TempStorage();
        await Seed(t);
        string path = Path.Combine(t.Friends, "characters", "juniper.json");
        File.WriteAllText(path, File.ReadAllText(path).Replace("Hey, you.", "EDITED GREETING"));
        string template = Path.Combine(t.Friends, "templates", "default-system.txt");
        File.WriteAllText(template, "my own template");
        File.Delete(Path.Combine(t.Friends, "characters", "ferris.json"));
        File.Delete(Path.Combine(t.Friends, ".seeded"));

        await Seed(t);

        Assert.Contains("EDITED GREETING", File.ReadAllText(path));
        Assert.Equal("my own template", File.ReadAllText(template));
        Assert.True(File.Exists(Path.Combine(t.Friends, "characters", "ferris.json")));
        Assert.True(File.Exists(Path.Combine(t.Friends, ".seeded")));
    }

    [Fact]
    public async Task Seeding_twice_changes_nothing()
    {
        using var t = new TempStorage();
        await Seed(t);
        var before = t.Snapshot();
        await Seed(t);
        Assert.Equal(before, t.Snapshot());
    }

    [Fact]
    public void Both_seed_characters_are_original_valid_and_round_trip_through_the_mapper()
    {
        Assert.Equal(2, FriendsSeedData.Characters.Count);
        foreach (var c in FriendsSeedData.Characters)
        {
            Assert.True(FriendsIds.IsValid(c.Id));
            Assert.False(string.IsNullOrWhiteSpace(c.Name));
            Assert.Equal(Provenance.Authored, c.Provenance);
            JsonNode card = CharacterCardMapper.ToCard(c);
            Assert.True(CharacterCardMapper.TryFromCard(card, c.Id, out var back, out string? error), error);
            Assert.Equal(c.ExampleDialogue, back!.ExampleDialogue);
            Assert.True(JsonNode.DeepEquals(card, CharacterCardMapper.ToCard(back)));
        }
    }

    [Fact]
    public void Every_seeded_default_model_exists_in_the_seeded_profiles_and_so_does_the_settings_default()
    {
        var ids = FriendsSeedData.Profiles.Select(p => p.Id).ToHashSet();
        foreach (var c in FriendsSeedData.Characters.Where(c => c.DefaultModelId is not null))
            Assert.Contains(c.DefaultModelId!, ids);
        Assert.Contains(FriendsSettings.DefaultModel, ids);
    }

    [Fact]
    public void Seeded_profiles_match_the_decided_table()
    {
        var p = FriendsSeedData.Profiles.ToDictionary(x => x.Id);
        Assert.Equal(("llama3.2:3b", 8192, "10m", (bool?)null), (p["llama-3b"].Model, p["llama-3b"].Options.NumCtx, p["llama-3b"].KeepAlive, p["llama-3b"].Think));
        Assert.Equal(("qwen3.5:4b", 4096, "10m", (bool?)false), (p["qwen-4b"].Model, p["qwen-4b"].Options.NumCtx, p["qwen-4b"].KeepAlive, p["qwen-4b"].Think));
        Assert.Equal(("gemma3:4b", 4096, "10m", (bool?)null), (p["gemma-4b"].Model, p["gemma-4b"].Options.NumCtx, p["gemma-4b"].KeepAlive, p["gemma-4b"].Think));
        Assert.All(p.Values, m => Assert.True(m.Options.Temperature is null && m.Options.TopP is null && m.Options.RepeatPenalty is null));
        Assert.All(p.Values, m => Assert.Equal("ollama", m.Provider));
    }

    [Fact]
    public async Task The_shipped_template_carries_the_three_design_rules()
    {
        using var t = new TempStorage();
        await Seed(t);
        foreach (string text in new[] { FriendsSeedData.DefaultSystemTemplate, File.ReadAllText(Path.Combine(t.Friends, "templates", "default-system.txt")) })
        {
            // honest about being an AI (always on)
            Assert.Contains("sincerely asks whether you are a real person or an AI", text);
            Assert.Contains("answer truthfully", text);
            // no engagement mechanics
            Assert.Contains("You speak when spoken to", text);
            Assert.Contains("don't say you missed them", text);
            Assert.Contains("don't guilt them", text);
            // points outward
            Assert.Contains("Encourage {{user}}'s friendships, family and plans away from this chat", text);
            Assert.Contains("never suggest you are all they need", text);
        }
    }

    [Fact]
    public void Seed_data_has_no_per_character_honesty_switch()
    {
        string json = CharacterCardMapper.ToCard(FriendsSeedData.Characters[0]).ToJsonString();
        Assert.DoesNotContain("honestAboutBeingAI", json, StringComparison.OrdinalIgnoreCase);
    }
}
