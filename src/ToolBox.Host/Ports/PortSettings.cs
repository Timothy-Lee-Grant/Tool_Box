using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Configuration;

namespace ToolBox.Host.Ports;

/// <summary>One service's resolved, validated bind.</summary>
internal sealed record ServiceBinding(string Service, string Name, int Port, IPAddress Address)
{
    public string PortKey => PortTable.PortKey(Name);
    public string AddressKey => PortTable.AddressKey(Name);

    /// <summary>"http://127.0.0.1:8080" — IPv6 addresses are bracketed.</summary>
    public string Url
    {
        get
        {
            string host = Address.AddressFamily == AddressFamily.InterNetworkV6
                ? $"[{Address}]" : Address.ToString();
            return $"http://{host}:{Port}";
        }
    }
}

/// <summary>Invalid port configuration — fails startup loudly with a message naming the key.</summary>
internal sealed class PortConfigurationException(string message) : Exception(message);

/// <summary>The four resolved bindings. Port 0 means "OS picks" (tests).</summary>
internal sealed record PortSettings(ServiceBinding Mcp, ServiceBinding Admin, ServiceBinding Viewer, ServiceBinding PaintViewer)
{
    public static PortSettings Resolve(IConfiguration config)
    {
        var settings = new PortSettings(
            ResolveOne(config, PortTable.Mcp, "MCP"),
            ResolveOne(config, PortTable.Admin, "admin API"),
            ResolveOne(config, PortTable.Viewer, "viewer"),
            ResolveOne(config, PortTable.PaintViewer, "Paint viewer"));

        // Brainstorm 004: the admin API is loopback-only. Refuse rather than warn.
        if (!IPAddress.IsLoopback(settings.Admin.Address))
            throw new PortConfigurationException(
                $"{settings.Admin.AddressKey} is '{settings.Admin.Address}', but the admin API must bind to a loopback address " +
                "(127.0.0.1 or ::1). It is never exposed beyond this machine.");

        var all = new[] { settings.Mcp, settings.Admin, settings.Viewer, settings.PaintViewer };
        foreach (var group in all.Where(b => b.Port != 0).GroupBy(b => b.Port).Where(g => g.Count() > 1))
        {
            string names = string.Join(" and ", group.Select(b => $"{b.Service} ({b.PortKey})"));
            throw new PortConfigurationException($"{names} are both configured for port {group.Key}. Each service needs its own port.");
        }

        return settings;
    }

    private static ServiceBinding ResolveOne(IConfiguration config, string name, string service)
    {
        string portKey = PortTable.PortKey(name), addressKey = PortTable.AddressKey(name);

        string? rawPort = config[portKey];
        if (!int.TryParse(rawPort, NumberStyles.None, CultureInfo.InvariantCulture, out int port) || port is < 0 or > 65535)
            throw new PortConfigurationException($"{portKey} is '{rawPort}' ({service}); expected a port number 0-65535.");

        string? rawAddress = config[addressKey];
        if (!IPAddress.TryParse(rawAddress, out IPAddress? address))
            throw new PortConfigurationException($"{addressKey} is '{rawAddress}' ({service}); expected an IP address such as 127.0.0.1 or 0.0.0.0.");

        return new ServiceBinding(service, name, port, address);
    }
}

/// <summary>
/// The Paint <c>viewerPort</c> setting must not equal another service's port (P-F). The Paint toolset cannot see the
/// port table, so the Host checks it where a settings write passes through (ADR-033). Reads the config with the table
/// defaults as fallback, so it does not depend on <see cref="PortTable.AddDefaults"/> having run.
/// </summary>
internal static class PaintViewerPortCheck
{
    /// <summary>The service already using <paramref name="port"/> (e.g. "MCP (Ports:Mcp:Port)"), or null.</summary>
    public static string? FindClash(IConfiguration config, int port)
    {
        foreach (var (name, label) in new[] { (PortTable.Mcp, "MCP"), (PortTable.Admin, "admin API"), (PortTable.Viewer, "Voxel viewer") })
        {
            string key = PortTable.PortKey(name);
            string? raw = config[key] ?? PortTable.Defaults[key];
            if (int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out int other) && other == port)
                return $"{label} ({key})";
        }
        return null;
    }
}
