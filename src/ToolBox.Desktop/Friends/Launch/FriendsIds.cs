namespace ToolBox.Desktop.Friends.Launch;

/// <summary>
/// Desktop's own copy of the Friends id rule (1 to 64 of a-z, 0-9, '-'); Desktop may not reference the toolset (ADR-003, ADR-026).
/// A contract test compares it with the real one. Ids are checked again right before they reach a command line.
/// </summary>
public static class FriendsIds
{
    public const int MaxLength = 64;

    public static bool IsValid(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > MaxLength) return false;
        foreach (char c in id)
            if (!(c is >= 'a' and <= 'z' || c is >= '0' and <= '9' || c == '-')) return false;
        return true;
    }
}
