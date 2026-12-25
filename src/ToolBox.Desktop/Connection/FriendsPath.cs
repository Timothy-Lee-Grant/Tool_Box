namespace ToolBox.Desktop.Connection;

/// <summary>
/// The allow-list for <see cref="IAdminClient.SendJsonAsync"/> (ADR-039). A path is allowed only if it starts with
/// <c>friends/</c> and every character is a letter, digit, '-', '_' or '/', with no empty segment. That one rule
/// rejects absolute URLs (':'), <c>..</c> and its percent-encoded forms ('.' and '%'), backslashes, a smuggled '?' or '#',
/// whitespace and control characters. It is deliberately stricter than needed (ids are lowercase), because the
/// door must not become a way to reach the rest of the admin API.
/// </summary>
public static class FriendsPath
{
    private const string Prefix = "friends/";

    public static bool IsAllowed(string? path)
    {
        if (path is null || path.Length <= Prefix.Length || !path.StartsWith(Prefix, StringComparison.Ordinal)) return false;
        char previous = '/';
        foreach (char c in path)
        {
            bool ok = c is >= 'a' and <= 'z' || c is >= 'A' and <= 'Z' || c is >= '0' and <= '9' || c is '-' or '_' or '/';
            if (!ok || c == '/' && previous == '/') return false;
            previous = c;
        }
        return previous != '/';
    }
}
