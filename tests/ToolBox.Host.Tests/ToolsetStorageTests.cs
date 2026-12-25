using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using ToolBox.Core.Toolsets;

namespace ToolBox.Host.Tests;

/// <summary>#166 step 1: toolset storage follows the desired-state path (ADR-034).</summary>
[Collection(VoxelViewerCollection.Name)]
public sealed class ToolsetStorageTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("toolbox-storage-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void DirectoryFor_IsSiblingFolderOfTheDesiredStateFile()
    {
        var storage = new HostToolsetStorage(Path.Combine(_dir, "desired-state.json"));

        Assert.Equal(Path.Combine(_dir, "paint") + Path.DirectorySeparatorChar, storage.DirectoryFor("paint"));
    }

    [Fact]
    public void DirectoryFor_DoesNotCreateTheDirectory()
    {
        var storage = new HostToolsetStorage(Path.Combine(_dir, "desired-state.json"));

        storage.DirectoryFor("paint");

        Assert.False(Directory.Exists(Path.Combine(_dir, "paint")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("../x")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("Paint")]
    [InlineData("-x")]
    [InlineData("a b")]
    public void DirectoryFor_RejectsIdsThatCouldEscape(string id)
    {
        var storage = new HostToolsetStorage(Path.Combine(_dir, "desired-state.json"));

        Assert.Throws<ArgumentException>(() => storage.DirectoryFor(id));
    }

    [Fact]
    public async Task HostStartedWithOverriddenDesiredPath_ResolvesStorageUnderThatDirectory()
    {
        string state = Path.Combine(_dir, "nested", "desired-state.json");
        var settings = new Dictionary<string, string?>
        {
            ["Desired:Path"] = state,
            ["Ports:Viewer:Port"] = "0",
            ["Ports:Admin:Port"] = "0",
            ["Admin:TokenPath"] = Path.Combine(_dir, "admin-token"),
        };
        var app = ToolBoxHttpApp.Build([], overrideUrl: "http://127.0.0.1:0", settings: settings);
        try
        {
            await app.StartAsync();
            var storage = app.Services.GetRequiredService<IToolsetStorage>();

            Assert.Equal(
                Path.Combine(_dir, "nested", "paint") + Path.DirectorySeparatorChar,
                storage.DirectoryFor("paint"));
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
