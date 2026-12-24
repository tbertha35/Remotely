using Microsoft.AspNetCore.Mvc;
using Remotely.Server.Services;
using Remotely.Shared.Models;
using Remotely.Shared.Services;

namespace Remotely.Server.API;

[Route("api/custom-binaries")]
[ApiController]
public class CustomBinariesController(
    IDataService _dataService,
    IPublicUrlProvider _publicUrl,
    IWebHostEnvironment _hostingEnvironment,
    IEmbeddedServerDataProvider _embeddedData) : ControllerBase
{
    [HttpGet("win-x64/desktop/{organizationId}")]
    public async Task<IActionResult> GetWinX64Desktop(string organizationId)
    {
        var serverUrl = await _publicUrl.GetUrl(Request);
        if (serverUrl is null || !Guid.TryParse(organizationId, out _))
        {
            return BadRequest();
        }

        var embeddedData = await GetEmbeddedData(serverUrl, organizationId);
        var filePath = Path.Combine(_hostingEnvironment.ContentRootPath, "AppData", "Win-x64", "Remotely_Desktop.exe");
        var fileName = _embeddedData.GetEncodedFileName(filePath, embeddedData);
        var rs = System.IO.File.Open(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return File(rs, "application/octet-stream", fileName);
    }

    private async Task<EmbeddedServerData> GetEmbeddedData(string serverUrl, string? organizationId)
    {
        var defaultOrg = await _dataService.GetDefaultOrganization();

        // The default org will be used if unspecified, so might as well save the
        // space in the file name.
        if (defaultOrg.IsSuccess &&
            defaultOrg.Value.ID.Equals(organizationId, StringComparison.OrdinalIgnoreCase))
        {
            organizationId = null;
        }

        return new EmbeddedServerData(new Uri(serverUrl), organizationId);
    }
}
