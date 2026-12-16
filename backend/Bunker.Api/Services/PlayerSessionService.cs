using Bunker.Api.Data;
using Bunker.Api.Hubs;
using Bunker.Api.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Bunker.Api.Services;

public sealed record SessionLobbyPlayerDto(
    Guid Id,
    string Nickname,
    bool IsHost,
    bool IsReady,
    bool IsOnline,
    bool IsSilenced,
    bool SurvivedInBunker
);

public sealed record SessionTraitCardDto(
    int Id,
    string Category,
    string Value,
    string? Description,
    bool IsRevealed,
    int? RevealedOnDay
);

public sealed record PlayerSessionSnapshotDto(
    string RoomCode,
    GamePhase CurrentPhase,
    string PhaseNamePl,
    int CurrentDay,
    int MaxDays,
    int MaxPlayers,
    int BunkerCapacity,
    bool IsGameStarted,
    bool IsGameEnded,
    Guid PlayerId,
    string Nickname,
    bool IsHost,
    bool IsReady,
    bool IsOnline,
    SecretRole Role,
    string RoleNamePl,
    string RoleDescriptionPl,
    bool IsSilenced,
    bool CanSpeak,
    bool CanRevealCards,
    string SilenceMessage,
    RoomTimerStateDto Timer,
    IReadOnlyList<SessionTraitCardDto> Cards,
    IReadOnlyList<SessionLobbyPlayerDto> Players,
    NightStatusDto? NightStatus,
    DateTime RestoredAtUtc
);

public sealed record HostPublicPlayerCardsDto(
    Guid Id,
    string Nickname,
    bool IsOnline,
    bool IsSilenced,
    IReadOnlyList<object> Cards
);

public sealed record HostSessionSnapshotDto(
    Room Room,
    string QrCodeBase64,
    string JoinUrl,
    GamePhase CurrentPhase,
    int CurrentDay,
    int MaxDays,
    RoomTimerStateDto Timer,
    IReadOnlyList<HostPublicPlayerCardsDto> PublicCards,
    IReadOnlyList<GameEventDto> Events,
    IReadOnlyList<SilencedPlayerDto> SilencedPlayers,
    NightStatusDto NightStatus,
    MorningReportDto? MorningReport,
    DateTime RestoredAtUtc
);

public sealed record LeaveSessionResultDto(
    string RoomCode,
    Guid PlayerId,
    string Nickname,
    bool RemovedFromLobby,
    string Message
);

public interface IPlayerSessionService
{
    Task<PlayerSessionSnapshotDto?> RestorePlayerSessionAsync(string roomCode, Guid playerId);
    Task<HostSessionSnapshotDto?> RestoreHostSessionAsync(string roomCode, string frontendBaseUrl);
    Task<LeaveSessionResultDto?> LeaveSessionAsync(string roomCode, Guid playerId);
}

/// <summary>
/// Task 36: Serwis przywracania sesji gracza i Hosta po odświeżeniu strony lub utracie połączenia.
/// </summary>
public class PlayerSessionService : IPlayerSessionService
{
    private readonly BunkerDbContext _db;
    private readonly IDiscussionTimerService _timerService;
    private readonly INightSabotageService _nightSabotageService;
    private readonly IGameEventService _eventService;
    private readonly IHubContext<GameHub> _hubContext;

    public PlayerSessionService(
        BunkerDbContext db,
        IDiscussionTimerService timerService,
        INightSabotageService nightSabotageService,
        IGameEventService eventService,
        IHubContext<GameHub> hubContext)
    {
        _db = db;
        _timerService = timerService;
        _nightSabotageService = nightSabotageService;
        _eventService = eventService;
        _hubContext = hubContext;
    }

    public async Task<PlayerSessionSnapshotDto?> RestorePlayerSessionAsync(string roomCode, Guid playerId)
    {
        if (string.IsNullOrWhiteSpace(roomCode) || playerId == Guid.Empty)
            return null;

        var code = roomCode.ToUpper().Trim();

        var room = await _db.Rooms
            .Include(r => r.Players)
                .ThenInclude(p => p.PlayerTraitCards)
                    .ThenInclude(pt => pt.TraitCard)
            .FirstOrDefaultAsync(r => r.Code == code);

        if (room == null)
            return null;

        var player = room.Players.FirstOrDefault(p => p.Id == playerId);
        if (player == null)
            return null;

        var wasOffline = !player.IsOnline;
        if (wasOffline)
        {
            player.IsOnline = true;
            await _db.SaveChangesAsync();

            await _hubContext.Clients.Group(code).SendAsync("PlayerConnectionChanged", new
            {
                roomCode = code,
                playerId = player.Id,
                nickname = player.Nickname,
                isOnline = true,
                reconnected = true,
                timestampUtc = DateTime.UtcNow
            });
        }

        var timer = await _timerService.GetTimerStateAsync(code);
        var silenceStatus = await _nightSabotageService.GetPlayerSilenceStatusAsync(code, player.Id);
        NightStatusDto? nightStatus = room.CurrentPhase != GamePhase.Lobby
            ? await _nightSabotageService.GetNightStatusAsync(code, player.Id)
            : null;

        var (roleNamePl, roleDescPl) = RoomService.GetRoleMetadata(player.Role);

        var cards = player.PlayerTraitCards
            .Where(pt => pt.TraitCard != null)
            .OrderBy(pt => pt.TraitCard!.Category)
            .Select(pt => new SessionTraitCardDto(
                pt.TraitCardId,
                pt.TraitCard!.Category.ToString(),
                pt.TraitCard.Value,
                pt.TraitCard.Description,
                pt.IsRevealed,
                pt.RevealedOnDay
            ))
            .ToList();

        var lobbyPlayers = room.Players
            .Select(p => new SessionLobbyPlayerDto(
                p.Id,
                p.Nickname,
                p.IsHost,
                p.IsReady,
                p.IsOnline,
                p.IsSilenced,
                p.SurvivedInBunker
            ))
            .ToList();

        return new PlayerSessionSnapshotDto(
            RoomCode: room.Code,
            CurrentPhase: room.CurrentPhase,
            PhaseNamePl: GamePhaseStateMachine.GetPhaseNamePl(room.CurrentPhase),
            CurrentDay: room.CurrentDay,
            MaxDays: room.MaxDays,
            MaxPlayers: room.MaxPlayers,
            BunkerCapacity: room.BunkerCapacity,
            IsGameStarted: room.CurrentPhase != GamePhase.Lobby,
            IsGameEnded: room.CurrentPhase == GamePhase.Ended,
            PlayerId: player.Id,
            Nickname: player.Nickname,
            IsHost: player.IsHost,
            IsReady: player.IsReady,
            IsOnline: player.IsOnline,
            Role: player.Role,
            RoleNamePl: roleNamePl,
            RoleDescriptionPl: roleDescPl,
            IsSilenced: silenceStatus.IsSilenced,
            CanSpeak: silenceStatus.CanSpeak,
            CanRevealCards: silenceStatus.CanRevealCards,
            SilenceMessage: silenceStatus.IsSilenced ? silenceStatus.Message : string.Empty,
            Timer: timer,
            Cards: cards,
            Players: lobbyPlayers,
            NightStatus: nightStatus,
            RestoredAtUtc: DateTime.UtcNow
        );
    }

    public async Task<HostSessionSnapshotDto?> RestoreHostSessionAsync(string roomCode, string frontendBaseUrl)
    {
        if (string.IsNullOrWhiteSpace(roomCode))
            return null;

        var code = roomCode.ToUpper().Trim();

        var room = await _db.Rooms
            .AsNoTracking()
            .Include(r => r.Players)
                .ThenInclude(p => p.PlayerTraitCards)
                    .ThenInclude(pt => pt.TraitCard)
            .FirstOrDefaultAsync(r => r.Code == code);

        if (room == null)
            return null;

        var (joinUrl, qrCodeBase64) = RoomService.BuildJoinQrForRoom(frontendBaseUrl, code);
        var timer = await _timerService.GetTimerStateAsync(code);
        var events = await _eventService.GetRoomEventsAsync(code, limit: 50, newestFirst: true);
        var silencedPlayers = await _nightSabotageService.GetSilencedPlayersAsync(code);
        var nightStatus = await _nightSabotageService.GetNightStatusAsync(code, playerId: null);
        var morningReport = await _nightSabotageService.GetMorningReportAsync(code);

        var publicCards = room.Players
            .Select(p => new HostPublicPlayerCardsDto(
                p.Id,
                p.Nickname,
                p.IsOnline,
                p.IsSilenced,
                p.PlayerTraitCards
                    .Where(pt => pt.TraitCard != null)
                    .OrderBy(pt => pt.TraitCard!.Category)
                    .Select(pt => (object)new
                    {
                        pt.TraitCardId,
                        Category = pt.TraitCard!.Category.ToString(),
                        pt.IsRevealed,
                        pt.RevealedOnDay,
                        Value = pt.IsRevealed ? pt.TraitCard.Value : "UKRYTA KARTA",
                        Description = pt.IsRevealed ? pt.TraitCard.Description : null
                    })
                    .ToList()
            ))
            .ToList();

        return new HostSessionSnapshotDto(
            Room: room,
            QrCodeBase64: qrCodeBase64,
            JoinUrl: joinUrl,
            CurrentPhase: room.CurrentPhase,
            CurrentDay: room.CurrentDay,
            MaxDays: room.MaxDays,
            Timer: timer,
            PublicCards: publicCards,
            Events: events,
            SilencedPlayers: silencedPlayers,
            NightStatus: nightStatus,
            MorningReport: morningReport,
            RestoredAtUtc: DateTime.UtcNow
        );
    }

    public async Task<LeaveSessionResultDto?> LeaveSessionAsync(string roomCode, Guid playerId)
    {
        if (string.IsNullOrWhiteSpace(roomCode) || playerId == Guid.Empty)
            return null;

        var code = roomCode.ToUpper().Trim();

        var room = await _db.Rooms
            .Include(r => r.Players)
            .FirstOrDefaultAsync(r => r.Code == code);

        if (room == null)
            return null;

        var player = room.Players.FirstOrDefault(p => p.Id == playerId);
        if (player == null)
            return null;

        var nick = player.Nickname;

        if (room.CurrentPhase == GamePhase.Lobby)
        {
            _db.Players.Remove(player);
            await _db.SaveChangesAsync();

            await _eventService.AddEventForRoomAsync(
                room,
                GameEventType.System,
                $"Gracz {nick} opuścił poczekalnię pokoju {code}.",
                playerId,
                nick
            );

            await _hubContext.Clients.Group(code).SendAsync("PlayerLeft", new
            {
                roomCode = code,
                playerId,
                nickname = nick
            });

            return new LeaveSessionResultDto(
                code,
                playerId,
                nick,
                RemovedFromLobby: true,
                Message: "Opuszczono poczekalnię pokoju."
            );
        }

        player.IsOnline = false;
        player.ConnectionId = null;
        await _db.SaveChangesAsync();

        await _hubContext.Clients.Group(code).SendAsync("PlayerConnectionChanged", new
        {
            roomCode = code,
            playerId,
            nickname = nick,
            isOnline = false,
            reconnected = false,
            timestampUtc = DateTime.UtcNow
        });

        return new LeaveSessionResultDto(
            code,
            playerId,
            nick,
            RemovedFromLobby: false,
            Message: "Rozłączono sesję gracza."
        );
    }
}
