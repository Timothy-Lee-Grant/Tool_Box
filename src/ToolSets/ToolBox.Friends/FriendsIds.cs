using System.Text;

namespace ToolBox.Friends;

/// <summary>
/// The one rule for ids that name things AI Friends stores (characters, model profiles, conversations):
/// 1 to 64 characters, lowercase letters, digits and '-'. Ids become file names (F-C step 2), so this
/// rule is also the path-traversal guard: a store never builds a path from an id that failed it.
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

    /// <summary>A valid id derived from a display name: lowercased, other runs of characters become one '-'. Never empty.</summary>
    public static string Slug(string? name, string fallback = "character")
    {
        var sb = new StringBuilder();
        bool pendingDash = false;
        foreach (char raw in name ?? "")
        {
            char c = char.ToLowerInvariant(raw);
            if (c is >= 'a' and <= 'z' || c is >= '0' and <= '9')
            {
                if (pendingDash && sb.Length > 0) sb.Append('-');
                pendingDash = false;
                sb.Append(c);
            }
            else pendingDash = true;
            if (sb.Length >= MaxLength) break;
        }
        return sb.Length == 0 ? fallback : sb.ToString();
    }

    /// <summary>
    /// <paramref name="baseId"/> if it is free, else <c>baseId-2</c>, <c>-3</c> and so on (the base is shortened so the
    /// result stays within the length limit).
    /// </summary>
    public static string MakeUnique(string baseId, Func<string, bool> exists)
    {
        if (!exists(baseId)) return baseId;
        for (int n = 2; ; n++)
        {
            string suffix = "-" + n;
            string head = baseId.Length + suffix.Length > MaxLength ? baseId[..(MaxLength - suffix.Length)] : baseId;
            string candidate = head + suffix;
            if (!exists(candidate)) return candidate;
        }
    }
}
