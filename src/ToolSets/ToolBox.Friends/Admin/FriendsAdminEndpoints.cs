using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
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
/// never reaches a store (so nothing is created on disk).
/// <para>
/// Minimal APIs bind handler parameters BEFORE endpoint filters run. That is harmless for services (registered while the
/// toolset is off, ADR-018, with side-effect-free constructors), but a typed body parameter (a record, JsonElement or
/// [FromBody]) would be read and parsed before the gate and before any size limit. So no route here declares a bound body:
/// each handler reads its body itself with <see cref="BodyLimit.ReadJsonAsync"/>, which runs after the gate and enforces the cap.
/// </para>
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
        group.MapPost("/recheck", async ([FromServices] OllamaProbe probe, CancellationToken ct) =>
            Results.Ok(new { llm = await probe.ProbeAsync(ct) }));

        MapCharacters(group);
        MapModels(group);
        MapUser(group);
        FriendsConversationEndpoints.Map(group);
        return group;
    }

    private static IResult Json(int status, object value) =>
        Results.Json(value, FriendsJson.Options, statusCode: status);

    private static T? Deserialize<T>(JsonNode node) where T : class
    {
        try { return node.Deserialize<T>(FriendsJson.Options); }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException) { return null; }
    }

    private static void MapCharacters(RouteGroupBuilder group)
    {
        group.MapGet("/characters", async ([FromServices] ICharacterStore store, CancellationToken ct) =>
        {
            var listed = await store.ListAsync(ct);
            return Json(200, new { items = listed.Items, warnings = listed.Warnings });
        });

        group.MapGet("/characters/{id}", async (string id, [FromServices] ICharacterStore store, CancellationToken ct) =>
        {
            if (!FriendsIds.IsValid(id)) return UnknownCharacter();
            var loaded = await store.GetAsync(id, ct);
            return loaded.Value is null ? UnknownCharacter() : Json(200, new { character = loaded.Value, warnings = loaded.Warnings });
        });

        // Provenance, trustedBy and unknown in the body are ignored: a new character is always Authored with no trust, an existing one
        // keeps what is stored (Character.ApplyEdit). Trust has its own route.
        group.MapPut("/characters/{id}", async (string id, HttpRequest request, [FromServices] ICharacterStore store, CancellationToken ct) =>
        {
            if (!FriendsIds.IsValid(id))
                return FriendsProblems.Create(400, "invalid-character", "The character id is not valid.", "use 1 to 64 lowercase letters, digits and '-'");
            var (node, problem) = await BodyLimit.ReadJsonAsync(request, BodyLimit.JsonBytes, ct);
            if (problem is not null) return problem;
            var incoming = Deserialize<Character>(node!);
            if (incoming is null || string.IsNullOrWhiteSpace(incoming.Name))
                return FriendsProblems.Create(400, "invalid-character", "The character needs a name.");
            incoming = incoming with
            {
                Id = id,
                Description = incoming.Description ?? "", Personality = incoming.Personality ?? "",
                Scenario = incoming.Scenario ?? "", Greeting = incoming.Greeting ?? "",
                ExampleDialogue = incoming.ExampleDialogue ?? [], Tags = incoming.Tags ?? [],
            };
            var stored = (await store.GetAsync(id, ct)).Value;
            bool existed = stored is not null;
            // Unknown is for round-tripping cards via import/export, never for API edits: ignore the body's, keep the stored one.
            incoming = incoming with { Unknown = stored?.Unknown };
            var saved = await store.SaveAsync(incoming, ct);
            return Json(existed ? 200 : 201, new { character = saved });
        });

        group.MapDelete("/characters/{id}", async (string id, [FromServices] ICharacterStore store, CancellationToken ct) =>
            FriendsIds.IsValid(id) && await store.DeleteAsync(id, ct) ? Results.NoContent() : UnknownCharacter());

        group.MapPost("/characters/import", async (HttpRequest request, HttpResponse response, [FromServices] ICharacterStore store, CancellationToken ct) =>
        {
            var (node, problem) = await BodyLimit.ReadJsonAsync(request, BodyLimit.ImportBytes, ct);
            if (problem is not null) return problem;
            var outcome = await store.ImportAsync(node, ct);
            if (!outcome.Ok)
                return FriendsProblems.Create(400, "invalid-card", "The card could not be imported.", outcome.Error);
            var result = outcome.Result!;
            response.Headers.Location = $"/api/v1/friends/characters/{result.Character.Id}";
            return Json(201, new { character = result.Character, dropped = result.Dropped, warnings = Array.Empty<string>() });
        });

        // The only way to change trust (never a character save).
        group.MapPut("/characters/{id}/trust", async (string id, HttpRequest request, [FromServices] ICharacterStore store, CancellationToken ct) =>
        {
            if (!FriendsIds.IsValid(id)) return UnknownCharacter();
            var (node, problem) = await BodyLimit.ReadJsonAsync(request, BodyLimit.JsonBytes, ct);
            if (problem is not null) return problem;
            if (node is not JsonObject o || !o.ContainsKey("trustedBy")
                || o["trustedBy"] is not (null or JsonValue))
                return FriendsProblems.InvalidBody("expected {\"trustedBy\": \"<who>\" | null}");
            string? who;
            try { who = o["trustedBy"]?.GetValue<string>(); }
            catch (InvalidOperationException) { return FriendsProblems.InvalidBody("trustedBy must be a string or null"); }
            var updated = await store.SetTrustedByAsync(id, who, ct);
            return updated is null ? UnknownCharacter() : Json(200, new { character = updated });
        });
    }

    private static IResult UnknownCharacter() =>
        FriendsProblems.Create(404, "unknown-character", "There is no character with that id.");

    private static void MapModels(RouteGroupBuilder group)
    {
        // Profiles from models.json, each flagged with whether Ollama has the model (null when Ollama can't be asked).
        // Ollama being down is a normal answer: 200, the profiles still editable, installed empty.
        group.MapGet("/models", async ([FromServices] IModelProfileStore store, [FromServices] OllamaProbe probe, CancellationToken ct) =>
        {
            var listed = await store.ListAsync(ct);
            var (status, names) = await probe.ListModelsAsync(ct);
            bool asked = status == "ok";
            var profiles = listed.Items.Select(p =>
            {
                var node = JsonSerializer.SerializeToNode(p, FriendsJson.Options)!.AsObject();
                node["pulled"] = asked ? IsPulled(p.Model, names) : null;
                return node;
            }).ToArray();
            return Json(200, new { profiles, installed = names, ollama = status, warnings = listed.Warnings });
        });

        group.MapPut("/models/{id}", async (string id, HttpRequest request, [FromServices] IModelProfileStore store, CancellationToken ct) =>
        {
            if (!FriendsIds.IsValid(id))
                return FriendsProblems.Create(400, "invalid-model", "The model profile id is not valid.", "use 1 to 64 lowercase letters, digits and '-'");
            var (node, problem) = await BodyLimit.ReadJsonAsync(request, BodyLimit.JsonBytes, ct);
            if (problem is not null) return problem;
            var profile = Deserialize<ModelProfile>(node!);
            if (profile is null)
                return FriendsProblems.Create(400, "invalid-model", "The model profile is malformed.");
            try { return Json(200, new { profile = await store.SaveAsync(profile with { Id = id, KeepAlive = profile.KeepAlive ?? "" }, ct) }); }
            catch (ArgumentException ex) { return FriendsProblems.Create(400, "invalid-model", "The model profile was rejected.", ex.Message); }
        });

        // No "in use" check (decision on #189): a send to a missing profile answers model-profile-missing.
        group.MapDelete("/models/{id}", async (string id, [FromServices] IModelProfileStore store, CancellationToken ct) =>
            FriendsIds.IsValid(id) && await store.DeleteAsync(id, ct)
                ? Results.NoContent()
                : FriendsProblems.Create(404, "unknown-model", "There is no model profile with that id."));
    }

    /// <summary>"llama3" is pulled when Ollama lists "llama3" or "llama3:latest"; a tag with a colon must match exactly.</summary>
    private static bool IsPulled(string model, IReadOnlyList<string> names) =>
        names.Any(n => string.Equals(n, model, StringComparison.OrdinalIgnoreCase)
            || (!model.Contains(':') && string.Equals(n, model + ":latest", StringComparison.OrdinalIgnoreCase)));

    private static void MapUser(RouteGroupBuilder group)
    {
        group.MapGet("/user", async ([FromServices] IUserProfileStore store, CancellationToken ct) =>
        {
            var loaded = await store.GetAsync(ct);
            return Json(200, new { user = loaded.Value, warnings = loaded.Warnings });
        });

        group.MapPut("/user", async (HttpRequest request, [FromServices] IUserProfileStore store, CancellationToken ct) =>
        {
            var (node, problem) = await BodyLimit.ReadJsonAsync(request, BodyLimit.JsonBytes, ct);
            if (problem is not null) return problem;
            var profile = Deserialize<UserProfile>(node!);
            if (profile is null) return FriendsProblems.InvalidBody("expected {\"name\": \"...\", \"about\": \"...\"}");
            return Json(200, new { user = await store.SaveAsync(profile, ct) });
        });
    }

    private static async ValueTask<object?> ToolsetGate(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var board = context.HttpContext.RequestServices.GetRequiredService<ToolsetStatusBoard>();
        if (board.Get(FriendsSettings.ToolsetId).Status != ToolsetStatus.On)
            return FriendsProblems.ToolsetOff();
        return await next(context);
    }
}
