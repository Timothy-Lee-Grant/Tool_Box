using System.Runtime.CompilerServices;

namespace ToolBox.Desktop.Tests.Connection;

// Copied from tests/ToolBox.E2E.Tests (xunit v2 FactAttribute) and ported to xunit v3 (ADR-026). Dedupe in #142.

/// <summary>A fact that only runs when <c>TOOLBOX_E2E=1</c>, so a plain <c>dotnet test</c> needs no child processes.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class E2EFactAttribute : FactAttribute
{
    public const string EnvVar = "TOOLBOX_E2E";

    public E2EFactAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (Environment.GetEnvironmentVariable(EnvVar) != "1")
            Skip = $"E2E test: set {EnvVar}=1 to run.";
    }
}
