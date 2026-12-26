using Microsoft.Extensions.DependencyInjection;
using ToolBox.Core;
using ToolBox.Core.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using ToolBox.Core.Health;
using ToolBox.Core.Toolsets;
using ToolBox.Paint.Live;

namespace ToolBox.Paint;

/// <summary>
/// The toolset's single public doorway (ADR-005). The canvas, write tools (P-D), view_canvas (P-E) and the live viewer (P-F) are here. The lifecycle loads and saves the painting and runs the viewer.
/// </summary>
public static class PaintToolsetExtensions
{
    private const string Description = "A canvas an agent paints on with strokes, viewable as an image.";

    public static ToolsetCatalogEntry CatalogEntry { get; } = new(
        Id: PaintLimits.ToolsetId,
        Name: "Paint",
        Description: Description,
        Register: services => services.AddMcpServer().AddPaintToolset(),
        ValidateSettings: PaintSettings.Validate);

    public static IMcpServerBuilder AddPaintToolset(this IMcpServerBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        // Singletons, so the painting survives the toolset being switched off and on.
        builder.Services.AddSingleton<PaintCanvas>();
        builder.Services.AddSingleton<PaintLimits>();
        builder.Services.AddSingleton(sp => new PaintPersistence(
            sp.GetRequiredService<PaintCanvas>(), sp.GetRequiredService<IToolsetStorage>(),
            sp.GetService<TimeProvider>() ?? TimeProvider.System));
        builder.Services.AddSingleton(sp => new PaintViewer(
            sp.GetRequiredService<PaintCanvas>(), sp.GetRequiredService<PaintLimits>(),
            sp.GetService<TimeProvider>() ?? TimeProvider.System));
        builder.Services.AddSingleton(sp => new PaintLiveViewer(
            sp.GetRequiredService<PaintCanvas>(), sp.GetRequiredService<PaintLimits>(),
            sp.GetRequiredService<IConfiguration>(), sp.GetRequiredService<ComponentStatusRegistry>(),
            sp.GetRequiredService<ILogger<PaintLiveViewer>>()));
        builder.Services.AddSingleton<IToolsetLifecycle>(sp => new PaintLifecycle(
            sp.GetRequiredService<PaintPersistence>(), sp.GetRequiredService<PaintLiveViewer>()));
        builder.Services.AddToolsetDescriptor(name: "Paint", description: Description);
        return builder.WithTools<PaintTools>();
    }
}
