using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ToolBox.Core;
using ToolBox.Core.Toolsets;
using ToolBox.Paint;

namespace ToolBox.Paint.Tests;

public class PaintLimitsTests
{
    private sealed class FakeSource : IToolsetSettingsSource
    {
        public Dictionary<string, JsonElement> Paint { get; set; } = [];
        public IReadOnlyDictionary<string, JsonElement> Get(string toolsetId) =>
            toolsetId == "paint" ? Paint : new Dictionary<string, JsonElement>();
    }

    private static Dictionary<string, JsonElement> Settings(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

    [Fact]
    public void Limits_are_read_on_every_call_so_a_change_applies_to_the_next_call()
    {
        var source = new FakeSource();
        var limits = new PaintLimits(source);
        Assert.Equal(PaintSettings.Strokes.Default, limits.Current.MaxStrokes);

        source.Paint = Settings("""{"maxStrokes": 10}""");
        Assert.Equal(10, limits.Current.MaxStrokes);
    }

    [Fact]
    public void A_lowered_limit_refuses_new_strokes_but_never_trims_the_painting()
    {
        var source = new FakeSource { Paint = Settings("""{"maxStrokes": 10}""") };
        var limits = new PaintLimits(source);
        var holder = new PaintCanvasHolder();
        for (int i = 0; i < 50; i++) holder.Bump();

        Assert.False(limits.CanAddStroke(50));
        Assert.Equal(50, holder.Revision);
        Assert.True(limits.CanAddStroke(9));
        Assert.False(limits.CanAddStroke(10));
    }

    [Fact]
    public void A_typo_in_stored_settings_cannot_lift_a_ceiling()
    {
        var limits = new PaintLimits(new FakeSource { Paint = Settings("""{"maxStrokes": 2000000000}""") });
        Assert.Equal(PaintSettings.Strokes.Ceiling, limits.Current.MaxStrokes);
    }

    [Fact]
    public void Entry_registers_singletons_so_the_holder_survives_and_has_the_validator()
    {
        var entry = PaintToolsetExtensions.CatalogEntry;
        Assert.Equal("paint", entry.Id);
        Assert.Equal("Paint", entry.Name);
        Assert.NotNull(entry.ValidateSettings);

        var services = new ServiceCollection();
        services.AddSingleton<IToolsetSettingsSource>(new FakeSource());
        entry.Register(services);
        using var sp = services.BuildServiceProvider();
        Assert.Same(sp.GetRequiredService<PaintCanvasHolder>(), sp.GetRequiredService<PaintCanvasHolder>());
        Assert.Contains(sp.GetServices<ToolsetDescriptor>(), d => d.Name == "Paint");
    }
}
