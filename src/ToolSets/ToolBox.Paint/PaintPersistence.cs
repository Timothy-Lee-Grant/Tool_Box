using System.Text.Json;
using System.Text.Json.Serialization;
using ToolBox.Core.Toolsets;

namespace ToolBox.Paint;

/// <summary>
/// Saves and loads the painting as <c>&lt;storage&gt;/paint/canvas.json</c> (#166, ADR-034 for the directory).
/// Save: debounced, so a burst of strokes becomes one write about 2 s after the last one (the timer starts on the
/// first write and is pushed back by each later one), plus <see cref="Flush"/> on stop. The write is atomic
/// (temp file, then move over the target), so a crash leaves the previous good file.
/// Load: fail soft. A corrupt file is renamed <c>.bad</c> and the canvas starts empty; a file written by a newer
/// version is left untouched and never overwritten. The helper stays local to Paint until Voxel (S3) is a second user.
/// </summary>
public sealed class PaintPersistence(PaintCanvas canvas, IToolsetStorage storage, TimeProvider time) : IDisposable
{
    public const int FormatVersion = 1;
    public static readonly TimeSpan DebounceDelay = TimeSpan.FromSeconds(2);

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    private readonly object _timerGate = new();
    private readonly object _saveGate = new();
    private ITimer? _timer;
    private bool _subscribed, _loaded, _readOnly;
    private long _savedRevision = -1;

    public string FilePath => Path.Combine(storage.DirectoryFor(PaintLimits.ToolsetId), "canvas.json");

    /// <summary>True when the file on disk came from a newer build, so this process never writes it.</summary>
    public bool SaveDisabled => _readOnly;

    /// <summary>
    /// Called by the lifecycle's StartAsync. Reads the file only the first time in this process: a later off -> on keeps
    /// the in-memory canvas, so a damaged file can never replace a good painting. Also starts listening for writes.
    /// </summary>
    public void Start()
    {
        lock (_timerGate)
        {
            if (!_subscribed) { canvas.Changed += OnChanged; _subscribed = true; }
        }
        lock (_saveGate)
        {
            if (_loaded) return;
            _loaded = true;
            Load();
        }
    }

    private void OnChanged()
    {
        lock (_timerGate)
        {
            if (_timer is null) _timer = time.CreateTimer(_ => Save(), null, DebounceDelay, Timeout.InfiniteTimeSpan);
            else _timer.Change(DebounceDelay, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Saves now if anything changed since the last save, and cancels the pending timer.</summary>
    public void Flush()
    {
        lock (_timerGate) _timer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        Save();
    }

    private void Save()
    {
        lock (_saveGate)
        {
            if (_readOnly) return;
            var snap = canvas.Snapshot();
            if (snap.Revision == _savedRevision) return;
            try
            {
                string path = FilePath;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var dto = new FileDto(FormatVersion, new CanvasDto(snap.Width, snap.Height, snap.Background),
                    [.. snap.Strokes.Select(ToDto)]);
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(dto, Json));
                File.Move(tmp, path, overwrite: true);
                _savedRevision = snap.Revision;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"paint: could not save the painting: {e.Message}");
            }
        }
    }

    private void Load()
    {
        string path = FilePath;
        if (!File.Exists(path)) return;
        try
        {
            string text = File.ReadAllText(path);
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("version", out var v) || !v.TryGetInt32(out int version) || version < 1)
            {
                MoveAside(path, "it has no valid version");
                return;
            }
            if (version > FormatVersion)
            {
                _readOnly = true;
                Console.Error.WriteLine($"paint: {path} is version {version}, newer than this build ({FormatVersion}); " +
                                        "starting empty and leaving the file untouched.");
                return;
            }
            var dto = Migrate(doc.RootElement, version).Deserialize<FileDto>(Json);
            if (dto?.Canvas is null || dto.Strokes is null || !TryBuild(dto, out int height, out string bg, out var strokes))
            {
                MoveAside(path, "its contents are not a valid painting");
                return;
            }
            canvas.Restore(height, bg, strokes);
            _savedRevision = canvas.Revision;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            MoveAside(path, e.Message);
        }
    }

    /// <summary>Upgrade hook for older files. Version 1 is the first, so there is nothing to migrate yet.</summary>
    private static JsonElement Migrate(JsonElement root, int fromVersion) => root;

    private static void MoveAside(string path, string why)
    {
        try
        {
            File.Move(path, path + ".bad", overwrite: true);
            Console.Error.WriteLine($"paint: {path} was unreadable ({why}); moved to canvas.json.bad and starting empty.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"paint: {path} was unreadable ({why}) and could not be moved: {e.Message}");
        }
    }

    private static bool TryBuild(FileDto dto, out int height, out string background, out List<Stroke> strokes)
    {
        strokes = [];
        height = dto.Canvas.Height;
        background = "";
        if (dto.Canvas.Width != PaintCanvas.LogicalWidth || height < 1 || height > 100_000 ||
            !PaintColor.TryNormalize(dto.Canvas.Background, out background)) return false;
        foreach (var s in dto.Strokes)
        {
            if (!Enum.TryParse<StrokeKind>(s.Kind, ignoreCase: true, out var kind) ||
                !PaintColor.TryNormalize(s.Color, out string color) || s.Points is null ||
                !double.IsFinite(s.Opacity) || !double.IsFinite(s.Width)) return false;
            string? color2 = null;
            if (s.Color2 is not null && !PaintColor.TryNormalize(s.Color2, out color2)) return false;
            var points = new List<PaintPoint>(s.Points.Length);
            foreach (var p in s.Points)
            {
                if (p is null || p.Length != 2 || !double.IsFinite(p[0]) || !double.IsFinite(p[1])) return false;
                points.Add(new PaintPoint(p[0], p[1]));
            }
            strokes.Add(new Stroke(kind, color, s.Opacity, s.Width, s.Brush ?? "round", points, color2, s.Shape));
        }
        return true;
    }

    private static StrokeDto ToDto(Stroke s) => new(
        s.Kind.ToString().ToLowerInvariant(), s.Color, s.Opacity, s.Width, s.Brush,
        [.. s.Points.Select(p => new[] { p.X, p.Y })], s.Color2, s.Shape);

    public void Dispose()
    {
        lock (_timerGate) { _timer?.Dispose(); _timer = null; }
    }

    private sealed record FileDto(int Version, CanvasDto Canvas, List<StrokeDto> Strokes);
    private sealed record CanvasDto(int Width, int Height, string Background);
    private sealed record StrokeDto(string Kind, string Color, double Opacity, double Width, string? Brush,
        double[][] Points, string? Color2, string? Shape);
}
