namespace ToolBox.Desktop.Connection;

/// <summary>
/// The client-side counterpart to ADR-021 (see ADR-027). <c>host.json</c> is a hint any process under the user's
/// account could rewrite; if the GUI followed a tampered <c>adminUrl</c> it would send the admin bearer token to
/// another machine. So a URL is accepted only in the forms the Host itself writes (<c>BackgroundMode.Reachable</c>):
/// scheme <c>http</c>, host <c>127.0.0.1</c> or <c>[::1]</c>, an explicit port, no credentials.
/// <c>localhost</c> is NOT accepted: the Host never writes it, and a name can resolve elsewhere.
/// </summary>
public static class LoopbackUrl
{
    public static bool TryParse(string? text, out Uri uri)
    {
        uri = null!;
        if (!Uri.TryCreate(text, UriKind.Absolute, out Uri? parsed)) return false;
        if (parsed.Scheme != Uri.UriSchemeHttp) return false;
        if (parsed.UserInfo.Length > 0) return false;
        if (parsed.Host is not ("127.0.0.1" or "[::1]")) return false;
        if (parsed.IsDefaultPort || parsed.Port <= 0) return false;
        uri = parsed;
        return true;
    }
}
