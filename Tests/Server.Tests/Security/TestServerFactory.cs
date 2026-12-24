using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Remotely.Server.Models;
using Remotely.Server.Services;
using Remotely.Shared.Dtos;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Remotely.Server.Tests.Security;

/// <summary>
/// Runs the real server, including Program.cs, against a temporary SQLite database.
/// </summary>
public class TestServerFactory : WebApplicationFactory<Program>
{
    public const string Email = "admin@example.com";
    public const string Password = "Correct-Horse-Battery-1";

    private readonly string _contentRoot = Directory.CreateTempSubdirectory("remotely-tests-").FullName;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Directory.CreateDirectory(Path.Combine(_contentRoot, "wwwroot"));
        builder.UseEnvironment("Production");
        builder.UseContentRoot(_contentRoot);
        builder.UseSetting("ApplicationOptions:DbProvider", "SQLite");
        builder.UseSetting("ConnectionStrings:SQLite", $"Data Source={Path.Combine(_contentRoot, "test.db")};Pooling=False");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try
        {
            Directory.Delete(_contentRoot, true);
        }
        catch (IOException)
        {
            // Left for the OS to clean up.
        }
    }

    public HttpClient CreateHttpClient() => CreateClient(new WebApplicationFactoryClientOptions()
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false
    });

    public HubConnection CreateHub(string path)
    {
        _ = Server;
        return new HubConnectionBuilder()
            .WithUrl($"https://localhost{path}", options =>
            {
                options.HttpMessageHandlerFactory = _ => Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
            })
            .AddMessagePackProtocol()
            .Build();
    }

    public async Task<HubConnection> StartHub(string path)
    {
        var hub = CreateHub(path);
        await hub.StartAsync();
        return hub;
    }

    public async Task UpdateSettings(Action<SettingsModel> update)
    {
        using var scope = Services.CreateScope();
        var dataService = scope.ServiceProvider.GetRequiredService<IDataService>();
        var settings = await dataService.GetSettings();
        update(settings);
        await dataService.SaveSettings(settings);
    }

    public async Task<string> RegisterAdmin()
    {
        using var client = CreateHttpClient();
        await PostForm(client, "/Account/Register", new()
        {
            ["Input.Email"] = Email,
            ["Input.Password"] = Password,
            ["Input.ConfirmPassword"] = Password
        });

        using var scope = Services.CreateScope();
        var user = await scope.ServiceProvider.GetRequiredService<IDataService>().GetUserByName(Email);
        return user.Value!.OrganizationID;
    }

    public static async Task<HttpResponseMessage> PostForm(HttpClient client, string url, Dictionary<string, string> fields)
    {
        // Blazor's static forms need the antiforgery token and handler name from the page.
        var html = await client.GetStringAsync(url);
        foreach (var name in new[] { "__RequestVerificationToken", "_handler" })
        {
            var match = Regex.Match(html, $"name=\"{name}\" value=\"([^\"]+)\"");
            if (match.Success)
            {
                fields[name] = System.Net.WebUtility.HtmlDecode(match.Groups[1].Value);
            }
        }
        return await client.PostAsync(url, new FormUrlEncodedContent(fields));
    }

    public static DeviceClientDto CreateDevice(string id, string orgId, string secret) => new()
    {
        ID = id,
        OrganizationID = orgId,
        DeviceName = id,
        DeviceSecret = secret
    };
}
