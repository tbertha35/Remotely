using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System;
using System.Runtime.InteropServices;
using System.Net.Http;

namespace Remotely.Agent.Services.Linux;

public class UpdaterLinux(
    IConfigService configService,
    IUpdateDownloader updateDownloader,
    IHttpClientFactory httpClientFactory,
    ILogger<UpdaterLinux> logger) : UpdaterBase(configService, updateDownloader, httpClientFactory, logger)
{
    protected override string InstallerName =>
        RuntimeInformation.OSDescription.Contains("Manjaro", StringComparison.OrdinalIgnoreCase) ?
            "Install-Manjaro-x64.sh" :
            "Install-Ubuntu-x64.sh";

    protected override string PackageName => "Remotely-Linux";
    protected override string Platform => "linux";

    protected override void StartInstaller(string installerPath, string packagePath, string serverUrl, string organizationId)
    {
        Process.Start("sudo",
        [
            "bash", installerPath,
            "--path", packagePath,
            "--organization", organizationId,
            "--server-url", serverUrl
        ]);
    }
}
