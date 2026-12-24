using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Remotely.Server.Data;
using Remotely.Server.Models;
using Remotely.Server.Services;
using System.Text.Json;
using System.Threading.Tasks;

namespace Remotely.Server.Tests;

[TestClass]
public class SmtpPasswordTests
{
    private const string Password = "email-password";
    private IDataService _dataService = null!;

    [TestInitialize]
    public async Task Init()
    {
        await new TestData().Init();
        _dataService = IoCActivator.ServiceProvider.GetRequiredService<IDataService>();
    }

    [TestMethod]
    public async Task SavedPassword_IsEncrypted()
    {
        var settings = new SettingsModel() { SmtpPassword = Password, SmtpHost = "mail.example.com" };
        await _dataService.SaveSettings(settings);

        Assert.AreEqual(Password, settings.SmtpPassword);
        var saved = await GetSavedValue();
        Assert.IsFalse(saved.Contains(Password));
        StringAssert.Contains(saved, "mail.example.com");
        Assert.AreEqual(Password, (await _dataService.GetSettings()).SmtpPassword);
    }

    [TestMethod]
    public async Task PasswordFromOlderVersion_GetsEncrypted()
    {
        var old = new SettingsModel() { SmtpPassword = Password, SmtpHost = "mail.example.com" };
        await SetSavedValue(JsonSerializer.Serialize(old));
        Assert.AreEqual(Password, (await _dataService.GetSettings()).SmtpPassword);

        await _dataService.ProtectSavedSmtpPassword();
        var saved = await GetSavedValue();
        Assert.IsFalse(saved.Contains(Password));

        // Running it again doesn't encrypt it twice.
        await _dataService.ProtectSavedSmtpPassword();
        Assert.AreEqual(saved, await GetSavedValue());
        var settings = await _dataService.GetSettings();
        Assert.AreEqual(Password, settings.SmtpPassword);
        Assert.AreEqual("mail.example.com", settings.SmtpHost);
    }

    [TestMethod]
    public async Task PasswordWithMissingKey_IsIgnored()
    {
        await SetSavedValue(JsonSerializer.Serialize(
            new SettingsModel() { SmtpPassword = "protected:unreadable", SmtpHost = "mail.example.com" }));
        var settings = await _dataService.GetSettings();
        Assert.AreEqual("", settings.SmtpPassword);
        Assert.AreEqual("mail.example.com", settings.SmtpHost);
    }

    private static async Task<string> GetSavedValue()
    {
        using var db = IoCActivator.ServiceProvider.GetRequiredService<IAppDbFactory>().GetContext();
        return (await db.KeyValueRecords.FindAsync(SettingsModel.DbKey))!.Value!;
    }

    private async Task SetSavedValue(string value)
    {
        await _dataService.SaveSettings(new());
        using var db = IoCActivator.ServiceProvider.GetRequiredService<IAppDbFactory>().GetContext();
        (await db.KeyValueRecords.FindAsync(SettingsModel.DbKey))!.Value = value;
        await db.SaveChangesAsync();
    }
}
