using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.SignalR;
using Remotely.Server.Services;

namespace Remotely.Server.Filters;

public interface IViewerAuthorizer
{
    Task<bool> IsAuthorized(HttpContext? httpContext);
}

public class ViewerAuthorizer(
    IDataService _dataService,
    IOtpProvider _otpProvider) : IViewerAuthorizer
{
    public async Task<bool> IsAuthorized(HttpContext? httpContext)
    {
        if (httpContext is null)
        {
            return false;
        }

        var settings = await _dataService.GetSettings();
        if (!settings.RemoteControlRequiresAuthentication)
        {
            return true;
        }

        if (httpContext.User.Identity?.IsAuthenticated == true)
        {
            if (!settings.Require2FA)
            {
                return true;
            }

            var userResult = await _dataService.GetUserByName($"{httpContext.User.Identity.Name}");
            return userResult.IsSuccess && userResult.Value.TwoFactorEnabled;
        }

        return
            httpContext.Request.Query.TryGetValue("otp", out var otp) &&
            _otpProvider.Exists($"{otp}");
    }
}

/// <summary>
/// Protects the viewer page.
/// </summary>
public class ViewerAuthorizationFilter(IViewerAuthorizer _authorizer) : IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        if (!await _authorizer.IsAuthorized(context.HttpContext))
        {
            context.Result = new RedirectResult("/Account/Login");
        }
    }
}

/// <summary>
/// Protects the viewer hub.  MVC filters have no effect on SignalR hubs, so
/// the hub needs its own.
/// </summary>
public class ViewerHubFilter(
    IViewerAuthorizer _authorizer,
    ILogger<ViewerHubFilter> _logger) : IHubFilter
{
    public async Task OnConnectedAsync(HubLifetimeContext context, Func<HubLifetimeContext, Task> next)
    {
        var httpContext = context.Context.GetHttpContext();
        if (!await _authorizer.IsAuthorized(httpContext))
        {
            _logger.LogWarning(
                "Unauthorized viewer connection rejected.  IP: {ip}.",
                httpContext?.Connection.RemoteIpAddress);
            throw new HubException("Unauthorized.");
        }

        await next(context);
    }
}
