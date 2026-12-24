using Microsoft.AspNetCore.Identity;
using Remotely.Server.Extensions;
using Remotely.Shared.Entities;
using Remotely.Shared.Services;

namespace Remotely.Server.Services;

/// <summary>
/// Requires a code from the user's authenticator app before they can use the terminal
/// or scripts.  It's tracked separately for each browser tab, and needs a new code
/// after the tab is reloaded or hasn't used them for a while.
/// </summary>
public interface IStepUpService
{
    event EventHandler? CodeRequired;

    bool IsVerified { get; }

    /// <summary>
    /// Call this before every protected action.  Returns false, and
    /// prompts for a code, if the user needs to enter one.
    /// </summary>
    bool Require();

    Task<Result> Verify(string? code);
}

public class StepUpService(
    IAuthService _authService,
    IServiceScopeFactory _scopeFactory,
    ISystemTime _systemTime,
    ILogger<StepUpService> _logger) : IStepUpService
{
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(15);

    private DateTimeOffset _verifiedUntil = DateTimeOffset.MinValue;

    public event EventHandler? CodeRequired;

    public bool IsVerified => _systemTime.Now < _verifiedUntil;

    public bool Require()
    {
        if (IsVerified)
        {
            _verifiedUntil = _systemTime.Now + IdleTimeout;
            return true;
        }

        CodeRequired?.Invoke(this, EventArgs.Empty);
        return false;
    }

    public async Task<Result> Verify(string? code)
    {
        var userResult = await _authService.GetUser();
        if (!userResult.IsSuccess)
        {
            return Result.Fail(userResult.Reason);
        }

        // Pages can stay open for a long time, so use a new scope to get current data.
        await using var scope = _scopeFactory.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<RemotelyUser>>();
        var user = await userManager.FindByIdAsync(userResult.Value.Id);
        if (user is null)
        {
            return Result.Fail("User not found.");
        }

        var result = await userManager.VerifyAuthenticatorCode(user, code);
        if (result.IsSuccess)
        {
            _verifiedUntil = _systemTime.Now + IdleTimeout;
        }
        else
        {
            _logger.LogWarning("Code for terminal and script access rejected for user {username}.", user.UserName);
        }
        return result;
    }
}
