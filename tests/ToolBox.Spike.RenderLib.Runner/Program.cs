// THROWAWAY spike code (issue #163). Not part of the product; never merged.
using ToolBox.Spike.RenderLib;

string outDir = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "spike-renderlib");
string prefix = args.Length > 1 ? args[1] : "spike-";
var results = SpikeRunner.RunAll(outDir, prefix, Console.WriteLine);
Console.WriteLine($"wrote {results.Count} results to {outDir}");
Console.WriteLine(File.ReadAllText(Path.Combine(outDir, $"{prefix}results.json")));
