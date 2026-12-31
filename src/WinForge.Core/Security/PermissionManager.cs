using WinForge.Common.Enums;

namespace WinForge.Core.Security;

public interface IPermissionManager
{
    bool HasPermission(string requesterId, PermissionType permission);
    void GrantPermission(string requesterId, PermissionType permission);
    void RevokePermission(string requesterId, PermissionType permission);
    IReadOnlyList<PermissionType> GetPermissions(string requesterId);
}

public class PermissionManager : IPermissionManager
{
    private readonly Dictionary<string, HashSet<PermissionType>> _grants = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    public bool HasPermission(string requesterId, PermissionType permission)
    {
        lock (_lock)
        {
            // Core WinForge built-in modules are trusted by default
            if (requesterId.StartsWith("WinForge.Module.", StringComparison.OrdinalIgnoreCase) ||
                requesterId.StartsWith("WinForge.App", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return _grants.TryGetValue(requesterId, out var set) && set.Contains(permission);
        }
    }

    public void GrantPermission(string requesterId, PermissionType permission)
    {
        lock (_lock)
        {
            if (!_grants.TryGetValue(requesterId, out var set))
            {
                set = new HashSet<PermissionType>();
                _grants[requesterId] = set;
            }
            set.Add(permission);
        }
    }

    public void RevokePermission(string requesterId, PermissionType permission)
    {
        lock (_lock)
        {
            if (_grants.TryGetValue(requesterId, out var set))
            {
                set.Remove(permission);
            }
        }
    }

    public IReadOnlyList<PermissionType> GetPermissions(string requesterId)
    {
        lock (_lock)
        {
            return _grants.TryGetValue(requesterId, out var set) ? set.ToList() : Array.Empty<PermissionType>();
        }
    }
}
