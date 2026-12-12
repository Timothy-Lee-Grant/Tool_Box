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
        builder.Services.AddSingleton(sp => new FriendsFiles(
            sp.GetRequiredService<IToolsetStorage>(), sp.GetService<TimeProvider>()));
        builder.Services.AddSingleton<ICharacterStore, CharacterStore>();
        builder.Services.AddSingleton<IModelProfileStore, ModelProfileStore>();
        builder.Services.AddSingleton<IUserProfileStore, UserProfileStore>();
        builder.Services.AddSingleton<IConversationStore, ConversationStore>();
        builder.Services.AddSingleton<ITokenCounter, CharsPerFourTokenCounter>();
        builder.Services.AddSingleton<PromptBuilder>();
        builder.Services.AddSingleton<IChatClientFactory>(sp => new OllamaChatClientFactory(sp.GetRequiredService<IToolsetSettingsSource>()));
        builder.Services.AddSingleton<IFriendsLlmStatus>(sp => new FriendsLlmStatus(
            sp.GetRequiredService<OllamaProbe>(), sp.GetRequiredService<ToolBox.Core.Health.ComponentStatusRegistry>()));
        builder.Services.AddSingleton(sp => new ChatEngine(
            sp.GetRequiredService<ICharacterStore>(), sp.GetRequiredService<IModelProfileStore>(),
            sp.GetRequiredService<IUserProfileStore>(), sp.GetRequiredService<IConversationStore>(),
            sp.GetRequiredService<FriendsFiles>(), sp.GetRequiredService<PromptBuilder>(),
            sp.GetRequiredService<IChatClientFactory>(), sp.GetRequiredService<IFriendsLlmStatus>(),
            sp.GetService<Microsoft.Extensions.Logging.ILogger<ChatEngine>>()));
        builder.Services.AddSingleton<FriendsSeeder>();
        builder.Services.AddSingleton<IToolsetLifecycle, FriendsLifecycle>();
        builder.Services.AddToolsetDescriptor(name: "Friends", description: Description);
        return builder;
    }
}
