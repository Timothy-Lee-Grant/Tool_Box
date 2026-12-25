using System.Xml.Linq;

namespace ToolBox.Chat.Tests;

/// <summary>
/// Layer test (ADR-003): ToolBox.Chat may reference ToolBox.Core and nothing else under ToolBox.*, and carries no packages.
/// Checked twice, because the compiler drops references the code never uses.
/// </summary>
public class ArchitectureTests
{
    private static bool IsForbidden(string name) =>
        name.StartsWith("ToolBox.", StringComparison.Ordinal) && name != "ToolBox.Core" && name != "ToolBox.Chat";

    [Fact]
    public void Compiled_references_contain_no_host_desktop_or_toolset()
    {
        var referenced = typeof(ChatOptions).Assembly.GetReferencedAssemblies().Select(a => a.Name!).Where(IsForbidden).ToList();
        Assert.True(referenced.Count == 0, "ToolBox.Chat references forbidden assemblies: " + string.Join(", ", referenced));
    }

    [Fact]
    public void Csproj_has_only_the_core_project_reference_and_no_packages()
    {
        var doc = XDocument.Load(Path.Combine(FindRepoRoot(), "src", "ToolBox.Chat", "ToolBox.Chat.csproj"));
        var projects = doc.Descendants("ProjectReference")
            .Select(e => Path.GetFileNameWithoutExtension(((string?)e.Attribute("Include") ?? "").Replace('\\', '/'))).ToList();

        Assert.Equal(new[] { "ToolBox.Core" }, projects);
        Assert.Empty(doc.Descendants("PackageReference"));
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ToolBox.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("ToolBox.slnx not found above " + AppContext.BaseDirectory);
    }
}
