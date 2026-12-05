namespace ToolBox.E2E.Tests;

// Deliberately no E2E trait: needs no Docker, so it runs in build-and-test.
public class VersionPadTests
{
    [Theory]
    [InlineData("2.0.0-alpha")]
    [InlineData("2.0.0.0")]
    [InlineData("2.0.0+abc123")]
    [InlineData("2.0.0-alpha+abc123")]
    [InlineData("2.0")]
    public void Equivalent_spellings_of_2_0_0_compare_equal(string raw) =>
        Assert.Equal(new Version(2, 0, 0, 0), VersionPad.Pad(raw));

    [Fact]
    public void Different_versions_stay_different() =>
        Assert.NotEqual(VersionPad.Pad("2.0.0-alpha"), VersionPad.Pad("1.2.0"));
}
