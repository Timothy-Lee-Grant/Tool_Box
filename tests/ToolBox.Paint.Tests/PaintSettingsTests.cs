using System.Text.Json;
using ToolBox.Paint;

namespace ToolBox.Paint.Tests;

public class PaintSettingsTests
{
    private static Dictionary<string, JsonElement> Settings(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

    [Fact]
    public void Empty_settings_are_valid_and_mean_defaults()
    {
        Assert.Empty(PaintSettings.Validate(Settings("{}")));
        Assert.Equal(PaintSettings.Defaults, PaintSettings.From(Settings("{}")));
    }

    [Fact]
    public void A_valid_subset_is_accepted_and_the_rest_stay_default()
    {
        var s = Settings("""{"maxStrokes": 50}""");
        Assert.Empty(PaintSettings.Validate(s));
        var paint = PaintSettings.From(s);
        Assert.Equal(50, paint.MaxStrokes);
        Assert.Equal(PaintSettings.Defaults with { MaxStrokes = 50 }, paint);
    }

    [Fact]
    public void Unknown_keys_are_rejected()
    {
        var errors = PaintSettings.Validate(Settings("""{"viewerPrt": 9000}"""));
        var error = Assert.Single(errors);
        Assert.Equal("viewerPrt", error.Key);
    }

    [Theory]
    [InlineData("""{"canvasWidth": 0}""", "canvasWidth")]
    [InlineData("""{"canvasWidth": 4097}""", "canvasWidth")]
    [InlineData("""{"canvasHeight": "tall"}""", "canvasHeight")]
    [InlineData("""{"maxStrokes": 1.5}""", "maxStrokes")]
    [InlineData("""{"maxPointsPerStroke": 1}""", "maxPointsPerStroke")]
    [InlineData("""{"maxImagePixels": 99999999999}""", "maxImagePixels")]
    [InlineData("""{"maxStrokes": null}""", "maxStrokes")]
    public void Out_of_range_or_wrong_type_is_rejected_naming_the_key(string json, string key)
    {
        var error = Assert.Single(PaintSettings.Validate(Settings(json)));
        Assert.Equal(key, error.Key);
        Assert.DoesNotContain("tall", error.Message); // messages never echo the value
    }

    [Fact]
    public void Every_ceiling_is_accepted_and_one_above_is_not()
    {
        foreach (var spec in PaintSettings.All)
        {
            Assert.Empty(PaintSettings.Validate(Settings($$"""{"{{spec.Key}}": {{spec.Ceiling}}}""")));
            Assert.Single(PaintSettings.Validate(Settings($$"""{"{{spec.Key}}": {{spec.Ceiling + 1}}}""")));
        }
    }

    [Fact]
    public void From_never_exceeds_a_ceiling_and_falls_back_per_value()
    {
        var paint = PaintSettings.From(Settings(
            """{"canvasWidth": 999999, "canvasHeight": "x", "maxStrokes": -5, "maxPointsPerStroke": 7}"""));
        Assert.Equal(PaintSettings.Width.Ceiling, paint.CanvasWidth);
        Assert.Equal(PaintSettings.Height.Default, paint.CanvasHeight);
        Assert.Equal(PaintSettings.Strokes.Min, paint.MaxStrokes);
        Assert.Equal(7, paint.MaxPointsPerStroke);
        Assert.Equal(PaintSettings.ImagePixels.Default, paint.MaxImagePixels);
    }

    [Fact]
    public void Defaults_sit_inside_their_own_ranges()
    {
        foreach (var spec in PaintSettings.All)
            Assert.InRange(spec.Default, spec.Min, spec.Ceiling);
    }

    [Fact]
    public void ViewerPort_is_unset_by_default_and_read_when_in_range()
    {
        Assert.Null(PaintSettings.From(Settings("{}")).ViewerPort);
        Assert.Equal(9100, PaintSettings.From(Settings("""{"viewerPort": 9100}""")).ViewerPort);
        Assert.Null(PaintSettings.From(Settings("""{"viewerPort": 80}""")).ViewerPort);
    }

    [Theory]
    [InlineData("""{"viewerPort": 80}""")]
    [InlineData("""{"viewerPort": 0}""")]
    [InlineData("""{"viewerPort": "9000"}""")]
    public void ViewerPort_outside_1024_to_65535_is_rejected(string json) =>
        Assert.Equal("viewerPort", Assert.Single(PaintSettings.Validate(Settings(json))).Key);
}
