using System.Collections.Concurrent;

namespace Corvus.Api.Services.Deployments;

public interface IDeploymentLockManager
{
    bool TryAcquireLock(string containerId, out IDisposable releaser);
    bool IsLocked(string containerId);
}

public sealed class DeploymentLockManager : IDeploymentLockManager
{
    private readonly ConcurrentDictionary<string, Lease> _locks = new(StringComparer.OrdinalIgnoreCase);

    public bool TryAcquireLock(string containerId, out IDisposable releaser)
    {
        var lease = new Lease(this, containerId);
        releaser = lease;
        return !string.IsNullOrWhiteSpace(containerId) && _locks.TryAdd(containerId, lease);
    }

    public bool IsLocked(string containerId) =>
        !string.IsNullOrWhiteSpace(containerId) && _locks.ContainsKey(containerId);

    private sealed class Lease(DeploymentLockManager owner, string key) : IDisposable
    {
        public void Dispose()
        {
            if (!string.IsNullOrWhiteSpace(key))
                owner._locks.TryRemove(new KeyValuePair<string, Lease>(key, this));
        }
    }
}
