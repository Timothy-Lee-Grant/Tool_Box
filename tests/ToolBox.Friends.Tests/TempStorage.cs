using ToolBox.Core.Toolsets;

namespace ToolBox.Friends.Tests;

/// <summary>A throw-away storage root. The "friends" folder is NOT created, like the real thing (ADR-034).</summary>
public sealed class TempStorage : IToolsetStorage, IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("friends-tests-").FullName;

    public string DirectoryFor(string toolsetId) => Path.Combine(Root, toolsetId);

    public string Friends => DirectoryFor("friends");

    public void Dispose()
    {
        try { Directory.Delete(Root, recursive: true); } catch (IOException) { }
    }

    public sealed class Fixed(string path) : IToolsetStorage
    {
        public string DirectoryFor(string toolsetId) => path;
    }

    public FriendsFiles Files(TimeProvider? time = null) => new(this, time);

    /// <summary>Every file under the root as relative path to bytes, to prove that a read changed nothing.</summary>
    public Dictionary<string, string> Snapshot() =>
        Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(Root, f), f => Convert.ToBase64String(File.ReadAllBytes(f)) + File.GetLastWriteTimeUtc(f).Ticks);
}
