using System.Text.Json;
using ToolBox.Core.Admin;
using ToolBox.Core.Instance;
using ToolBox.Desktop.Connection;
using ToolBox.Desktop.Friends;
using ToolBox.Desktop.Friends.Launch;
using ToolBox.Desktop.Tests.Connection;

namespace ToolBox.Desktop.Tests.Friends;

/// <summary>
/// Layer 3: <see cref="FriendsClient"/> and Desktop's own DTOs against the real Host as a child process. This is the guard
/// that the wire shapes still match, and that Desktop's copy of the id rule agrees with the Host's. Needs <c>TOOLBOX_E2E=1</c>.
/// </summary>
[Trait("Category", "E2E")]
public sealed class FriendsContractTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [E2EFact]
    public async Task FriendsClient_and_the_id_rule_agree_with_the_real_host()
    {
        await using HostProcess host = HostProcess.Start();
        await host.WaitUntilReadyAsync(TimeSpan.FromSeconds(60));
        try
        {
            var running = Assert.IsType<HostRunning>(await new HostLocator(host.Dir).LocateAsync());
            using var admin = new AdminClient(running.AdminUrl, new AdminTokenStore(host.TokenPath), timeout: TimeSpan.FromSeconds(30));
            var friends = new FriendsClient(admin);

            // Off (or still starting): a normal answer, not an error.
            if (!(await friends.GetStatusAsync(Ct)).Ok)
            {
                Assert.IsType<AdminAccepted>(await admin.SetEnabledAsync("friends", true, Ct));
                await WaitUntilAsync(async () => (await friends.GetStatusAsync(Ct)).Ok);
            }

            var status = await friends.GetStatusAsync(Ct);
            Assert.True(status.Ok, status.Error);
            Assert.False(string.IsNullOrEmpty(status.Value!.Llm)); // a label, whether or not Ollama runs here

            var recheck = await friends.RecheckAsync(Ct);
            Assert.True(recheck.Ok, recheck.Error);
            Assert.False(string.IsNullOrEmpty(recheck.Value!.Llm));

            var characters = await friends.ListCharactersAsync(Ct);
            Assert.True(characters.Ok, characters.Error);
            Assert.NotNull(characters.Value!.Items);
            Assert.All(characters.Value.Items!, c => { Assert.True(FriendsIds.IsValid(c.Id)); Assert.False(string.IsNullOrEmpty(c.Name)); });

            var models = await friends.ListModelsAsync(Ct); // Ollama may be absent: still 200
            Assert.True(models.Ok, models.Error);
            Assert.NotNull(models.Value!.Profiles);
            Assert.All(models.Value.Profiles!, p => Assert.True(FriendsIds.IsValid(p.Id)));

            // The id rule: for each id the seam lets through, the host accepts a save exactly when Desktop says valid.
            string[] ids = ["a", "0", "a-b", "-", "a--b", "A", "ab_c", "Abc", new string('x', 64), new string('x', 65)];
            JsonElement body = JsonDocument.Parse("""{"name":"Contract probe"}""").RootElement.Clone();
            foreach (string id in ids)
            {
                AdminResult put = await admin.SendJsonAsync(HttpMethod.Put, $"friends/characters/{id}", body, Ct);
                bool hostAccepts = put is AdminJson;
                Assert.True(FriendsIds.IsValid(id) == hostAccepts, $"id '{id}': Desktop says {FriendsIds.IsValid(id)}, host accepted={hostAccepts}");
                if (hostAccepts) Assert.IsType<AdminJson>(await admin.SendJsonAsync(HttpMethod.Delete, $"friends/characters/{id}", null, Ct));
            }

            // Step 3: the write calls, with their real shapes.
            Assert.False((await friends.CharacterExistsAsync("contract-new", Ct)).Value); // 404 unknown-character means free
            var charBody = new System.Text.Json.Nodes.JsonObject { ["name"] = "Contract New", ["description"] = "d", ["tags"] = new System.Text.Json.Nodes.JsonArray("a") };
            var saved = await friends.SaveCharacterAsync("contract-new", charBody, Ct);
            Assert.True(saved.Ok, saved.Error);
            Assert.True(saved.Value!.Created);
            Assert.True((await friends.CharacterExistsAsync("contract-new", Ct)).Value);
            var again = await friends.SaveCharacterAsync("contract-new", charBody, Ct);
            Assert.False(again.Value!.Created); // 200: replaced, which the editor reports
            var loaded = await friends.GetCharacterAsync("contract-new", Ct);
            Assert.True(loaded.Ok, loaded.Error);
            Assert.Equal("Contract New", loaded.Value!["name"]!.GetValue<string>());
            Assert.Equal("authored", loaded.Value["provenance"]!.GetValue<string>());

            var card = JsonDocument.Parse("""{"spec":"chara_card_v3","spec_version":"3.0","data":{"name":"Contract Card","description":"x","personality":"","scenario":"","first_mes":"hi","mes_example":"","extensions":{"zzz":1}}}""").RootElement.Clone();
            var imported = await friends.ImportAsync(card, Ct);
            Assert.True(imported.Ok, imported.Error);
            string importedId = imported.Value!.Character!.Id;
            Assert.True(imported.Value.Character.IsImported);
            var trusted = await friends.SetTrustAsync(importedId, "desktop", Ct);
            Assert.True(trusted.Ok, trusted.Error);
            Assert.Equal("desktop", trusted.Value!["trustedBy"]!.GetValue<string>());
            Assert.True((await friends.SetTrustAsync(importedId, null, Ct)).Ok);

            var profile = JsonDocument.Parse("""{"provider":"ollama","model":"contract:1b","options":{"numCtx":2048},"keepAlive":"1m"}""").RootElement.Clone();
            Assert.True((await friends.SaveModelAsync("contract-model", profile, Ct)).Ok);
            var listed = await friends.ListModelsAsync(Ct);
            Assert.Contains("contract-model", listed.Value!.RawById!.Keys);
            Assert.DoesNotContain("pulled", listed.Value.RawById["contract-model"]);
            Assert.True((await friends.DeleteModelAsync("contract-model", Ct)).Ok);

            Assert.IsType<AdminJson>(await admin.SendJsonAsync(HttpMethod.Delete, "friends/characters/contract-new", null, Ct));
            Assert.IsType<AdminJson>(await admin.SendJsonAsync(HttpMethod.Delete, $"friends/characters/{importedId}", null, Ct));

            Assert.IsType<AdminAccepted>(await admin.ShutdownAsync(Ct));
            await host.WaitForExitAsync(TimeSpan.FromSeconds(30));
        }
        catch (Exception ex) when (ex is not Xunit.Sdk.XunitException)
        {
            throw new InvalidOperationException($"friends contract failed; host output:\n{host.Output}", ex);
        }
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(30);
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("the friends toolset did not turn on");
            await Task.Delay(200, Ct);
        }
    }
}
