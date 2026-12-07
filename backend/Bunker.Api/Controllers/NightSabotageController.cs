using Bunker.Api.Models;
using Bunker.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Bunker.Api.Controllers;

[ApiController]
[Route("api/rooms/{roomCode}/night")]
public class NightSabotageController : ControllerBase
{
    private readonly INightSabotageService _nightSabotageService;
    private readonly IGamePhaseService _phaseService;

    public NightSabotageController(
        INightSabotageService nightSabotageService,
        IGamePhaseService phaseService)
    {
        _nightSabotageService = nightSabotageService;
        _phaseService = phaseService;
    }

    public record SubmitNightActionRequest(Guid PlayerId, Guid TargetPlayerId);
    public record ResolveNightRequest(int? NextPhaseDurationSeconds = null);

    // Task 24, 25 & 26: Zunifikowany endpoint akcji nocnej dla Zdrajcy (sabotaż), Lekarza (ochrona) i Naukowca (śledztwo)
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

    // Task 26: Dedykowany endpoint ochrony dla Lekarza
    // POST /api/rooms/{roomCode}/night/doctor/protect  { playerId, targetPlayerId }
    [HttpPost("doctor/protect")]
    public async Task<IActionResult> SubmitDoctorProtection(
        string roomCode,
        [FromBody] SubmitNightActionRequest request)
    {
        var result = await _nightSabotageService.SubmitNightActionAsync(
            roomCode,
            request.PlayerId,
            request.TargetPlayerId,
            requiredRole: SecretRole.Doctor);

        return Ok(result);
    }

    // Task 26: Dedykowany endpoint śledztwa dla Naukowca
    // POST /api/rooms/{roomCode}/night/scientist/investigate  { playerId, targetPlayerId }
    [HttpPost("scientist/investigate")]
    public async Task<IActionResult> SubmitScientistInvestigation(
        string roomCode,
        [FromBody] SubmitNightActionRequest request)
    {
        var result = await _nightSabotageService.SubmitNightActionAsync(
            roomCode,
            request.PlayerId,
            request.TargetPlayerId,
            requiredRole: SecretRole.Scientist);

        return Ok(result);
    }

    // Task 26: Prywatna historia wyników śledztwa Naukowca (tylko dla gracza z rolą Scientist)
    // GET /api/rooms/{roomCode}/night/scientist/{playerId}/results
    [HttpGet("scientist/{playerId:guid}/results")]
    public async Task<IActionResult> GetScientistInvestigationResults(string roomCode, Guid playerId)
    {
        var results = await _nightSabotageService.GetScientistInvestigationsAsync(roomCode, playerId);
        return Ok(new
        {
            roomCode = roomCode.ToUpper().Trim(),
            scientistPlayerId = playerId,
            count = results.Count,
            investigations = results
        });
    }

    // Task 26: Jawne rozstrzygnięcie bieżącej Nocy (Sabotaż vs Ochrona Lekarza + Śledztwo Naukowca) i przejście do kolejnej fazy
    // POST /api/rooms/{roomCode}/night/resolve
    [HttpPost("resolve")]
    public async Task<IActionResult> ResolveNight(
        string roomCode,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ResolveNightRequest? request = null)
    {
        var currentState = await _phaseService.GetPhaseStateAsync(roomCode);
        if (currentState.CurrentPhase != GamePhase.NightActions)
        {
            throw new InvalidOperationException(
                "Rozstrzygnięcie Nocy można uruchomić wyłącznie podczas fazy Nocy.");
        }

        var transition = await _phaseService.AdvanceToNextPhaseAsync(
            roomCode,
            request?.NextPhaseDurationSeconds,
            trigger: "NightResolved");

        return Ok(transition);
    }

    // Task 25 & 26: Pobranie statusu fazy nocnej, postępu akcji, zablokowanych celów i historii śledztwa (bez spoilerów)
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
