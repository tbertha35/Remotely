#nullable enable
using Remotely.Server.Services;
using Bitbound.SimpleMessenger;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Remotely.Server.Hubs;
using Remotely.Server.Services.Stores;
using Remotely.Server.Tests.Mocks;
using Remotely.Shared.Extensions;
using Remotely.Shared.Interfaces;
using System.Threading.Tasks;

namespace Remotely.Server.Tests;

[TestClass]
public class CircuitConnectionTests
{
#nullable disable
    private TestData _testData;
    private IDataService _dataService;
    private Mock<IAuthService> _authService;
    private Mock<ISelectedCardsStore> _clientAppState;
    private HubContextFixture<AgentHub, IAgentHubClient> _agentHubContextFixture;
    private Mock<ICircuitManager> _circuitManager;
    private Mock<IToastService> _toastService;
    private Mock<IExpiringTokenService> _expiringTokenService;
    private Mock<IRemoteControlSessionCache> _remoteControlSessionCache;
    private Mock<IMessenger> _messenger;
    private Mock<IStepUpService> _stepUp;
    private Mock<IAgentHubSessionCache> _agentSessionCache;
    private Mock<ILogger<CircuitConnection>> _logger;
    private CircuitConnection _circuitConnection;
#nullable enable

    [TestInitialize]
    public async Task Init()
    {
        _testData = new TestData();
        await _testData.Init();

        _dataService = IoCActivator.ServiceProvider.GetRequiredService<IDataService>();
        _authService = new Mock<IAuthService>();
        _clientAppState = new Mock<ISelectedCardsStore>();
        _agentHubContextFixture = new HubContextFixture<AgentHub, IAgentHubClient>();
        _circuitManager = new Mock<ICircuitManager>();
        _toastService = new Mock<IToastService>();
        _expiringTokenService = new Mock<IExpiringTokenService>();
        _remoteControlSessionCache = new Mock<IRemoteControlSessionCache>();
        _messenger = new Mock<IMessenger>();
        _stepUp = new Mock<IStepUpService>();
        _agentSessionCache = new Mock<IAgentHubSessionCache>();
        _logger = new Mock<ILogger<CircuitConnection>>();

        _circuitConnection = new CircuitConnection(
            _authService.Object,
            _dataService,
            _clientAppState.Object,
            _agentHubContextFixture.HubContextMock.Object,
            _circuitManager.Object,
            _toastService.Object,
            _expiringTokenService.Object,
            _remoteControlSessionCache.Object,
            _agentSessionCache.Object,
            _messenger.Object,
            _stepUp.Object,
            _logger.Object);
    }

    [TestMethod]
    [DataRow(false, false, false)]
    [DataRow(true, false, true)]
    [DataRow(false, true, true)]
    public async Task RunScript_NeedsCodeUnlessScheduled(bool isVerified, bool runAsHostedService, bool isSent)
    {
        _circuitConnection.User = _testData.Org1Admin1;
        _stepUp.Setup(x => x.Require()).Returns(isVerified);
        var connectionId = "connection";
        _agentSessionCache
            .Setup(x => x.TryGetConnectionId(_testData.Org1Device1.ID, out connectionId))
            .Returns(true);

        await _circuitConnection.RunScript(
            [_testData.Org1Device1.ID],
            System.Guid.NewGuid(),
            1,
            Remotely.Shared.Enums.ScriptInputType.ScheduledScript,
            runAsHostedService);

        _agentHubContextFixture.HubClientsMock.Verify(x => x.Client(connectionId), isSent ? Times.Once() : Times.Never());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Terminal_NeedsCode(bool isVerified)
    {
        _circuitConnection.User = _testData.Org1Admin1;
        _stepUp.Setup(x => x.Require()).Returns(isVerified);
        var connectionId = "connection";
        _agentSessionCache
            .Setup(x => x.TryGetConnectionId(_testData.Org1Device1.ID, out connectionId))
            .Returns(true);
        var device = _testData.Org1Device1;
        _agentSessionCache
            .Setup(x => x.TryGetByDeviceId(device.ID, out device))
            .Returns(true);

        await _circuitConnection.ExecuteCommandOnAgent(
            Remotely.Shared.Enums.ScriptingShell.PSCore, "whoami", [_testData.Org1Device1.ID]);

        _agentHubContextFixture.HubClientsMock.Verify(
            x => x.Client(connectionId), isVerified ? Times.Once() : Times.Never());
    }
}
