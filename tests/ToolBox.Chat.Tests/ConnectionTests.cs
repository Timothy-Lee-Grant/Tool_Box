using ToolBox.Core.Instance;

namespace ToolBox.Chat.Tests;

public sealed class ConnectionTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("toolbox-chat-conn-").FullName;
    private string TokenPath => Path.Combine(_dir, "admin-token");

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private Func<string, string?> Env(bool instance = true, bool token = true) => name => name switch
    {
        HostConnection.InstanceDirVariable when instance => _dir,
        HostConnection.TokenPathVariable when token => TokenPath,
        _ => null,
    };

    private void WriteHost(string mcp = "http://127.0.0.1:5000/mcp", string admin = "http://127.0.0.1:5001") =>
        HostInfoFile.Write(_dir, new HostInfo(1, DateTimeOffset.UtcNow, "1", mcp, admin));

    private static Task<bool> Up(HostInfo _) => Task.FromResult(true);

    private async Task<ChatExitException> Fails(Func<string, string?> env, Func<HostInfo, Task<bool>>? probe = null) =>
        await Assert.ThrowsAsync<ChatExitException>(() => HostConnection.ConnectAsync(env, probe ?? Up));

    [Fact]
    public async Task A_running_host_with_a_token_connects_using_both_environment_overrides()
    {
        WriteHost();
        File.WriteAllText(TokenPath, "secret-token\n");

        var c = await HostConnection.ConnectAsync(Env(), Up);

        Assert.Equal(5001, c.AdminUrl.Port);
        Assert.Equal(TokenPath, c.Tokens.Path);
    }

    [Fact]
    public async Task Without_the_instance_variable_a_host_in_a_custom_folder_is_not_found()
    {
        WriteHost();
        File.WriteAllText(TokenPath, "t");
        // The default folder is the user's real one; the probe must never run for a folder with no host.json there.
        var ex = await Fails(Env(instance: false), _ => Task.FromResult(false));
        Assert.Equal(ExitCodes.HostUnreachable, ex.Code);
    }

    [Fact]
    public async Task No_host_json_or_a_stale_one_is_exit_2_with_a_start_hint()
    {
        var none = await Fails(Env());
        Assert.Equal(ExitCodes.HostUnreachable, none.Code);
        Assert.Contains("isn't running", none.Message);

        WriteHost();
        var stale = await Fails(Env(), _ => Task.FromResult(false));
        Assert.Equal(ExitCodes.HostUnreachable, stale.Code);
    }

    [Theory]
    [InlineData("http://evil.example:5001")]
    [InlineData("http://localhost:5001")]
    [InlineData("http://user:pw@127.0.0.1:5001")]
    public async Task A_tampered_host_json_is_refused_before_the_probe_or_any_token_read(string admin)
    {
        WriteHost(admin: admin);
        File.WriteAllText(TokenPath, "secret-token");
        int probes = 0;

        var ex = await Fails(Env(), _ => { probes++; return Task.FromResult(true); });

        Assert.Equal(ExitCodes.HostUnreachable, ex.Code);
        Assert.Contains("isn't on this computer", ex.Message);
        Assert.Equal(0, probes);
        Assert.DoesNotContain("secret-token", ex.Message);
    }

    [Fact]
    public async Task A_missing_or_empty_token_names_the_path_only()
    {
        WriteHost();
        var missing = await Fails(Env());
        Assert.Equal(ExitCodes.HostUnreachable, missing.Code);
        Assert.Contains(TokenPath, missing.Message);

        File.WriteAllText(TokenPath, "   \n");
        Assert.Equal(ExitCodes.HostUnreachable, (await Fails(Env())).Code);
    }

    [Fact]
    public async Task The_tamper_message_follows_the_typed_kind_not_the_wording_of_the_reason()
    {
        WriteHost(admin: "http://evil.example:5001");
        var tampered = await Fails(Env());
        Assert.Contains("isn't on this computer", tampered.Message);

        // A stale host.json whose reason text happens to mention "loopback" must still get the plain hint.
        WriteHost();
        var stale = await Fails(Env(), _ => Task.FromResult(false));
        Assert.Contains("isn't running", stale.Message);
        Assert.DoesNotContain("isn't on this computer", stale.Message);
    }
}
