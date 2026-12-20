using ToolBox.Chat;

// toolbox-chat: terminal client for AI Friends (#190). Exit codes are pinned in ExitCodes and the README.
if (!ChatOptions.TryParse(args, out ChatOptions options, out string? argError))
{
    Console.Error.WriteLine(argError);
    Console.Error.WriteLine(ChatOptions.Usage);
    return ExitCodes.InvalidArguments;
}
if (options.Help)
{
    Console.WriteLine(ChatOptions.Usage);
    return ExitCodes.Ok;
}

try
{
    HostConnection connection = await HostConnection.ConnectAsync(Environment.GetEnvironmentVariable);
    using var api = new FriendsApi(connection.AdminUrl, connection.Tokens);
    return await new ChatSession(api, new SystemConsole()).RunAsync(options);
}
catch (ChatExitException ex)
{
    Console.Error.WriteLine(ex.Message);
    return ex.Code;
}
catch (Exception ex) when (ex is not OutOfMemoryException)
{
    // Message only: never the stack, and nothing here has the token in it.
    Console.Error.WriteLine("Unexpected error: " + ex.Message);
    return ExitCodes.Unexpected;
}
