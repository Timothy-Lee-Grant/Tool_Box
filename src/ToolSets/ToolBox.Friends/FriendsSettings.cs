using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using ToolBox.Core;

namespace ToolBox.Friends;

/// <summary>
/// AI Friends' settings (ADR-032, ADR-033). A missing key means "default". Model knobs (keep_alive, num_ctx)
/// are not here: they belong to the model profile (F-C).
/// </summary>
public sealed partial record FriendsSettings(
    string OllamaUrl, bool AllowRemoteOllama, string DefaultModelId, int RequestTimeoutSeconds)
{
    public const string ToolsetId = "friends";

    public const string UrlKey = "ollamaUrl";
    public const string AllowRemoteKey = "allowRemoteOllama";
    public const string ModelKey = "defaultModelId";
    public const string TimeoutKey = "requestTimeoutSeconds";

    public const string DefaultUrl = "http://localhost:11434";
    public const string DefaultModel = "llama-3b";
    public const int DefaultTimeout = 120;
    public const int MinTimeout = 5;
    public const int CeilingTimeout = 600;

    public static FriendsSettings Defaults { get; } = new(DefaultUrl, false, DefaultModel, DefaultTimeout);

    [GeneratedRegex("^[a-z0-9-]{1,64}$")]
    private static partial Regex ModelIdShape();

    /// <summary>
    /// Pure and cheap, never resolves DNS (it runs on every roster refresh, even while the toolset is off):
    /// "local" is decided by name or literal IP only.
    /// </summary>
    public static IReadOnlyList<SettingsError> Validate(IReadOnlyDictionary<string, JsonElement> settings)
    {
        var errors = new List<SettingsError>();
        bool allowRemote = settings.TryGetValue(AllowRemoteKey, out var ar) && ar.ValueKind == JsonValueKind.True;

        foreach (var (key, value) in settings)
        {
            switch (key)
            {
                case UrlKey:
                    string? urlError = CheckUrl(value, allowRemote);
                    if (urlError is not null) errors.Add(new(key, urlError));
                    break;
                case AllowRemoteKey:
                    if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                        errors.Add(new(key, "must be true or false"));
                    break;
                case ModelKey:
                    if (value.ValueKind != JsonValueKind.String || !ModelIdShape().IsMatch(value.GetString()!))
                        errors.Add(new(key, "must be 1 to 64 characters: lowercase letters, digits and '-'"));
                    break;
                case TimeoutKey:
                    if (!TryInt(value, out int n) || n < MinTimeout || n > CeilingTimeout)
                        errors.Add(new(key, $"must be a whole number from {MinTimeout} to {CeilingTimeout}"));
                    break;
                default:
                    errors.Add(new(key, "unknown setting"));
                    break;
            }
        }
        return errors;
    }

    /// <summary>Settings as used at run time. Never throws: a bad or missing value is the default.</summary>
    public static FriendsSettings From(IReadOnlyDictionary<string, JsonElement> settings)
    {
        bool allowRemote = settings.TryGetValue(AllowRemoteKey, out var ar) && ar.ValueKind == JsonValueKind.True;

        string url = DefaultUrl;
        if (settings.TryGetValue(UrlKey, out var u) && CheckUrl(u, allowRemote) is null) url = u.GetString()!;

        string model = settings.TryGetValue(ModelKey, out var m)
            && m.ValueKind == JsonValueKind.String && ModelIdShape().IsMatch(m.GetString()!)
            ? m.GetString()! : DefaultModel;

        int timeout = settings.TryGetValue(TimeoutKey, out var t) && TryInt(t, out int n)
            ? Math.Clamp(n, MinTimeout, CeilingTimeout) : DefaultTimeout;

        return new(url, allowRemote, model, timeout);
    }

    private static string? CheckUrl(JsonElement v, bool allowRemote)
    {
        if (v.ValueKind != JsonValueKind.String) return "must be a text URL such as http://localhost:11434";
        if (!Uri.TryCreate(v.GetString(), UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https"))
            return "must be an absolute http or https URL such as http://localhost:11434";
        if (!string.IsNullOrEmpty(uri.UserInfo)) return "must not contain a user name or password";
        if (!allowRemote && !IsLocal(uri.Host))
            return "a non-loopback host needs allowRemoteOllama: true (loopback and host.docker.internal are always allowed)";
        return null;
    }

    /// <summary>localhost, 127.0.0.0/8, ::1 and host.docker.internal (traffic to it stays on the machine). Name or literal only.</summary>
    internal static bool IsLocal(string host)
    {
        host = host.Trim('[', ']');
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.Equals("host.docker.internal", StringComparison.OrdinalIgnoreCase)) return true;
        return IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip);
    }

    private static bool TryInt(JsonElement v, out int n)
    {
        n = 0;
        return v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out n);
    }
}
