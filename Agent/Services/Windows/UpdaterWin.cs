using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.Net.Http;

namespace Remotely.Agent.Services.Windows;

public class UpdaterWin(
    IConfigService configService,
    IUpdateDownloader updateDownloader,
    IHttpClientFactory httpClientFactory,
    ILogger<UpdaterWin> logger) : UpdaterBase(configService, updateDownloader, httpClientFactory, logger)
{
    protected override string InstallerName => "Install-Remotely.ps1";
    protected override string PackageName => "Remotely-Win-x64";
    protected override string Platform => "win-x64";

    protected override void StartInstaller(string installerPath, string packagePath, string serverUrl, string organizationId)
    {
        Process.Start("powershell.exe",
        [
            "-ExecutionPolicy", "Bypass",
            "-File", installerPath,
            "-Path", packagePath,
            "-OrganizationId", organizationId,
            "-ServerUrl", serverUrl
        ]);
    }
}
