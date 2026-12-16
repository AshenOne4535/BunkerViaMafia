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
    RoomTimerStateDto Timer,
    IReadOnlyList<SilencedPlayerDto> SilencedPlayers,
    MorningReportDto? MorningReport = null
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
    DateTime ChangedAtUtc,
    IReadOnlyList<SilencedPlayerDto> SilencedPlayers,
    IReadOnlyList<SilencedPlayerDto> RestoredVoicePlayers,
    NightResolutionResultDto? NightResolution = null,
    MorningReportDto? MorningReport = null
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
    private readonly RoomTurnOrderTracker _turnOrderTracker;
    private readonly IGameEventService _eventService;
    private readonly INightSabotageService _nightSabotageService;
    private readonly IHubContext<GameHub> _hubContext;

    public GamePhaseService(
        BunkerDbContext db,
        RoomTimerTracker tracker,
        RoomTurnOrderTracker turnOrderTracker,
        IGameEventService eventService,
        INightSabotageService nightSabotageService,
        IHubContext<GameHub> hubContext)
    {
        _db = db;
        _tracker = tracker;
        _turnOrderTracker = turnOrderTracker;
        _eventService = eventService;
        _nightSabotageService = nightSabotageService;
        _hubContext = hubContext;
    }

    public async Task<GamePhaseStateDto> GetPhaseStateAsync(string roomCode)
    {
        var room = await GetRequiredRoomAsync(roomCode, includePlayers: false);
        var tracked = _tracker.TryGet(room.Code);
        var timer = DiscussionTimerService.BuildStateDto(room, DateTime.UtcNow, tracked?.TotalSeconds);
        var maxDays = Math.Max(1, room.MaxDays);
        var currentDay = Math.Clamp(room.CurrentDay, 1, maxDays);
        var silencedPlayers = await _nightSabotageService.GetSilencedPlayersAsync(room.Code);
        var morningReport = await _nightSabotageService.GetMorningReportAsync(room.Code);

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
            timer,
            silencedPlayers,
            morningReport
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

        var holdForMorningReport =
            decision.FromPhase == GamePhase.NightActions &&
            (decision.ToPhase == GamePhase.DayDiscussion || decision.ToPhase == GamePhase.FinalVoting);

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
        else if (holdForMorningReport)
        {
            // Task 30: Wstrzymujemy odliczanie nowego Dnia / Głosowania na czas wyświetlania „Raportu Porannego” na TV
            totalSeconds = customDurationSeconds is > 0
                ? Math.Clamp(customDurationSeconds.Value, 5, 3600)
                : DiscussionTimerService.GetDefaultPhaseDurationSeconds(room);

            room.PhaseStartedAtUtc = now;
            room.PhaseEndsAtUtc = null;
            room.IsTimerPaused = true;
            room.PausedRemainingSeconds = totalSeconds;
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

        // Task 25, 26 & 30: Rozstrzygnięcie całej Nocy + Raport Poranny lub przywrócenie głosu po dniu
        NightResolutionResultDto? nightResolution = null;
        IReadOnlyList<SilencedPlayerDto> restoredVoicePlayers = [];

        if (holdForMorningReport)
        {
            nightResolution = await _nightSabotageService.ResolveNightSabotageForRoomAsync(
                room,
                decision.FromDay,
                decision.ToDay,
                applySilence: decision.ToPhase == GamePhase.DayDiscussion,
                nextPhase: decision.ToPhase);

            if (decision.ToPhase == GamePhase.FinalVoting)
            {
                _nightSabotageService.ClearPendingNightActions(room.Code);
            }
        }
        else if (decision.FromPhase == GamePhase.Lobby ||
                 decision.ToPhase == GamePhase.NightActions ||
                 decision.ToPhase == GamePhase.FinalVoting ||
                 decision.ToPhase == GamePhase.Ended)
        {
            if (decision.FromPhase == GamePhase.Lobby)
            {
                _nightSabotageService.ResetRoomNightState(room.Code);
            }

            restoredVoicePlayers = await _nightSabotageService.RestoreSilencedPlayersForRoomAsync(
                room,
                decision.FromDay,
                broadcast: true);

            if (decision.ToPhase == GamePhase.FinalVoting ||
                decision.ToPhase == GamePhase.Ended)
            {
                _nightSabotageService.ClearPendingNightActions(room.Code);
            }
        }

        var currentSilencedPlayers = await _nightSabotageService.GetSilencedPlayersAsync(room.Code);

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
            GamePhaseStateMachine.GetAllowedTransitions(room.CurrentPhase, decision.ToDay, maxDays),
            timerState,
            now,
            currentSilencedPlayers,
            restoredVoicePlayers,
            nightResolution,
            nightResolution?.MorningReport
        );

        await BroadcastPhaseChangeAsync(room.Code, result);

        if (decision.ToPhase == GamePhase.DayDiscussion)
        {
            var orderedIds = RoomSettingsEngine.BuildRevealOrder(room.Players.ToList(), room.IsRandomRevealOrder);
            var entry = _turnOrderTracker.InitializeDayOrder(
                room.Code,
                decision.ToDay,
                orderedIds,
                room.IsRandomRevealOrder);
            var turnOrderDto = RoomTurnOrderTracker.BuildDto(
                room.Code,
                _turnOrderTracker.GetMatchNumber(room.Code),
                room,
                entry);
            await _hubContext.Clients.Group(room.Code).SendAsync("TurnOrderUpdated", turnOrderDto);
        }

        if (decision.ToPhase == GamePhase.NightActions)
        {
            await _nightSabotageService.BroadcastNightStartedAsync(room);
        }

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
