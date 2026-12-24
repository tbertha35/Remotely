using Microsoft.AspNetCore.Mvc;
using Remotely.Server.Services;
using Remotely.Shared.Extensions;
using Remotely.Shared.Models;
using Remotely.Shared.Services;
using System.Text;
using FileIO = System.IO.File;

namespace Remotely.Server.API;

[Route("api/[controller]")]
[ApiController]
public class ClientDownloadsController : ControllerBase
{
    private readonly IDataService _dataService;
    private readonly IEmbeddedServerDataProvider _embeddedDataSearcher;
    private readonly SemaphoreSlim _fileLock = new(1, 1);
    private readonly IWebHostEnvironment _hostEnv;
    private readonly ILogger<ClientDownloadsController> _logger;
    private readonly IPublicUrlProvider _publicUrl;

    public ClientDownloadsController(
        IWebHostEnvironment hostEnv,
        IEmbeddedServerDataProvider embeddedDataSearcher,
        IDataService dataService,
        IPublicUrlProvider publicUrl,
        ILogger<ClientDownloadsController> logger)
    {
        _hostEnv = hostEnv;
        _embeddedDataSearcher = embeddedDataSearcher;
        _dataService = dataService;
        _publicUrl = publicUrl;
        _logger = logger;
    }

    [HttpGet("desktop/{platformID}")]
    public async Task<IActionResult> GetDesktop(string platformID)
    {
        switch (platformID)
        {
            case "WindowsDesktop-x64":
                {
                    var filePath = Path.Combine("Content", "Win-x64", "Remotely_Desktop.exe");
                    return await GetDesktopFile(filePath);
                }
            case "UbuntuDesktop":
                {
                    var filePath = Path.Combine("Content", "Linux-x64", "Remotely_Desktop");
                    return await GetDesktopFile(filePath);
                }
            default:
                return NotFound();
        }
    }


    [HttpGet("desktop/{platformId}/{organizationId}")]
    public async Task<IActionResult> GetDesktop(string platformId, string organizationId)
    {
        switch (platformId)
        {
            case "WindowsDesktop-x64":
                {
                    var filePath = Path.Combine("Content", "Win-x64", "Remotely_Desktop.exe");
                    return await GetDesktopFile(filePath, organizationId);
                }
            case "UbuntuDesktop":
                {
                    var filePath = Path.Combine("Content", "Linux-x64", "Remotely_Desktop");
                    return await GetDesktopFile(filePath, organizationId);
                }
            default:
                return NotFound();
        }
    }

    [HttpGet("{platformId}/{organizationId}")]
    public async Task<IActionResult> GetInstaller(string platformId, string organizationId, [FromQuery] string? code = null)
    {
        // These values are written into scripts that run as an administrator.
        // Only let through what can't be anything other than an ID, a code, and a URL.
        var serverUrl = await _publicUrl.GetUrl(Request);
        if (serverUrl is null ||
            !Guid.TryParse(organizationId, out var orgId) ||
            (!string.IsNullOrEmpty(code) && !EnrollmentCodeService.IsValidFormat(code)))
        {
            return BadRequest();
        }

        return await GetInstallFile($"{orgId}", platformId, serverUrl, $"{code}");
    }

    private async Task<IActionResult> GetBashInstaller(string fileName, string organizationId, string serverUrl, string code)
    {
        var fileContents = new List<string>();
        fileContents.AddRange(await FileIO.ReadAllLinesAsync(Path.Combine(_hostEnv.WebRootPath, "Content", fileName)));

        var hostIndex = fileContents.IndexOf("HostName=");
        var orgIndex = fileContents.IndexOf("Organization=");

        var codeIndex = fileContents.IndexOf("EnrollmentCode=");

        fileContents[hostIndex] = $"HostName=\"{serverUrl}\"";
        fileContents[codeIndex] = $"EnrollmentCode=\"{code}\"";
        fileContents[orgIndex] = $"Organization=\"{organizationId}\"";
        var fileBytes = Encoding.UTF8.GetBytes(string.Join("\n", fileContents));
        return File(fileBytes, "application/octet-stream", fileName);
    }

    private async Task<IActionResult> GetDesktopFile(string relativeFilePath, string? organizationId = null)
    {
        await LogRequest(nameof(GetDesktopFile));
        var defaultOrg = await _dataService.GetDefaultOrganization();

        // The default org will be used if unspecified, so might as well save the
        // space in the file name.
        if (defaultOrg.IsSuccess && 
            defaultOrg.Value.ID.Equals(organizationId, StringComparison.OrdinalIgnoreCase))
        {
            organizationId = null;
        }

        var serverUrl = await _publicUrl.GetUrl(Request);
        if (serverUrl is null || (organizationId is not null && !Guid.TryParse(organizationId, out _)))
        {
            return BadRequest();
        }

        var embeddedData = new EmbeddedServerData(new Uri(serverUrl), organizationId);
        var fileName = _embeddedDataSearcher.GetEncodedFileName(relativeFilePath, embeddedData);
        return File(relativeFilePath, "application/octet-stream", fileName);
    }

    private async Task<IActionResult> GetInstallFile(string organizationId, string platformID, string serverUrl, string code)
    {
        await LogRequest(nameof(GetInstallFile));

        if (!await _fileLock.WaitAsync(TimeSpan.FromSeconds(15)))
        {
            return StatusCode(StatusCodes.Status408RequestTimeout);
        }

        try
        {
            switch (platformID)
            {
                case "WindowsInstaller":
                    {
                        var filePath = Path.Combine(_hostEnv.WebRootPath, "Content", "Install-Remotely.ps1");
                        if (!FileIO.Exists(filePath))
                        {
                            return NotFound();
                        }
                        
                        var fileContents = await FileIO.ReadAllLinesAsync(filePath);
                        var hostIndex = fileContents.IndexWhere(x => 
                            x.Contains("[string]$HostName = $null", StringComparison.OrdinalIgnoreCase));
                        var orgIndex = fileContents.IndexWhere(x => 
                            x.Contains("[string]$Organization = $null", StringComparison.OrdinalIgnoreCase));

                        var codeIndex = fileContents.IndexWhere(x =>
                            x.Contains("[string]$Code = $null", StringComparison.OrdinalIgnoreCase));

                        if (hostIndex < 0 || orgIndex < 0 || codeIndex < 0)
                        {
                            return NotFound();
                        }

                        fileContents[hostIndex] = $"[string]$HostName = \"{serverUrl}\"";
                        fileContents[codeIndex] = $"[string]$Code = \"{code}\"";
                        fileContents[orgIndex] = $"[string]$Organization = \"{organizationId}\"";
                        var fileBytes = Encoding.UTF8.GetBytes(string.Join("\n", fileContents));

                        return File(fileBytes, "application/octet-stream", "Install-Remotely.ps1");
                    }
                case "ManjaroInstaller-x64":
                    {
                        var fileName = "Install-Manjaro-x64.sh";

                        return await GetBashInstaller(fileName, organizationId, serverUrl, code);
                    }
                case "UbuntuInstaller-x64":
                    {
                        var fileName = "Install-Ubuntu-x64.sh";

                        return await GetBashInstaller(fileName, organizationId, serverUrl, code);
                    }
                default:
                    return BadRequest();
            }
        }
        finally
        {
            _fileLock.Release();
        }
    }

    private async Task LogRequest(string methodName)
    {
        var settings = await _dataService.GetSettings();
        if (settings.UseHttpLogging)
        {
            var ip = Request.HttpContext.Connection.RemoteIpAddress;
            if (ip?.IsIPv4MappedToIPv6 == true)
            {
                ip = ip.MapToIPv4();
            }

            var effectiveScheme = settings.ForceClientHttps ? "https" : Request.Scheme;

            _logger.LogInformation(
                "Started client download via {methodName}.  Effective Scheme: {scheme}.  Effective Host: {host}.  Remote IP: {ip}.",
                methodName,
                effectiveScheme,
                Request.Host,
                $"{ip}");
        }
    }
}
