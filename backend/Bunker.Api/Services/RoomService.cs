using Bunker.Api.Data;
using Bunker.Api.Models;
using Microsoft.EntityFrameworkCore;
using QRCoder;

namespace Bunker.Api.Services;

public record CreateRoomResult(Room Room, string QrCodeBase64, string JoinUrl);

public record PlayerRoleAssignmentDto(
    Guid PlayerId,
    string Nickname,
    SecretRole Role,
    string RoleNamePl,
    string RoleDescriptionPl,
    string? ConnectionId
);

public record UpdateRoomSettingsDto(
    int DayDurationMinutes = 5,
    int NightDurationSeconds = 60,
    int VotingDurationSeconds = 45,
    int MaxDays = 5,
    int MaxPlayers = 8,
    int? BunkerCapacity = null,
    bool IsRandomRevealOrder = true,
    bool IsSoundEnabled = true
);

public record ResetRoomOptionsDto(
    bool KeepPlayers = true,
    bool RemoveOfflinePlayers = false,
    bool ResetSettings = false,
    bool ClearEvents = true,
    bool ClearNotes = true
);

public record RoomResetResultDto(
    Room Room,
    RoomSettingsDto Settings,
    int MatchNumber,
    int RemainingPlayersCount,
    int ClearedCardsCount,
    int ClearedNightActionsCount,
    int ClearedNotesCount,
    int ClearedEventsCount,
    string Message,
    DateTime ResetAtUtc
);

public record RematchOptionsDto(
    bool AutoStart = true,
    bool RemoveOfflinePlayers = false,
    bool ResetSettings = false,
    UpdateRoomSettingsDto? Settings = null
);

public record RematchResultDto(
    RoomResetResultDto Reset,
    bool AutoStarted,
    IReadOnlyList<PlayerRoleAssignmentDto> RoleAssignments,
    TurnOrderStateDto? TurnOrder
);

public interface IRoomService
{
    Task<CreateRoomResult> CreateRoomAsync(string frontendBaseUrl);
    Task<Room?> GetRoomAsync(string roomCode);
    Task<RoomSettingsDto> GetRoomSettingsAsync(string roomCode);
    Task<Room> UpdateRoomSettingsAsync(string roomCode, UpdateRoomSettingsDto settings);
    Task<Room> ResetRoomSettingsAsync(string roomCode);
    Task<Room> SetSoundEnabledAsync(string roomCode, bool isSoundEnabled);
    Task<Player> JoinRoomAsync(string roomCode, string nickname);
    Task<IReadOnlyList<PlayerRoleAssignmentDto>> AssignSecretRolesAsync(string roomCode);
    Task<PlayerRoleAssignmentDto> GetPlayerRoleAsync(string roomCode, Guid playerId);
    Task<TurnOrderStateDto> GetTurnOrderAsync(string roomCode);
    Task<TurnOrderStateDto> AdvanceSpeakerAsync(string roomCode);
    Task<TurnOrderStateDto> SelectSpeakerAsync(string roomCode, Guid playerId);
    Task<RoomResetResultDto> ResetRoomAsync(string roomCode, ResetRoomOptionsDto? options = null);
    Task<RematchResultDto> StartRematchAsync(string roomCode, RematchOptionsDto? options = null);
}

public class RoomService : IRoomService
{
    private readonly BunkerDbContext _db;
    private readonly IGameEventService _eventService;
    private readonly RoomTimerTracker _timerTracker;
    private readonly INightSabotageService _nightSabotageService;
    private readonly RoomTurnOrderTracker _turnOrderTracker;
    private readonly CardAssignmentService _cardAssignmentService;

    // Алфавит без похожих символов (0, O, I, 1)
    private const string AllowedChars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public RoomService(
        BunkerDbContext db,
        IGameEventService eventService,
        RoomTimerTracker timerTracker,
        INightSabotageService nightSabotageService,
        RoomTurnOrderTracker turnOrderTracker,
        CardAssignmentService cardAssignmentService)
    {
        _db = db;
        _eventService = eventService;
        _timerTracker = timerTracker;
        _nightSabotageService = nightSabotageService;
        _turnOrderTracker = turnOrderTracker;
        _cardAssignmentService = cardAssignmentService;
    }

    public async Task<CreateRoomResult> CreateRoomAsync(string frontendBaseUrl)
    {
        string code;
        do
        {
            code = GenerateCode(4);
        } while (await _db.Rooms.AnyAsync(r => r.Code == code));

        var room = new Room
        {
            Code = code,
            CurrentPhase = GamePhase.Lobby,
            CurrentDay = 1,
            CreatedAt = DateTime.UtcNow
        };

        _db.Rooms.Add(room);
        await _db.SaveChangesAsync();

        await _eventService.AddEventForRoomAsync(
            room,
            GameEventType.System,
            $"System B-07 zainicjalizował pokój {code}. Oczekiwanie na ocalałych.",
            broadcast: false
        );

        var joinUrl = $"{frontendBaseUrl.TrimEnd('/')}/join?code={code}";
        var qrCodeBase64 = GenerateQrCodeBase64(joinUrl);

        return new CreateRoomResult(room, qrCodeBase64, joinUrl);
    }

    public async Task<Room?> GetRoomAsync(string roomCode)
    {
        if (string.IsNullOrWhiteSpace(roomCode)) return null;
        var code = roomCode.ToUpper().Trim();

        return await _db.Rooms
            .Include(r => r.Players)
            .FirstOrDefaultAsync(r => r.Code == code);
    }

    public async Task<RoomSettingsDto> GetRoomSettingsAsync(string roomCode)
    {
        var room = await GetRequiredRoomAsync(roomCode, includePlayers: false);
        return RoomSettingsEngine.ToDto(room);
    }

    public async Task<Room> UpdateRoomSettingsAsync(string roomCode, UpdateRoomSettingsDto settings)
    {
        var room = await GetRequiredRoomAsync(roomCode, includePlayers: true);

        if (room.CurrentPhase != GamePhase.Lobby)
            throw new InvalidOperationException("Ustawienia rozgrywki można zmieniać tylko w lobby przed startem gry.");

        RoomSettingsEngine.ApplySettings(room, settings, room.Players.Count);
        await _db.SaveChangesAsync();
        return room;
    }

    // Task 37: Przywrócenie domyślnych ustawień Hosta (przycisk „Przywróć domyślne”)
    public async Task<Room> ResetRoomSettingsAsync(string roomCode)
    {
        var room = await GetRequiredRoomAsync(roomCode, includePlayers: true);

        if (room.CurrentPhase != GamePhase.Lobby)
            throw new InvalidOperationException("Domyślne ustawienia można przywrócić tylko w lobby przed startem gry.");

        RoomSettingsEngine.ApplyDefaultSettings(room, room.Players.Count);
        await _db.SaveChangesAsync();
        return room;
    }

    // Task 37: Zmiana przełącznika „Dźwięk” dostępna dla Hosta w dowolnej fazie gry
    public async Task<Room> SetSoundEnabledAsync(string roomCode, bool isSoundEnabled)
    {
        var room = await GetRequiredRoomAsync(roomCode, includePlayers: false);
        room.IsSoundEnabled = isSoundEnabled;
        await _db.SaveChangesAsync();
        return room;
    }

    public async Task<Player> JoinRoomAsync(string roomCode, string nickname)
    {
        var code = roomCode.ToUpper().Trim();
        var cleanNick = nickname.Trim();

        var room = await _db.Rooms
            .Include(r => r.Players)
            .FirstOrDefaultAsync(r => r.Code == code);

        if (room == null)
            throw new Exception("Pokój o podanym kodzie nie istnieje.");

        if (room.CurrentPhase != GamePhase.Lobby)
            throw new Exception("Gra w tym pokoju już się rozpoczęła.");

        if (room.Players.Count >= room.MaxPlayers)
            throw new Exception("Pokój jest pełny.");

        if (room.Players.Any(p => p.Nickname.Equals(cleanNick, StringComparison.OrdinalIgnoreCase)))
            throw new Exception("Gracz o takim nicku już znajduje się w pokoju.");

        var player = new Player
        {
            RoomId = room.Id,
            Nickname = cleanNick,
            IsHost = room.Players.Count == 0,
            IsReady = true,
            IsOnline = true
        };

        _db.Players.Add(player);
        await _db.SaveChangesAsync();

        var crewCount = room.Players.Select(p => p.Id).Append(player.Id).Distinct().Count();
        await _eventService.AddEventForRoomAsync(
            room,
            GameEventType.PlayerJoined,
            $"Gracz {player.Nickname} dołączył do załogi ({crewCount}/{room.MaxPlayers}).",
            player.Id,
            player.Nickname
        );

        return player;
    }

    // Task 13 & Task 37: Algorytm losowania tajnych ról + zastosowanie ustawień Hosta (BunkerCapacity, MaxPlayers, RevealOrder)
    public async Task<IReadOnlyList<PlayerRoleAssignmentDto>> AssignSecretRolesAsync(string roomCode)
    {
        var room = await GetRequiredRoomAsync(roomCode, includePlayers: true);

        var players = room.Players.ToList();
        if (players.Count < RoomSettingsEngine.MinPlayers)
            throw new InvalidOperationException($"Do wylosowania ról potrzebnych jest minimum {RoomSettingsEngine.MinPlayers} graczy.");

        if (players.Count > room.MaxPlayers)
            throw new InvalidOperationException($"Liczba graczy ({players.Count}) przekracza limit pokoju ({room.MaxPlayers}).");

        // Task 37: Upewniamy się, że liczba miejsc w bunkrze jest mniejsza niż liczba graczy
        room.BunkerCapacity = RoomSettingsEngine.GetEffectiveBunkerCapacity(room.BunkerCapacity, players.Count);

        var rolePool = BuildRolePool(players.Count);
        ShuffleRoles(rolePool);

        var assignments = new List<PlayerRoleAssignmentDto>(players.Count);

        for (int i = 0; i < players.Count; i++)
        {
            players[i].Role = rolePool[i];
            players[i].IsSilenced = false;
            players[i].SurvivedInBunker = false;

            var (namePl, descPl) = GetRoleMetadata(players[i].Role);
            assignments.Add(new PlayerRoleAssignmentDto(
                players[i].Id,
                players[i].Nickname,
                players[i].Role,
                namePl,
                descPl,
                players[i].ConnectionId
            ));
        }

        await _db.SaveChangesAsync();

        // Task 37: Inicjalizacja kolejności odkryć / debaty na Dzień 1 zgodnie z ustawieniem Hosta (Losowa / Ręczna)
        var dayOneOrder = RoomSettingsEngine.BuildRevealOrder(players, room.IsRandomRevealOrder);
        _turnOrderTracker.InitializeDayOrder(room.Code, day: 1, dayOneOrder, room.IsRandomRevealOrder);

        var orderLabel = room.IsRandomRevealOrder ? "losowa" : "ręczna";
        await _eventService.AddEventForRoomAsync(
            room,
            GameEventType.GameStarted,
            $"Protokół przetrwania B-07 aktywowany! Przydzielono role dla {players.Count} ocalałych (miejsca w bunkrze: {room.BunkerCapacity}, kolejność odkryć: {orderLabel})."
        );

        return assignments;
    }

    public async Task<PlayerRoleAssignmentDto> GetPlayerRoleAsync(string roomCode, Guid playerId)
    {
        var code = roomCode.ToUpper().Trim();

        var player = await _db.Players
            .Include(p => p.Room)
            .FirstOrDefaultAsync(p => p.Id == playerId && p.Room.Code == code);

        if (player == null)
            throw new Exception("Gracz nie został znaleziony w tym pokoju.");

        var (namePl, descPl) = GetRoleMetadata(player.Role);
        return new PlayerRoleAssignmentDto(
            player.Id,
            player.Nickname,
            player.Role,
            namePl,
            descPl,
            player.ConnectionId
        );
    }

    // Task 37: Kolejność odkryć / mówców zgodna z ustawieniem Hosta (IsRandomRevealOrder)
    public async Task<TurnOrderStateDto> GetTurnOrderAsync(string roomCode)
    {
        var room = await GetRequiredRoomAsync(roomCode, includePlayers: true);
        var entry = _turnOrderTracker.GetOrder(room.Code);
        if (entry == null && room.Players.Count > 0 && room.CurrentPhase != GamePhase.Lobby)
        {
            var ordered = RoomSettingsEngine.BuildRevealOrder(room.Players.ToList(), room.IsRandomRevealOrder);
            entry = _turnOrderTracker.InitializeDayOrder(room.Code, room.CurrentDay, ordered, room.IsRandomRevealOrder);
        }

        return RoomTurnOrderTracker.BuildDto(
            room.Code,
            _turnOrderTracker.GetMatchNumber(room.Code),
            room,
            entry);
    }

    public async Task<TurnOrderStateDto> AdvanceSpeakerAsync(string roomCode)
    {
        var room = await GetRequiredRoomAsync(roomCode, includePlayers: true);
        var entry = _turnOrderTracker.GetOrder(room.Code);
        if (entry == null)
        {
            var ordered = RoomSettingsEngine.BuildRevealOrder(room.Players.ToList(), room.IsRandomRevealOrder);
            _turnOrderTracker.InitializeDayOrder(room.Code, room.CurrentDay, ordered, room.IsRandomRevealOrder);
        }

        entry = _turnOrderTracker.AdvanceSpeaker(room.Code);
        return RoomTurnOrderTracker.BuildDto(
            room.Code,
            _turnOrderTracker.GetMatchNumber(room.Code),
            room,
            entry);
    }

    public async Task<TurnOrderStateDto> SelectSpeakerAsync(string roomCode, Guid playerId)
    {
        var room = await GetRequiredRoomAsync(roomCode, includePlayers: true);
        if (!room.Players.Any(p => p.Id == playerId))
            throw new InvalidOperationException("Wybrany gracz nie należy do tego pokoju.");

        var entry = _turnOrderTracker.GetOrder(room.Code);
        if (entry == null)
        {
            var ordered = RoomSettingsEngine.BuildRevealOrder(room.Players.ToList(), room.IsRandomRevealOrder);
            _turnOrderTracker.InitializeDayOrder(room.Code, room.CurrentDay, ordered, room.IsRandomRevealOrder);
        }

        entry = _turnOrderTracker.SelectSpeaker(room.Code, playerId);
        return RoomTurnOrderTracker.BuildDto(
            room.Code,
            _turnOrderTracker.GetMatchNumber(room.Code),
            room,
            entry);
    }

    // Task 37: Pełny reset pokoju (powrót do Lobby z zachowaniem kodu pokoju, graczy i ustawień Hosta)
    public async Task<RoomResetResultDto> ResetRoomAsync(string roomCode, ResetRoomOptionsDto? options = null)
    {
        var opts = options ?? new ResetRoomOptionsDto();
        var room = await GetRequiredRoomAsync(roomCode, includePlayers: true);
        var now = DateTime.UtcNow;

        // 1. Zatrzymujemy zegar i czyścimy pamięć sesji (nocne akcje, wyciszenia, raport poranny, kolejność odkryć)
        _timerTracker.Remove(room.Code);
        _nightSabotageService.ResetRoomNightState(room.Code);
        _turnOrderTracker.ClearDayOrder(room.Code);
        var matchNumber = _turnOrderTracker.IncrementMatchNumber(room.Code);

        var allPlayerIds = room.Players.Select(p => p.Id).ToList();

        // 2. Czyścimy wszystkie dane poprzedniego meczu z PostgreSQL
        var nightActions = await _db.NightActions
            .Where(na => na.RoomId == room.Id)
            .ToListAsync();
        if (nightActions.Count > 0)
            _db.NightActions.RemoveRange(nightActions);

        var traitCards = allPlayerIds.Count > 0
            ? await _db.PlayerTraitCards
                .Where(pt => allPlayerIds.Contains(pt.PlayerId))
                .ToListAsync()
            : [];
        if (traitCards.Count > 0)
            _db.PlayerTraitCards.RemoveRange(traitCards);

        var clearedNotesCount = 0;
        if (opts.ClearNotes && allPlayerIds.Count > 0)
        {
            var notes = await _db.PlayerNotes
                .Where(n => allPlayerIds.Contains(n.AuthorPlayerId) || allPlayerIds.Contains(n.TargetPlayerId))
                .ToListAsync();
            clearedNotesCount = notes.Count;
            if (notes.Count > 0)
                _db.PlayerNotes.RemoveRange(notes);
        }

        var clearedEventsCount = 0;
        if (opts.ClearEvents)
        {
            var oldEvents = await _db.GameEvents
                .Where(e => e.RoomId == room.Id)
                .ToListAsync();
            clearedEventsCount = oldEvents.Count;
            if (oldEvents.Count > 0)
                _db.GameEvents.RemoveRange(oldEvents);
        }

        // 3. Resetujemy lub usuwamy graczy
        if (!opts.KeepPlayers)
        {
            if (room.Players.Count > 0)
            {
                _db.Players.RemoveRange(room.Players);
                room.Players.Clear();
            }
        }
        else
        {
            if (opts.RemoveOfflinePlayers)
            {
                var offlinePlayers = room.Players.Where(p => !p.IsOnline).ToList();
                if (offlinePlayers.Count > 0)
                {
                    _db.Players.RemoveRange(offlinePlayers);
                    foreach (var offline in offlinePlayers)
                        room.Players.Remove(offline);
                }
            }

            foreach (var player in room.Players)
            {
                player.Role = SecretRole.None;
                player.IsSilenced = false;
                player.SurvivedInBunker = false;
                player.IsReady = true;
            }

            if (room.Players.Count > 0 && !room.Players.Any(p => p.IsHost))
            {
                room.Players.First().IsHost = true;
            }
        }

        // 4. Przywracamy stan pokoju do Lobby z zachowaniem (lub opcjonalnym resetem) ustawień Hosta
        room.CurrentPhase = GamePhase.Lobby;
        room.CurrentDay = 1;
        room.PhaseStartedAtUtc = null;
        room.PhaseEndsAtUtc = null;
        room.IsTimerPaused = false;
        room.PausedRemainingSeconds = null;

        if (opts.ResetSettings)
        {
            RoomSettingsEngine.ApplyDefaultSettings(room, room.Players.Count);
        }
        else
        {
            // Zachowujemy ustawienia Hosta, dbając jedynie o spójność MaxPlayers z obecną załogą
            room.MaxPlayers = Math.Clamp(room.MaxPlayers, Math.Max(RoomSettingsEngine.MinPlayers, room.Players.Count), RoomSettingsEngine.MaxPlayersLimit);
        }

        await _db.SaveChangesAsync();

        var resetMessage = opts.ResetSettings
            ? $"Pokój {room.Code} został zresetowany do nowej rozgrywki (Mecz #{matchNumber}) z domyślnymi ustawieniami."
            : $"Pokój {room.Code} został zresetowany do rewanżu (Mecz #{matchNumber}). Ustawienia Hosta i załoga ({room.Players.Count} graczy) zostały zachowane.";

        await _eventService.AddEventForRoomAsync(
            room,
            GameEventType.System,
            resetMessage,
            broadcast: true
        );

        return new RoomResetResultDto(
            room,
            RoomSettingsEngine.ToDto(room),
            matchNumber,
            room.Players.Count,
            traitCards.Count,
            nightActions.Count,
            clearedNotesCount,
            clearedEventsCount,
            resetMessage,
            now
        );
    }

    // Task 37: Mechanika rewanżu („Zagraj ponownie”) — reset + opcjonalny natychmiastowy start nowej gry
    public async Task<RematchResultDto> StartRematchAsync(string roomCode, RematchOptionsDto? options = null)
    {
        var opts = options ?? new RematchOptionsDto();

        var resetResult = await ResetRoomAsync(roomCode, new ResetRoomOptionsDto(
            KeepPlayers: true,
            RemoveOfflinePlayers: opts.RemoveOfflinePlayers,
            ResetSettings: opts.ResetSettings,
            ClearEvents: true,
            ClearNotes: true
        ));

        var room = resetResult.Room;
        if (opts.Settings != null)
        {
            room = await UpdateRoomSettingsAsync(room.Code, opts.Settings);
            resetResult = resetResult with
            {
                Room = room,
                Settings = RoomSettingsEngine.ToDto(room)
            };
        }

        if (!opts.AutoStart)
        {
            return new RematchResultDto(
                resetResult,
                AutoStarted: false,
                RoleAssignments: [],
                TurnOrder: null
            );
        }

        if (room.Players.Count < RoomSettingsEngine.MinPlayers)
        {
            throw new InvalidOperationException(
                $"Do natychmiastowego rewanżu potrzebnych jest minimum {RoomSettingsEngine.MinPlayers} graczy (obecnie: {room.Players.Count}). Pokój wrócił do lobby.");
        }

        await _cardAssignmentService.AssignCardsToRoomAsync(room.Code);
        var assignments = await AssignSecretRolesAsync(room.Code);
        var turnOrder = await GetTurnOrderAsync(room.Code);

        // Odświeżamy snapshot pokoju/ustawień (np. po normalizacji BunkerCapacity)
        var refreshedRoom = await GetRequiredRoomAsync(room.Code, includePlayers: true);
        resetResult = resetResult with
        {
            Room = refreshedRoom,
            Settings = RoomSettingsEngine.ToDto(refreshedRoom)
        };

        return new RematchResultDto(
            resetResult,
            AutoStarted: true,
            RoleAssignments: assignments,
            TurnOrder: turnOrder
        );
    }

    private async Task<Room> GetRequiredRoomAsync(string roomCode, bool includePlayers)
    {
        if (string.IsNullOrWhiteSpace(roomCode))
            throw new Exception("Kod pokoju jest wymagany.");

        var code = roomCode.ToUpper().Trim();
        IQueryable<Room> query = _db.Rooms;
        if (includePlayers)
            query = query.Include(r => r.Players);

        var room = await query.FirstOrDefaultAsync(r => r.Code == code);
        if (room == null)
            throw new Exception("Pokój o podanym kodzie nie istnieje.");

        return room;
    }

    private static List<SecretRole> BuildRolePool(int playerCount)
    {
        var roles = new List<SecretRole>(playerCount);

        if (playerCount == 3)
        {
            roles.Add(SecretRole.Traitor);
            roles.Add(SecretRole.Doctor);
            roles.Add(SecretRole.Survivor);
            return roles;
        }

        // Dla 4-7 graczy: 1 Zdrajca, 1 Lekarz, 1 Naukowiec + Ocalali
        // Dla 8+ graczy: 2 Zdrajców, 1 Lekarz, 1 Naukowiec + Ocalali
        int traitorCount = playerCount >= 8 ? 2 : 1;

        for (int i = 0; i < traitorCount; i++)
            roles.Add(SecretRole.Traitor);

        roles.Add(SecretRole.Doctor);
        roles.Add(SecretRole.Scientist);

        while (roles.Count < playerCount)
            roles.Add(SecretRole.Survivor);

        return roles;
    }

    // Algorytm tasowania Fishera-Yatesa
    private static void ShuffleRoles(IList<SecretRole> roles)
    {
        var rng = Random.Shared;
        for (int i = roles.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (roles[i], roles[j]) = (roles[j], roles[i]);
        }
    }

    private static (string NamePl, string DescriptionPl) GetRoleMetadata(SecretRole role) => role switch
    {
        SecretRole.Survivor => (
            "Ocalały",
            "Twoim celem jest zdobycie miejsca w bunkrze i niedopuszczenie do wejścia Zdrajcy."
        ),
        SecretRole.Traitor => (
            "Zdrajca",
            "Sabotuj grupę w nocy (pozbawiaj głosu wybranych graczy) i dostań się do bunkra nierozpoznany."
        ),
        SecretRole.Doctor => (
            "Lekarz",
            "W nocy możesz uchronić wybranego gracza przed sabotażem Zdrajcy i przywrócić mu głos."
        ),
        SecretRole.Scientist => (
            "Naukowiec",
            "W nocy możesz zbadać wybranego gracza lub odkryć ukrytą informację o jego karcie."
        ),
        _ => ("Brak roli", "Rola nie została jeszcze przydzielona.")
    };

    private static string GenerateCode(int length)
    {
        var random = Random.Shared;
        return new string(Enumerable.Repeat(AllowedChars, length)
            .Select(s => s[random.Next(s.Length)]).ToArray());
    }

    private static string GenerateQrCodeBase64(string url)
    {
        using var qrGenerator = new QRCodeGenerator();
        using var qrCodeData = qrGenerator.CreateQrCode(url, QRCodeGenerator.ECCLevel.Q);
        using var qrCode = new PngByteQRCode(qrCodeData);
        var qrBytes = qrCode.GetGraphic(10);
        return $"data:image/png;base64,{Convert.ToBase64String(qrBytes)}";
    }
}
