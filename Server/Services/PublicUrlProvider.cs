using Microsoft.AspNetCore.Http;
using Remotely.Server.Models;

namespace Remotely.Server.Services;

public interface IPublicUrlProvider
{
    /// <summary>
    /// The address from the server config, or null if it isn't set.  Use this for anything
    /// that's sent to someone else, since the request's Host header can be faked.
    /// </summary>
    Task<string?> GetConfiguredUrl();

    /// <summary>
    /// The configured address, or the one that the request was sent to.
    /// Returns null if the request's address isn't valid.
    /// </summary>
    Task<string?> GetUrl(HttpRequest request);
}

public class PublicUrlProvider(IDataService _dataService) : IPublicUrlProvider
{
    /// <summary>
    /// Removes any path from the URL.  Returns null if it isn't a valid HTTP(S) address.
    /// </summary>
    public static string? Normalize(string? url)
    {
        return
            Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) &&
            uri.UserInfo.Length == 0 &&
            uri.HostNameType is UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6 ?
                uri.GetLeftPart(UriPartial.Authority) :
                null;
    }

    public async Task<string?> GetConfiguredUrl()
    {
        var settings = await _dataService.GetSettings();
        return Normalize(settings.PublicUrl);
    }

    public async Task<string?> GetUrl(HttpRequest request)
    {
        var settings = await _dataService.GetSettings();
        var scheme = settings.ForceClientHttps ? "https" : request.Scheme;
        return Normalize(settings.PublicUrl) ?? Normalize($"{scheme}://{request.Host}");
    }
}
