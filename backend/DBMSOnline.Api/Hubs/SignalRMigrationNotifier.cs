using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR;
using DBMSOnline.Application.DTOs;
using DBMSOnline.Application.Interfaces;

namespace DBMSOnline.Api.Hubs;

public class SignalRMigrationNotifier : IMigrationProgressNotifier
{
    private readonly IHubContext<QueryHub> _hubContext;

    public SignalRMigrationNotifier(IHubContext<QueryHub> hubContext)
    {
        _hubContext = hubContext;
    }

    public async Task BroadcastProgressAsync(MigrationProgressDto progress)
    {
        try
        {
            await _hubContext.Clients.All.SendAsync("MigrationProgress", progress);
        }
        catch
        {
            // Never let a broadcast hiccup interrupt a live migration
        }
    }
}
