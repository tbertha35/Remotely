using System.Collections.Concurrent;

namespace Remotely.Server.Services;

/// <summary>
/// Keeps track of when a user's access changes, so pages and remote control
/// sessions that are already open don't keep using the old access.
/// </summary>
public interface IUserAccessTracker
{
    int GetVersion(string? userId);
    void AccessChanged(string userId);
}

public class UserAccessTracker : IUserAccessTracker
{
    private readonly ConcurrentDictionary<string, int> _versions = new();

    public void AccessChanged(string userId)
    {
        _versions.AddOrUpdate(userId, 1, (_, version) => version + 1);
    }

    public int GetVersion(string? userId)
    {
        return userId is not null && _versions.TryGetValue(userId, out var version) ? version : 0;
    }
}
