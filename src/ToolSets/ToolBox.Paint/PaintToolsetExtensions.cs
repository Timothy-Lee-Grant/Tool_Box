using Microsoft.Extensions.DependencyInjection;
using ToolBox.Core;
using ToolBox.Core.DependencyInjection;

namespace ToolBox.Paint;

/// <summary>
/// The toolset's single public doorway (ADR-005). The canvas and write tools are here (P-D); rendering is P-E and
/// the viewer lifecycle P-F, so for now it is gate-only.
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
        builder.Services.AddToolsetDescriptor(name: "Paint", description: Description);
        return builder.WithTools<PaintTools>();
    }
}
