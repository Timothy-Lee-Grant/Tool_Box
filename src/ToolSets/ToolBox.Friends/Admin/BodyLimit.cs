using Microsoft.AspNetCore.Http;

namespace ToolBox.Friends.Admin;

/// <summary>
/// Reads a request body up to a byte limit. Kestrel's own default is 30 MB, far too much for a chat message or a pasted
/// card, so each route states its own limit (import 1 MiB, a message 64 KiB) and answers 413 problem+json past it.
/// </summary>
public static class BodyLimit
{
    public const int ImportBytes = 1024 * 1024;
    public const int MessageBytes = 64 * 1024;

    /// <summary>The body bytes, or a ready-made 413 / 400 result. Checks Content-Length first, then counts while reading (chunked bodies).</summary>
    public static async Task<(byte[]? Body, IResult? Problem)> ReadAsync(HttpRequest request, int limit, CancellationToken ct)
    {
        if (request.ContentLength is { } declared && declared > limit)
            return (null, FriendsProblems.PayloadTooLarge(limit));

        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > limit) return (null, FriendsProblems.PayloadTooLarge(limit));
            buffer.Write(chunk, 0, read);
        }
        return (buffer.ToArray(), null);
    }
}
