using Bunker.Api.Data;
using Bunker.Api.Models;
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
    private readonly IPlayerSessionService _sessionService;

    public GameHub(
        BunkerDbContext db,
        IDiscussionTimerService timerService,
        IGamePhaseService phaseService,
        INightSabotageService nightSabotageService,
        IPlayerSessionService sessionService)
    {
        _db = db;
        _timerService = timerService;
        _phaseService = phaseService;
        _nightSabotageService = nightSabotageService;
        _sessionService = sessionService;
    }

    public async Task JoinRoomGroup(string roomCode)
    {
        var code = roomCode.ToUpper().Trim();
        await Groups.AddToGroupAsync(Context.ConnectionId, code);
    }

    // Task 36: Rejestracja / ponowne podłączenie sesji smartfona gracza po odświeżeniu lub Reconnect SignalR
    public async Task RegisterPlayerConnection(string roomCode, Guid playerId)
    {
        var code = roomCode.ToUpper().Trim();
        await Groups.AddToGroupAsync(Context.ConnectionId, code);

        var player = await _db.Players
            .Include(p => p.Room)
            .FirstOrDefaultAsync(p => p.Id == playerId && p.Room != null && p.Room.Code == code);

        if (player == null)
            return;

        var wasOffline = !player.IsOnline;
        player.ConnectionId = Context.ConnectionId;
        player.IsOnline = true;
        await _db.SaveChangesAsync();

        var now = DateTime.UtcNow;
        var connectionPayload = new
        {
            roomCode = code,
            playerId = player.Id,
            nickname = player.Nickname,
            isOnline = true,
            reconnected = wasOffline,
            timestampUtc = now
        };

        await Clients.Group(code).SendAsync("PlayerConnectionChanged", connectionPayload);
        if (wasOffline)
        {
            await Clients.Group(code).SendAsync("PlayerReconnected", connectionPayload);
        }

        // Natychmiastowa resynchronizacja zegara, wyciszenia i wyników ról na telefonie po połączeniu
        if (player.Room != null && player.Room.CurrentPhase != GamePhase.Lobby)
        {
            var timerState = await _timerService.GetTimerStateAsync(code);
            await Clients.Caller.SendAsync("TimerUpdated", timerState);

            var silenced = await _nightSabotageService.GetSilencedPlayersAsync(code);
            await Clients.Caller.SendAsync("SilencedPlayersUpdated", new
            {
                roomCode = code,
                silencedPlayers = silenced
            });

            var nightStatus = await _nightSabotageService.GetNightStatusAsync(code, playerId);
            await Clients.Caller.SendAsync("NightStatusSynced", nightStatus);
        }
    }

    // Task 36: Pełna synchronizacja sesji gracza na żądanie przez SignalR
    public async Task SyncPlayerSession(string roomCode, Guid playerId)
    {
        var snapshot = await _sessionService.RestorePlayerSessionAsync(roomCode, playerId);
        if (snapshot != null)
        {
            await Clients.Caller.SendAsync("PlayerSessionSynced", snapshot);
        }
    }

    // Task 36: Automatyczne wykrycie utraty połączenia WebSocket / zamknięcia karty na smartfonie
    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var disconnectedPlayers = await _db.Players
            .Include(p => p.Room)
            .Where(p => p.ConnectionId == Context.ConnectionId)
            .ToListAsync();

        if (disconnectedPlayers.Count > 0)
        {
            var now = DateTime.UtcNow;
            foreach (var player in disconnectedPlayers)
            {
                player.ConnectionId = null;
                player.IsOnline = false;
            }

            await _db.SaveChangesAsync();

            foreach (var player in disconnectedPlayers)
            {
                if (player.Room == null) continue;
                var code = player.Room.Code;
                var payload = new
                {
                    roomCode = code,
                    playerId = player.Id,
                    nickname = player.Nickname,
                    isOnline = false,
                    reconnected = false,
                    timestampUtc = now
                };

                await Clients.Group(code).SendAsync("PlayerConnectionChanged", payload);
                await Clients.Group(code).SendAsync("PlayerDisconnected", payload);
            }
        }

        await base.OnDisconnectedAsync(exception);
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

    public async Task SyncMorningReport(string roomCode)
    {
        var report = await _nightSabotageService.GetMorningReportAsync(roomCode);
        if (report != null)
        {
            await Clients.Caller.SendAsync("MorningReportReady", report);
        }
    }

    public async Task ConfirmNightReady(string roomCode, Guid playerId)
    {
        var result = await _nightSabotageService.ConfirmNightReadyAsync(roomCode, playerId);
        if (result.AllPhonesReady)
        {
            try
            {
                var phaseState = await _phaseService.GetPhaseStateAsync(roomCode);
                if (phaseState.CurrentPhase == GamePhase.NightActions)
                {
                    await _phaseService.AdvanceToNextPhaseAsync(roomCode, trigger: "AllPhonesReady");
                }
            }
            catch (InvalidOperationException)
            {
            }
        }
    }

    public async Task AcknowledgeMorningReport(string roomCode)
    {
        var code = roomCode.ToUpper().Trim();
        var report = _nightSabotageService.AcknowledgeMorningReport(code);
        var currentTimer = await _timerService.GetTimerStateAsync(code);

        if (currentTimer.IsPaused)
        {
            currentTimer = await _timerService.ResumeTimerAsync(code);
        }

        await Clients.Group(code).SendAsync("MorningReportDismissed", new
        {
            roomCode = code,
            currentPhase = currentTimer.CurrentPhase,
            currentDay = currentTimer.CurrentDay,
            timer = currentTimer,
            morningReport = report
        });
    }

    public async Task LeaveRoomGroup(string roomCode)
    {
        var code = roomCode.ToUpper().Trim();
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, code);
    }
}
