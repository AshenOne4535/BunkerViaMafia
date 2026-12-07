using Bunker.Api.Data;
using Bunker.Api.Services;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Bunker.Api.Hubs;

public class GameHub : Hub
{
    private readonly BunkerDbContext _db;
    private readonly IDiscussionTimerService _timerService;
    private readonly IGamePhaseService _phaseService;
    private readonly INightSabotageService _nightSabotageService;

    public GameHub(
        BunkerDbContext db,
        IDiscussionTimerService timerService,
        IGamePhaseService phaseService,
        INightSabotageService nightSabotageService)
    {
        _db = db;
        _timerService = timerService;
        _phaseService = phaseService;
        _nightSabotageService = nightSabotageService;
    }

    public async Task JoinRoomGroup(string roomCode)
    {
        var code = roomCode.ToUpper().Trim();
        await Groups.AddToGroupAsync(Context.ConnectionId, code);
    }

    public async Task RegisterPlayerConnection(string roomCode, Guid playerId)
    {
        var code = roomCode.ToUpper().Trim();
        await Groups.AddToGroupAsync(Context.ConnectionId, code);

        var player = await _db.Players.FirstOrDefaultAsync(p => p.Id == playerId);
        if (player != null)
        {
            player.ConnectionId = Context.ConnectionId;
            player.IsOnline = true;
            await _db.SaveChangesAsync();
        }
    }

    public async Task SyncTimer(string roomCode)
    {
        var state = await _timerService.GetTimerStateAsync(roomCode);
        await Clients.Caller.SendAsync("TimerUpdated", state);
    }

    public async Task SyncPhaseState(string roomCode)
    {
        var phaseState = await _phaseService.GetPhaseStateAsync(roomCode);
        await Clients.Caller.SendAsync("PhaseStateSynced", phaseState);
        await Clients.Caller.SendAsync("TimerUpdated", phaseState.Timer);
    }

    public async Task SyncSilenceStatus(string roomCode)
    {
        var silenced = await _nightSabotageService.GetSilencedPlayersAsync(roomCode);
        await Clients.Caller.SendAsync("SilencedPlayersUpdated", new
        {
            roomCode = roomCode.ToUpper().Trim(),
            silencedPlayers = silenced
        });
    }

    public async Task SyncNightStatus(string roomCode, Guid? playerId = null)
    {
        var status = await _nightSabotageService.GetNightStatusAsync(roomCode, playerId);
        await Clients.Caller.SendAsync("NightStatusSynced", status);
    }

    public async Task LeaveRoomGroup(string roomCode)
    {
        var code = roomCode.ToUpper().Trim();
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, code);
    }
}