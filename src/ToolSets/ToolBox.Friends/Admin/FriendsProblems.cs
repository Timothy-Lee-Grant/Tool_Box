using Microsoft.AspNetCore.Http;

namespace ToolBox.Friends.Admin;

/// <summary>
/// RFC 9457 <c>application/problem+json</c> errors for the Friends admin routes (ADR-020 style). The shape matches the
/// Host's <c>AdminProblems</c> (status, title, and a stable <c>code</c> extension); that class is internal to the Host, so
/// the toolset has its own and a Host test pins the two shapes against each other. Clients switch on <c>code</c>, never on prose.
/// </summary>
public static class FriendsProblems
{
    public static IResult Create(int status, string code, string title, string? detail = null) =>
        Results.Problem(statusCode: status, title: title, detail: detail,
            extensions: new Dictionary<string, object?> { ["code"] = code });

    public static IResult ToolsetOff() =>
        Create(StatusCodes.Status409Conflict, "toolset-off", "AI Friends is off; turn it on first.");

    public static IResult PayloadTooLarge(int limitBytes) =>
        Create(StatusCodes.Status413PayloadTooLarge, "payload-too-large",
            $"The request body is larger than the {limitBytes} byte limit for this route.");

    public static IResult InvalidBody(string detail) =>
        Create(StatusCodes.Status400BadRequest, "invalid-body", "The request body was rejected.", detail);
}
