using Bunker.Api.Hubs;
using Bunker.Api.Models;
using Bunker.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.SignalR;

namespace Bunker.Api.Controllers;

[ApiController]
[Route("api/rooms/{roomCode}/night")]
public class NightSabotageController : ControllerBase
{
    private readonly INightSabotageService _nightSabotageService;
    private readonly IGamePhaseService _phaseService;
    private readonly IDiscussionTimerService _timerService;
    private readonly IHubContext<GameHub> _hubContext;

    public NightSabotageController(
        INightSabotageService nightSabotageService,
        IGamePhaseService phaseService,
        IDiscussionTimerService timerService,
        IHubContext<GameHub> hubContext)
    {
        _nightSabotageService = nightSabotageService;
        _phaseService = phaseService;
        _timerService = timerService;
        _hubContext = hubContext;
    }

    public record SubmitNightActionRequest(Guid PlayerId, Guid TargetPlayerId);
    public record ConfirmNightReadyRequest(Guid PlayerId);
    public record ResolveNightRequest(int? NextPhaseDurationSeconds = null);

    // Task 24, 25, 26 & 30: Zunifikowany endpoint akcji nocnej dla Zdrajcy (sabotaż), Lekarza (ochrona) i Naukowca (śledztwo)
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

        if (result.AllPhonesReady)
        {
            await TryAutoResolveNightAsync(roomCode);
        }

        return Ok(result);
    }

    // Task 26 & 30: Dedykowany endpoint ochrony dla Lekarza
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

        if (result.AllPhonesReady)
        {
            await TryAutoResolveNightAsync(roomCode);
        }

        return Ok(result);
    }

    // Task 26 & 30: Dedykowany endpoint śledztwa dla Naukowca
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

        if (result.AllPhonesReady)
        {
            await TryAutoResolveNightAsync(roomCode);
        }

        return Ok(result);
    }

    // Task 30: Potwierdzenie gotowości na ekranie nocnym przez Ocalałego (licznik „Telefony gotowe” na TV)
    // POST /api/rooms/{roomCode}/night/ready  { playerId }
    [HttpPost("ready")]
    public async Task<IActionResult> ConfirmNightReady(
        string roomCode,
        [FromBody] ConfirmNightReadyRequest request)
    {
        var result = await _nightSabotageService.ConfirmNightReadyAsync(
            roomCode,
            request.PlayerId);

        if (result.AllPhonesReady)
        {
            await TryAutoResolveNightAsync(roomCode);
        }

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

    // Task 30: Prywatne wyniki ról nocnych konkretnego gracza (Naukowiec / Lekarz / Zdrajca)
    // GET /api/rooms/{roomCode}/night/my-results/{playerId}
    [HttpGet("my-results/{playerId:guid}")]
    public async Task<IActionResult> GetMyPrivateRoleResults(string roomCode, Guid playerId)
    {
        var results = await _nightSabotageService.GetPrivateRoleResultsAsync(roomCode, playerId);
        return Ok(new
        {
            roomCode = roomCode.ToUpper().Trim(),
            playerId,
            count = results.Count,
            results
        });
    }

    // Task 26 & 30: Jawne rozstrzygnięcie bieżącej Nocy i wygenerowanie „Raportu Porannego”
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

    // Task 30: Publiczny „Raport Poranny” z ostatniej rozstrzygniętej nocy (bez spoilerów ról)
    // GET /api/rooms/{roomCode}/night/morning-report
    [HttpGet("morning-report")]
    public async Task<IActionResult> GetMorningReport(string roomCode)
    {
        var report = await _nightSabotageService.GetMorningReportAsync(roomCode);
        return Ok(new
        {
            roomCode = roomCode.ToUpper().Trim(),
            morningReport = report
        });
    }

    // Task 30: Zamknięcie „Raportu Porannego” przez Hosta („Rozpocznij dzień N”) i start odliczania zegara Dnia
    // POST /api/rooms/{roomCode}/night/morning-report/ack
    [HttpPost("morning-report/ack")]
    public async Task<IActionResult> AcknowledgeMorningReport(string roomCode)
    {
        var code = roomCode.ToUpper().Trim();
        var report = _nightSabotageService.AcknowledgeMorningReport(code);
        var currentTimer = await _timerService.GetTimerStateAsync(code);

        if (currentTimer.IsPaused)
        {
            currentTimer = await _timerService.ResumeTimerAsync(code);
        }

        var payload = new
        {
            roomCode = code,
            currentPhase = currentTimer.CurrentPhase,
            currentDay = currentTimer.CurrentDay,
            timer = currentTimer,
            morningReport = report
        };

        await _hubContext.Clients.Group(code).SendAsync("MorningReportDismissed", payload);
        return Ok(payload);
    }

    // Task 25, 26 & 30: Pobranie statusu fazy nocnej, postępu telefonów, zablokowanych celów i raportu porannego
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

    private async Task TryAutoResolveNightAsync(string roomCode)
    {
        try
        {
            var currentState = await _phaseService.GetPhaseStateAsync(roomCode);
            if (currentState.CurrentPhase == GamePhase.NightActions)
            {
                await _phaseService.AdvanceToNextPhaseAsync(roomCode, trigger: "AllPhonesReady");
            }
        }
        catch (InvalidOperationException)
        {
            // Równoległe żądanie zdążyło już rozstrzygnąć fazę Nocy
        }
    }
}
