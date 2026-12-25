using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ToolBox.E2E.Tests;

/// <summary>
/// AI Friends the way a person meets it (F-H, epic #184): the real Host and the real toolbox-chat as separate
/// processes, a fake Ollama, and a real restart in between. The in-process tests in Host.Tests own the contract detail
/// (busy, cancel, partial replies); only this one can show that the toggle, the settings and the conversation survive
/// a graceful shutdown and are read by the NEXT process.
/// </summary>
[Trait("Category", "E2E")]
public sealed class FriendsEndToEndTests
{
    private static readonly TimeSpan Ready = TimeSpan.FromSeconds(60);

    [E2EFact]
    public async Task AiFriends_IsOffByDefault_ChatsThroughTheStub_AndHistorySurvivesARestart()
    {
        await using FakeOllamaStub ollama = await FakeOllamaStub.StartAsync();
        // One instance dir for both host runs, owned by the test, so the restart provably reuses everything.
        string dir = Directory.CreateTempSubdirectory("toolbox-e2e-friends-").FullName;
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        string? conversationId = null;
        string[] firstRunIds;

        try
        {
            await using (HostProcess host = HostProcess.Start(dir))
            {
                string token = await host.WaitUntilReadyAsync(Ready);
                using var admin = new FriendsAdminClient(host, token);
                try
                {
                    // 1. Opt-in: a fresh host has AI Friends off, and says so.
                    var (offStatus, offBody) = await admin.SendAsync(HttpMethod.Get, "/friends/status", null, cts.Token);
                    Assert.Equal(HttpStatusCode.Conflict, offStatus);
                    Assert.Equal("toolset-off", (string?)offBody?["code"]);

                    // 2. Turn it on, pointed at the stub; wait until the probe sees Ollama.
                    await admin.EnableFriendsAsync(ollama.Url, cts.Token);

                    // 3. Seeds: both sample characters, and the stub's model flagged as pulled.
                    var (_, characters) = await admin.SendAsync(HttpMethod.Get, "/friends/characters", null, cts.Token);
                    string[] characterIds = characters!["items"]!.AsArray().Select(c => (string)c!["id"]!).ToArray();
                    Assert.Contains("juniper", characterIds);
                    Assert.Contains("ferris", characterIds);
                    var (_, models) = await admin.SendAsync(HttpMethod.Get, "/friends/models", null, cts.Token);
                    JsonNode profile = models!["profiles"]!.AsArray().Single(p => (string?)p!["model"] == FakeOllamaStub.ModelTag)!;
                    Assert.True((bool?)profile["pulled"]);

                    // 4. A conversation starts with the character's greeting, macros filled in.
                    var (createStatus, created) = await admin.SendAsync(HttpMethod.Post, "/friends/conversations", new { characterId = "juniper" }, cts.Token);
                    Assert.Equal(HttpStatusCode.Created, createStatus);
                    conversationId = (string)created!["conversation"]!["id"]!;
                    JsonNode greeting = Assert.Single(created["messages"]!.AsArray())!;
                    Assert.Equal("assistant", (string?)greeting["role"]);
                    Assert.StartsWith("Hey, you.", (string?)greeting["text"]);
                    Assert.DoesNotContain("{{", (string?)greeting["text"]);

                    // 5. Stream a reply: state thinking, tokens, done (not interrupted), and the text is exactly the stub's.
                    var frames = await admin.SendMessageAsync(conversationId, "Hello Juniper", cts.Token);
                    Assert.Equal("state", frames[0].Event);
                    Assert.Equal("thinking", (string?)frames[0].Data["value"]);
                    string streamed = string.Concat(frames.Where(f => f.Event == "token").Select(f => (string)f.Data["text"]!));
                    Assert.Equal(FakeOllamaStub.ReplyText, streamed);
                    var done = Assert.Single(frames, f => f.Event == "done");
                    Assert.False((bool)done.Data["interrupted"]!);
                    Assert.False(string.IsNullOrEmpty((string?)done.Data["messageId"]));

                    // 6. What the stub was actually sent: one streaming request, the profile's model, the character in
                    // the system prompt, and the user's message LAST (#208).
                    JsonElement sent = Assert.Single(ollama.ChatRequests).RootElement;
                    Assert.True(sent.GetProperty("stream").GetBoolean());
                    Assert.Equal(FakeOllamaStub.ModelTag, sent.GetProperty("model").GetString());
                    JsonElement[] sentMessages = sent.GetProperty("messages").EnumerateArray().ToArray();
                    Assert.Equal("system", sentMessages[0].GetProperty("role").GetString());
                    Assert.Contains("Juniper", sentMessages[0].GetProperty("content").GetString());
                    Assert.Equal("user", sentMessages[^1].GetProperty("role").GetString());

                    var (_, before) = await admin.SendAsync(HttpMethod.Get, $"/friends/conversations/{conversationId}", null, cts.Token);
                    firstRunIds = before!["messages"]!.AsArray().Select(m => (string)m!["id"]!).ToArray();
                    Assert.Equal(3, firstRunIds.Length); // greeting, user, assistant

                    // 7a. Graceful shutdown: 202, exit 0, host.json removed.
                    var (stopStatus, _) = await admin.SendAsync(HttpMethod.Post, "/shutdown", null, cts.Token);
                    Assert.Equal(HttpStatusCode.Accepted, stopStatus);
                    Assert.Equal(0, await host.WaitForExitAsync(TimeSpan.FromSeconds(30)));
                    Assert.False(File.Exists(host.HostJsonPath), "host.json must be removed on a clean shutdown");
                }
                catch (Exception ex) when (ex is not Xunit.Sdk.XunitException)
                {
                    throw new InvalidOperationException($"first host run failed; host output:\n{host.Output}", ex);
                }
            }

            // 7b. Restart on the SAME instance dir (same desired-state file, same token path) and the same stub.
            await using (HostProcess host2 = HostProcess.Start(dir))
            {
                string token2 = await host2.WaitUntilReadyAsync(Ready);
                Assert.Equal(dir, host2.Dir);
                Assert.Equal(Path.Combine(dir, "host.json"), host2.HostJsonPath);
                Assert.True(File.Exists(host2.HostJsonPath));
                using var admin = new FriendsAdminClient(host2, token2);
                try
                {
                    // No toggle: AI Friends comes back on by itself, and settings (the stub's URL) with it.
                    await admin.WaitForLlmOkAsync(cts.Token);

                    // 8. History intact: same messages, ids and texts, and the list still has the conversation.
                    var (_, after) = await admin.SendAsync(HttpMethod.Get, $"/friends/conversations/{conversationId}", null, cts.Token);
                    string[] afterIds = after!["messages"]!.AsArray().Select(m => (string)m!["id"]!).ToArray();
                    Assert.Equal(firstRunIds, afterIds);
                    JsonArray msgs = after["messages"]!.AsArray();
                    Assert.Equal("Hello Juniper", (string?)msgs[1]!["text"]);
                    Assert.Equal(FakeOllamaStub.ReplyText, (string?)msgs[2]!["text"]);
                    var (_, list) = await admin.SendAsync(HttpMethod.Get, "/friends/conversations", null, cts.Token);
                    Assert.Contains(list!["items"]!.AsArray(), i => (string?)i!["header"]?["id"] == conversationId);

                    // 9. The history is fed back to the model: the next request carries the earlier turns.
                    var frames = await admin.SendMessageAsync(conversationId!, "Do you remember me?", cts.Token);
                    Assert.Single(frames, f => f.Event == "done");
                    Assert.Equal(2, ollama.ChatRequests.Count);
                    string all = ollama.ChatRequests[1].RootElement.GetProperty("messages").GetRawText();
                    Assert.Contains("Hello Juniper", all);
                    Assert.Contains(FakeOllamaStub.ReplyText, all);
                    Assert.Contains("Do you remember me?", all);
                }
                catch (Exception ex) when (ex is not Xunit.Sdk.XunitException)
                {
                    throw new InvalidOperationException($"second host run failed; host output:\n{host2.Output}", ex);
                }
            }
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (Exception) { }
        }
    }

    [E2EFact]
    public async Task ToolboxChat_ExitCodes_AndAReplyThroughTheStub()
    {
        await using FakeOllamaStub ollama = await FakeOllamaStub.StartAsync();
        string dir = Directory.CreateTempSubdirectory("toolbox-e2e-chat-").FullName;
        string emptyDir = Directory.CreateTempSubdirectory("toolbox-e2e-chat-none-").FullName;
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        TimeSpan limit = TimeSpan.FromSeconds(60);

        try
        {
            // No host running: exit 2.
            var none = await ChatProcess.RunAsync(emptyDir, "hello\n/quit\n", limit, "--character", "juniper");
            Assert.True(none.ExitCode == 2, $"expected exit 2 with no host, got {none.ExitCode}:\n{none.Output}");

            await using HostProcess host = HostProcess.Start(dir);
            string token = await host.WaitUntilReadyAsync(Ready);
            using var admin = new FriendsAdminClient(host, token);
            try
            {
                // AI Friends off: exit 3.
                var off = await ChatProcess.RunAsync(dir, "hello\n/quit\n", limit, "--character", "juniper");
                Assert.True(off.ExitCode == 3, $"expected exit 3 with AI Friends off, got {off.ExitCode}:\n{off.Output}");

                // On: piped "hello" then /quit exits 0 and the reply reached the stub and came back.
                await admin.EnableFriendsAsync(ollama.Url, cts.Token);
                var on = await ChatProcess.RunAsync(dir, "hello\n/quit\n", limit, "--character", "juniper");
                Assert.True(on.ExitCode == 0, $"expected exit 0, got {on.ExitCode}:\n{on.Output}");
                Assert.Contains(FakeOllamaStub.ReplyText, on.Output);
                JsonElement sent = Assert.Single(ollama.ChatRequests).RootElement;
                JsonElement[] messages = sent.GetProperty("messages").EnumerateArray().ToArray();
                Assert.Equal("hello", messages[^1].GetProperty("content").GetString());
            }
            catch (Exception ex) when (ex is not Xunit.Sdk.XunitException)
            {
                throw new InvalidOperationException($"toolbox-chat scenario failed; host output:\n{host.Output}", ex);
            }
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (Exception) { }
            try { Directory.Delete(emptyDir, recursive: true); } catch (Exception) { }
        }
    }
}
