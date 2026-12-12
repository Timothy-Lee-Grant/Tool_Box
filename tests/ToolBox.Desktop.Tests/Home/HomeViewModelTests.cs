using Microsoft.Extensions.Time.Testing;
using ToolBox.Desktop.Connection;
using ToolBox.Desktop.Home;

namespace ToolBox.Desktop.Tests.Home;

/// <summary>Layer 1: the view model with a fake host connection and a fake clock. No Avalonia.</summary>
public class HomeViewModelTests
{
    private readonly FakeHostConnection _conn = new();
    private readonly FakeTimeProvider _time = new();
    private readonly HomeViewModel _vm;

    public HomeViewModelTests() => _vm = new HomeViewModel(_conn, _time, a => a());

    private FakeAdminClient Client => _conn.Client;

    [Fact]
    public async Task Rows_render_sorted_by_name_with_host_state()
    {
        Client.Status = FakeAdminClient.Ok(
            FakeAdminClient.Row("b", "Beta", "on"),
            FakeAdminClient.Row("a", "Alpha", "off"),
            FakeAdminClient.Row("c", "Gamma", "failed", reason: "boom"));

        await _vm.PollAsync();

        Assert.Equal(["Alpha", "Beta", "Gamma"], _vm.Rows.Select(r => r.Name));
        Assert.Equal(BannerKind.Connected, _vm.Banner);
        Assert.Equal("on", _vm.Rows[1].DisplayState);
        Assert.True(_vm.Rows[1].IsOn);
        Assert.False(_vm.Rows[0].IsOn);
        Assert.Equal("boom", _vm.Rows[2].Reason);
        Assert.Equal("Alpha description", _vm.Rows[0].Description);
    }

    private static AdminToolsetDto Raw(string? id, string name) =>
        new(id!, name, "", false, false, "off", null, null, null);

    [Fact]
    public async Task Toolsets_without_ids_do_not_crash_and_show_the_mismatch_banner()
    {
        Client.Status = new AdminOk<StatusDto>(new StatusDto("ok", "0.9-old", "00:00:01", null, null,
            new() { ["a"] = Raw(null, "Alpha"), ["b"] = Raw(null, "Beta") }));

        await _vm.PollAsync();

        Assert.Empty(_vm.Rows);
        Assert.Equal(BannerKind.Unreachable, _vm.Banner);
        Assert.Contains("format", _vm.BannerText);
        Assert.Contains("0.9-old", _vm.BannerDetail);
    }

    [Fact]
    public async Task Duplicate_ids_do_not_crash_and_keep_one_row()
    {
        Client.Status = FakeAdminClient.Ok(FakeAdminClient.Row("a", "Alpha", "off"), FakeAdminClient.Row("b", "Beta", "off"));
        await _vm.PollAsync();

        Client.Status = new AdminOk<StatusDto>(new StatusDto("ok", "1.0", "00:00:01", null, null,
            new() { ["x"] = Raw("a", "Zed"), ["y"] = Raw("a", "Alpha"), ["z"] = Raw("b", "Beta") }));
        await _vm.PollAsync();

        Assert.Equal(["a", "b"], _vm.Rows.Select(r => r.Id).Order());
        Assert.Equal(BannerKind.Unreachable, _vm.Banner);
    }

    [Fact]
    public async Task Unreadable_status_shows_the_host_version_in_the_banner()
    {
        Client.Status = new AdminProblem(new ProblemInfo(200, "x", ProblemInfo.UnreadableCode, null, "0.9-old"));
        await _vm.PollAsync();
        Assert.Contains("format", _vm.BannerText);
        Assert.Contains("0.9-old", _vm.BannerDetail);
    }

    [Fact]
    public async Task An_exception_while_applying_a_poll_becomes_a_banner()
    {
        var vm = new HomeViewModel(_conn, _time, a => a());
        vm.Rows.CollectionChanged += (_, _) => throw new InvalidOperationException("boom");
        Client.Status = FakeAdminClient.Ok(FakeAdminClient.Row("a", "Alpha", "off"));

        await vm.PollAsync();

        Assert.Equal(BannerKind.Unreachable, vm.Banner);
    }

    [Fact]
    public async Task Unknown_actual_is_shown_raw_without_crashing()
    {
        Client.Status = FakeAdminClient.Ok(FakeAdminClient.Row("a", "Alpha", "hibernating"));
        await _vm.PollAsync();
        Assert.Equal("hibernating", _vm.Rows[0].DisplayState);
        Assert.False(_vm.Rows[0].IsOn);
    }

    [Fact]
    public async Task Rows_are_updated_in_place_and_removed_when_the_host_drops_them()
    {
        Client.Status = FakeAdminClient.Ok(FakeAdminClient.Row("a", "Alpha", "off"), FakeAdminClient.Row("b", "Beta", "off"));
        await _vm.PollAsync();
        var first = _vm.Rows[0];

        Client.Status = FakeAdminClient.Ok(FakeAdminClient.Row("a", "Alpha", "on"));
        await _vm.PollAsync();

        Assert.Single(_vm.Rows);
        Assert.Same(first, _vm.Rows[0]);
        Assert.Equal("on", first.Actual);
    }

    [Fact]
    public async Task Pinned_row_cannot_toggle_and_sends_nothing()
    {
        Client.Status = FakeAdminClient.Ok(FakeAdminClient.Row("a", "Alpha", "on", pinnedBy: "environment"));
        await _vm.PollAsync();
        var row = _vm.Rows[0];

        Assert.False(row.CanToggle);
        Assert.False(row.ToggleCommand.CanExecute(null));
        Assert.Equal("Set by environment", row.PinnedLabel);
        await _vm.ToggleAsync(row);
        Assert.Empty(Client.SetCalls);
    }

    [Fact]
    public async Task Toggle_goes_pending_polls_once_and_clears_on_the_matching_state()
    {
        Client.Status = FakeAdminClient.Ok(FakeAdminClient.Row("a", "Alpha", "off"));
        await _vm.PollAsync();
        var row = _vm.Rows[0];
        int before = Client.StatusCalls;

        await _vm.ToggleAsync(row); // host still reports off after the immediate poll

        Assert.Equal([("a", true)], Client.SetCalls);
        Assert.Equal(before + 1, Client.StatusCalls);
        Assert.True(row.IsPending);
        Assert.Equal("starting", row.DisplayState);
        Assert.False(row.CanToggle);

        Client.Status = FakeAdminClient.Ok(FakeAdminClient.Row("a", "Alpha", "starting"));
        await _vm.PollAsync();
        Assert.True(row.IsPending);

        Client.Status = FakeAdminClient.Ok(FakeAdminClient.Row("a", "Alpha", "on"));
        await _vm.PollAsync();
        Assert.False(row.IsPending);
        Assert.Equal("on", row.DisplayState);
        Assert.True(row.CanToggle);
    }

    [Fact]
    public async Task Pending_clears_on_failed_and_shows_the_reason()
    {
        Client.Status = FakeAdminClient.Ok(FakeAdminClient.Row("a", "Alpha", "off"));
        await _vm.PollAsync();
        var row = _vm.Rows[0];
        await _vm.ToggleAsync(row);

        Client.Status = FakeAdminClient.Ok(FakeAdminClient.Row("a", "Alpha", "failed", reason: "no good"));
        await _vm.PollAsync();

        Assert.False(row.IsPending);
        Assert.Equal("failed", row.DisplayState);
        Assert.Equal("no good", row.Reason);
        Assert.False(row.IsOn);
    }

    [Fact]
    public async Task Stuck_toggle_times_out_after_ten_seconds()
    {
        Client.Status = FakeAdminClient.Ok(FakeAdminClient.Row("a", "Alpha", "off"));
        await _vm.PollAsync();
        var row = _vm.Rows[0];
        await _vm.ToggleAsync(row);

        _time.Advance(TimeSpan.FromSeconds(9));
        await _vm.PollAsync();
        Assert.True(row.IsPending);

        _time.Advance(TimeSpan.FromSeconds(2));
        await _vm.PollAsync();
        Assert.False(row.IsPending);
        Assert.Equal("off", row.DisplayState);
        Assert.True(row.HasNote);
    }

    [Fact]
    public async Task Conflict_is_not_pending_and_resyncs_from_the_next_poll()
    {
        Client.Status = FakeAdminClient.Ok(FakeAdminClient.Row("a", "Alpha", "off"));
        await _vm.PollAsync();
        var row = _vm.Rows[0];
        Client.SetEnabledResult = new AdminConflict(new ProblemInfo(409, "pinned", "pinned"));
        Client.Status = FakeAdminClient.Ok(FakeAdminClient.Row("a", "Alpha", "off", pinnedBy: "environment"));

        await _vm.ToggleAsync(row);

        Assert.False(row.IsPending);
        Assert.True(row.IsPinned);
        Assert.False(row.CanToggle);
    }

    [Fact]
    public async Task Polling_runs_only_while_visible_and_resumes_with_an_immediate_poll()
    {
        Assert.False(_vm.IsPolling);
        _vm.SetVisible(true);
        Assert.Equal(1, Client.StatusCalls);

        _time.Advance(HomeViewModel.PollInterval);
        Assert.Equal(2, Client.StatusCalls);

        _vm.SetVisible(false);
        Assert.False(_vm.IsPolling);
        _time.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(2, Client.StatusCalls);

        _vm.SetVisible(true);
        Assert.Equal(3, Client.StatusCalls);
        _time.Advance(HomeViewModel.PollInterval);
        Assert.Equal(4, Client.StatusCalls);
    }

    [Fact]
    public async Task A_tick_while_a_poll_is_in_flight_is_skipped()
    {
        Client.Gate = new TaskCompletionSource<AdminResult>();
        _vm.SetVisible(true);
        Assert.Equal(1, _conn.ConnectCalls);

        _time.Advance(HomeViewModel.PollInterval);
        _time.Advance(HomeViewModel.PollInterval);
        Assert.Equal(1, _conn.ConnectCalls);

        Client.Gate.SetResult(FakeAdminClient.Ok(FakeAdminClient.Row("a", "Alpha", "on")));
        await Task.Yield();
        Assert.Single(_vm.Rows);

        Client.Gate = null;
        _time.Advance(HomeViewModel.PollInterval);
        Assert.Equal(2, _conn.ConnectCalls);
    }

    [Fact]
    public async Task Host_not_running_then_appearing_flips_the_banner_without_a_restart()
    {
        _conn.Result = new HostUnavailable("No host.json");
        await _vm.PollAsync();
        Assert.Equal(BannerKind.NotRunning, _vm.Banner);
        Assert.Equal("Tool_Box is not running", _vm.BannerText);

        _conn.Result = new HostConnected(Client);
        Client.Status = FakeAdminClient.Ok(FakeAdminClient.Row("a", "Alpha", "on"));
        await _vm.PollAsync();
        Assert.Equal(BannerKind.Connected, _vm.Banner);
        Assert.Single(_vm.Rows);
    }

    [Theory]
    [InlineData("token", BannerKind.TokenUnavailable)]
    [InlineData("unauthorized", BannerKind.Unauthorized)]
    [InlineData("unreachable", BannerKind.Unreachable)]
    public async Task Each_failure_has_its_own_banner_and_dims_the_rows_without_clearing(string failure, BannerKind expected)
    {
        Client.Status = FakeAdminClient.Ok(FakeAdminClient.Row("a", "Alpha", "on"));
        await _vm.PollAsync();

        Client.Status = failure switch
        {
            "token" => new AdminTokenUnavailable("/x/admin-token"),
            "unauthorized" => new AdminUnauthorized(),
            _ => new AdminUnreachable("refused"),
        };
        await _vm.PollAsync();

        Assert.Equal(expected, _vm.Banner);
        Assert.Single(_vm.Rows);
        Assert.True(_vm.Rows[0].IsStale);
        Assert.False(_vm.Rows[0].CanToggle);
        Assert.True(_vm.Rows[0].RowOpacity < 1);

        Client.Status = FakeAdminClient.Ok(FakeAdminClient.Row("a", "Alpha", "on"));
        await _vm.PollAsync();
        Assert.False(_vm.Rows[0].IsStale);
        Assert.Equal(BannerKind.Connected, _vm.Banner);
    }

    [Fact]
    public async Task Token_banner_shows_the_path_and_never_contents()
    {
        Client.Status = new AdminTokenUnavailable("/x/admin-token");
        await _vm.PollAsync();
        Assert.Equal("Can't read the admin token at /x/admin-token.", _vm.BannerDetail);
    }
}
