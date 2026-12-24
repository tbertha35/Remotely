using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Remotely.Server.Hubs;
using Remotely.Server.Services;
using Remotely.Shared.Entities;
using Remotely.Shared.Enums;
using Remotely.Shared.Primitives;
using Remotely.Shared.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Remotely.Server.Tests;

[TestClass]
public class ScriptScheduleDispatcherTests
{
    private ScriptSchedule _schedule1 = null!;
    private Mock<IDataService> _dataService = null!;
    private Mock<ICircuitConnection> _circuitConnection = null!;
    private Mock<IAgentHubSessionCache> _serviceSessionCache = null!;
    private Mock<ILogger<ScriptScheduleDispatcher>> _logger = null!;
    private ScriptScheduleDispatcher _dispatcher = null!;
    private TestData _testData = null!;
    private SavedScript _savedScript = null!;

    [TestInitialize]
    public async Task Init()
    {
        _testData = new TestData();
        await _testData.Init();

        _savedScript = new SavedScript()
        {
            Id = Guid.NewGuid(),
            Name = "Test Script",
        };

        _schedule1 = new()
        {
            CreatedAt = Time.Now,
            CreatorId = _testData.Org1User1.Id,
            Devices = new List<Device>()
                {
                    _testData.Org1Device1
                },
            DeviceGroups = new List<DeviceGroup>()
            {
                new DeviceGroup()
                {
                    Name = "Group1",
                    Devices = new List<Device>()
                    {
                        _testData.Org1Device2
                    }
                }
            },
            Interval = RepeatInterval.Hourly,
            Name = "_scheduleName",
            Id = 5,
            NextRun = Time.Now.AddMinutes(1),
            OrganizationID = _testData.Org1User1.OrganizationID,
            SavedScriptId = _savedScript.Id
        };

        var scriptSchedules = new List<ScriptSchedule>()
        {
            _schedule1
        };

        _dataService = new Mock<IDataService>();
        _dataService.Setup(x => x.GetScriptSchedulesDue()).Returns(Task.FromResult(scriptSchedules));
        _dataService.Setup(x => x.GetDevices(It.Is<IEnumerable<string>>(x =>
            x.Contains(_testData.Org1Device1.ID) &&
            x.Contains(_testData.Org1Device2.ID)
        ))).Returns(new List<Device>() { _testData.Org1Device1, _testData.Org1Device2 });

        _dataService
            .Setup(x => x.GetUserById(_testData.Org1User1.Id))
            .ReturnsAsync(Result.Ok(_testData.Org1User1));
        _dataService
            .Setup(x => x.GetSavedScript(_testData.Org1User1.Id, _savedScript.Id))
            .ReturnsAsync(Result.Ok(_savedScript));
        _dataService
            .Setup(x => x.FilterDeviceIdsByUserPermission(It.IsAny<string[]>(), _testData.Org1User1))
            .Returns((string[] ids, RemotelyUser _) => ids);

        _circuitConnection = new Mock<ICircuitConnection>();
        _serviceSessionCache = new Mock<IAgentHubSessionCache>();
        _logger = new Mock<ILogger<ScriptScheduleDispatcher>>();
        _dispatcher = new ScriptScheduleDispatcher(_dataService.Object, _serviceSessionCache.Object, _circuitConnection.Object, _logger.Object);
    }

    [TestMethod]
    public async Task DispatchPendingScriptRuns_GivenNoSchedulesDue_DoesNothing()
    {
        await _dispatcher.DispatchPendingScriptRuns();

        _dataService.Verify(x => x.GetScriptSchedulesDue(), Times.Once);
        _dataService.VerifyNoOtherCalls();
        _circuitConnection.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task DispatchPendingScriptRuns_GivenSchedulesDue_CreatesScriptRuns()
    {
        Assert.IsFalse(_schedule1.LastRun.HasValue);

        Time.Adjust(TimeSpan.FromMinutes(5));

        await _dispatcher.DispatchPendingScriptRuns();

        Assert.IsTrue(_schedule1.LastRun.HasValue);

        _dataService.Verify(x => x.GetScriptSchedulesDue(), Times.Once);
        _dataService.Verify(x => x.AddOrUpdateScriptSchedule(_schedule1), Times.Once);
        _dataService.Verify(x => x.GetDevices(It.Is<IEnumerable<string>>(x =>
            x.Contains(_schedule1.Devices.First().ID))));
        _dataService.Verify(x => x.AddScriptRun(It.Is<ScriptRun>(x =>
            x.ScheduleId == _schedule1.Id &&
            x.Devices!.Exists(d => d.ID == _testData.Org1Device1.ID) &&
            x.Devices!.Exists(d => d.ID == _testData.Org1Device2.ID))));
        _dataService.Verify(x => x.GetUserById(_testData.Org1User1.Id), Times.Once);
        _dataService.Verify(x => x.GetSavedScript(_testData.Org1User1.Id, _savedScript.Id), Times.Once);
        _dataService.Verify(x => x.FilterDeviceIdsByUserPermission(It.IsAny<string[]>(), _testData.Org1User1), Times.Once);
        _dataService.VerifyNoOtherCalls();

        _circuitConnection.Verify(x => x.RunScript(
            It.IsAny<IEnumerable<string>>(),
            _savedScript.Id,
            It.IsAny<int>(),
            ScriptInputType.ScheduledScript,
            true
        ), Times.Once);
        _circuitConnection.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task DispatchPendingScriptRuns_GivenCreatorLostDeviceAccess_SkipsDevice()
    {
        var allowedIds = new[] { _testData.Org1Device1.ID };
        _dataService
            .Setup(x => x.FilterDeviceIdsByUserPermission(It.IsAny<string[]>(), _testData.Org1User1))
            .Returns(allowedIds);
        _dataService
            .Setup(x => x.GetDevices(It.IsAny<IEnumerable<string>>()))
            .Returns((IEnumerable<string> ids) => ids.Select(id => new Device() { ID = id }).ToList());

        Time.Adjust(TimeSpan.FromMinutes(5));
        await _dispatcher.DispatchPendingScriptRuns();

        _serviceSessionCache.Verify(x => x.FilterDevicesByOnlineStatus(allowedIds, true), Times.Once);
        _dataService.Verify(x => x.AddScriptRun(It.Is<ScriptRun>(run =>
            run.Devices!.Single().ID == _testData.Org1Device1.ID)), Times.Once);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task DispatchPendingScriptRuns_GivenCreatorOrScriptUnavailable_DoesNotRun(bool creatorExists)
    {
        if (creatorExists)
        {
            _dataService
                .Setup(x => x.GetSavedScript(_testData.Org1User1.Id, _savedScript.Id))
                .ReturnsAsync(Result.Fail<SavedScript>("Script not found."));
        }
        else
        {
            _dataService
                .Setup(x => x.GetUserById(_testData.Org1User1.Id))
                .ReturnsAsync(Result.Fail<RemotelyUser>("User not found."));
        }

        Time.Adjust(TimeSpan.FromMinutes(5));
        await _dispatcher.DispatchPendingScriptRuns();

        _dataService.Verify(x => x.AddScriptRun(It.IsAny<ScriptRun>()), Times.Never);
        _circuitConnection.VerifyNoOtherCalls();

        // It should wait for the next interval instead of retrying constantly.
        _dataService.Verify(x => x.AddOrUpdateScriptSchedule(_schedule1), Times.Once);
        Assert.IsTrue(_schedule1.NextRun > Time.Now);
        Assert.IsFalse(_schedule1.LastRun.HasValue);
    }
}
