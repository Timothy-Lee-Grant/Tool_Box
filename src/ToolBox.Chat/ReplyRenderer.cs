using ToolBox.Chat.Sse;

namespace ToolBox.Chat;

public enum ReplyOutcome
{
    /// <summary>done: the reply is saved (see <c>Interrupted</c>).</summary>
    Saved,
    /// <summary>error event: shown text (if any) was not saved.</summary>
    Failed,
    /// <summary>state idle with no done: cancelled, nothing saved.</summary>
    CancelledNothingSaved,
    /// <summary>The stream ended with no done, error or idle: the caller must find out what happened.</summary>
    Dropped,
}

/// <summary>Writes one reply as its events arrive and remembers how it ended (the event contract of ADR-037).</summary>
public sealed class ReplyRenderer(IChatConsole console, string name)
{
    private bool _tokensShown, _sawIdle, _sawEnd;
    private bool _cancelAsked;

    public ReplyOutcome? Outcome { get; private set; }
    public string? SavedMessageId { get; private set; }

    public void Handle(ChatStreamEvent ev, bool cancelAsked)
    {
        _cancelAsked = cancelAsked;
        switch (ev)
        {
            case ChatStreamEvent.State s:
                if (s.Value == "idle") _sawIdle = true;
                break;
            case ChatStreamEvent.Token t:
                if (!_tokensShown) console.Write(console.Cyan(name + ": "));
                _tokensShown = true;
                console.Write(t.Text);
                break;
            case ChatStreamEvent.Done d:
                _sawEnd = true;
                SavedMessageId = d.MessageId;
                Outcome = ReplyOutcome.Saved;
                EndLine();
                if (d.Interrupted)
                    console.WriteLine(console.Dim(cancelAsked ? "^C — stopped; the part above was saved." : "(interrupted; the part above was saved)"));
                else if (d.Finish == "length")
                    console.WriteLine(console.Dim("(the model hit its length limit)"));
                break;
            case ChatStreamEvent.Error e:
                _sawEnd = true;
                Outcome = ReplyOutcome.Failed;
                EndLine();
                foreach (string line in ErrorText.ForStreamError(e.Code, e.Message)) console.WriteLine(console.Red(line));
                if (e.Partial || (e.Code == ChatStreamEvent.BadStreamCode && _tokensShown))
                    console.WriteLine(console.Yellow("[not saved] the text above was cut off by an error and will not be in your history."));
                break;
        }
    }

    /// <summary>Call when the stream has ended (or been cut). Sets the outcome for the cases that have no done/error event.</summary>
    public ReplyOutcome Finish(bool localCancel)
    {
        if (Outcome is { } o) return o;
        EndLine();
        if (_sawIdle && !_sawEnd || localCancel)
        {
            console.WriteLine(console.Dim(_cancelAsked || localCancel ? "^C — cancelled; nothing saved." : "(cancelled; nothing saved)"));
            Outcome = ReplyOutcome.CancelledNothingSaved;
            return ReplyOutcome.CancelledNothingSaved;
        }
        Outcome = ReplyOutcome.Dropped;
        return ReplyOutcome.Dropped;
    }

    private bool _lineOpen => _tokensShown && !_ended;
    private bool _ended;
    private void EndLine()
    {
        if (_lineOpen) console.WriteLine();
        _ended = true;
    }
}
