using System.Xml.Linq;

namespace ToolBox.Desktop.Tests;

/// <summary>
/// Layer 0 (ADR-003, ADR-026): Desktop may reference ToolBox.Core and nothing else under
/// ToolBox.*. Checked twice, because the compiler drops references the code never uses.
/// </summary>
public class ArchitectureTests
{
    private static bool IsForbidden(string name) =>
        name.StartsWith("ToolBox.", StringComparison.Ordinal)
        && name != "ToolBox.Core"
        && name != "ToolBox.Desktop";

    [Fact]
    public void Compiled_references_contain_no_host_or_toolset()
    {
        var referenced = typeof(App).Assembly.GetReferencedAssemblies()
            .Select(a => a.Name!)
            .Where(IsForbidden)
            .ToList();

        Assert.True(referenced.Count == 0,
            "ToolBox.Desktop references forbidden assemblies: " + string.Join(", ", referenced));
    }

    [Fact]
    public void Csproj_project_references_contain_no_host_or_toolset()
    {
        var csproj = Path.Combine(FindRepoRoot(), "src", "ToolBox.Desktop", "ToolBox.Desktop.csproj");
        var forbidden = XDocument.Load(csproj)
            .Descendants("ProjectReference")
            .Select(e => (string?)e.Attribute("Include") ?? "")
            .Select(p => Path.GetFileNameWithoutExtension(p.Replace('\\', '/')))
            .Where(IsForbidden)
            .ToList();

        Assert.True(forbidden.Count == 0,
            "ToolBox.Desktop.csproj has forbidden ProjectReferences: " + string.Join(", ", forbidden));
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ToolBox.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("ToolBox.slnx not found above " + AppContext.BaseDirectory);
    }
}
