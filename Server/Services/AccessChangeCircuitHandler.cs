using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using System.Security.Claims;

namespace Remotely.Server.Services;

/// <summary>
/// Ignores everything sent by an open page after the user's access changes or they get
/// signed out, and reloads it.  Without this, the page would keep its old access until it's closed.
/// </summary>
public class AccessChangeCircuitHandler(
    IUserAccessTracker _accessTracker,
    AuthenticationStateProvider _authProvider,
    NavigationManager _navManager,
    ILogger<AccessChangeCircuitHandler> _logger) : CircuitHandler, IDisposable
{
    private bool _isReloading;
    private volatile bool _signedOut;
    private string? _userId;
    private int _version;

    public override Func<CircuitInboundActivityContext, Task> CreateInboundActivityHandler(
        Func<CircuitInboundActivityContext, Task> next)
    {
        return context =>
        {
            if (_userId is null ||
                (!_signedOut && _accessTracker.GetVersion(_userId) == _version))
            {
                return next(context);
            }

            if (!_isReloading)
            {
                _isReloading = true;
                _logger.LogInformation("Reloading a page because the access of user {userId} changed.", _userId);
                _navManager.NavigateTo(_navManager.Uri, forceLoad: true);
            }
            return Task.CompletedTask;
        };
    }

    public void Dispose()
    {
        _authProvider.AuthenticationStateChanged -= HandleAuthenticationStateChanged;
        GC.SuppressFinalize(this);
    }

    public override async Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        var state = await _authProvider.GetAuthenticationStateAsync();
        if (state.User.Identity?.IsAuthenticated == true)
        {
            var userId = state.User.FindFirstValue(ClaimTypes.NameIdentifier);
            _version = _accessTracker.GetVersion(userId);
            _userId = userId;
            _authProvider.AuthenticationStateChanged += HandleAuthenticationStateChanged;
        }
        await base.OnCircuitOpenedAsync(circuit, cancellationToken);
    }

    private async void HandleAuthenticationStateChanged(Task<AuthenticationState> stateTask)
    {
        try
        {
            _signedOut = (await stateTask).User.Identity?.IsAuthenticated != true;
        }
        catch (Exception ex)
        {
            _signedOut = true;
            _logger.LogError(ex, "Error while checking the authentication state.");
        }
    }
}
