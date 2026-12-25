using Microsoft.Extensions.DependencyInjection;
using ToolBox.Core;
using ToolBox.Core.DependencyInjection;
using ToolBox.Core.Toolsets;

namespace ToolBox.Paint;

/// <summary>
/// The toolset's single public doorway (ADR-005). The canvas, write tools (P-D) and view_canvas (P-E) are here; the viewer is P-F. The lifecycle loads and saves the painting.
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
        builder.Services.AddSingleton<IToolsetLifecycle, PaintLifecycle>();
        builder.Services.AddToolsetDescriptor(name: "Paint", description: Description);
        return builder.WithTools<PaintTools>();
    }
}
