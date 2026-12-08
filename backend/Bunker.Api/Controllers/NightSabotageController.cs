using Bunker.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Bunker.Api.Controllers;

[ApiController]
[Route("api/rooms/{roomCode}/night")]
public class NightSabotageController : ControllerBase
{
    private readonly INightSabotageService _nightSabotageService;

    public NightSabotageController(INightSabotageService nightSabotageService)
    {
        _nightSabotageService = nightSabotageService;
    }

    public record SubmitNightActionRequest(Guid PlayerId, Guid TargetPlayerId);

    // Task 24 & Task 25: Wybór ofiary sabotażu przez Zdrajcę (lub ochrony przez Lekarza) podczas fazy Nocy
    // POST /api/rooms/{roomCode}/night/action  { playerId, targetPlayerId }
    [HttpPost("action")]
    public async Task<IActionResult> SubmitNightAction(
        string roomCode,
        [FromBody] SubmitNightActionRequest request)
    {
        var result = await _nightSabotageService.SubmitNightActionAsync(
            roomCode,
            request.PlayerId,
            request.TargetPlayerId);

        return Ok(result);
    }

    // Task 25: Pobranie statusu fazy nocnej i listy aktualnie wyciszonych graczy (bez ujawniania tożsamości Zdrajcy)
    // GET /api/rooms/{roomCode}/night/status?playerId=...
    [HttpGet("status")]
    public async Task<IActionResult> GetNightStatus(
        string roomCode,
        [FromQuery] Guid? playerId = null)
    {
        var status = await _nightSabotageService.GetNightStatusAsync(roomCode, playerId);
        return Ok(status);
    }

    // Task 25: Pobranie listy graczy aktualnie pozbawionych głosu po sabotażu
    // GET /api/rooms/{roomCode}/night/silenced
    [HttpGet("silenced")]
    public async Task<IActionResult> GetSilencedPlayers(string roomCode)
    {
        var silenced = await _nightSabotageService.GetSilencedPlayersAsync(roomCode);
        return Ok(new
        {
            roomCode = roomCode.ToUpper().Trim(),
            count = silenced.Count,
            silencedPlayers = silenced
        });
    }

    // Task 25: Pobranie statusu głosu konkretnego gracza (dla ekranu smartfona)
    // GET /api/rooms/{roomCode}/players/{playerId}/silence-status
    [HttpGet("/api/rooms/{roomCode}/players/{playerId:guid}/silence-status")]
    public async Task<IActionResult> GetPlayerSilenceStatus(string roomCode, Guid playerId)
    {
        var status = await _nightSabotageService.GetPlayerSilenceStatusAsync(roomCode, playerId);
        return Ok(status);
    }

    // Task 25: Ręczne przywrócenie głosu wyciszonym graczom w pokoju
    // POST /api/rooms/{roomCode}/night/clear-silence
    [HttpPost("clear-silence")]
    public async Task<IActionResult> ClearSilence(string roomCode)
    {
        var restored = await _nightSabotageService.ClearSilenceAsync(roomCode);
        return Ok(new
        {
            roomCode = roomCode.ToUpper().Trim(),
            restoredCount = restored.Count,
            restoredPlayers = restored
        });
    }
}
