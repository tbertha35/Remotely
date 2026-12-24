using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Remotely.Server.Extensions;
using Remotely.Server.Services;
using Remotely.Shared.Entities;
using Remotely.Shared.Primitives;
using Remotely.Shared.Services;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace Remotely.Server.Tests;

[TestClass]
public class StepUpServiceTests
{
    private readonly SystemTime _time = new();
    private string _key = null!;
    private StepUpService _stepUp = null!;
    private RemotelyUser _user = null!;
    private UserManager<RemotelyUser> _userManager = null!;

    [TestInitialize]
    public async Task Init()
    {
        var testData = new TestData();
        await testData.Init();

        _userManager = IoCActivator.ServiceProvider.CreateScope()
            .ServiceProvider.GetRequiredService<UserManager<RemotelyUser>>();
        _user = (await _userManager.FindByIdAsync(testData.Org1Admin1.Id))!;
        await _userManager.SetLockoutEnabledAsync(_user, true);
        await _userManager.ResetAuthenticatorKeyAsync(_user);
        await _userManager.SetTwoFactorEnabledAsync(_user, true);
        _key = (await _userManager.GetAuthenticatorKeyAsync(_user))!;

        var authService = new Mock<IAuthService>();
        authService.Setup(x => x.GetUser()).ReturnsAsync(Result.Ok(_user));

        _stepUp = new StepUpService(
            authService.Object,
            IoCActivator.ServiceProvider.GetRequiredService<IServiceScopeFactory>(),
            _time,
            NullLogger<StepUpService>.Instance);
    }

    [TestMethod]
    public async Task Require_NeedsCorrectCode()
    {
        var prompts = 0;
        _stepUp.CodeRequired += (_, _) => prompts++;
        Assert.IsFalse(_stepUp.Require());
        Assert.AreEqual(1, prompts);

        foreach (var code in new[] { null, "", "abc", Totp.GetWrongCode(_key) })
        {
            Assert.IsFalse((await _stepUp.Verify(code)).IsSuccess);
            Assert.IsFalse(_stepUp.IsVerified);
        }

        Assert.IsTrue((await _stepUp.Verify(Totp.GetCode(_key).Insert(3, " "))).IsSuccess);
        Assert.IsTrue(_stepUp.Require());
        Assert.AreEqual(1, prompts);
    }

    [TestMethod]
    public async Task Require_ExpiresWhenNotUsed()
    {
        _time.Set(DateTimeOffset.Now);
        Assert.IsTrue((await _stepUp.Verify(Totp.GetCode(_key))).IsSuccess);

        _time.Offset(TimeSpan.FromMinutes(10));
        Assert.IsTrue(_stepUp.Require());
        _time.Offset(TimeSpan.FromMinutes(10));
        Assert.IsTrue(_stepUp.Require());
        _time.Offset(TimeSpan.FromMinutes(16));
        Assert.IsFalse(_stepUp.Require());
    }

    [TestMethod]
    public async Task Verify_LocksOutAfterRepeatedFailures()
    {
        for (var i = 0; i < _userManager.Options.Lockout.MaxFailedAccessAttempts; i++)
        {
            await _stepUp.Verify(Totp.GetWrongCode(_key));
        }
        Assert.IsFalse((await _stepUp.Verify(Totp.GetCode(_key))).IsSuccess);
    }

    [TestMethod]
    public async Task RecoveryCode_OnlyWorksOnceAndWhenAllowed()
    {
        var code = (await _userManager.GenerateNewTwoFactorRecoveryCodesAsync(_user, 2))!.First();
        Assert.IsFalse((await _userManager.VerifyAuthenticatorCode(_user, code)).IsSuccess);
        Assert.IsTrue((await _userManager.VerifyAuthenticatorCode(_user, code, allowRecoveryCode: true)).IsSuccess);
        Assert.IsFalse((await _userManager.VerifyAuthenticatorCode(_user, code, allowRecoveryCode: true)).IsSuccess);
    }
}
