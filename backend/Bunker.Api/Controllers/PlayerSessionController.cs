using Bunker.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Bunker.Api.Controllers;

[ApiController]
[Route("api/rooms/{roomCode}/sessions")]
public class PlayerSessionController : ControllerBase
{
    private readonly IPlayerSessionService _sessionService;

    public PlayerSessionController(IPlayerSessionService sessionService)
    {
        _sessionService = sessionService;
    }

    // Task 36: Przywrócenie pełnej sesji gracza po odświeżeniu strony (localStorage -> REST + SignalR)
    // GET /api/rooms/{roomCode}/sessions/player/{playerId}
    [HttpGet("player/{playerId:guid}")]
    public async Task<IActionResult> RestorePlayerSession(string roomCode, Guid playerId)
    {
        var snapshot = await _sessionService.RestorePlayerSessionAsync(roomCode, playerId);
        if (snapshot == null)
        {
            return NotFound(new
            {
                message = "Sesja gracza wygasła lub pokój nie istnieje.",
                error = "Sesja gracza wygasła lub pokój nie istnieje."
            });
        }

        return Ok(snapshot);
    }

    // Task 36: Przywrócenie sesji ekranu Hosta (TV) po odświeżeniu przeglądarki
    // GET /api/rooms/{roomCode}/sessions/host?frontendUrl=http://localhost:5173
    [HttpGet("host")]
    public async Task<IActionResult> RestoreHostSession(
        string roomCode,
        [FromQuery] string frontendUrl = "http://localhost:5173")
    {
        var snapshot = await _sessionService.RestoreHostSessionAsync(roomCode, frontendUrl);
        if (snapshot == null)
        {
            return NotFound(new
            {
                message = "Pokój Hosta nie został znaleziony.",
                error = "Pokój Hosta nie został znaleziony."
            });
        }

        return Ok(snapshot);
    }

    // Task 36: Świadome opuszczenie pokoju / wylogowanie sesji z telefonu
    // POST /api/rooms/{roomCode}/sessions/player/{playerId}/leave
    [HttpPost("player/{playerId:guid}/leave")]
    public async Task<IActionResult> LeaveSession(string roomCode, Guid playerId)
    {
        var result = await _sessionService.LeaveSessionAsync(roomCode, playerId);
        if (result == null)
        {
            return NotFound(new
            {
                message = "Nie znaleziono sesji gracza w tym pokoju.",
                error = "Nie znaleziono sesji gracza w tym pokoju."
            });
        }

        return Ok(result);
    }
}
