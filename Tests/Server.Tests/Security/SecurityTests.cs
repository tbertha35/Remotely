using MessagePack;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Remotely.Server.Models;
using Remotely.Server.Services;
using Remotely.Shared;
using Remotely.Shared.Entities;
using Remotely.Shared.Models.Dtos;
using Remotely.Shared.Primitives;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http.Json;
using System.Threading.Tasks;

namespace Remotely.Server.Tests.Security;

[TestClass]
[DoNotParallelize]
public class SecurityTests
{
    private static readonly string _secret = new('a', 64);
    private static readonly string _wrongSecret = new('b', 64);
    private TestServerFactory _server = null!;
    private string _orgId = null!;

    [TestInitialize]
    public async Task Init()
    {
        _server = new TestServerFactory();
        _orgId = await _server.RegisterAdmin();
    }

    [TestCleanup]
    public void Cleanup() => _server.Dispose();

    [TestMethod]
    public async Task Agent_MethodsAreBlockedUntilAuthenticated()
    {
        await using var hub = await _server.StartHub("/hubs/service");
        await Assert.ThrowsExactlyAsync<HubException>(() => hub.InvokeAsync<string>("GetServerVerificationToken"));
        await Assert.ThrowsExactlyAsync<HubException>(() => hub.InvokeAsync("DeviceHeartbeat", Device("pc1", _secret)));
    }

    [TestMethod]
    public async Task Agent_CannotImpersonateEnrolledDevice()
    {
        await using var real = await _server.StartHub("/hubs/service");
        Assert.IsTrue(await CameOnline(real, "pc1", _secret));
        await real.InvokeAsync("SetServerVerificationToken", "token");

        await using var fake = await _server.StartHub("/hubs/service");
        Assert.IsFalse(await CameOnline(fake, "pc1", _wrongSecret));
        Assert.IsFalse(await CameOnline(fake, "pc1", ""));
        await Assert.ThrowsExactlyAsync<HubException>(() => fake.InvokeAsync<string>("GetServerVerificationToken"));

        await using var reconnect = await _server.StartHub("/hubs/service");
        Assert.IsTrue(await CameOnline(reconnect, "pc1", _secret));
        Assert.AreEqual("token", await reconnect.InvokeAsync<string>("GetServerVerificationToken"));
    }

    [TestMethod]
    public async Task Agent_CannotSendHeartbeatForAnotherDevice()
    {
        await using var victim = await _server.StartHub("/hubs/service");
        Assert.IsTrue(await CameOnline(victim, "pc1", _secret));

        await using var hub = await _server.StartHub("/hubs/service");
        Assert.IsTrue(await CameOnline(hub, "pc2", _wrongSecret));
        var closed = new TaskCompletionSource();
        hub.Closed += _ => { closed.TrySetResult(); return Task.CompletedTask; };

        var spoofed = Device("pc1", _wrongSecret);
        spoofed.DeviceName = "spoofed";
        await hub.SendAsync("DeviceHeartbeat", spoofed);

        await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        using var scope = _server.Services.CreateScope();
        var saved = await scope.ServiceProvider.GetRequiredService<IDataService>().GetDevice("pc1");
        Assert.AreEqual("pc1", saved.Value!.DeviceName);
    }

    [TestMethod]
    public async Task Agent_ExistingDeviceWithoutSecretIsEnrolledOnce()
    {
        using (var scope = _server.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IDataService>()
                .CreateDevice(new() { DeviceID = "old", OrganizationID = _orgId });
        }

        await using var hub = await _server.StartHub("/hubs/service");
        Assert.IsFalse(await hub.InvokeAsync<bool>("DeviceCameOnline", TestServerFactory.CreateDevice("old", "wrong-org", _secret)));
        Assert.IsTrue(await CameOnline(hub, "old", _secret));

        await using var fake = await _server.StartHub("/hubs/service");
        Assert.IsFalse(await CameOnline(fake, "old", _wrongSecret));
    }

    [TestMethod]
    public async Task Agent_EnrollmentCanBeTurnedOff()
    {
        await using var known = await _server.StartHub("/hubs/service");
        Assert.IsTrue(await CameOnline(known, "pc1", _secret));
        await _server.UpdateSettings(x => x.AllowDeviceEnrollment = false);

        await using var hub = await _server.StartHub("/hubs/service");
        Assert.IsFalse(await CameOnline(hub, "new-pc", _secret));
        Assert.IsTrue(await CameOnline(hub, "pc1", _secret));

        using var client = _server.CreateHttpClient();
        var response = await client.PostAsJsonAsync("/api/devices", new { DeviceID = "x", OrganizationID = _orgId, EnrollmentCode = NewCode() });
        Assert.AreEqual(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [TestMethod]
    public async Task Agent_NewDeviceNeedsUnusedCode()
    {
        await using var hub = await _server.StartHub("/hubs/service");
        Assert.IsFalse(await hub.InvokeAsync<bool>("DeviceCameOnline", TestServerFactory.CreateDevice("pc1", _orgId, _secret)));

        var first = Device("pc1", _secret);
        Assert.IsTrue(await hub.InvokeAsync<bool>("DeviceCameOnline", first));

        await using var other = await _server.StartHub("/hubs/service");
        var second = Device("pc2", _wrongSecret);
        second.EnrollmentCode = first.EnrollmentCode;
        Assert.IsFalse(await other.InvokeAsync<bool>("DeviceCameOnline", second));

        using var client = _server.CreateHttpClient();
        var response = await client.PostAsJsonAsync("/api/devices", new { DeviceID = "x", OrganizationID = _orgId });
        Assert.AreEqual(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [TestMethod]
    public async Task Http_BrandingDoesNotRevealOrganizationId()
    {
        using var client = _server.CreateHttpClient();
        var json = await client.GetStringAsync("/api/branding");
        StringAssert.Contains(json, "product");
        Assert.IsFalse(json.Contains(_orgId));
    }

    [TestMethod]
    public async Task Http_InstallerRejectsInjectedValues()
    {
        var content = Path.Combine(_server.WebRoot, "Content");
        Directory.CreateDirectory(content);
        var source = Path.Combine(AppContext.BaseDirectory, "Content");
        foreach (var file in Directory.GetFiles(source))
        {
            File.Copy(file, Path.Combine(content, Path.GetFileName(file)));
        }

        using var client = _server.CreateHttpClient();
        var code = NewCode();
        foreach (var platform in new[] { "WindowsInstaller", "UbuntuInstaller-x64", "ManjaroInstaller-x64" })
        {
            var url = $"/api/ClientDownloads/{platform}";
            var script = await client.GetStringAsync($"{url}/{_orgId}?code={code}");
            StringAssert.Contains(script, $"\"{_orgId}\"");
            StringAssert.Contains(script, $"\"{code}\"");
            StringAssert.Contains(script, "\"https://localhost\"");

            Assert.AreEqual(HttpStatusCode.OK, (await client.GetAsync($"{url}/{_orgId}")).StatusCode);
            Assert.AreEqual(HttpStatusCode.BadRequest, (await client.GetAsync($"{url}/{Uri.EscapeDataString("$(calc)")}")).StatusCode);
            Assert.AreEqual(HttpStatusCode.BadRequest, (await client.GetAsync($"{url}/{_orgId}?code={Uri.EscapeDataString("$(calc)")}")).StatusCode);
        }
    }

    [TestMethod]
    [DataRow("https://remote.example.com/some/path", "https://remote.example.com")]
    [DataRow(" http://192.168.1.5:5000/ ", "http://192.168.1.5:5000")]
    [DataRow("https://user@evil.com", null)]
    [DataRow("https://$(calc)", null)]
    [DataRow("javascript:alert(1)", null)]
    [DataRow("", null)]
    public void PublicUrl_OnlyAllowsWebAddresses(string url, string? expected)
    {
        Assert.AreEqual(expected, PublicUrlProvider.Normalize(url));
    }

    [TestMethod]
    public async Task ForgotPassword_IgnoresAddressInRequest()
    {
        using var client = _server.CreateHttpClient();
        client.DefaultRequestHeaders.Host = "evil.example.com";
        async Task Submit() => await TestServerFactory.PostForm(client, "/Account/ForgotPassword", new()
        {
            ["Input.Email"] = TestServerFactory.Email
        });

        await Submit();
        Assert.AreEqual(0, _server.ResetLinks.Count);

        await _server.UpdateSettings(x => x.PublicUrl = "https://remote.example.com");
        await Submit();
        StringAssert.StartsWith(_server.ResetLinks.Single(), "https://remote.example.com/Account/ResetPassword?code=");
    }

    [TestMethod]
    public async Task Token_OnlyWorksForItsOwnDeviceAndScript()
    {
        await using var hub = await _server.StartHub("/hubs/service");
        Assert.IsTrue(await CameOnline(hub, "pc1", _secret));

        using var client = _server.CreateHttpClient();
        async Task<HttpStatusCode> Upload(string deviceId, Guid? scriptId = null) =>
            (await client.PostAsJsonAsync("/api/ScriptResults", new { DeviceID = deviceId, SavedScriptId = scriptId, RunTime = "00:00:01" })).StatusCode;

        Assert.AreEqual(HttpStatusCode.Unauthorized, await Upload("pc1"));

        var scriptId = Guid.NewGuid();
        client.DefaultRequestHeaders.Add(AppConstants.ExpiringTokenHeaderName, NewToken(new("pc1") { FileIds = ["mine"] }));
        Assert.AreEqual(HttpStatusCode.OK, await Upload("pc1"));
        Assert.AreEqual(HttpStatusCode.Forbidden, await Upload("pc2"));
        Assert.AreEqual(HttpStatusCode.Forbidden, await Upload("pc1", scriptId));
        Assert.AreEqual(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/SavedScripts/{scriptId}")).StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, (await client.GetAsync("/api/FileSharing/other")).StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, (await client.GetAsync("/api/FileSharing/mine")).StatusCode);
    }

    [TestMethod]
    public async Task Http_AccountsWithout2faAreBlocked()
    {
        using var client = _server.CreateHttpClient();
        await Login(client, TestServerFactory.Password);
        foreach (var url in new[] { "/api/ScriptResults", "/api/ServerLogs/Download", "/Viewer" })
        {
            Assert.AreNotEqual(HttpStatusCode.OK, (await client.GetAsync(url)).StatusCode, url);
        }
        Assert.AreEqual(HttpStatusCode.OK, (await client.GetAsync("/Account/Manage/EnableAuthenticator")).StatusCode);
    }

    [TestMethod]
    public async Task Account_EnablingAuthenticatorKeepsUserSignedIn()
    {
        const string url = "/Account/Manage/EnableAuthenticator";
        using var client = _server.CreateHttpClient();
        await Login(client, TestServerFactory.Password);
        await client.GetAsync(url);
        var response = await TestServerFactory.PostForm(client, url, new()
        {
            ["Input.Code"] = Totp.GetCode(await GetAuthenticatorKey())
        });

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.IsTrue(response.Headers.Contains("Set-Cookie"));
        StringAssert.Contains(await response.Content.ReadAsStringAsync(), "<code class=\"recovery-code\">");
        Assert.AreEqual(HttpStatusCode.OK, (await client.GetAsync("/api/ScriptResults")).StatusCode);
    }

    [TestMethod]
    public async Task Account_AuthenticatorIsProtectedOnceEnabled()
    {
        using var client = _server.CreateHttpClient();
        var key = await _server.EnableAdmin2fa();
        await LoginWith2fa(client, key);

        // The key isn't shown again.
        Assert.AreEqual(HttpStatusCode.Redirect, (await client.GetAsync("/Account/Manage/EnableAuthenticator")).StatusCode);

        foreach (var url in new[] { "/Account/Manage/ResetAuthenticator", "/Account/Manage/GenerateRecoveryCodes" })
        {
            foreach (var code in new[] { "", Totp.GetWrongCode(key) })
            {
                var response = await TestServerFactory.PostForm(client, url, new() { ["Input.Code"] = code });
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, url);
                Assert.IsFalse((await response.Content.ReadAsStringAsync()).Contains("<code class=\"recovery-code\">"), url);
            }
        }
        Assert.AreEqual(key, await GetAuthenticatorKey());

        var generated = await TestServerFactory.PostForm(
            client, "/Account/Manage/GenerateRecoveryCodes", new() { ["Input.Code"] = Totp.GetCode(key) });
        StringAssert.Contains(await generated.Content.ReadAsStringAsync(), "<code class=\"recovery-code\">");

        await TestServerFactory.PostForm(
            client, "/Account/Manage/ResetAuthenticator", new() { ["Input.Code"] = Totp.GetCode(key) });
        Assert.AreNotEqual(key, await GetAuthenticatorKey());
    }

    [TestMethod]
    public async Task Viewer_ViewOnlyIsEnforcedByServer()
    {
        await _server.UpdateSettings(x => x.RemoteControlRequiresAuthentication = false);
        var sessions = _server.Services.GetRequiredService<IRemoteControlSessionCache>();
        var id = Guid.NewGuid();
        var session = new RemoteControlSession()
        {
            UnattendedSessionId = id,
            AccessKey = "the-key",
            Mode = RemoteControlMode.Unattended,
            ViewOnly = true
        };
        sessions.AddOrUpdate($"{id}", session);

        await using var desktop = await _server.StartHub("/hubs/desktop");
        var received = new List<DtoType>();
        var gotFrame = new TaskCompletionSource();
        desktop.On<byte[], string>("SendDtoToClient", (dto, _) =>
        {
            var type = MessagePackSerializer.Deserialize<DtoWrapper>(dto).DtoType;
            received.Add(type);
            if (type == DtoType.FrameReceived)
            {
                gotFrame.TrySetResult();
            }
        });
        Assert.IsTrue((await desktop.InvokeAsync<Result>(
            "ReceiveUnattendedSessionInfo", id, "the-key", "pc", "me", "org")).IsSuccess);

        await using var viewer = await _server.StartHub("/hubs/viewer");
        Assert.IsTrue((await viewer.InvokeAsync<Result>("SendScreenCastRequestToDevice", $"{id}", "the-key", "me")).IsSuccess);

        Task Send(DtoType type) => viewer.InvokeAsync(
            "SendDtoToClient", MessagePackSerializer.Serialize(new DtoWrapper() { DtoType = type }));
        foreach (var type in new[] { DtoType.KeyDown, DtoType.MouseDown, DtoType.File, DtoType.TextTransfer, DtoType.FrameReceived })
        {
            await Send(type);
        }
        await viewer.InvokeAsync("SendDtoToClient", new byte[] { 0xc1 });

        await gotFrame.Task.WaitAsync(TimeSpan.FromSeconds(10));
        CollectionAssert.AreEqual(new[] { DtoType.FrameReceived }, received);
        Assert.IsTrue(session.CreateNew().ViewOnly);
    }

    [TestMethod]
    public async Task Desktop_CannotMessageViewersInOtherSessions()
    {
        await _server.UpdateSettings(x => x.RemoteControlRequiresAuthentication = false);
        await using var viewer = await _server.StartHub("/hubs/viewer");
        var received = false;
        viewer.On<string>("ShowMessage", _ => received = true);

        await using var desktop = await _server.StartHub("/hubs/desktop");
        await desktop.InvokeAsync("SendMessageToViewer", viewer.ConnectionId, "<img src=x onerror=alert(1)>");
        await Task.Delay(500);
        Assert.IsFalse(received);
    }

    [TestMethod]
    public async Task Viewer_IsDisconnectedWhenAccessChanges()
    {
        using var client = _server.CreateHttpClient();
        var login = await LoginWith2fa(client, await _server.EnableAdmin2fa());
        var cookies = string.Join("; ", login.Headers.GetValues("Set-Cookie").Select(x => x.Split(';')[0]));
        await using var viewer = _server.CreateHub("/hubs/viewer", cookies);
        await viewer.StartAsync();
        Assert.IsNotNull(await viewer.InvokeAsync<object>("GetViewerOptions"));

        _server.Services.GetRequiredService<IUserAccessTracker>().AccessChanged(await GetAdminId());
        await Assert.ThrowsAsync<Exception>(() => viewer.InvokeAsync<object>("GetViewerOptions"));
    }

    [TestMethod]
    public async Task Access_ChangesAreTracked()
    {
        using var scope = _server.Services.CreateScope();
        var data = scope.ServiceProvider.GetRequiredService<IDataService>();
        var tracker = _server.Services.GetRequiredService<IUserAccessTracker>();
        await data.CreateUser("other@example.com", true, _orgId);
        var user = (await data.GetUserByName("other@example.com")).Value!;
        var before = tracker.GetVersion(user.Id);

        await data.ChangeUserIsAdmin(_orgId, user.Id, false);
        Assert.AreNotEqual(before, tracker.GetVersion(user.Id));

        before = tracker.GetVersion(user.Id);
        Assert.IsTrue((await data.DeleteUser(_orgId, user.Id)).IsSuccess);
        Assert.AreNotEqual(before, tracker.GetVersion(user.Id));
        Assert.AreEqual(0, tracker.GetVersion(await GetAdminId()));
    }

    [TestMethod]
    public async Task Viewer_AnonymousConnectionIsRejected()
    {
        await using var hub = _server.CreateHub("/hubs/viewer");
        await Assert.ThrowsAsync<Exception>(async () =>
        {
            await hub.StartAsync();
            await hub.InvokeAsync<object>("GetViewerOptions");
        });
    }

    [TestMethod]
    public async Task Viewer_OneTimePasswordIsAccepted()
    {
        var otp = _server.Services.GetRequiredService<IOtpProvider>().GetOtp("pc1");
        await using var hub = await _server.StartHub($"/hubs/viewer?otp={otp}");
        Assert.IsNotNull(await hub.InvokeAsync<object>("GetViewerOptions"));
    }

    [TestMethod]
    public async Task Viewer_IsDisconnectedAfterRepeatedGuesses()
    {
        await _server.UpdateSettings(x => x.RemoteControlRequiresAuthentication = false);
        await using var hub = await _server.StartHub("/hubs/viewer");
        var closed = new TaskCompletionSource();
        hub.Closed += _ => { closed.TrySetResult(); return Task.CompletedTask; };

        for (var i = 0; i < 5; i++)
        {
            await hub.SendAsync("SendScreenCastRequestToDevice", $"{i}", "", "me");
        }
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [TestMethod]
    public async Task Desktop_CanOnlyJoinSessionWithCorrectKey()
    {
        var sessions = _server.Services.GetRequiredService<IRemoteControlSessionCache>();
        var id = Guid.NewGuid();
        sessions.AddOrUpdate($"{id}", new RemoteControlSession()
        {
            UnattendedSessionId = id,
            AccessKey = "the-key",
            Mode = RemoteControlMode.Unattended
        });

        await using var hub = await _server.StartHub("/hubs/desktop");
        Task<Result> Join(Guid session, string key) => hub.InvokeAsync<Result>(
            "ReceiveUnattendedSessionInfo", session, key, "pc", "../../evil", "org");

        Assert.IsFalse((await Join(Guid.NewGuid(), "anything")).IsSuccess);
        Assert.IsFalse((await Join(id, "")).IsSuccess);
        Assert.IsFalse((await Join(id, "wrong")).IsSuccess);
        Assert.IsTrue((await Join(id, "the-key")).IsSuccess);
    }

    [TestMethod]
    public async Task Recording_NameCannotEscapeRecordingsFolder()
    {
        var marker = $"evil{Guid.NewGuid():N}";
        var sink = new SessionRecordingSink(NullLogger<SessionRecordingSink>.Instance);
        await sink.SinkWebmStream(Chunks(), new RemoteControlSession() { RequesterName = $"../../{marker}" });

        var root = AppDomain.CurrentDomain.BaseDirectory;
        var file = Directory.GetFiles(root, $"*{marker}*", SearchOption.AllDirectories).Single();
        StringAssert.StartsWith(file, SessionRecordingSink.RecordingsDirectory);
        File.Delete(file);
    }

    [TestMethod]
    public async Task Login_LocksOutAfterRepeatedFailures()
    {
        using var client = _server.CreateHttpClient();
        var good = await Login(client, TestServerFactory.Password);
        Assert.AreEqual(HttpStatusCode.Redirect, good.StatusCode);
        Assert.IsTrue(good.Headers.Contains("Set-Cookie"));

        using var attacker = _server.CreateHttpClient();
        for (var i = 0; i < 10; i++)
        {
            await Login(attacker, "wrong-password");
        }

        var locked = await Login(attacker, TestServerFactory.Password);
        StringAssert.Contains($"{locked.Headers.Location}", "Lockout");
    }

    [TestMethod]
    public async Task Login_IsRateLimited()
    {
        using var client = _server.CreateHttpClient();
        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 25; i++)
        {
            codes.Add((await client.PostAsync("/Account/Login", JsonContent.Create(new { }))).StatusCode);
        }
        CollectionAssert.Contains(codes, HttpStatusCode.TooManyRequests);
    }

    [TestMethod]
    public async Task Http_SensitivePagesNeedLogin()
    {
        using var client = _server.CreateHttpClient();
        foreach (var url in new[] { "/api/ServerLogs/Download", "/Viewer", "/api/ScriptResults", "/server-config" })
        {
            var status = (await client.GetAsync(url)).StatusCode;
            Assert.IsFalse((int)status is >= 200 and < 300, $"{url} returned {status}");
        }

        Assert.AreEqual(HttpStatusCode.NotFound, (await client.GetAsync("/swagger/v1/swagger.json")).StatusCode);
        Assert.AreEqual("nosniff", (await client.GetAsync("/")).Headers.GetValues("X-Content-Type-Options").Single());
    }

    [TestMethod]
    public async Task Http_AdminCanDownloadScriptHistory()
    {
        using var client = _server.CreateHttpClient();
        await LoginWith2fa(client, await _server.EnableAdmin2fa());
        Assert.AreEqual(HttpStatusCode.OK, (await client.GetAsync("/api/ScriptResults")).StatusCode);
    }

    [TestMethod]
    public async Task Register_IsClosedAfterFirstAccount()
    {
        using var client = _server.CreateHttpClient();
        var html = await client.GetStringAsync("/Account/Register");
        Assert.IsFalse(html.Contains("Input.ConfirmPassword"));
    }

    private static async IAsyncEnumerable<byte[]> Chunks()
    {
        await Task.Yield();
        yield return [1, 2, 3];
    }

    private static Task<System.Net.Http.HttpResponseMessage> Login(System.Net.Http.HttpClient client, string password) =>
        TestServerFactory.PostForm(client, "/Account/Login", new()
        {
            ["Input.Email"] = TestServerFactory.Email,
            ["Input.Password"] = password
        });

    private static async Task<System.Net.Http.HttpResponseMessage> LoginWith2fa(System.Net.Http.HttpClient client, string key)
    {
        await Login(client, TestServerFactory.Password);
        var response = await TestServerFactory.PostForm(client, "/Account/LoginWith2fa", new()
        {
            ["Input.TwoFactorCode"] = Totp.GetCode(key)
        });
        Assert.AreEqual(HttpStatusCode.Redirect, response.StatusCode);
        return response;
    }

    private async Task<string> GetAuthenticatorKey()
    {
        using var scope = _server.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<RemotelyUser>>();
        return (await userManager.GetAuthenticatorKeyAsync((await userManager.FindByNameAsync(TestServerFactory.Email))!))!;
    }

    private Task<bool> CameOnline(HubConnection hub, string id, string secret) =>
        hub.InvokeAsync<bool>("DeviceCameOnline", Device(id, secret));

    private Remotely.Shared.Dtos.DeviceClientDto Device(string id, string secret)
    {
        var device = TestServerFactory.CreateDevice(id, _orgId, secret);
        device.EnrollmentCode = NewCode();
        return device;
    }

    private string NewCode() =>
        _server.Services.GetRequiredService<IEnrollmentCodeService>().Create(_orgId);

    private string NewToken(ExpiringTokenGrant grant)
    {
        using var scope = _server.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IExpiringTokenService>()
            .GetToken(DateTimeOffset.Now.AddMinutes(1), grant);
    }

    private async Task<string> GetAdminId()
    {
        using var scope = _server.Services.CreateScope();
        var user = await scope.ServiceProvider.GetRequiredService<IDataService>().GetUserByName(TestServerFactory.Email);
        return user.Value!.Id;
    }
}
