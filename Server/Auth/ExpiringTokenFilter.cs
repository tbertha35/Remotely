using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Remotely.Server.Services;
using Remotely.Shared;

namespace Remotely.Server.Auth;

/// <summary>
/// Protects the endpoints that agents use to download scripts and files, and to
/// upload results.  The endpoint must check that the grant covers the request.
/// </summary>
public class ExpiringTokenFilter(
    IExpiringTokenService _expiringTokenService,
    ILogger<ExpiringTokenFilter> _logger) : IAuthorizationFilter
{
    public static ExpiringTokenGrant GetGrant(HttpContext context)
    {
        return context.Items[typeof(ExpiringTokenGrant)] as ExpiringTokenGrant ??
            throw new InvalidOperationException("The request has no token grant.");
    }

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var http = context.HttpContext;

        if (http.Request.Headers.TryGetValue(AppConstants.ExpiringTokenHeaderName, out var token) &&
            _expiringTokenService.TryGetGrant($"{token}", out var grant))
        {
            http.Items[typeof(ExpiringTokenGrant)] = grant;
            return;
        }

        _logger.LogDebug("Expiring token authorization failed.");
        context.Result = new UnauthorizedResult();
    }
}
