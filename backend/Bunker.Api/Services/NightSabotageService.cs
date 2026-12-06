using Bunker.Api.Data;
using Bunker.Api.Hubs;
using Bunker.Api.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Bunker.Api.Services;

public record SilencedPlayerDto(
    Guid PlayerId,
    string Nickname,
    bool IsSilenced,
    int? SabotagedOnNight,
    int? SilencedOnDay,
    string ExpiresWhen
);

public record SubmitNightActionResultDto(
    string RoomCode,
    int NightDay,
    NightActionKind ActionKind,
    Guid ActorPlayerId,
    Guid TargetPlayerId,
    string TargetNickname,
    string Message,
    DateTime SubmittedAtUtc
);

public record NightResolutionResultDto(
    string RoomCode,
    NightResolutionOutcome Outcome,
    int NightDay,
    int EffectiveOnDay,
    Guid? SilencedPlayerId,
    string? SilencedPlayerNickname,
    bool WasBlockedByDoctor,
    string SummaryMessage
);

public record MyNightActionDto(
    NightActionKind ActionKind,
    Guid TargetPlayerId,
    string TargetNickname,
    DateTime SubmittedAtUtc
);

public record NightStatusDto(
    string RoomCode,
    GamePhase CurrentPhase,
    int CurrentDay,
    bool IsNightActive,
    int SubmittedActionsCount,
    MyNightActionDto? MySubmittedAction,
    IReadOnlyList<SilencedPlayerDto> SilencedPlayers
);

public record PlayerSilenceStatusDto(
    string RoomCode,
    Guid PlayerId,
    string Nickname,
    bool IsSilenced,
    bool CanSpeak,
    bool CanRevealCards,
    GamePhase CurrentPhase,
    int CurrentDay,
    int? SabotagedOnNight,
    int? SilencedOnDay,
    string Message
);

public interface INightSabotageService
{
    Task<SubmitNightActionResultDto> SubmitNightActionAsync(string roomCode, Guid playerId, Guid targetPlayerId);
    Task<NightResolutionResultDto> ResolveNightSabotageForRoomAsync(Room room, int nightDay, int effectiveOnDay);
    Task<IReadOnlyList<SilencedPlayerDto>> RestoreSilencedPlayersForRoomAsync(Room room, int endedDay, bool broadcast = true);
    Task<NightStatusDto> GetNightStatusAsync(string roomCode, Guid? playerId = null);
    Task<IReadOnlyList<SilencedPlayerDto>> GetSilencedPlayersAsync(string roomCode);
    Task<PlayerSilenceStatusDto> GetPlayerSilenceStatusAsync(string roomCode, Guid playerId);
    Task<IReadOnlyList<SilencedPlayerDto>> ClearSilenceAsync(string roomCode);
    void ClearPendingNightActions(string roomCode);
}

public class NightSabotageService : INightSabotageService
{
    private readonly BunkerDbContext _db;
    private readonly NightSabotageTracker _tracker;
    private readonly IGameEventService _eventService;
    private readonly IHubContext<GameHub> _hubContext;

    public NightSabotageService(
        BunkerDbContext db,
        NightSabotageTracker tracker,
        IGameEventService eventService,
        IHubContext<GameHub> hubContext)
    {
        _db = db;
        _tracker = tracker;
        _eventService = eventService;
        _hubContext = hubContext;
    }

    public async Task<SubmitNightActionResultDto> SubmitNightActionAsync(
        string roomCode,
        Guid playerId,
        Guid targetPlayerId)
    {
        if (playerId == Guid.Empty || targetPlayerId == Guid.Empty)
            throw new InvalidOperationException("Identyfikator gracza i celu są wymagane.");

        if (playerId == targetPlayerId)
            throw new InvalidOperationException("Nie możesz wybrać samego siebie jako celu akcji nocnej.");

        var room = await GetRequiredRoomWithPlayersAsync(roomCode);

        if (room.CurrentPhase != GamePhase.NightActions)
            throw new InvalidOperationException("Akcje nocne można wykonywać wyłącznie podczas fazy Nocy.");

        var actor = room.Players.FirstOrDefault(p => p.Id == playerId);
        if (actor == null)
            throw new InvalidOperationException("Gracz wykonujący akcję nie należy do tego pokoju.");

        var target = room.Players.FirstOrDefault(p => p.Id == targetPlayerId);
        if (target == null)
            throw new InvalidOperationException("Wybrany cel nie znajduje się w tym pokoju.");

        NightActionKind actionKind;
        switch (actor.Role)
        {
            case SecretRole.Traitor:
                var hasNonTraitors = room.Players.Any(p => p.Role != SecretRole.Traitor);
                if (target.Role == SecretRole.Traitor && hasNonTraitors)
                    throw new InvalidOperationException("Zdrajca nie może sabotować innego Zdrajcy.");
                actionKind = NightActionKind.Sabotage;
                break;

            case SecretRole.Doctor:
                actionKind = NightActionKind.Protect;
                break;

            default:
                throw new InvalidOperationException("Twoja rola nie posiada akcji sabotażu ani ochrony w tej fazie.");
        }

        var now = DateTime.UtcNow;
        var record = new NightActionRecord(
            actor.Id,
            actor.Role,
            actionKind,
            target.Id,
            now
        );

        if (!_tracker.TryRecordAction(room.Code, room.CurrentDay, record))
        {
            throw new InvalidOperationException("W tej nocy już zatwierdziłeś swój wybór — nie można go zmienić.");
        }

        // Jeśli w pokoju jest kilku Zdrajców, informujemy wyłącznie pozostałych Zdrajców na ich telefony
        if (actionKind == NightActionKind.Sabotage)
        {
            var fellowTraitors = room.Players
                .Where(p => p.Role == SecretRole.Traitor && p.Id != actor.Id && !string.IsNullOrEmpty(p.ConnectionId))
                .ToList();

            foreach (var fellow in fellowTraitors)
            {
                await _hubContext.Clients.Client(fellow.ConnectionId!).SendAsync("TraitorTargetSelected", new
                {
                    roomCode = room.Code,
                    nightDay = room.CurrentDay,
                    byPlayerId = actor.Id,
                    byNickname = actor.Nickname,
                    targetPlayerId = target.Id,
                    targetNickname = target.Nickname
                });
            }
        }

        var confirmationMessage = actionKind == NightActionKind.Sabotage
            ? $"Cel sabotażu ({target.Nickname}) został zapisany. Utrata głosu zadziała o świcie."
            : $"Ochrona dla gracza {target.Nickname} została zapisana na tę noc.";

        return new SubmitNightActionResultDto(
            room.Code,
            room.CurrentDay,
            actionKind,
            actor.Id,
            target.Id,
            target.Nickname,
            confirmationMessage,
            now
        );
    }

    public async Task<NightResolutionResultDto> ResolveNightSabotageForRoomAsync(
        Room room,
        int nightDay,
        int effectiveOnDay)
    {
        var actions = _tracker.ConsumeNightActions(room.Code, nightDay);
        var decision = SabotageResolutionEngine.ResolveNight(nightDay, effectiveOnDay, actions);

        // Zawsze zaczynamy nowy dzień od czystego stanu wyciszeń przed nałożeniem wyniku bieżącej nocy
        _tracker.ClearSilenced(room.Code);
        foreach (var player in room.Players)
        {
            player.IsSilenced = false;
        }

        var now = DateTime.UtcNow;
        Player? silencedVictim = null;

        if (decision.Outcome == NightResolutionOutcome.PlayerSilenced && decision.SilencedPlayerId.HasValue)
        {
            silencedVictim = room.Players.FirstOrDefault(p => p.Id == decision.SilencedPlayerId.Value);
            if (silencedVictim != null)
            {
                silencedVictim.IsSilenced = true;
                _tracker.SetSilenced(room.Code, new ActiveSilenceRecord(
                    silencedVictim.Id,
                    silencedVictim.Nickname,
                    nightDay,
                    effectiveOnDay,
                    now
                ));
            }
        }

        await _db.SaveChangesAsync();

        string summaryMessage;
        var silencedList = new List<SilencedPlayerDto>();

        if (silencedVictim != null)
        {
            summaryMessage =
                $"Nocny sabotaż! Gracz {silencedVictim.Nickname} został pozbawiony głosu na cały Dzień {effectiveOnDay} (nadal może odkrywać karty cech).";

            var silencedDto = new SilencedPlayerDto(
                silencedVictim.Id,
                silencedVictim.Nickname,
                IsSilenced: true,
                SabotagedOnNight: nightDay,
                SilencedOnDay: effectiveOnDay,
                ExpiresWhen: $"Koniec Dnia {effectiveOnDay}"
            );
            silencedList.Add(silencedDto);

            await _eventService.AddEventForRoomAsync(
                room,
                GameEventType.PlayerSilenced,
                summaryMessage,
                silencedVictim.Id,
                silencedVictim.Nickname
            );

            await _hubContext.Clients.Group(room.Code).SendAsync("PlayerSilenced", new
            {
                roomCode = room.Code,
                playerId = silencedVictim.Id,
                nickname = silencedVictim.Nickname,
                sabotagedOnNight = nightDay,
                day = effectiveOnDay,
                isSilenced = true,
                canRevealCards = true,
                expiresWhen = silencedDto.ExpiresWhen,
                message = summaryMessage
            });

            if (!string.IsNullOrEmpty(silencedVictim.ConnectionId))
            {
                await _hubContext.Clients.Client(silencedVictim.ConnectionId).SendAsync("YouWereSilenced", new
                {
                    roomCode = room.Code,
                    playerId = silencedVictim.Id,
                    day = effectiveOnDay,
                    isSilenced = true,
                    canRevealCards = true,
                    message = $"Padłeś ofiarą sabotażu! W Dniu {effectiveOnDay} nie możesz zabierać głosu w dyskusji, ale nadal możesz odsłonić swoją kartę cechy."
                });
            }
        }
        else if (decision.Outcome == NightResolutionOutcome.SavedByDoctor)
        {
            summaryMessage =
                $"Nocny sabotaż został udaremniony dzięki interwencji Lekarza — nikt nie stracił głosu w Dniu {effectiveOnDay}!";

            await _eventService.AddEventForRoomAsync(
                room,
                GameEventType.NightAction,
                summaryMessage
            );
        }
        else
        {
            summaryMessage =
                $"Noc {nightDay} minęła spokojnie — żaden z ocalałych nie stracił głosu w Dniu {effectiveOnDay}.";

            await _eventService.AddEventForRoomAsync(
                room,
                GameEventType.NightAction,
                summaryMessage
            );
        }

        await _hubContext.Clients.Group(room.Code).SendAsync("SilencedPlayersUpdated", new
        {
            roomCode = room.Code,
            day = effectiveOnDay,
            silencedPlayers = silencedList
        });

        return new NightResolutionResultDto(
            room.Code,
            silencedVictim != null ? NightResolutionOutcome.PlayerSilenced : decision.Outcome,
            nightDay,
            effectiveOnDay,
            silencedVictim?.Id,
            silencedVictim?.Nickname,
            decision.WasBlockedByDoctor,
            summaryMessage
        );
    }

    public async Task<IReadOnlyList<SilencedPlayerDto>> RestoreSilencedPlayersForRoomAsync(
        Room room,
        int endedDay,
        bool broadcast = true)
    {
        var metadata = _tracker.GetSilencedMap(room.Code);
        var silencedPlayers = room.Players.Where(p => p.IsSilenced).ToList();

        _tracker.ClearSilenced(room.Code);

        if (silencedPlayers.Count == 0)
        {
            return [];
        }

        var restoredList = new List<SilencedPlayerDto>(silencedPlayers.Count);

        foreach (var player in silencedPlayers)
        {
            player.IsSilenced = false;
            metadata.TryGetValue(player.Id, out var meta);

            restoredList.Add(new SilencedPlayerDto(
                player.Id,
                player.Nickname,
                IsSilenced: false,
                SabotagedOnNight: meta?.SabotagedOnNight,
                SilencedOnDay: meta?.SilencedOnDay ?? endedDay,
                ExpiresWhen: "Przywrócono głos"
            ));
        }

        await _db.SaveChangesAsync();

        foreach (var player in silencedPlayers)
        {
            var message = $"Gracz {player.Nickname} odzyskał głos po zakończeniu Dnia {endedDay}.";

            await _eventService.AddEventForRoomAsync(
                room,
                GameEventType.System,
                message,
                player.Id,
                player.Nickname,
                broadcast
            );

            if (broadcast)
            {
                await _hubContext.Clients.Group(room.Code).SendAsync("PlayerUnsilenced", new
                {
                    roomCode = room.Code,
                    playerId = player.Id,
                    nickname = player.Nickname,
                    restoredAfterDay = endedDay,
                    isSilenced = false,
                    message
                });

                if (!string.IsNullOrEmpty(player.ConnectionId))
                {
                    await _hubContext.Clients.Client(player.ConnectionId).SendAsync("YourVoiceRestored", new
                    {
                        roomCode = room.Code,
                        playerId = player.Id,
                        restoredAfterDay = endedDay,
                        isSilenced = false,
                        message = "Odzyskałeś głos! Możesz ponownie uczestniczyć w dyskusji."
                    });
                }
            }
        }

        if (broadcast)
        {
            await _hubContext.Clients.Group(room.Code).SendAsync("SilencedPlayersUpdated", new
            {
                roomCode = room.Code,
                day = room.CurrentDay,
                silencedPlayers = Array.Empty<SilencedPlayerDto>()
            });
        }

        return restoredList;
    }

    public async Task<NightStatusDto> GetNightStatusAsync(string roomCode, Guid? playerId = null)
    {
        var room = await GetRequiredRoomWithPlayersAsync(roomCode, asNoTracking: true);
        var actions = _tracker.GetNightActions(room.Code, room.CurrentDay);
        var silenced = BuildSilencedDtos(room);

        MyNightActionDto? myAction = null;
        if (playerId.HasValue)
        {
            var own = actions.FirstOrDefault(a => a.ActorPlayerId == playerId.Value);
            if (own != null)
            {
                var target = room.Players.FirstOrDefault(p => p.Id == own.TargetPlayerId);
                myAction = new MyNightActionDto(
                    own.Kind,
                    own.TargetPlayerId,
                    target?.Nickname ?? "Nieznany gracz",
                    own.SubmittedAtUtc
                );
            }
        }

        return new NightStatusDto(
            room.Code,
            room.CurrentPhase,
            room.CurrentDay,
            room.CurrentPhase == GamePhase.NightActions,
            actions.Count,
            myAction,
            silenced
        );
    }

    public async Task<IReadOnlyList<SilencedPlayerDto>> GetSilencedPlayersAsync(string roomCode)
    {
        var room = await GetRequiredRoomWithPlayersAsync(roomCode, asNoTracking: true);
        return BuildSilencedDtos(room);
    }

    public async Task<PlayerSilenceStatusDto> GetPlayerSilenceStatusAsync(string roomCode, Guid playerId)
    {
        var room = await GetRequiredRoomWithPlayersAsync(roomCode, asNoTracking: true);
        var player = room.Players.FirstOrDefault(p => p.Id == playerId);

        if (player == null)
            throw new InvalidOperationException("Gracz nie został znaleziony w tym pokoju.");

        var metadata = _tracker.GetSilencedMap(room.Code);
        metadata.TryGetValue(player.Id, out var meta);

        var canReveal = GamePhaseStateMachine.CanRevealCards(room.CurrentPhase);
        var message = player.IsSilenced
            ? $"Jesteś czasowo pozbawiony głosu w Dniu {meta?.SilencedOnDay ?? room.CurrentDay} po nocnym sabotażu. Nadal możesz odsłaniać karty cech."
            : "Masz pełne prawo głosu w dyskusji.";

        return new PlayerSilenceStatusDto(
            room.Code,
            player.Id,
            player.Nickname,
            player.IsSilenced,
            CanSpeak: !player.IsSilenced,
            CanRevealCards: canReveal,
            room.CurrentPhase,
            room.CurrentDay,
            player.IsSilenced ? meta?.SabotagedOnNight : null,
            player.IsSilenced ? (meta?.SilencedOnDay ?? room.CurrentDay) : null,
            message
        );
    }

    public async Task<IReadOnlyList<SilencedPlayerDto>> ClearSilenceAsync(string roomCode)
    {
        var room = await GetRequiredRoomWithPlayersAsync(roomCode);
        return await RestoreSilencedPlayersForRoomAsync(room, room.CurrentDay, broadcast: true);
    }

    public void ClearPendingNightActions(string roomCode)
    {
        _tracker.ClearPendingActionsForRoom(roomCode);
    }

    private IReadOnlyList<SilencedPlayerDto> BuildSilencedDtos(Room room)
    {
        var metadata = _tracker.GetSilencedMap(room.Code);

        return room.Players
            .Where(p => p.IsSilenced)
            .Select(p =>
            {
                metadata.TryGetValue(p.Id, out var meta);
                var day = meta?.SilencedOnDay ?? room.CurrentDay;
                return new SilencedPlayerDto(
                    p.Id,
                    p.Nickname,
                    IsSilenced: true,
                    SabotagedOnNight: meta?.SabotagedOnNight,
                    SilencedOnDay: day,
                    ExpiresWhen: $"Koniec Dnia {day}"
                );
            })
            .ToList();
    }

    private async Task<Room> GetRequiredRoomWithPlayersAsync(string roomCode, bool asNoTracking = false)
    {
        if (string.IsNullOrWhiteSpace(roomCode))
            throw new Exception("Kod pokoju jest wymagany.");

        var code = roomCode.ToUpper().Trim();
        IQueryable<Room> query = _db.Rooms.Include(r => r.Players);
        if (asNoTracking)
            query = query.AsNoTracking();

        var room = await query.FirstOrDefaultAsync(r => r.Code == code);
        if (room == null)
            throw new Exception("Pokój o podanym kodzie nie istnieje.");

        return room;
    }
}
