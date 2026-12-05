// THROWAWAY spike code (issue #163). Not part of the product; never merged.
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace ToolBox.Spike.RenderLib;

public static class SpikeRunner
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static List<ProbeResult> RunAll(string outDir, string prefix, Action<string> log)
    {
        Directory.CreateDirectory(outDir);
        var results = new List<ProbeResult>();

        void Probe(string probe, string lib, Func<(byte[] Png, string? Detail)> render)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var (png, detail) = render();
                double ms = sw.Elapsed.TotalMilliseconds;
                string file = $"{prefix}{probe}-{lib}.png";
                File.WriteAllBytes(Path.Combine(outDir, file), png);
                Add(new ProbeResult(probe, lib, "ok", detail, Math.Round(ms, 1), Convert.ToHexString(SHA256.HashData(png)), file));
            }
            catch (Exception e)
            {
                bool unsupported = e is NotSupportedException or PlatformNotSupportedException;
                Add(new ProbeResult(probe, lib, unsupported ? "unsupported" : "failed", $"{e.GetType().Name}: {e.Message}", Math.Round(sw.Elapsed.TotalMilliseconds, 1), null, null));
            }
        }

        void Add(ProbeResult r)
        {
            results.Add(r);
            log($"[{r.Lib}] {r.Probe}: {r.Status} {r.Ms} ms {r.Detail} {r.Sha256?[..12]}");
        }

        void Bench(string lib, Func<Stroke[], (byte[] Png, double RenderMs, double EncodeMs)> bench)
        {
            var strokes = Geo.BenchStrokes();
            try
            {
                bench(strokes); // warm-up
                var runs = Enumerable.Range(0, 5).Select(_ => bench(strokes)).ToList();
                double render = runs.Select(r => r.RenderMs).Order().ElementAt(2);
                double encode = runs.Select(r => r.EncodeMs).Order().ElementAt(2);
                byte[] png = runs[0].Png;
                string file = $"{prefix}bench-{lib}.png";
                File.WriteAllBytes(Path.Combine(outDir, file), png);
                Add(new ProbeResult("bench1000", lib, "ok", $"render median {render:F0} ms, png encode median {encode:F0} ms, png {png.Length} bytes",
                    Math.Round(render, 1), Convert.ToHexString(SHA256.HashData(png)), file));
            }
            catch (Exception e)
            {
                Add(new ProbeResult("bench1000", lib, "failed", $"{e.GetType().Name}: {e.Message}", 0, null, null));
            }
        }

        Probe("load", "skia", () => (SkiaProbes.Load(), SkiaProbes.Version()));
        Probe("a-strokes", "skia", () => (SkiaProbes.A_CrossingStrokes(), null));
        Probe("b-blend", "skia", () => (SkiaProbes.B_BlendModes(), null));
        Probe("c-stamp", "skia", () => (SkiaProbes.C_TextureStamping(), null));
        Probe("d-soft", "skia", () => (SkiaProbes.D_SoftStroke(), null));
        Probe("e-custom", "skia", () => (SkiaProbes.E_CustomBlendSkSl(), "SkSL runtime effect"));
        Probe("f-raw", "skia", () => { var (p, d) = SkiaProbes.F_RawPixels(); return (p, d); });
        Bench("skia", SkiaProbes.Bench);

#if IMAGESHARP
        Probe("load", "sharp", () => (SharpProbes.Load(), SharpProbes.Version()));
        Probe("a-strokes", "sharp", () => (SharpProbes.A_CrossingStrokes(), null));
        Probe("b-blend", "sharp", () => (SharpProbes.B_BlendModes(), null));
        Probe("c-stamp", "sharp", () => (SharpProbes.C_TextureStamping(), null));
        Probe("d-soft", "sharp", () => (SharpProbes.D_SoftStroke(), null));
        Probe("e-custom", "sharp", () => (SharpProbes.E_CustomBlendPerPixel(), "managed per-pixel loop (no shader language)"));
        Probe("f-raw", "sharp", () => { var (p, d) = SharpProbes.F_RawPixels(); return (p, d); });
        Bench("sharp", SharpProbes.Bench);
#else
        Add(new ProbeResult("all", "sharp", "blocked", "Release build of SixLabors.ImageSharp.Drawing 3.1.3 requires a Six Labors licence key (build error 'No Six Labors license found'); not bypassed", 0, null, null));
#endif

        var env = Environment(outDir);
        string json = JsonSerializer.Serialize(new { env, results }, Json);
        File.WriteAllText(Path.Combine(outDir, $"{prefix}results.json"), json);
        // The CI artifact globs only *.png, so a copy with a .png name carries results.json out of the runners.
        File.WriteAllText(Path.Combine(outDir, $"{prefix}results.json.png"), json);
        return results;
    }

    private static object Environment(string outDir)
    {
        string baseDir = AppContext.BaseDirectory;
        var files = Directory.EnumerateFiles(baseDir, "*", SearchOption.AllDirectories)
            .Where(f => f.Contains("SkiaSharp", StringComparison.OrdinalIgnoreCase) || f.Contains("SixLabors", StringComparison.OrdinalIgnoreCase))
            .Where(f => !f.EndsWith(".pdb") && !f.EndsWith(".xml"))
            .Select(f => new { path = Path.GetRelativePath(baseDir, f), bytes = new FileInfo(f).Length })
            .OrderBy(f => f.path).ToList();
        return new
        {
            os = RuntimeInformation.OSDescription,
            arch = RuntimeInformation.OSArchitecture.ToString(),
            rid = RuntimeInformation.RuntimeIdentifier,
            framework = RuntimeInformation.FrameworkDescription,
            osRelease = File.Exists("/etc/os-release") ? File.ReadAllText("/etc/os-release") : null,
            uid = File.Exists("/proc/self/status") ? File.ReadLines("/proc/self/status").FirstOrDefault(l => l.StartsWith("Uid:")) : null,
            files,
        };
    }
}
