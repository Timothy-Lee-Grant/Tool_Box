using System.Text;
using ToolBox.Desktop.Friends.Launch;

namespace ToolBox.Desktop.Friends;

/// <summary>
/// Desktop's copy of the host's slug rule (<c>FriendsIds.Slug</c>): a name becomes lowercase letters and digits with single
/// '-' between runs, at most 64 characters, "character" if nothing is left. The result always passes
/// <see cref="FriendsIds.IsValid"/>, and the "new character" flow still checks the id is free before saving.
/// </summary>
public static class FriendsSlug
{
    public const string Fallback = "character";

    public static string From(string? name)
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
            if (sb.Length >= FriendsIds.MaxLength) break;
        }
        return sb.Length == 0 ? Fallback : sb.ToString();
    }

    /// <summary>The id with a "-2", "-3" … suffix for attempt <paramref name="n"/> (2 or more), shortened to stay within the limit.</summary>
    public static string WithSuffix(string baseId, int n)
    {
        string suffix = "-" + n;
        string head = baseId.Length + suffix.Length > FriendsIds.MaxLength ? baseId[..(FriendsIds.MaxLength - suffix.Length)] : baseId;
        return head.TrimEnd('-') + suffix;
    }
}
