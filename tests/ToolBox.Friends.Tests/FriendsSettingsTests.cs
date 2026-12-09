using System.Text.Json;
using ToolBox.Friends;

namespace ToolBox.Friends.Tests;

public sealed class FriendsSettingsTests
{
    private static Dictionary<string, JsonElement> S(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

    [Fact]
    public void Empty_settings_are_valid_and_give_the_defaults()
    {
        Assert.Empty(FriendsSettings.Validate(S("{}")));
        Assert.Equal(FriendsSettings.Defaults, FriendsSettings.From(S("{}")));
        Assert.Equal("llama-3b", FriendsSettings.Defaults.DefaultModelId);
    }

    [Theory]
    [InlineData("http://localhost:11434")]
    [InlineData("http://127.0.0.1:11434")]
    [InlineData("http://[::1]:11434")]
    [InlineData("http://host.docker.internal:11434")]
    public void Local_urls_are_accepted(string url) =>
        Assert.Empty(FriendsSettings.Validate(S($$"""{"ollamaUrl":"{{url}}"}""")));

    [Theory]
    [InlineData("ftp://localhost:11434")]
    [InlineData("localhost:11434")]
    [InlineData("not a url")]
    [InlineData("http://user:pw@localhost:11434")]
    [InlineData("http://192.168.1.20:11434")]
    [InlineData("http://my-mac.local:11434")]
    public void Bad_or_remote_urls_are_rejected_without_allowRemoteOllama(string url)
    {
        var errors = FriendsSettings.Validate(S($$"""{"ollamaUrl":"{{url}}"}"""));
        Assert.Contains(errors, e => e.Key == "ollamaUrl");
    }

    [Fact]
    public void A_lan_url_is_accepted_with_allowRemoteOllama_and_the_message_names_the_fix_without_it()
    {
        Assert.Empty(FriendsSettings.Validate(S("""{"ollamaUrl":"http://192.168.1.20:11434","allowRemoteOllama":true}""")));
        var errors = FriendsSettings.Validate(S("""{"ollamaUrl":"http://192.168.1.20:11434"}"""));
        Assert.Contains("allowRemoteOllama", Assert.Single(errors).Message);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(601)]
    public void Timeout_outside_the_range_is_rejected(int n) =>
        Assert.Contains(FriendsSettings.Validate(S($$"""{"requestTimeoutSeconds":{{n}}}""")), e => e.Key == "requestTimeoutSeconds");

    [Theory]
    [InlineData(5)]
    [InlineData(600)]
    public void Timeout_at_the_edges_is_accepted(int n) =>
        Assert.Empty(FriendsSettings.Validate(S($$"""{"requestTimeoutSeconds":{{n}}}""")));

    [Theory]
    [InlineData("llama3.2-3b")]
    [InlineData("Llama")]
    [InlineData("")]
    public void Model_id_shape_is_enforced(string id) =>
        Assert.Contains(FriendsSettings.Validate(S($$"""{"defaultModelId":"{{id}}"}""")), e => e.Key == "defaultModelId");

    [Fact]
    public void Unknown_keys_and_wrong_types_are_errors_and_never_throw()
    {
        var errors = FriendsSettings.Validate(S("""{"keepAlive":"10m","ollamaUrl":5,"allowRemoteOllama":"yes","defaultModelId":1,"requestTimeoutSeconds":"x"}"""));
        Assert.Equal(5, errors.Count);
    }

    [Fact]
    public void From_never_throws_clamps_and_falls_back_to_defaults()
    {
        var s = FriendsSettings.From(S("""{"ollamaUrl":5,"allowRemoteOllama":"yes","defaultModelId":1,"requestTimeoutSeconds":99999}"""));
        Assert.Equal(FriendsSettings.DefaultUrl, s.OllamaUrl);
        Assert.False(s.AllowRemoteOllama);
        Assert.Equal(FriendsSettings.DefaultModel, s.DefaultModelId);
        Assert.Equal(600, s.RequestTimeoutSeconds);
        Assert.Equal(5, FriendsSettings.From(S("""{"requestTimeoutSeconds":1}""")).RequestTimeoutSeconds);
    }

    [Fact]
    public void From_ignores_a_remote_url_that_is_not_allowed()
    {
        Assert.Equal(FriendsSettings.DefaultUrl, FriendsSettings.From(S("""{"ollamaUrl":"http://192.168.1.20:11434"}""")).OllamaUrl);
        Assert.Equal("http://192.168.1.20:11434",
            FriendsSettings.From(S("""{"ollamaUrl":"http://192.168.1.20:11434","allowRemoteOllama":true}""")).OllamaUrl);
    }
}
