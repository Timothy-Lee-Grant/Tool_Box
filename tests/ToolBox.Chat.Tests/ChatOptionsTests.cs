namespace ToolBox.Chat.Tests;

public class ChatOptionsTests
{
    private static (bool Ok, ChatOptions O, string? Error) Parse(params string[] args)
    {
        bool ok = ChatOptions.TryParse(args, out var o, out var e);
        return (ok, o, e);
    }

    [Fact]
    public void No_arguments_is_all_null_so_the_picker_runs()
    {
        var (ok, o, _) = Parse();
        Assert.True(ok);
        Assert.Equal(new ChatOptions(null, null, null, false), o);
    }

    [Fact]
    public void Both_value_forms_work()
    {
        var (ok, o, _) = Parse("--character", "juniper", "--model=llama-3b");
        Assert.True(ok);
        Assert.Equal("juniper", o.Character);
        Assert.Equal("llama-3b", o.Model);
    }

    [Fact]
    public void Conversation_with_model_is_allowed()
    {
        var (ok, o, _) = Parse("--conversation", "abc123", "--model", "big");
        Assert.True(ok);
        Assert.Equal("abc123", o.Conversation);
        Assert.Equal("big", o.Model);
    }

    [Fact]
    public void Conversation_with_character_is_rejected_with_a_reason()
    {
        var (ok, _, error) = Parse("--conversation", "abc", "--character", "juniper");
        Assert.False(ok);
        Assert.Contains("belongs to one character", error);
    }

    [Theory]
    [InlineData("--character")]
    [InlineData("--character=")]
    public void A_missing_value_is_rejected(string arg)
    {
        var (ok, _, error) = Parse(arg);
        Assert.False(ok);
        Assert.Contains("needs a value", error);
    }

    [Fact]
    public void A_flag_followed_by_another_flag_has_no_value()
    {
        var (ok, _, error) = Parse("--character", "--model", "x");
        Assert.False(ok);
        Assert.Contains("needs a value", error);
    }

    [Fact]
    public void Unknown_duplicate_and_positional_arguments_are_rejected()
    {
        Assert.Contains("Unknown option", Parse("--nope", "x").Error);
        Assert.Contains("more than once", Parse("--model", "a", "--model", "b").Error);
        Assert.Contains("Unexpected argument", Parse("juniper").Error);
    }

    [Theory]
    [InlineData("Upper")]
    [InlineData("has space")]
    [InlineData("../etc")]
    public void Ids_that_fail_the_server_rule_are_rejected(string id)
    {
        var (ok, _, error) = Parse("--character=" + id);
        Assert.False(ok);
        Assert.Contains("not a valid id", error);
    }

    [Fact]
    public void An_id_of_64_is_fine_and_65_is_not()
    {
        Assert.True(ChatOptions.IsValidId(new string('a', 64)));
        Assert.False(ChatOptions.IsValidId(new string('a', 65)));
        Assert.False(ChatOptions.IsValidId(""));
        Assert.False(ChatOptions.IsValidId(null));
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    public void Help_is_recognised(string flag) => Assert.True(Parse(flag).O.Help);
}
