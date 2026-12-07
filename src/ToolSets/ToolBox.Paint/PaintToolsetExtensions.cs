using Microsoft.Extensions.DependencyInjection;
using ToolBox.Core;
using ToolBox.Core.DependencyInjection;

namespace ToolBox.Paint;

/// <summary>
/// The toolset's single public doorway (ADR-005). No tools yet (P-D adds the canvas, P-E rendering) and no
/// lifecycle (P-F adds the viewer), so like Basics it is gate-only.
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
        builder.Services.AddSingleton<PaintCanvasHolder>();
        builder.Services.AddSingleton<PaintLimits>();
        builder.Services.AddToolsetDescriptor(name: "Paint", description: Description);
        return builder;
    }
}
