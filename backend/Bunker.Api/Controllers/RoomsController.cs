using Bunker.Api.Hubs;
using Bunker.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.SignalR;

namespace Bunker.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class RoomsController : ControllerBase
{
    private readonly IRoomService _roomService;
    private readonly IDiscussionTimerService _timerService;
    private readonly IHubContext<GameHub> _hubContext;

    public RoomsController(
        IRoomService roomService,
        IDiscussionTimerService timerService,
        IHubContext<GameHub> hubContext)
    {
        _roomService = roomService;
        _timerService = timerService;
        _hubContext = hubContext;
    }

    [HttpGet("ping")]
    public IActionResult Ping() => Ok(new { message = "Backend is working!" });

    [HttpPost("create")]
    public async Task<IActionResult> CreateRoom([FromQuery] string frontendUrl = "http://localhost:5173")
    {
        var result = await _roomService.CreateRoomAsync(frontendUrl);
        return Ok(new
        {
            room = result.Room,
            qrCodeBase64 = result.QrCodeBase64,
            joinUrl = result.JoinUrl
        });
    }

    [HttpGet("{code}")]
    public async Task<IActionResult> GetRoom(string code)
    {
        var room = await _roomService.GetRoomAsync(code);
        if (room == null) return NotFound(new { message = "Pokój nie został znaleziony." });
        return Ok(room);
    }

    // Task 37: Pobranie aktualnych ustawień Hosta dla pokoju
    [HttpGet("{code}/settings")]
    public async Task<IActionResult> GetSettings(string code)
    {
        var settings = await _roomService.GetRoomSettingsAsync(code);
        return Ok(settings);
    }

    // Task 20 & Task 37: Zapis ustawień pokoju (czas dnia/nocy/głosowania, liczba dni, limit graczy, kolejność odkryć, dźwięk)
    [HttpPut("{code}/settings")]
    public async Task<IActionResult> UpdateSettings(string code, [FromBody] UpdateRoomSettingsDto request)
    {
        var normalizedCode = code.ToUpper().Trim();
        var updatedRoom = await _roomService.UpdateRoomSettingsAsync(normalizedCode, request);
        var settingsDto = RoomSettingsEngine.ToDto(updatedRoom);

        await _hubContext.Clients.Group(normalizedCode).SendAsync("RoomSettingsUpdated", settingsDto);

        return Ok(updatedRoom);
    }

    // Task 37: Przywrócenie domyślnych ustawień Hosta („Przywróć domyślne”)
    [HttpPost("{code}/settings/reset")]
    public async Task<IActionResult> ResetSettings(string code)
    {
        var normalizedCode = code.ToUpper().Trim();
        var updatedRoom = await _roomService.ResetRoomSettingsAsync(normalizedCode);
        var settingsDto = RoomSettingsEngine.ToDto(updatedRoom);

        await _hubContext.Clients.Group(normalizedCode).SendAsync("RoomSettingsUpdated", settingsDto);

        return Ok(new
        {
            message = "Przywrócono domyślne ustawienia pokoju.",
            settings = settingsDto,
            room = updatedRoom
        });
    }

    public record ToggleSoundRequest(bool IsSoundEnabled);

    // Task 37: Przełącznik „Dźwięk” działający na żywo w każdej fazie gry (synchronizowany z ekranem TV)
    [HttpPatch("{code}/settings/sound")]
    public async Task<IActionResult> SetSoundEnabled(string code, [FromBody] ToggleSoundRequest request)
    {
        var normalizedCode = code.ToUpper().Trim();
        var updatedRoom = await _roomService.SetSoundEnabledAsync(normalizedCode, request.IsSoundEnabled);
        var settingsDto = RoomSettingsEngine.ToDto(updatedRoom);

        await _hubContext.Clients.Group(normalizedCode).SendAsync("RoomSettingsUpdated", settingsDto);
        await _hubContext.Clients.Group(normalizedCode).SendAsync("RoomSoundUpdated", new
        {
            roomCode = normalizedCode,
            isSoundEnabled = updatedRoom.IsSoundEnabled
        });

        return Ok(settingsDto);
    }

    public record JoinRoomRequest(string RoomCode, string Nickname);

    [HttpPost("join")]
    public async Task<IActionResult> JoinRoom([FromBody] JoinRoomRequest request)
    {
        var player = await _roomService.JoinRoomAsync(request.RoomCode, request.Nickname);
        var code = request.RoomCode.ToUpper().Trim();

        // Мгновенное уведомление по WebSockets
        await _hubContext.Clients.Group(code).SendAsync("PlayerJoined", player);

        return Ok(player);
    }

    // Task 13 & Task 37: Losowanie tajnych ról + inicjalizacja kolejności odkryć i Dnia 1
    [HttpPost("{code}/assign-roles")]
    public async Task<IActionResult> AssignRoles(string code)
    {
        var normalizedCode = code.ToUpper().Trim();
        var assignments = await _roomService.AssignSecretRolesAsync(normalizedCode);

        await SendPrivateRolesAsync(assignments);

        await _hubContext.Clients.Group(normalizedCode).SendAsync("RolesAssigned", new
        {
            roomCode = normalizedCode,
            playersCount = assignments.Count
        });

        // Task 20: Automatyczny start Dnia 1 i serwerowego zegara dyskusji przy starcie gry
        var timerState = await _timerService.StartDiscussionTimerAsync(normalizedCode);
        var turnOrder = await _roomService.GetTurnOrderAsync(normalizedCode);
        await _hubContext.Clients.Group(normalizedCode).SendAsync("TurnOrderUpdated", turnOrder);

        return Ok(new
        {
            message = "Role zostały pomyślnie przydzielone.",
            roomCode = normalizedCode,
            playersCount = assignments.Count,
            timer = timerState,
            turnOrder
        });
    }

    // Pobranie tajnej roli konkretnego gracza (np. dla ekranu telefonu gracza)
    [HttpGet("{code}/players/{playerId:guid}/role")]
    public async Task<IActionResult> GetPlayerRole(string code, Guid playerId)
    {
        var roleInfo = await _roomService.GetPlayerRoleAsync(code, playerId);
        return Ok(roleInfo);
    }

    // Task 37: Pobranie kolejności odkryć / debaty na bieżący dzień (Losowa / Ręczna)
    [HttpGet("{code}/turn-order")]
    public async Task<IActionResult> GetTurnOrder(string code)
    {
        var order = await _roomService.GetTurnOrderAsync(code);
        return Ok(order);
    }

    // Task 37: Przejście do następnego mówcy w kolejności dnia
    [HttpPost("{code}/turn-order/next")]
    public async Task<IActionResult> AdvanceSpeaker(string code)
    {
        var normalizedCode = code.ToUpper().Trim();
        var order = await _roomService.AdvanceSpeakerAsync(normalizedCode);
        await _hubContext.Clients.Group(normalizedCode).SendAsync("TurnOrderUpdated", order);
        return Ok(order);
    }

    public record SelectSpeakerRequest(Guid PlayerId);

    // Task 37: Ręczny wybór mówcy (tryb Ręczna lub korekta Hosta)
    [HttpPost("{code}/turn-order/select")]
    public async Task<IActionResult> SelectSpeaker(string code, [FromBody] SelectSpeakerRequest request)
    {
        var normalizedCode = code.ToUpper().Trim();
        var order = await _roomService.SelectSpeakerAsync(normalizedCode, request.PlayerId);
        await _hubContext.Clients.Group(normalizedCode).SendAsync("TurnOrderUpdated", order);
        return Ok(order);
    }

    // Task 37: Pełny reset pokoju do Lobby z zachowaniem kodu, załogi i ustawień Hosta
    [HttpPost("{code}/reset")]
    public async Task<IActionResult> ResetRoom(
        string code,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ResetRoomOptionsDto? options = null)
    {
        var normalizedCode = code.ToUpper().Trim();
        var resetResult = await _roomService.ResetRoomAsync(normalizedCode, options);
        var timerState = await _timerService.GetTimerStateAsync(normalizedCode);

        var payload = new
        {
            roomCode = normalizedCode,
            matchNumber = resetResult.MatchNumber,
            currentPhase = resetResult.Room.CurrentPhase,
            currentDay = resetResult.Room.CurrentDay,
            settings = resetResult.Settings,
            players = resetResult.Room.Players,
            remainingPlayersCount = resetResult.RemainingPlayersCount,
            cleared = new
            {
                cards = resetResult.ClearedCardsCount,
                nightActions = resetResult.ClearedNightActionsCount,
                notes = resetResult.ClearedNotesCount,
                events = resetResult.ClearedEventsCount
            },
            timer = timerState,
            message = resetResult.Message,
            resetAtUtc = resetResult.ResetAtUtc
        };

        await _hubContext.Clients.Group(normalizedCode).SendAsync("RoomReset", payload);
        await _hubContext.Clients.Group(normalizedCode).SendAsync("RoomSettingsUpdated", resetResult.Settings);
        await _hubContext.Clients.Group(normalizedCode).SendAsync("SilencedPlayersUpdated", new
        {
            roomCode = normalizedCode,
            day = 1,
            silencedPlayers = Array.Empty<SilencedPlayerDto>()
        });
        await _hubContext.Clients.Group(normalizedCode).SendAsync("TimerUpdated", timerState);

        return Ok(payload);
    }

    // Task 37: Mechanika rewanżu („Zagraj ponownie”) — reset pokoju + opcjonalny natychmiastowy start nowego meczu
    [HttpPost("{code}/rematch")]
    public async Task<IActionResult> StartRematch(
        string code,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RematchOptionsDto? options = null)
    {
        var normalizedCode = code.ToUpper().Trim();
        var rematch = await _roomService.StartRematchAsync(normalizedCode, options);

        RoomTimerStateDto timerState;
        if (rematch.AutoStarted)
        {
            await SendPrivateRolesAsync(rematch.RoleAssignments);

            await _hubContext.Clients.Group(normalizedCode).SendAsync("RolesAssigned", new
            {
                roomCode = normalizedCode,
                playersCount = rematch.RoleAssignments.Count
            });

            timerState = await _timerService.StartDiscussionTimerAsync(normalizedCode);

            if (rematch.TurnOrder != null)
            {
                await _hubContext.Clients.Group(normalizedCode).SendAsync("TurnOrderUpdated", rematch.TurnOrder);
            }
        }
        else
        {
            timerState = await _timerService.GetTimerStateAsync(normalizedCode);
        }

        var responsePayload = new
        {
            roomCode = normalizedCode,
            matchNumber = rematch.Reset.MatchNumber,
            autoStarted = rematch.AutoStarted,
            currentPhase = rematch.AutoStarted ? timerState.CurrentPhase : rematch.Reset.Room.CurrentPhase,
            currentDay = rematch.AutoStarted ? timerState.CurrentDay : rematch.Reset.Room.CurrentDay,
            playersCount = rematch.Reset.RemainingPlayersCount,
            players = rematch.Reset.Room.Players,
            settings = rematch.Reset.Settings,
            cleared = new
            {
                cards = rematch.Reset.ClearedCardsCount,
                nightActions = rematch.Reset.ClearedNightActionsCount,
                notes = rematch.Reset.ClearedNotesCount,
                events = rematch.Reset.ClearedEventsCount
            },
            timer = timerState,
            turnOrder = rematch.TurnOrder,
            message = rematch.AutoStarted
                ? $"Rewanż #{rematch.Reset.MatchNumber} wystartował! Rozdano nowe karty i tajne role dla {rematch.Reset.RemainingPlayersCount} graczy."
                : rematch.Reset.Message,
            resetAtUtc = rematch.Reset.ResetAtUtc
        };

        await _hubContext.Clients.Group(normalizedCode).SendAsync("RoomSettingsUpdated", rematch.Reset.Settings);
        await _hubContext.Clients.Group(normalizedCode).SendAsync("SilencedPlayersUpdated", new
        {
            roomCode = normalizedCode,
            day = responsePayload.currentDay,
            silencedPlayers = Array.Empty<SilencedPlayerDto>()
        });
        await _hubContext.Clients.Group(normalizedCode).SendAsync(
            rematch.AutoStarted ? "RematchStarted" : "RoomReset",
            responsePayload);

        return Ok(responsePayload);
    }

    private async Task SendPrivateRolesAsync(IReadOnlyList<PlayerRoleAssignmentDto> assignments)
    {
        foreach (var item in assignments)
        {
            if (!string.IsNullOrEmpty(item.ConnectionId))
            {
                await _hubContext.Clients.Client(item.ConnectionId).SendAsync("SecretRoleAssigned", new
                {
                    playerId = item.PlayerId,
                    role = item.Role,
                    roleNamePl = item.RoleNamePl,
                    roleDescriptionPl = item.RoleDescriptionPl
                });
            }
        }
    }
}
