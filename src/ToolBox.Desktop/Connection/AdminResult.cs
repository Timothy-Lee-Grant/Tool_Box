namespace ToolBox.Desktop.Connection;

/// <summary>
/// What an admin call produced. Expected failures are values the UI renders, not exceptions (only caller
/// cancellation throws). Writes are intents (ADR-020): <see cref="AdminAccepted"/> means "recorded", never "applied";
/// the new state arrives with the next poll.
/// </summary>
public abstract record AdminResult;

/// <summary>200 with a body that parsed.</summary>
public sealed record AdminOk<T>(T Value) : AdminResult;

/// <summary>Any 2xx from <see cref="IAdminClient.SendJsonAsync"/>: the status and the raw body (maybe empty) for the caller to parse.</summary>
public sealed record AdminJson(int Status, string Body) : AdminResult;

/// <summary>202: the intent is durable and a reconcile is queued.</summary>
public sealed record AdminAccepted : AdminResult;

/// <summary>204 (token rotate). The caller's next request re-reads the token file.</summary>
public sealed record AdminNoContent : AdminResult;

/// <summary>The fields of an RFC 9457 problem+json body the GUI uses. All three are null if the body was not parseable.</summary>
public sealed record ProblemInfo(int Status, string? Title, string? Code, string? Detail = null, string? HostVersion = null)
{
    /// <summary><see cref="Code"/> of a 2xx whose body this GUI could not read: usually a host of a different version.</summary>
    public const string UnreadableCode = "unreadable-response";
}

/// <summary>409, e.g. a toolset pinned by the host's environment.</summary>
public sealed record AdminConflict(ProblemInfo Problem) : AdminResult;

/// <summary>Any other non-success, any unexpected status, or a success whose body could not be parsed. Never silent success.</summary>
public sealed record AdminProblem(ProblemInfo Problem) : AdminResult;

/// <summary>401 twice: the token was re-read once and still refused.</summary>
public sealed record AdminUnauthorized : AdminResult;

/// <summary>Connection refused, reset or an HttpClient timeout. Transient: the host may be starting or stopping.</summary>
public sealed record AdminUnreachable(string Reason) : AdminResult;

/// <summary>The token file is missing, empty or unreadable (not told apart, ADR-027). Carries the path, never any contents.</summary>
public sealed record AdminTokenUnavailable(string TokenPath) : AdminResult
{
    public string Message => $"Can't read the admin token at {TokenPath}.";
}
