using Microsoft.Extensions.Caching.Memory;
using Remotely.Shared.Helpers;
using System.Diagnostics.CodeAnalysis;

namespace Remotely.Server.Services;

/// <summary>
/// What an expiring token can be used for.  Each token is given to one device,
/// for one command, script run, or file transfer.
/// </summary>
public record ExpiringTokenGrant(string DeviceId)
{
    public IReadOnlyCollection<string> FileIds { get; init; } = [];
    public Guid? SavedScriptId { get; init; }
    public int? ScriptRunId { get; init; }
    public string? SenderConnectionId { get; init; }
    public string? SenderUserName { get; init; }
}

public interface IExpiringTokenService
{
    string GetToken(DateTimeOffset expiration, ExpiringTokenGrant grant);
    bool TryGetGrant(string token, [NotNullWhen(true)] out ExpiringTokenGrant? grant);
}

public class ExpiringTokenService : IExpiringTokenService
{
    private static readonly MemoryCache _tokenCache = new(new MemoryCacheOptions());

    public string GetToken(DateTimeOffset expiration, ExpiringTokenGrant grant)
    {
        var token = RandomGenerator.GenerateString(36);
        _tokenCache.Set(token, grant, expiration);
        return token;
    }

    public bool TryGetGrant(string token, [NotNullWhen(true)] out ExpiringTokenGrant? grant)
    {
        return _tokenCache.TryGetValue(token, out grant) && grant is not null;
    }
}
