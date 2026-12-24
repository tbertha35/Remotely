using Remotely.Shared.Dtos;
using System.Security.Cryptography;
using System.Text;

namespace Remotely.Server.Services;

public interface IDeviceAuthenticator
{
    /// <summary>
    /// Verifies that the caller owns the device ID that it's presenting.  A device's
    /// secret is recorded the first time it connects, and must match from then on.
    /// </summary>
    Task<Result> Authenticate(DeviceClientDto device);
}

public class DeviceAuthenticator(
    IDataService _dataService,
    IEnrollmentCodeService _enrollmentCodes,
    IHostEnvironment _hostEnvironment,
    ILogger<DeviceAuthenticator> _logger) : IDeviceAuthenticator
{
    public const int MinimumSecretLength = 32;

    // Prevents two connections from enrolling the same device at once.
    private static readonly SemaphoreSlim _enrollmentLock = new(1, 1);

    public static string HashSecret(string secret)
    {
        // The secret is 256 bits of random data, so a slow password hash isn't needed.
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
    }

    public async Task<Result> Authenticate(DeviceClientDto device)
    {
        if (string.IsNullOrWhiteSpace(device.ID) ||
            string.IsNullOrWhiteSpace(device.DeviceSecret) ||
            device.DeviceSecret.Length < MinimumSecretLength)
        {
            return Reject(device, "The agent did not provide a device secret.  It may need to be updated.");
        }

        var secretHash = HashSecret(device.DeviceSecret);

        await _enrollmentLock.WaitAsync();
        try
        {
            var existing = await _dataService.GetDevice(device.ID);

            if (!existing.IsSuccess)
            {
                var settings = await _dataService.GetSettings();
                if (!settings.AllowDeviceEnrollment)
                {
                    return Reject(device, "New device enrollment is disabled in the server config.");
                }

                // The debug agent uses a pre-defined device and has no installer to give it a code.
                if (!_hostEnvironment.IsDevelopment() &&
                    !_enrollmentCodes.TryUse(device.EnrollmentCode, device.OrganizationID, device.ID))
                {
                    return Reject(device, "The enrollment code is missing, expired, or was used by another device.");
                }

                return await _dataService.EnrollDevice(device.ID, device.OrganizationID, secretHash);
            }

            var savedHash = existing.Value.DeviceSecretHash;

            if (string.IsNullOrWhiteSpace(savedHash))
            {
                if (existing.Value.OrganizationID != device.OrganizationID)
                {
                    return Reject(device, "The organization ID doesn't match.");
                }

                _logger.LogInformation("Recording secret for existing device {deviceId}.", device.ID);
                return await _dataService.EnrollDevice(device.ID, device.OrganizationID, secretHash);
            }

            return CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(savedHash),
                    Encoding.UTF8.GetBytes(secretHash)) ?
                Result.Ok() :
                Reject(device, "The device secret is incorrect.");
        }
        finally
        {
            _enrollmentLock.Release();
        }
    }

    private Result Reject(DeviceClientDto device, string reason)
    {
        _logger.LogWarning(
            "Rejected device connection.  Device ID: {deviceId}.  IP: {ip}.  Reason: {reason}",
            device.ID,
            device.PublicIP,
            reason);
        return Result.Fail(reason);
    }
}
