using Microsoft.AspNetCore.SignalR;
using Remotely.Shared.Entities;

namespace Remotely.Server.Hubs;

/// <summary>
/// Blocks every <see cref="AgentHub"/> method until the device has
/// authenticated via <see cref="AgentHub.DeviceCameOnline"/>.
/// </summary>
public class AgentHubFilter(ILogger<AgentHubFilter> _logger) : IHubFilter
{
    public ValueTask<object?> InvokeMethodAsync(
        HubInvocationContext invocationContext,
        Func<HubInvocationContext, ValueTask<object?>> next)
    {
        if (invocationContext.HubMethodName != nameof(AgentHub.DeviceCameOnline) &&
            (!invocationContext.Context.Items.TryGetValue("Device", out var device) || device is not Device))
        {
            _logger.LogWarning(
                "Unauthenticated agent tried to call {method}.  Connection ID: {connectionId}.",
                invocationContext.HubMethodName,
                invocationContext.Context.ConnectionId);
            throw new HubException("Device is not authenticated.");
        }

        return next(invocationContext);
    }
}
