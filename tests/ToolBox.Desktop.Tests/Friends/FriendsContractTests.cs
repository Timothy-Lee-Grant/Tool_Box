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
