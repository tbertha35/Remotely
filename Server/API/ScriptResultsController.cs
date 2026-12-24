using Remotely.Shared.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Remotely.Server.Auth;
using Remotely.Server.Services;
using Remotely.Shared.Dtos;
using System.Text;

namespace Remotely.Server.API;

[Route("api/[controller]")]
[ApiController]
public class ScriptResultsController : ControllerBase
{
    private readonly IDataService _dataService;
    private readonly IEmailSenderEx _emailSender;
    private readonly ILogger<ScriptResultsController> _logger;

    public ScriptResultsController(
        IDataService dataService, 
        IEmailSenderEx emailSenderEx,
        ILogger<ScriptResultsController> logger)
    {
        _dataService = dataService;
        _emailSender = emailSenderEx;
        _logger = logger;
    }

    [HttpGet]
    [Authorize(Policy = PolicyNames.OrganizationAdminRequired)]
    public async Task<IActionResult> DownloadAll()
    {
        var userResult = await _dataService.GetUserByName($"{User.Identity?.Name}");
        if (!userResult.IsSuccess)
        {
            return Unauthorized();
        }

        var commandResults = _dataService.GetAllCommandResults(userResult.Value.OrganizationID);
        var content = System.Text.Json.JsonSerializer.Serialize(commandResults);
        return File(Encoding.UTF8.GetBytes(content), "application/octet-stream", "ScriptHistory.json");       
    }

    [HttpPost]
    [ServiceFilter(typeof(ExpiringTokenFilter))]
    public async Task<ActionResult<ScriptResultResponse>> Post([FromBody] ScriptResultDto result)
    {
        var grant = ExpiringTokenFilter.GetGrant(HttpContext);
        if (result.DeviceID != grant.DeviceId ||
            result.SavedScriptId != grant.SavedScriptId ||
            result.ScriptRunId != grant.ScriptRunId)
        {
            _logger.LogWarning(
                "Script result rejected.  The token was issued to device {deviceId} for something else.",
                grant.DeviceId);
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        // The server already knows who ran it, so don't rely on the device for that.
        result.SenderConnectionID = grant.SenderConnectionId;
        result.SenderUserName = grant.SenderUserName;

        var scriptResult = await _dataService.AddScriptResult(result);

        if (!scriptResult.IsSuccess)
        {
            _logger.LogResult(scriptResult);
            return BadRequest();
        }

        var errorOut = result.ErrorOutput ?? Array.Empty<string>();

        if (result.HadErrors && result.SavedScriptId.HasValue)
        {
            var savedScriptResult = await _dataService.GetSavedScript(result.SavedScriptId.Value);
            if (!savedScriptResult.IsSuccess)
            {
                return NotFound();
            }

            var savedScript = savedScriptResult.Value;
            if (savedScript.SendEmailOnError)
            {
                var deviceResult = await _dataService.GetDevice(
                    result.DeviceID, 
                    query => query.Include(x => x.DeviceGroup));

                if (!deviceResult.IsSuccess)
                {
                    return NotFound();
                }

                var device = deviceResult.Value;

                if (!string.IsNullOrWhiteSpace(savedScript.SendErrorEmailTo))
                {
                    await _emailSender.SendEmailAsync(savedScript.SendErrorEmailTo,
                        "Script Run Alert",
                        $"An alert was triggered while running script {Encode(savedScript.Name)} on device {Encode(device.DeviceName)}. <br /><br />" +
                            $"Device ID: {Encode(device.ID)} <br /> " +
                            $"Device Name: {Encode(device.DeviceName)} <br /> " +
                            $"Device Alias: {Encode(device.Alias)} <br /> " +
                            $"Device Group (if any): {Encode(device.DeviceGroup?.Name)} <br /> " +

                            $"Error Output: <br /> <br /> " +
                            $"{string.Join("<br /> <br />", errorOut.Select(Encode))}");
                }
            }
        }

        if (result.ScriptRunId.HasValue)
        {
            await _dataService.AddScriptResultToScriptRun(scriptResult.Value.ID, result.ScriptRunId.Value);
        }

        return new ScriptResultResponse()
        {
            Id = scriptResult.Value.ID
        };
    }

    private static string Encode(string? text) => System.Net.WebUtility.HtmlEncode($"{text}");
}
