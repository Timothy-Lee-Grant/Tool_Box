namespace ToolBox.Friends.Tests;

/// <summary>
/// Review point from F-A: every OllamaSharp type stays inside ONE adapter class (added in F-D), so the engine
/// sees only IChatClient and ModelProfile. The allowlist is exactly that one file.
/// </summary>
public sealed class ArchitectureTests
{
    private static readonly string[] AllowedFiles = ["OllamaChatOptions.cs"];

    [Fact]
    public void No_source_file_in_Friends_references_OllamaSharp_except_the_allowlist()
    {
        string dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src", "ToolSets", "ToolBox.Friends")))
            dir = Path.GetDirectoryName(dir)!;
        Assert.NotNull(dir);

        var offenders = Directory.EnumerateFiles(Path.Combine(dir, "src", "ToolSets", "ToolBox.Friends"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                     && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(f => !AllowedFiles.Contains(Path.GetFileName(f)))
            .Where(f => File.ReadAllText(f).Contains("OllamaSharp", StringComparison.Ordinal))
            .ToList();
        Assert.Empty(offenders);
    }
}
