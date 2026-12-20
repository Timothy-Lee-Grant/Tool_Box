using ToolBox.Chat.Sse;

namespace ToolBox.Chat.Tests;

public class ErrorTextTests
{
    [Theory]
    [InlineData("toolset-off", "AI Friends is off")]
    [InlineData("unknown-conversation", "no longer exists")]
    [InlineData("unknown-character", "no character")]
    [InlineData("model-profile-missing", "model profile")]
    [InlineData("busy", "still generating")]
    [InlineData("empty-message", "Write something")]
    [InlineData("nothing-to-regenerate", "unanswered message")]
    [InlineData("payload-too-large", "64 KiB")]
    [InlineData("unauthorized", "rejected the admin token")]
    public void Each_known_problem_code_has_its_own_message(string code, string expected) =>
        Assert.Contains(expected, ErrorText.ForProblem(new ApiException(409, code, "title")));

    [Fact]
    public void An_unknown_problem_code_still_prints_code_and_title() =>
        Assert.Equal("The host refused the request (brand-new): Something.", ErrorText.ForProblem(new ApiException(400, "brand-new", "Something.")));

    [Fact]
    public void Only_three_problems_end_the_program()
    {
        Assert.Equal(ExitCodes.FriendsOff, ErrorText.ExitCodeFor("toolset-off"));
        Assert.Equal(ExitCodes.HostUnreachable, ErrorText.ExitCodeFor("unauthorized"));
        Assert.Equal(ExitCodes.HostUnreachable, ErrorText.ExitCodeFor("unexpected-response"));
        Assert.Null(ErrorText.ExitCodeFor("busy"));
    }

    [Fact]
    public void Model_not_pulled_puts_the_command_on_its_own_line()
    {
        var lines = ErrorText.ForStreamError("model-not-pulled", "Model llama3 is not installed. Run: ollama pull llama3");
        Assert.Equal(2, lines.Count);
        Assert.Equal("ollama pull llama3", lines[1].Trim());
    }

    [Fact]
    public void Model_error_says_the_message_was_kept_and_offers_retry()
    {
        var lines = ErrorText.ForStreamError("model-error", "boom");
        Assert.Contains("boom", lines[0]);
        Assert.Contains("/retry", lines[1]);
    }

    [Fact]
    public void Prompt_too_large_and_unknown_codes_are_readable()
    {
        Assert.Contains("/new", Assert.Single(ErrorText.ForStreamError("prompt-too-large", "x")));
        Assert.Equal("error (zzz): m", Assert.Single(ErrorText.ForStreamError("zzz", "m")));
    }
}
