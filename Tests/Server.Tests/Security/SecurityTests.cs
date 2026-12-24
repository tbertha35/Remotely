using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Remotely.Server.Models;
using Remotely.Server.Services;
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
        var response = await client.PostAsJsonAsync("/api/devices", new { DeviceID = "x", OrganizationID = _orgId });
        Assert.AreEqual(HttpStatusCode.Forbidden, response.StatusCode);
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
        await Login(client, TestServerFactory.Password);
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

    private Task<bool> CameOnline(HubConnection hub, string id, string secret) =>
        hub.InvokeAsync<bool>("DeviceCameOnline", Device(id, secret));

    private Remotely.Shared.Dtos.DeviceClientDto Device(string id, string secret) =>
        TestServerFactory.CreateDevice(id, _orgId, secret);
}
