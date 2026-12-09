namespace ToolBox.Friends.Tests;

public sealed class FriendsIdsTests
{
    [Theory]
    [InlineData("juniper")]
    [InlineData("llama-3b")]
    [InlineData("a")]
    public void Valid_ids(string id) => Assert.True(FriendsIds.IsValid(id));

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("Juniper")]
    [InlineData("a_b")]
    [InlineData("a b")]
    public void Invalid_ids(string? id) => Assert.False(FriendsIds.IsValid(id));

    [Fact]
    public void Length_limit_is_64()
    {
        Assert.True(FriendsIds.IsValid(new string('a', 64)));
        Assert.False(FriendsIds.IsValid(new string('a', 65)));
    }

    [Theory]
    [InlineData("Ferris the Engineer!", "ferris-the-engineer")]
    [InlineData("  --Mira--  ", "mira")]
    [InlineData("日本語", "character")]
    public void Slug_is_always_valid(string name, string expected)
    {
        Assert.Equal(expected, FriendsIds.Slug(name));
        Assert.True(FriendsIds.IsValid(FriendsIds.Slug(name)));
    }

    [Fact]
    public void Slug_of_a_very_long_name_is_cut_to_a_valid_id() =>
        Assert.True(FriendsIds.IsValid(FriendsIds.Slug(new string('x', 200))));

    [Fact]
    public void MakeUnique_appends_a_counter_and_stays_within_the_limit()
    {
        var taken = new HashSet<string> { "mira", "mira-2" };
        Assert.Equal("mira-3", FriendsIds.MakeUnique("mira", taken.Contains));
        Assert.Equal("fresh", FriendsIds.MakeUnique("fresh", taken.Contains));

        string longId = new('a', 64);
        string made = FriendsIds.MakeUnique(longId, s => s == longId);
        Assert.True(FriendsIds.IsValid(made));
        Assert.EndsWith("-2", made);
    }
}
