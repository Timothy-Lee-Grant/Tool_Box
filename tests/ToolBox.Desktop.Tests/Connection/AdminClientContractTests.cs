using ToolBox.Core.Instance;
using ToolBox.Core.Admin;
using ToolBox.Desktop.Connection;

namespace ToolBox.Desktop.Tests.Connection;

/// <summary>
/// Layer 3: the real AdminClient against the real Host as a child process, in the shape of
/// BackgroundHostContractTests (E2E project). This is the ONLY guard that Desktop's own DTOs match Host's internal
/// views. It also proves the Host's own host.json URLs pass <see cref="LoopbackUrl"/>: if the Host ever wrote a form
/// the check rejects, the locator step here fails.
/// </summary>
[Trait("Category", "E2E")]
public sealed class AdminClientContractTests
{
    private static readonly TimeSpan Ready = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [E2EFact]
    public async Task AdminClient_FullLifecycle_AgainstTheRealHost()
    {
        await using HostProcess host = HostProcess.Start();
        await host.WaitUntilReadyAsync(Ready);

        try
        {
            // Locator: real host.json, real probe, Host's URLs pass the loopback check.
            var running = Assert.IsType<HostRunning>(await new HostLocator(host.Dir).LocateAsync());

            using var client = new AdminClient(running.AdminUrl, new AdminTokenStore(host.TokenPath), timeout: TimeSpan.FromSeconds(15));

            // Status + toolsets: the fields Desktop reads.
            var status = Assert.IsType<AdminOk<StatusDto>>(await client.GetStatusAsync(Ct)).Value;
            Assert.False(string.IsNullOrWhiteSpace(status.Status));
            Assert.False(string.IsNullOrWhiteSpace(status.Version));
            AssertToolsets(status.Toolsets);
            var toolsets = Assert.IsType<AdminOk<ToolsetsDto>>(await client.GetToolsetsAsync(Ct)).Value.Toolsets;
            AssertToolsets(toolsets);
            Assert.True(toolsets["basics"].Desired);

            // Writes are intents (ADR-020): 202 now, the state shows on a later poll.
            Assert.IsType<AdminAccepted>(await client.SetEnabledAsync("basics", false, Ct));
            await PollAsync(client, t => !t["basics"].Desired);
            Assert.IsType<AdminAccepted>(await client.SetEnabledAsync("basics", true, Ct));
            await PollAsync(client, t => t["basics"].Desired);
            Assert.IsType<AdminAccepted>(await client.SetSettingsAsync("basics", new Dictionary<string, System.Text.Json.JsonElement>(), Ct));

            // An unknown toolset is problem+json with a code.
            var problem = Assert.IsType<AdminProblem>(await client.SetEnabledAsync("no-such-toolset", true, Ct));
            Assert.Equal(404, problem.Problem.Status);
            Assert.Equal("unknown-toolset", problem.Problem.Code);

            // Rotate: 204, the old token dies at once, and the very next call works because the token is re-read.
            string before = File.ReadAllText(host.TokenPath);
            Assert.IsType<AdminNoContent>(await client.RotateTokenAsync(Ct));
            Assert.NotEqual(before, File.ReadAllText(host.TokenPath));
            Assert.IsType<AdminOk<StatusDto>>(await client.GetStatusAsync(Ct));

            // Shutdown: 202, clean exit, host.json gone, so the locator now says not running.
            Assert.IsType<AdminAccepted>(await client.ShutdownAsync(Ct));
            Assert.Equal(0, await host.WaitForExitAsync(TimeSpan.FromSeconds(30)));
            Assert.IsType<HostNotRunning>(await new HostLocator(host.Dir).LocateAsync());
        }
        catch (Exception ex) when (ex is not Xunit.Sdk.XunitException)
        {
            throw new InvalidOperationException($"admin client contract failed; host output:\n{host.Output}", ex);
        }
    }

    private static void AssertToolsets(Dictionary<string, AdminToolsetDto> toolsets)
    {
        Assert.NotEmpty(toolsets);
        foreach (var (key, t) in toolsets)
        {
            Assert.Equal(key, t.Id);
            Assert.False(string.IsNullOrWhiteSpace(t.Name), $"{key} has no name");
            Assert.False(string.IsNullOrWhiteSpace(t.Description), $"{key} has no description");
            Assert.False(string.IsNullOrWhiteSpace(t.Actual), $"{key} has no actual state");
        }
    }

    /// <summary>The write returns before the reconciler applies it, so poll with a bound; never a fixed sleep.</summary>
    private static async Task PollAsync(AdminClient client, Func<Dictionary<string, AdminToolsetDto>, bool> done)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        while (true)
        {
            var current = Assert.IsType<AdminOk<ToolsetsDto>>(await client.GetToolsetsAsync(limit.Token)).Value.Toolsets;
            if (done(current)) return;
            await Task.Delay(200, limit.Token);
        }
    }
}
