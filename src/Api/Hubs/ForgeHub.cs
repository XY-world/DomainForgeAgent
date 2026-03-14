using Microsoft.AspNetCore.SignalR;

namespace DomainForgeAgent.Api.Hubs;

public class ForgeHub : Hub
{
    public async Task JoinTaskGroup(string taskId)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, $"task:{taskId}");
    }

    public async Task LeaveTaskGroup(string taskId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"task:{taskId}");
    }
}

public interface IForgeHubClient
{
    Task TaskUpdated(string taskId, string status);
    Task LogAdded(string taskId, string level, string message);
}
