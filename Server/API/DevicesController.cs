using Remotely.Shared.Extensions;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.Mvc;
using Remotely.Server.Services;
using Remotely.Shared.Models;

namespace Remotely.Server.API;

[ApiController]
[Route("api/[controller]")]
public class DevicesController : ControllerBase
{
    private readonly IDataService _dataService;
    private readonly IEnrollmentCodeService _enrollmentCodes;
    private readonly ILogger<DevicesController> _logger;

    public DevicesController(
        IDataService dataService,
        IEnrollmentCodeService enrollmentCodes,
        ILogger<DevicesController> logger)
    {
        _dataService = dataService;
        _enrollmentCodes = enrollmentCodes;
        _logger = logger;
    }


    [HttpPost]
    public async Task<IActionResult> Create([FromBody] DeviceSetupOptions deviceOptions)
    {
        var settings = await _dataService.GetSettings();
        if (!settings.AllowDeviceEnrollment)
        {
            return StatusCode(StatusCodes.Status403Forbidden, "New device enrollment is disabled.");
        }

        if (!_enrollmentCodes.TryUse(
            deviceOptions.EnrollmentCode,
            deviceOptions.OrganizationID,
            deviceOptions.DeviceID))
        {
            return StatusCode(StatusCodes.Status403Forbidden, "The enrollment code is missing, expired, or was used by another device.");
        }

        var result = await _dataService.CreateDevice(deviceOptions);
        _logger.LogResult(result);

        if (!result.IsSuccess)
        {
            return BadRequest("Device already exists.");
        }
        return Created(Request.GetDisplayUrl(), result.Value);
    }
}
