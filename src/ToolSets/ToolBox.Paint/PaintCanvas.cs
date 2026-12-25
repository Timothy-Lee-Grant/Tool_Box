namespace ToolBox.Paint;

/// <summary>
/// The painting: an ordered stroke list behind one lock (ADR-018: a singleton that survives the toolset being
/// switched off and on). Limits come from <see cref="PaintLimits"/> on every call (ADR-033); a lowered limit
/// refuses new strokes and never trims. Bad input is a <see cref="PaintResult"/>, never an exception.
/// </summary>
public sealed class PaintCanvas(PaintLimits limits)
{
    public const int LogicalWidth = 1000;
    /// <summary>Points may sit this far outside the canvas (half its size on each side); rendering clips at the edge.</summary>
    public static double MarginFor(double size) => size / 2;
    public const double MinWidth = 0.5, MaxWidth = 200;
    private const int MaxCoordinateErrors = 5;

    private readonly object _gate = new();
    private readonly List<Stroke> _strokes = [];
    private string _background = "#FFFFFF";
    private int _height = HeightFor(limits.Current);
    private long _revision;

    /// <summary>Raised after a successful write (add, undo, reset), outside the lock. Not raised by <see cref="Restore"/>.</summary>
    public event Action? Changed;

    public long Revision { get { lock (_gate) return _revision; } }

    /// <summary>Logical height keeps the aspect ratio of the pixel settings, so rendering never stretches.</summary>
    public static int HeightFor(PaintSettings s) =>
        Math.Max(1, (int)Math.Round(LogicalWidth * (double)s.CanvasHeight / s.CanvasWidth));

    public PaintSnapshot Snapshot()
    {
        lock (_gate) return new(LogicalWidth, _height, _background, [.. _strokes], _revision);
    }

    /// <summary>Replaces the whole painting (disk load). Not limit-checked: a lowered limit never trims.</summary>
    public void Restore(int height, string background, IEnumerable<Stroke> strokes)
    {
        lock (_gate)
        {
            _height = height;
            _background = background;
            _strokes.Clear();
            _strokes.AddRange(strokes);
            _revision++;
        }
    }

    public PaintResult Reset(string? background)
    {
        string bg = "#FFFFFF";
        if (!string.IsNullOrEmpty(background) && !PaintColor.TryNormalize(background, out bg))
            return PaintResult.Rejected($"background '{background}' is not a valid colour. Use #RRGGBB or #RRGGBBAA.");
        var settings = limits.Current;
        PaintResult result;
        lock (_gate)
        {
            _strokes.Clear();
            _background = bg;
            _height = HeightFor(settings);
            _revision++;
            result = PaintResult.Ok($"new canvas {LogicalWidth} x {_height}, background {bg}. 0/{settings.MaxStrokes} strokes.", -1, 0);
        }
        Changed?.Invoke();
        return result;
    }

    public PaintResult AddStroke(StrokeKind kind, IReadOnlyList<PaintPoint>? points, string? color,
        double opacity = 1, double width = 4, string? color2 = null, string? shape = null)
    {
        var settings = limits.Current;
        var errors = new List<string>();

        if (!PaintColor.TryNormalize(color, out string c))
            errors.Add($"colour '{color}' is not valid. Use #RRGGBB or #RRGGBBAA.");
        string? c2 = null;
        if (kind == StrokeKind.Gradient)
        {
            if (!PaintColor.TryNormalize(color2, out string parsed2))
                errors.Add($"colour2 '{color2}' is not valid. Use #RRGGBB or #RRGGBBAA.");
            else c2 = parsed2;
            shape = string.IsNullOrEmpty(shape) ? "linear" : shape.ToLowerInvariant();
            if (shape is not ("linear" or "radial")) errors.Add($"shape '{shape}' must be 'linear' or 'radial'.");
        }
        else (c2, shape) = (null, null);

        if (!(opacity >= 0 && opacity <= 1)) errors.Add("opacity must be 0 to 1.");
        if (kind == StrokeKind.Path)
        {
            if (!(width >= MinWidth && width <= MaxWidth)) errors.Add($"width must be {MinWidth} to {MaxWidth}.");
        }
        else width = 0;

        points ??= [];
        int n = points.Count;
        switch (kind)
        {
            case StrokeKind.Path when n < 1:
                errors.Add("a stroke needs at least 1 point (a single point paints a dab of the brush width), got 0."); break;
            case StrokeKind.Path when n > settings.MaxPointsPerStroke:
                errors.Add($"stroke has {n} points, the limit is {settings.MaxPointsPerStroke}. Split it into several strokes."); break;
            case StrokeKind.Rect or StrokeKind.Ellipse when n != 2:
                errors.Add($"expected 2 corner points, got {n}."); break;
            case StrokeKind.Gradient when n != 2 && n != 4:
                errors.Add($"a gradient takes an axis (2 points) plus an optional rect (2 more), got {n} points."); break;
        }

        int height;
        lock (_gate) height = _height;
        int coordErrors = 0;
        for (int i = 0; i < n && coordErrors < MaxCoordinateErrors; i++)
        {
            var p = points[i];
            if (p is null || !double.IsFinite(p.X) || !double.IsFinite(p.Y) ||
                p.X < -MarginFor(LogicalWidth) || p.X > LogicalWidth + MarginFor(LogicalWidth) ||
                p.Y < -MarginFor(height) || p.Y > height + MarginFor(height))
            {
                coordErrors++;
                errors.Add(p is null
                    ? $"point {i + 1} is missing."
                    : $"point {i + 1} (x={p.X}, y={p.Y}) is too far outside the canvas (allowed: x {-MarginFor(LogicalWidth)} to {LogicalWidth + MarginFor(LogicalWidth)}, y {-MarginFor(height)} to {height + MarginFor(height)}; the canvas itself is x 0 to {LogicalWidth}, y 0 to {height}).");
            }
        }

        if (errors.Count > 0) return PaintResult.Rejected(string.Join(" ", errors));

        // A single point is a dab: repeat it so the round brush draws a dot of the brush width.
        var stored = kind == StrokeKind.Path && n == 1 ? [points[0], points[0]] : points.ToArray();
        var stroke = new Stroke(kind, c, opacity, width, "round", [.. stored], c2, shape);
        PaintResult result;
        lock (_gate)
        {
            int count = _strokes.Count;
            if (count >= settings.MaxStrokes)
                return PaintResult.Rejected(count > settings.MaxStrokes
                    ? $"canvas holds {count} strokes, over the limit of {settings.MaxStrokes}; nothing was removed. Call undo or new_canvas."
                    : $"canvas is full ({count} of {settings.MaxStrokes} strokes). Call undo or new_canvas.");
            _strokes.Add(stroke);
            _revision++;
            result = PaintResult.Ok(
                $"stroke {count} added ({kind.ToString().ToLowerInvariant()}, {n} points). {count + 1}/{settings.MaxStrokes} strokes.",
                count, count + 1);
        }
        Changed?.Invoke();
        return result;
    }

    public PaintResult Undo(int count)
    {
        if (count < 1) return PaintResult.Rejected("count must be at least 1.");
        PaintResult result;
        lock (_gate)
        {
            if (_strokes.Count == 0) return PaintResult.Ok("nothing to undo, the canvas is empty.", -1, 0);
            int removed = Math.Min(count, _strokes.Count);
            _strokes.RemoveRange(_strokes.Count - removed, removed);
            _revision++;
            result = PaintResult.Ok($"removed {removed}, {_strokes.Count} left.", -1, _strokes.Count);
        }
        Changed?.Invoke();
        return result;
    }

    private string ViewMax(PaintSettings s)
    {
        var fit = ToolBox.Core.ImageBounds.Fit(LogicalWidth, _height, PaintViewer.MaxSide, PaintViewer.MaxSide, s.MaxImagePixels);
        return $"{fit.Width}x{fit.Height} px";
    }

    public string Describe()
    {
        var s = limits.Current;
        lock (_gate)
            return $"canvas {LogicalWidth} x {_height} logical units (x 0 to {LogicalWidth}, y 0 to {_height}, origin top left), " +
                   $"background {_background}, revision {_revision}, {_strokes.Count}/{s.MaxStrokes} strokes, up to {s.MaxPointsPerStroke} points per stroke. " +
                   $"view_canvas: default {PaintViewer.DefaultSide} px, up to {ViewMax(s)} on the longest side (limit from maxImagePixels).";
    }
}
