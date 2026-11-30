using Bunker.Api.Data;
using Bunker.Api.Hubs;
using Bunker.Api.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Bunker.Api.Services;

public record GamePhaseStateDto(
    string RoomCode,
    GamePhase CurrentPhase,
    string PhaseNamePl,
    int CurrentDay,
    int MaxDays,
    bool IsDayPhase,
    bool IsNightPhase,
    bool CanRevealCards,
    bool CanPerformNightActions,
    bool CanVote,
    GamePhase? DefaultNextPhase,
    IReadOnlyList<GamePhase> AllowedNextPhases,
    RoomTimerStateDto Timer
);

public record PhaseTransitionResultDto(
    string RoomCode,
    GamePhase PreviousPhase,
    GamePhase CurrentPhase,
    string PhaseNamePl,
    int PreviousDay,
    int CurrentDay,
    int MaxDays,
    string Trigger,
    bool CanRevealCards,
    bool CanPerformNightActions,
    bool CanVote,
    GamePhase? DefaultNextPhase,
    IReadOnlyList<GamePhase> AllowedNextPhases,
    RoomTimerStateDto Timer,
    DateTime ChangedAtUtc
);

public interface IGamePhaseService
{
    Task<GamePhaseStateDto> GetPhaseStateAsync(string roomCode);
    Task<PhaseTransitionResultDto> TransitionToPhaseAsync(
        string roomCode,
        GamePhase targetPhase,
        int? customDurationSeconds = null,
        string trigger = "Manual");
    Task<PhaseTransitionResultDto> AdvanceToNextPhaseAsync(
        string roomCode,
        int? customDurationSeconds = null,
        string trigger = "Manual");
    Task<PhaseTransitionResultDto?> TryAdvanceFromExpiredTimerAsync(
        string roomCode,
        GamePhase expectedPhase,
        int expectedDay);
    Task<PhaseTransitionResultDto> StartDayAsync(string roomCode, int? customDurationSeconds = null);
    Task<PhaseTransitionResultDto> StartNightAsync(string roomCode, int? customDurationSeconds = null);
    Task<PhaseTransitionResultDto> StartFinalVotingAsync(string roomCode, int? customDurationSeconds = null);
    Task<PhaseTransitionResultDto> EndGameAsync(string roomCode);
}

public class GamePhaseService : IGamePhaseService
{
    private const int MinPlayersToStart = 3;

    private readonly BunkerDbContext _db;
    private readonly RoomTimerTracker _tracker;
    private readonly IGameEventService _eventService;
    private readonly IHubContext<GameHub> _hubContext;

    public GamePhaseService(
        BunkerDbContext db,
        RoomTimerTracker tracker,
        IGameEventService eventService,
        IHubContext<GameHub> hubContext)
    {
        _db = db;
        _tracker = tracker;
        _eventService = eventService;
        _hubContext = hubContext;
    }

    public async Task<GamePhaseStateDto> GetPhaseStateAsync(string roomCode)
    {
        var room = await GetRequiredRoomAsync(roomCode, includePlayers: false);
        var tracked = _tracker.TryGet(room.Code);
        var timer = DiscussionTimerService.BuildStateDto(room, DateTime.UtcNow, tracked?.TotalSeconds);
        var maxDays = Math.Max(1, room.MaxDays);
        var currentDay = Math.Clamp(room.CurrentDay, 1, maxDays);

        return new GamePhaseStateDto(
            room.Code,
            room.CurrentPhase,
            GamePhaseStateMachine.GetPhaseNamePl(room.CurrentPhase),
            currentDay,
            maxDays,
            room.CurrentPhase == GamePhase.DayDiscussion,
            room.CurrentPhase == GamePhase.NightActions,
            GamePhaseStateMachine.CanRevealCards(room.CurrentPhase),
            GamePhaseStateMachine.CanPerformNightActions(room.CurrentPhase),
            GamePhaseStateMachine.CanVote(room.CurrentPhase),
            GamePhaseStateMachine.GetDefaultNextPhase(room.CurrentPhase, currentDay, maxDays),
            GamePhaseStateMachine.GetAllowedTransitions(room.CurrentPhase, currentDay, maxDays),
            timer
        );
    }

    public async Task<PhaseTransitionResultDto> TransitionToPhaseAsync(
        string roomCode,
        GamePhase targetPhase,
        int? customDurationSeconds = null,
        string trigger = "Manual")
    {
        var room = await GetRequiredRoomAsync(roomCode, includePlayers: true);
        return await ApplyTransitionAsync(room, targetPhase, customDurationSeconds, trigger);
    }

    public async Task<PhaseTransitionResultDto> AdvanceToNextPhaseAsync(
        string roomCode,
        int? customDurationSeconds = null,
        string trigger = "Manual")
    {
        var room = await GetRequiredRoomAsync(roomCode, includePlayers: true);
        var nextPhase = GamePhaseStateMachine.GetDefaultNextPhase(
            room.CurrentPhase,
            room.CurrentDay,
            room.MaxDays);

        if (nextPhase == null)
            throw new InvalidOperationException("Gra w tym pokoju już się zakończyła — brak kolejnych faz.");

        return await ApplyTransitionAsync(room, nextPhase.Value, customDurationSeconds, trigger);
    }

    public async Task<PhaseTransitionResultDto?> TryAdvanceFromExpiredTimerAsync(
        string roomCode,
        GamePhase expectedPhase,
        int expectedDay)
    {
        var code = NormalizeCode(roomCode);
        var room = await _db.Rooms
            .Include(r => r.Players)
            .FirstOrDefaultAsync(r => r.Code == code);

        // Ochrona przed podwójnym przejściem, jeśli host ręcznie zmienił fazę lub wstrzymał zegar
        if (room == null ||
            room.CurrentPhase != expectedPhase ||
            room.CurrentDay != expectedDay ||
            room.IsTimerPaused)
        {
            return null;
        }

        var nextPhase = GamePhaseStateMachine.GetDefaultNextPhase(
            room.CurrentPhase,
            room.CurrentDay,
            room.MaxDays);

        if (nextPhase == null)
            return null;

        return await ApplyTransitionAsync(room, nextPhase.Value, customDurationSeconds: null, trigger: "TimerExpired");
    }

    public Task<PhaseTransitionResultDto> StartDayAsync(string roomCode, int? customDurationSeconds = null) =>
        TransitionToPhaseAsync(roomCode, GamePhase.DayDiscussion, customDurationSeconds);

    public Task<PhaseTransitionResultDto> StartNightAsync(string roomCode, int? customDurationSeconds = null) =>
        TransitionToPhaseAsync(roomCode, GamePhase.NightActions, customDurationSeconds);

    public Task<PhaseTransitionResultDto> StartFinalVotingAsync(string roomCode, int? customDurationSeconds = null) =>
        TransitionToPhaseAsync(roomCode, GamePhase.FinalVoting, customDurationSeconds);

    public Task<PhaseTransitionResultDto> EndGameAsync(string roomCode) =>
        TransitionToPhaseAsync(roomCode, GamePhase.Ended);

    private async Task<PhaseTransitionResultDto> ApplyTransitionAsync(
        Room room,
        GamePhase targetPhase,
        int? customDurationSeconds,
        string trigger)
    {
        if (room.CurrentPhase == GamePhase.Lobby && room.Players.Count < MinPlayersToStart)
        {
            throw new InvalidOperationException(
                $"Do rozpoczęcia gry potrzebnych jest minimum {MinPlayersToStart} graczy.");
        }

        var decision = GamePhaseStateMachine.ResolveTransition(
            room.CurrentPhase,
            room.CurrentDay,
            room.MaxDays,
            targetPhase);

        if (!decision.IsValid)
            throw new InvalidOperationException(decision.ErrorMessage);

        var now = DateTime.UtcNow;
        var maxDays = Math.Max(1, room.MaxDays);

        room.CurrentPhase = decision.ToPhase;
        room.CurrentDay = decision.ToDay;

        // Zakończenie dnia / start nowej gry / głosowanie finałowe zdejmuje efekt wyciszenia z poprzedniego dnia
        if (decision.FromPhase == GamePhase.Lobby ||
            decision.ToPhase == GamePhase.NightActions ||
            decision.ToPhase == GamePhase.FinalVoting ||
            decision.ToPhase == GamePhase.Ended)
        {
            foreach (var player in room.Players)
            {
                player.IsSilenced = false;
            }
        }

        int totalSeconds;
        if (decision.ToPhase == GamePhase.Ended)
        {
            totalSeconds = 0;
            room.PhaseStartedAtUtc ??= now;
            room.PhaseEndsAtUtc = now;
            room.IsTimerPaused = false;
            room.PausedRemainingSeconds = 0;
            _tracker.Remove(room.Code);
        }
        else
        {
            totalSeconds = customDurationSeconds is > 0
                ? Math.Clamp(customDurationSeconds.Value, 5, 3600)
                : DiscussionTimerService.GetDefaultPhaseDurationSeconds(room);

            room.PhaseStartedAtUtc = now;
            room.PhaseEndsAtUtc = now.AddSeconds(totalSeconds);
            room.IsTimerPaused = false;
            room.PausedRemainingSeconds = null;

            _tracker.SetRunning(new TrackedRoomTimer
            {
                RoomCode = room.Code,
                CurrentPhase = room.CurrentPhase,
                CurrentDay = room.CurrentDay,
                MaxDays = maxDays,
                TotalSeconds = totalSeconds,
                PhaseStartedAtUtc = now,
                PhaseEndsAtUtc = room.PhaseEndsAtUtc.Value
            });
        }

        await _db.SaveChangesAsync();

        var (eventType, eventMessage) = BuildTransitionEvent(decision, maxDays, totalSeconds);
        await _eventService.AddEventForRoomAsync(room, eventType, eventMessage);

        var timerState = DiscussionTimerService.BuildStateDto(room, now, totalSeconds);
        var result = new PhaseTransitionResultDto(
            room.Code,
            decision.FromPhase,
            decision.ToPhase,
            GamePhaseStateMachine.GetPhaseNamePl(decision.ToPhase),
            decision.FromDay,
            decision.ToDay,
            maxDays,
            trigger,
            GamePhaseStateMachine.CanRevealCards(decision.ToPhase),
            GamePhaseStateMachine.CanPerformNightActions(decision.ToPhase),
            GamePhaseStateMachine.CanVote(decision.ToPhase),
            GamePhaseStateMachine.GetDefaultNextPhase(decision.ToPhase, decision.ToDay, maxDays),
            GamePhaseStateMachine.GetAllowedTransitions(decision.ToPhase, decision.ToDay, maxDays),
            timerState,
            now
        );

        await BroadcastPhaseChangeAsync(room.Code, result);
        return result;
    }

    private async Task BroadcastPhaseChangeAsync(string roomCode, PhaseTransitionResultDto result)
    {
        await _hubContext.Clients.Group(roomCode).SendAsync("PhaseChanged", result);

        await _hubContext.Clients.Group(roomCode).SendAsync("DayProgressUpdated", new
        {
            roomCode = result.Timer.RoomCode,
            currentPhase = result.Timer.CurrentPhase,
            currentDay = result.Timer.CurrentDay,
            maxDays = result.Timer.MaxDays,
            dayProgressPercent = result.Timer.DayProgressPercent,
            days = result.Timer.Days
        });

        await _hubContext.Clients.Group(roomCode).SendAsync("TimerUpdated", result.Timer);
    }

    private static (GameEventType EventType, string Message) BuildTransitionEvent(
        PhaseTransitionDecision decision,
        int maxDays,
        int totalSeconds)
    {
        var durationLabel = FormatDurationLabel(totalSeconds);

        return decision.ToPhase switch
        {
            GamePhase.DayDiscussion => (
                GameEventType.DayStarted,
                $"Rozpoczął się Dzień {decision.ToDay} z {maxDays} — faza dyskusji ({durationLabel})."
            ),
            GamePhase.NightActions => (
                GameEventType.PhaseChanged,
                $"Zapadła Noc {decision.ToDay} — faza tajnych akcji na smartfonach ({durationLabel})."
            ),
            GamePhase.FinalVoting => (
                GameEventType.PhaseChanged,
                $"Wszystkie dni dyskusji zakończone! Rozpoczyna się głosowanie finałowe ({durationLabel})."
            ),
            GamePhase.Ended => (
                GameEventType.PhaseChanged,
                "Protokół B-07 zakończony — bunkier został zamknięty."
            ),
            _ => (
                GameEventType.PhaseChanged,
                $"Zmieniono fazę gry na: {GamePhaseStateMachine.GetPhaseNamePl(decision.ToPhase)}."
            )
        };
    }

    private async Task<Room> GetRequiredRoomAsync(string roomCode, bool includePlayers)
    {
        var code = NormalizeCode(roomCode);

        IQueryable<Room> query = _db.Rooms;
        if (includePlayers)
            query = query.Include(r => r.Players);

        var room = await query.FirstOrDefaultAsync(r => r.Code == code);
        if (room == null)
            throw new Exception("Pokój o podanym kodzie nie istnieje.");

        return room;
    }

    private static string NormalizeCode(string roomCode)
    {
        if (string.IsNullOrWhiteSpace(roomCode))
            throw new Exception("Kod pokoju jest wymagany.");

        return roomCode.ToUpper().Trim();
    }

    private static string FormatDurationLabel(int seconds)
    {
        if (seconds <= 0)
            return "00:00";
        if (seconds % 60 == 0)
            return $"{seconds / 60} min";
        return DiscussionTimerService.FormatMmSs(seconds);
    }
}
