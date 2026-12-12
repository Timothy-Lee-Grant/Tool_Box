using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace ToolBox.Core;

/// <summary>
/// One toolset's listing in the catalog: what it is, and how to switch it on.
/// This is data plus a delegate — no plugin loading (ADR-003). <paramref name="Register"/>
/// takes a plain <see cref="IServiceCollection"/> so Core stays free of any MCP package.
/// </summary>
/// <param name="Id">Short stable lowercase id used in configuration, e.g. "basics".</param>
/// <param name="Name">Human-readable name, e.g. "Basics".</param>
/// <param name="Description">One sentence: what the toolset provides.</param>
/// <param name="Register">Adds the toolset's tools, services and hosted services. Never called for a disabled toolset.</param>
/// <param name="ValidateSettings">
/// Optional (ADR-032). Given the toolset's whole settings object, returns the problems found (empty = valid).
/// Plain data in, plain data out, no DI, so the host can run it for a toolset that is switched off. Null means
/// the toolset accepts any settings. Missing keys mean "default", so a validator checks only what is present.
/// </param>
public sealed record ToolsetCatalogEntry(
    string Id,
    string Name,
    string Description,
    Action<IServiceCollection> Register,
    Func<IReadOnlyDictionary<string, JsonElement>, IReadOnlyList<SettingsError>>? ValidateSettings = null);

/// <summary>
/// One problem with a toolset's settings. <paramref name="Key"/> is the offending setting's name, or empty
/// when the problem spans several keys. <paramref name="Message"/> is shown to the user, so keep it short
/// and do not echo large values.
/// </summary>
public sealed record SettingsError(string Key, string Message);
