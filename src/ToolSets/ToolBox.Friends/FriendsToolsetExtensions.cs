using Microsoft.Extensions.DependencyInjection;
using ToolBox.Core;
using ToolBox.Core.DependencyInjection;
using ToolBox.Core.Toolsets;

namespace ToolBox.Friends;

/// <summary>The toolset's single public doorway (ADR-005). It has no MCP tools: the chat lives in the admin plane (ADR-035).</summary>
public static class FriendsToolsetExtensions
{
    private const string Description = "Chat with local AI characters running on your own Ollama.";

    public static ToolsetCatalogEntry CatalogEntry { get; } = new(
        Id: FriendsSettings.ToolsetId,
        Name: "AI Friends",
        Description: Description,
        Register: services => services.AddMcpServer().AddFriendsToolset(),
        ValidateSettings: FriendsSettings.Validate);

    public static IMcpServerBuilder AddFriendsToolset(this IMcpServerBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddSingleton(sp => new OllamaProbe(
            sp.GetRequiredService<IToolsetSettingsSource>(),
            sp.GetRequiredService<ToolBox.Core.Health.ComponentStatusRegistry>(),
            new HttpClient()));
        builder.Services.AddSingleton<IToolsetLifecycle, FriendsLifecycle>();
        builder.Services.AddToolsetDescriptor(name: "AI Friends", description: Description);
        return builder;
    }
}
