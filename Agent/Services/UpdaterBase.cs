using Microsoft.Extensions.Logging;
using Remotely.Agent.Interfaces;
using Remotely.Shared.Models;
using Remotely.Shared.Utilities;
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace Remotely.Agent.Services;

/// <summary>
/// Installs updates from the server, but only if they were signed when this fork was built and are
/// newer than the current version.  The installer script comes from the signed package too.
/// </summary>
public abstract class UpdaterBase(
    IConfigService _configService,
    IUpdateDownloader _updateDownloader,
    IHttpClientFactory _httpClientFactory,
    ILogger _logger) : IUpdater
{
    private static readonly string? _publicKey = typeof(UpdaterBase).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(x => x.Key == "UpdatePublicKey")?
        .Value;

    private readonly SemaphoreSlim _updateLock = new(1, 1);
    private readonly System.Timers.Timer _updateTimer = new(TimeSpan.FromHours(6).TotalMilliseconds);
    private DateTimeOffset _lastUpdateFailure;

    /// <summary>
    /// The installer's file name in the package.
    /// </summary>
    protected abstract string InstallerName { get; }

    /// <summary>
    /// The package's file name on the server, without the extension.
    /// </summary>
    protected abstract string PackageName { get; }

    protected abstract string Platform { get; }

    public async Task BeginChecking()
    {
        if (EnvironmentHelper.IsDebug)
        {
            return;
        }

        await CheckForUpdates();
        _updateTimer.Elapsed += async (_, _) => await CheckForUpdates();
        _updateTimer.Start();
    }

    public async Task CheckForUpdates()
    {
        if (EnvironmentHelper.IsDebug)
        {
            return;
        }

        if (_lastUpdateFailure.AddDays(1) > DateTimeOffset.Now)
        {
            _logger.LogInformation("Skipping update check due to previous failure.  Updating will be tried again after 24 hours have passed.");
            return;
        }

        await InstallLatestVersion();
    }

    public async Task InstallLatestVersion()
    {
        if (!await _updateLock.WaitAsync(0))
        {
            return;
        }

        string? updateDir = null;
        try
        {
            if (string.IsNullOrWhiteSpace(_publicKey))
            {
                _logger.LogWarning("Updates are turned off, because this agent was built without an update key.");
                return;
            }

            var connectionInfo = _configService.GetConnectionInfo();
            var serverUrl = $"{connectionInfo.Host}".TrimEnd('/');

            using var httpClient = _httpClientFactory.CreateClient();
            httpClient.MaxResponseContentBufferSize = 10_000;
            var manifest = await httpClient.GetFromJsonAsync<UpdateManifest>($"{serverUrl}/Content/{PackageName}.json");

            if (manifest?.IsSignatureValid(_publicKey) != true || manifest.Platform != Platform)
            {
                throw new InvalidDataException("The update's signature isn't valid.");
            }

            // Older versions are signed too, but could have security problems that were fixed since.
            if (Version.Parse(manifest.Version) <= Version.Parse(AppVersionHelper.GetAppVersion()))
            {
                _logger.LogInformation("Service Updater: Version is current.");
                return;
            }

            _logger.LogInformation("Service Updater: Downloading version {version}.", manifest.Version);

            // Only administrators can access this folder, so the files can't be swapped after they're checked.
            updateDir = PrivateDirectory.Create();
            var packagePath = Path.Combine(updateDir, "RemotelyUpdate.zip");
            await _updateDownloader.DownloadFile($"{serverUrl}/api/AgentUpdate/DownloadPackage/{Platform}", packagePath);

            var installerPath = Path.Combine(updateDir, InstallerName);
            using (var package = File.OpenRead(packagePath))
            {
                if (!manifest.IsPackageValid(package))
                {
                    throw new InvalidDataException("The update doesn't match its signature.");
                }

                package.Position = 0;
                using var archive = new ZipArchive(package);
                var installer = archive.GetEntry(InstallerName) ??
                    throw new InvalidDataException("The update doesn't have an installer.");
                installer.ExtractToFile(installerPath);
            }

            _logger.LogInformation("Launching installer to perform update.");
            StartInstaller(installerPath, packagePath, serverUrl, $"{connectionInfo.OrganizationID}");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while installing latest version.");
            _lastUpdateFailure = DateTimeOffset.Now;
            DeleteFolder(updateDir);
        }
        finally
        {
            _updateLock.Release();
        }
    }

    protected abstract void StartInstaller(string installerPath, string packagePath, string serverUrl, string organizationId);

    private void DeleteFolder(string? path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, true);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to delete the update's temporary folder.");
        }
    }
}
