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
    private readonly IRoomService _roomService;

    public GameHub(
        BunkerDbContext db,
        IDiscussionTimerService timerService,
        IGamePhaseService phaseService,
        INightSabotageService nightSabotageService,
        IRoomService roomService)
    {
        _db = db;
        _timerService = timerService;
        _phaseService = phaseService;
        _nightSabotageService = nightSabotageService;
        _roomService = roomService;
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

        var player = await _db.Players
            .Include(p => p.Room)
            .FirstOrDefaultAsync(p => p.Id == playerId);

        if (player != null)
        {
            player.ConnectionId = Context.ConnectionId;
            player.IsOnline = true;
            await _db.SaveChangesAsync();

            // Task 30: Natychmiastowa synchronizacja stanu nocy i prywatnych wyników ról po połączeniu telefonu
            if (player.Room != null && player.Room.CurrentPhase != GamePhase.Lobby)
            {
                var nightStatus = await _nightSabotageService.GetNightStatusAsync(code, playerId);
                await Clients.Caller.SendAsync("NightStatusSynced", nightStatus);
            }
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

    // Task 30: Pobranie aktualnego „Raportu Porannego” przez SignalR (np. po odświeżeniu ekranu TV)
    public async Task SyncMorningReport(string roomCode)
    {
        var report = await _nightSabotageService.GetMorningReportAsync(roomCode);
        if (report != null)
        {
            await Clients.Caller.SendAsync("MorningReportReady", report);
        }
    }

    // Task 30: Potwierdzenie gotowości telefonu Ocalałego w nocy przez SignalR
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

    // Task 30: Zamknięcie „Raportu Porannego” na TV i uruchomienie zegara Dnia przez SignalR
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

    // Task 37: Synchronizacja ustawień Hosta oraz kolejności odkryć przez SignalR
    public async Task SyncRoomSettings(string roomCode)
    {
        var settings = await _roomService.GetRoomSettingsAsync(roomCode);
        await Clients.Caller.SendAsync("RoomSettingsUpdated", settings);
    }

    public async Task SyncTurnOrder(string roomCode)
    {
        var turnOrder = await _roomService.GetTurnOrderAsync(roomCode);
        await Clients.Caller.SendAsync("TurnOrderUpdated", turnOrder);
    }

    public async Task LeaveRoomGroup(string roomCode)
    {
        var code = roomCode.ToUpper().Trim();
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, code);
    }
}
