namespace ToolBox.Chat;

/// <summary>Numbered pickers. Return the chosen index, <see cref="ExtraChoice"/> for the extra option, or null at end of input.</summary>
public static class Picker
{
    public const int ExtraChoice = -1;

    public static int? Pick(IChatConsole console, string title, IReadOnlyList<string> labels, int defaultIndex = -1, string? extraLabel = null)
    {
        while (true)
        {
            console.WriteLine(title);
            for (int i = 0; i < labels.Count; i++)
                console.WriteLine($"  {i + 1,2}. {labels[i]}" + (i == defaultIndex ? console.Dim("  (Enter)") : ""));
            if (extraLabel is not null) console.WriteLine($"   n. {extraLabel}");
            console.Write("> ");
            string? line = console.ReadLine()?.Trim();
            if (line is null) return null;
            if (line.Length == 0 && defaultIndex >= 0) return defaultIndex;
            if (extraLabel is not null && line.Equals("n", StringComparison.OrdinalIgnoreCase)) return ExtraChoice;
            if (int.TryParse(line, out int n) && n >= 1 && n <= labels.Count) return n - 1;
            console.WriteLine(console.Red("Type one of the numbers shown."));
        }
    }
}
