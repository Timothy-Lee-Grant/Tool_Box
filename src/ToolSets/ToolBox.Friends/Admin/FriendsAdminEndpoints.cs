using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using ToolBox.Core.Health;
using ToolBox.Core.Toolsets;

namespace ToolBox.Friends.Admin;

/// <summary>
/// The AI Friends admin routes under <c>/api/v1/friends</c> (ADR-035, ADR-037). Called once from the Host's
/// <c>MapAdminApi()</c> with the admin group, so every route here is already behind the plane-separation and guard
/// middlewares. This is admin-plane code, so the folder is in CODEOWNERS.
/// <para>
/// A group-level filter checks the toolset gate before any handler runs: a route cannot forget it, and a stopped toolset
/// never reaches a store (so nothing is created on disk). The services are registered while the toolset is off (ADR-018)
/// but are only resolved by handlers, which run after the filter.
/// </para>
/// </summary>
public static class FriendsAdminEndpoints
{
    public static RouteGroupBuilder Map(RouteGroupBuilder admin)
    {
        ArgumentNullException.ThrowIfNull(admin);
        RouteGroupBuilder group = admin.MapGroup("/friends");
        group.AddEndpointFilter(ToolsetGate);

        // The last Ollama probe result as the registry holds it ("ok" or "unavailable: ..."; never the URL).
        group.MapGet("/status", (ComponentStatusRegistry registry) =>
            Results.Ok(new { llm = registry.Snapshot().GetValueOrDefault(OllamaProbe.Component) }));

        // Probes now and records the result unless the toolset was stopped meanwhile (the probe's own lifecycle flag).
        // A down Ollama is a normal answer (200 with the label), not an error: the client asked what the state is.
        group.MapPost("/recheck", async (OllamaProbe probe, CancellationToken ct) =>
            Results.Ok(new { llm = await probe.ProbeAsync(ct) }));

        return group;
    }

    private static async ValueTask<object?> ToolsetGate(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var board = context.HttpContext.RequestServices.GetRequiredService<ToolsetStatusBoard>();
        if (board.Get(FriendsSettings.ToolsetId).Status != ToolsetStatus.On)
            return FriendsProblems.ToolsetOff();
        return await next(context);
    }
}
