namespace ToolBox.E2E.Tests;

/// <summary>Normalises version strings so "2.0.0-alpha", "2.0.0+abc" and "2.0.0.0" compare equal.</summary>
internal static class VersionPad
{
    /// <summary>
    /// Drops a SemVer prerelease ("-alpha") or build ("+sha") suffix, then pads to four parts.
    /// System.Version cannot hold a suffix, and Version.Parse leaves unset parts at -1.
    /// </summary>
    public static Version Pad(string v)
    {
        int cut = v.IndexOfAny(['-', '+']);
        var p = Version.Parse(cut >= 0 ? v[..cut] : v);
        return new Version(p.Major, Math.Max(p.Minor, 0), Math.Max(p.Build, 0), Math.Max(p.Revision, 0));
    }
}
