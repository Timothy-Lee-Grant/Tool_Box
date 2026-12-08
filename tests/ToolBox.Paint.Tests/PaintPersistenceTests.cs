using System.Text.Json;
using ToolBox.Core.Toolsets;

namespace ToolBox.Paint.Tests;

public sealed class PaintPersistenceTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("toolbox-paint-persist-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string File_ => Path.Combine(_dir, "paint", "canvas.json");

    private sealed class Storage(string root) : IToolsetStorage
    {
        public string DirectoryFor(string toolsetId) => Path.Combine(root, toolsetId);
    }

    private sealed class EmptySource : IToolsetSettingsSource
    {
        public IReadOnlyDictionary<string, JsonElement> Get(string toolsetId) => new Dictionary<string, JsonElement>();
    }

    /// <summary>A clock tests advance by hand; its timers fire only from <see cref="Advance"/>.</summary>
    private sealed class ManualTime : TimeProvider
    {
        private sealed class FakeTimer(ManualTime owner, TimerCallback cb, object? state) : ITimer
        {
            public TimeSpan Due = Timeout.InfiniteTimeSpan;
            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                Due = dueTime == Timeout.InfiniteTimeSpan ? dueTime : owner.Now + dueTime;
                return true;
            }
            public void Fire() { Due = Timeout.InfiniteTimeSpan; cb(state); }
            public void Dispose() => owner.Timers.Remove(this);
            public ValueTask DisposeAsync() { Dispose(); return default; }
        }

        public TimeSpan Now { get; private set; }
        private List<FakeTimer> Timers { get; } = [];
        public int TimersCreated { get; private set; }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var t = new FakeTimer(this, callback, state);
            t.Change(dueTime, period);
            Timers.Add(t);
            TimersCreated++;
            return t;
        }

        public void Advance(TimeSpan by)
        {
            Now += by;
            foreach (var t in Timers.ToArray())
                if (t.Due != Timeout.InfiniteTimeSpan && t.Due <= Now) t.Fire();
        }
    }

    private (PaintCanvas Canvas, PaintPersistence Persist, ManualTime Time) Make()
    {
        var canvas = new PaintCanvas(new PaintLimits(new EmptySource()));
        var time = new ManualTime();
        var persist = new PaintPersistence(canvas, new Storage(_dir), time);
        persist.Start();
        return (canvas, persist, time);
    }

    private static PaintResult Line(PaintCanvas c, double x = 1) =>
        c.AddStroke(StrokeKind.Path, [new(0, 0), new(x, 5)], "#112233", 0.5, 6);

    [Fact]
    public void Nothing_is_written_or_created_until_a_write_happens()
    {
        var (_, _, time) = Make();
        Assert.False(Directory.Exists(Path.Combine(_dir, "paint")));
        Assert.Equal(0, time.TimersCreated);
    }

    [Fact]
    public void A_save_happens_two_seconds_after_the_last_write_and_bursts_coalesce()
    {
        var (canvas, _, time) = Make();
        Line(canvas);
        time.Advance(TimeSpan.FromSeconds(1.5));
        Line(canvas, 2);
        time.Advance(TimeSpan.FromSeconds(1.5));
        Assert.False(File.Exists(File_));

        time.Advance(TimeSpan.FromSeconds(1));
        Assert.True(File.Exists(File_));
        Assert.Equal(1, time.TimersCreated);
        using var doc = JsonDocument.Parse(File.ReadAllText(File_));
        Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt32());
        Assert.Equal(2, doc.RootElement.GetProperty("strokes").GetArrayLength());
        Assert.False(File.Exists(File_ + ".tmp"));
    }

    [Fact]
    public void Flush_saves_immediately_and_a_second_flush_with_no_change_does_nothing()
    {
        var (canvas, persist, _) = Make();
        Line(canvas);
        persist.Flush();
        Assert.True(File.Exists(File_));
        var first = File.GetLastWriteTimeUtc(File_);
        File.Delete(File_);
        persist.Flush();
        Assert.False(File.Exists(File_));
        Assert.True(first > DateTime.MinValue);
    }

    [Fact]
    public void A_saved_painting_round_trips_into_a_fresh_canvas()
    {
        var (canvas, persist, _) = Make();
        canvas.Reset("#001122");
        Line(canvas);
        canvas.AddStroke(StrokeKind.Gradient, [new(0, 0), new(0, 100)], "#FF0000", 1, 0, "#0000FF", "radial");
        persist.Flush();

        var (loaded, _, _) = Make();
        var a = canvas.Snapshot();
        var b = loaded.Snapshot();
        Assert.Equal(a.Background, b.Background);
        Assert.Equal(a.Height, b.Height);
        Assert.Equal(2, b.Strokes.Count);
        Assert.Equal(a.Strokes[0], b.Strokes[0] with { Points = a.Strokes[0].Points });
        Assert.Equal(a.Strokes[0].Points, b.Strokes[0].Points);
        Assert.Equal("radial", b.Strokes[1].Shape);
        Assert.Equal("#0000FF", b.Strokes[1].Color2);
    }

    [Fact]
    public void A_corrupt_file_is_moved_to_bad_and_the_canvas_starts_empty()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
        File.WriteAllText(File_, "{ not json");
        var (canvas, _, _) = Make();
        Assert.Empty(canvas.Snapshot().Strokes);
        Assert.False(File.Exists(File_));
        Assert.Equal("{ not json", File.ReadAllText(File_ + ".bad"));
    }

    [Fact]
    public void A_file_with_invalid_contents_is_treated_as_corrupt()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
        File.WriteAllText(File_, """{"version":1,"canvas":{"width":1000,"height":500,"background":"#FFFFFF"},"strokes":[{"kind":"path","color":"red","opacity":1,"width":3,"points":[[0,0],[1,1]]}]}""");
        var (canvas, _, _) = Make();
        Assert.Empty(canvas.Snapshot().Strokes);
        Assert.True(File.Exists(File_ + ".bad"));
    }

    [Fact]
    public void A_newer_version_is_left_untouched_and_never_overwritten()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
        const string newer = """{"version":99,"future":true}""";
        File.WriteAllText(File_, newer);
        var (canvas, persist, _) = Make();
        Assert.Empty(canvas.Snapshot().Strokes);
        Line(canvas);
        persist.Flush();
        Assert.True(persist.SaveDisabled);
        Assert.Equal(newer, File.ReadAllText(File_));
        Assert.False(File.Exists(File_ + ".bad"));
    }

    [Fact]
    public void Load_happens_only_on_the_first_start_so_a_later_off_on_keeps_the_in_memory_painting()
    {
        var (canvas, persist, _) = Make();
        Line(canvas);
        persist.Flush();
        File.WriteAllText(File_, "garbage");

        persist.Start();

        Assert.Single(canvas.Snapshot().Strokes);
        Assert.False(File.Exists(File_ + ".bad"));
    }

    [Fact]
    public void A_lowered_limit_does_not_trim_a_loaded_painting()
    {
        var (canvas, persist, _) = Make();
        for (int i = 0; i < 5; i++) Line(canvas, i + 1);
        persist.Flush();

        var source = new LowSource();
        var loaded = new PaintCanvas(new PaintLimits(source));
        new PaintPersistence(loaded, new Storage(_dir), new ManualTime()).Start();

        Assert.Equal(5, loaded.Snapshot().Strokes.Count);
        Assert.False(Line(loaded).Succeeded);
    }

    private sealed class LowSource : IToolsetSettingsSource
    {
        public IReadOnlyDictionary<string, JsonElement> Get(string toolsetId) =>
            JsonSerializer.Deserialize<Dictionary<string, JsonElement>>("""{"maxStrokes":2}""")!;
    }

    [Fact]
    public async Task The_lifecycle_loads_on_start_and_flushes_on_stop()
    {
        var (canvas, persist, _) = Make();
        var lifecycle = new PaintLifecycle(persist);
        Line(canvas);
        await lifecycle.StopAsync(CancellationToken.None);
        Assert.True(File.Exists(File_));
        Assert.Equal("paint", lifecycle.ToolsetId);
    }
}
