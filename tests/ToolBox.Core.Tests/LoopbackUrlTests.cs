using ToolBox.Core.Instance;

namespace ToolBox.Core.Tests;

/// <summary>Guards the ADR-027 check shared by every client: only the URL forms the Host writes are followed.</summary>
public sealed class LoopbackUrlTests
{
    [Theory]
    [InlineData("http://127.0.0.1:5000/mcp", true)]
    [InlineData("http://[::1]:5000", true)]
    [InlineData("http://127.0.0.1", false)]
    [InlineData("http://0.0.0.0:5000", false)]
    [InlineData("http://[::]:5000", false)]
    [InlineData("ftp://127.0.0.1:5000", false)]
    [InlineData("http://localhost:5000", false)]
    [InlineData("http://user:pw@127.0.0.1:5000", false)]
    [InlineData("", false)]
    public void Accepts_only_the_forms_the_Host_writes(string url, bool expected) =>
        Assert.Equal(expected, LoopbackUrl.TryParse(url, out _));
}
