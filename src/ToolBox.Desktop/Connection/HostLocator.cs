using ToolBox.Core.Instance;

namespace ToolBox.Desktop.Connection;

/// <summary>
/// Desktop's door to the shared <see cref="HostFinder"/> (moved to Core so the terminal client can use
/// the same loopback validation). Behaviour is unchanged: production uses <see cref="InstanceLock.DefaultDirectory"/>
/// and nothing else. The Host's <c>Instance:Dir</c> override lives in an internal Host type Desktop may not reference
/// (ADR-026), so a host started with a non-default directory is not found until a GUI setting exists (ADR-027).
/// </summary>
public sealed class HostLocator
{
    private readonly HostFinder _inner;

    public HostLocator(string? directory = null, Func<HostInfo, Task<bool>>? probe = null) =>
        _inner = new HostFinder(directory ?? InstanceLock.DefaultDirectory(), probe);

    public Task<HostState> LocateAsync() => _inner.LocateAsync();
}
