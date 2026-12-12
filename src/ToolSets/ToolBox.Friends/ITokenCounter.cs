namespace ToolBox.Friends;

/// <summary>Estimates how many tokens a text costs. An estimate: the real tokenizer belongs to the model.</summary>
public interface ITokenCounter
{
    int Count(string text);
}

/// <summary>About four characters per token: good enough for English, and the engine learns a per-model correction on top.</summary>
public sealed class CharsPerFourTokenCounter : ITokenCounter
{
    public int Count(string text) => string.IsNullOrEmpty(text) ? 0 : (text.Length + 3) / 4;
}
