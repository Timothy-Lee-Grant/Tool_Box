using System.Text;
using ToolBox.Chat.Sse;

namespace ToolBox.Chat.Tests;

public class SseReaderTests
{
    private static async Task<List<ChatStreamEvent>> Read(Stream s)
    {
        var all = new List<ChatStreamEvent>();
        await foreach (var e in SseReader.ReadAsync(s)) all.Add(e);
        return all;
    }

    private static Task<List<ChatStreamEvent>> Read(string text) => Read(new MemoryStream(Encoding.UTF8.GetBytes(text)));

    /// <summary>Delivers at most <c>chunk</c> bytes per read, to prove frames are reassembled.</summary>
    private sealed class Trickle(byte[] bytes, int chunk) : Stream
    {
        private int _pos;
        public override int Read(byte[] buffer, int offset, int count)
        {
            int n = Math.Min(Math.Min(count, chunk), bytes.Length - _pos);
            Array.Copy(bytes, _pos, buffer, offset, n);
            _pos += n;
            return n;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private const string Full =
        "event: state\ndata: {\"value\":\"thinking\"}\n\n" +
        "event: token\ndata: {\"text\":\"Hi\"}\n\n" +
        "event: done\ndata: {\"messageId\":\"m1\",\"finish\":\"stop\",\"interrupted\":false}\n\n";

    [Fact]
    public async Task Parses_each_event_type()
    {
        var e = await Read(Full + "event: error\ndata: {\"code\":\"model-error\",\"message\":\"x\",\"partial\":true}\n\n");
        Assert.Equal(new ChatStreamEvent.State("thinking"), e[0]);
        Assert.Equal(new ChatStreamEvent.Token("Hi"), e[1]);
        Assert.Equal(new ChatStreamEvent.Done("m1", "stop", false), e[2]);
        Assert.Equal(new ChatStreamEvent.Error("model-error", "x", true), e[3]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(7)]
    public async Task A_frame_split_across_reads_is_reassembled(int chunk)
    {
        var e = await Read(new Trickle(Encoding.UTF8.GetBytes(Full), chunk));
        Assert.Equal(3, e.Count);
    }

    [Fact]
    public async Task A_multibyte_character_split_across_reads_survives()
    {
        const string frame = "event: token\ndata: {\"text\":\"héllo 😀 世界\"}\n\n";
        var e = await Read(new Trickle(Encoding.UTF8.GetBytes(frame), 1));
        Assert.Equal(new ChatStreamEvent.Token("héllo 😀 世界"), Assert.Single(e));
    }

    [Fact]
    public async Task Crlf_line_endings_work() =>
        Assert.Equal(3, (await Read(Full.Replace("\n", "\r\n"))).Count);

    [Fact]
    public async Task Comments_and_unknown_events_are_ignored()
    {
        var e = await Read(": keep-alive\n\nevent: emotion\ndata: {\"name\":\"joy\"}\n\nevent: token\ndata: {\"text\":\"a\"}\n\n: again\n\n");
        Assert.Equal(new ChatStreamEvent.Token("a"), Assert.Single(e));
    }

    [Fact]
    public async Task Multi_line_data_is_joined_with_a_newline()
    {
        // JSON allows a newline between tokens, so this is one valid object split over two data lines.
        var e = await Read("event: token\ndata: {\"text\":\ndata: \"x\"}\n\n");
        Assert.Equal(new ChatStreamEvent.Token("x"), Assert.Single(e));
    }

    [Fact]
    public async Task A_frame_cut_off_by_the_end_of_the_stream_is_dropped()
    {
        var e = await Read("event: token\ndata: {\"text\":\"a\"}\n\nevent: token\ndata: {\"text\":\"b\"}");
        Assert.Equal(new ChatStreamEvent.Token("a"), Assert.Single(e));
    }

    [Fact]
    public async Task Bad_json_in_a_known_event_becomes_a_local_error_not_a_crash()
    {
        var e = await Read("event: token\ndata: {nope\n\nevent: token\ndata: {\"text\":\"ok\"}\n\n");
        Assert.Equal(ChatStreamEvent.BadStreamCode, Assert.IsType<ChatStreamEvent.Error>(e[0]).Code);
        Assert.Equal(new ChatStreamEvent.Token("ok"), e[1]);
    }

    [Fact]
    public async Task A_known_event_missing_a_field_is_a_local_error()
    {
        var e = await Read("event: token\ndata: {}\n\n");
        Assert.Equal(ChatStreamEvent.BadStreamCode, Assert.IsType<ChatStreamEvent.Error>(Assert.Single(e)).Code);
    }
}
