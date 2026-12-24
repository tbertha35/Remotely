using Microsoft.Extensions.Caching.Memory;
using System.Security.Cryptography;

namespace Remotely.Server.Services;

public interface IEnrollmentCodeService
{
    string Create(string organizationId);

    /// <summary>
    /// Checks the code and ties it to the device.  The same device can use it again
    /// (e.g. if it lost its connection while enrolling), but no other device can.
    /// </summary>
    bool TryUse(string? code, string? organizationId, string? deviceId);
}

/// <summary>
/// Creates the codes that new devices need.  They're only kept in
/// memory, so unused codes stop working when the server restarts.
/// </summary>
public class EnrollmentCodeService : IEnrollmentCodeService
{
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromHours(24);

    private readonly MemoryCache _codes = new(new MemoryCacheOptions());

    public static bool IsValidFormat(string? code)
    {
        return code?.Length == 32 && code.All(char.IsAsciiHexDigitLower);
    }

    public string Create(string organizationId)
    {
        var code = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        _codes.Set(code, new CodeEntry(organizationId), CodeLifetime);
        return code;
    }

    public bool TryUse(string? code, string? organizationId, string? deviceId)
    {
        if (!IsValidFormat(code) ||
            string.IsNullOrWhiteSpace(deviceId) ||
            !_codes.TryGetValue(code!, out CodeEntry? entry) ||
            entry is null ||
            !string.Equals(entry.OrganizationId, organizationId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        lock (entry)
        {
            entry.DeviceId ??= deviceId;
            return entry.DeviceId == deviceId;
        }
    }

    private class CodeEntry(string organizationId)
    {
        public string? DeviceId { get; set; }
        public string OrganizationId { get; } = organizationId;
    }
}
