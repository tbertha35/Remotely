using Microsoft.AspNetCore.Identity;
using Remotely.Shared.Entities;

namespace Remotely.Server.Extensions;

public static class UserManagerExtensions
{
    /// <summary>
    /// Checks a code from the user's authenticator app.  Wrong codes
    /// count toward the same lockout as wrong passwords.
    /// </summary>
    public static async Task<Result> VerifyAuthenticatorCode(
        this UserManager<RemotelyUser> userManager,
        RemotelyUser user,
        string? code,
        bool allowRecoveryCode = false)
    {
        if (!await userManager.GetTwoFactorEnabledAsync(user))
        {
            return Result.Fail("Two-factor authentication isn't set up.");
        }

        if (await userManager.IsLockedOutAsync(user))
        {
            return Result.Fail("Too many wrong codes.  Try again in a few minutes.");
        }

        code = $"{code}".Replace(" ", string.Empty);

        var isValid = await userManager.VerifyTwoFactorTokenAsync(
            user,
            userManager.Options.Tokens.AuthenticatorTokenProvider,
            code.Replace("-", string.Empty));

        if (!isValid && allowRecoveryCode && code.Length > 0)
        {
            isValid = (await userManager.RedeemTwoFactorRecoveryCodeAsync(user, code)).Succeeded;
        }

        if (!isValid)
        {
            await userManager.AccessFailedAsync(user);
            return Result.Fail("The code is incorrect.");
        }

        await userManager.ResetAccessFailedCountAsync(user);
        return Result.Ok();
    }
}
