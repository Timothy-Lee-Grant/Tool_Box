using Microsoft.Extensions.AI;

namespace ToolBox.Friends;

/// <summary>
/// Everything the engine needs from a model vendor, in neutral terms. The implementation is the one adapter file
/// (<c>OllamaChatOptions.cs</c>); tests give the engine a fake.
/// </summary>
public interface IChatClientFactory
{
    /// <summary>A client for the profile's model. The engine disposes it after the call.</summary>
    IChatClient Create(ModelProfile profile);

    /// <summary>The request options for a profile: context size, keep-alive, and thinking only when the profile sets it.</summary>
    ChatOptions OptionsFor(ModelProfile profile);

    /// <summary>True when the failure means "that model is not installed on the server".</summary>
    bool IsModelNotInstalled(Exception error);
}
