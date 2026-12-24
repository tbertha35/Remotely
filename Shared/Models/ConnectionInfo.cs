#nullable enable
namespace Remotely.Shared.Models;

public class ConnectionInfo
{
    private string? _host;

    public string DeviceID { get; set; } = Guid.NewGuid().ToString();

    /// <summary>
    /// Proves this device's identity to the server.  Never share or log this value.
    /// </summary>
    public string? DeviceSecret { get; set; }
    public string? Host
    {
        get
        {
            return _host?.Trim()?.TrimEnd('/');
        }
        set
        {
            _host = value?.Trim()?.TrimEnd('/');
        }
    }
    public string? OrganizationID { get; set; }
    public string? ServerVerificationToken { get; set; }

}
