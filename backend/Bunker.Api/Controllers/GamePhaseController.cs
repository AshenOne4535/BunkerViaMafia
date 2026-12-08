using Bunker.Api.Models;
using Bunker.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Bunker.Api.Controllers;

[ApiController]
[Route("api/rooms/{roomCode}/phase")]
public class GamePhaseController : ControllerBase
{
    private readonly IGamePhaseService _phaseService;

    public GamePhaseController(IGamePhaseService phaseService)
    {
        _phaseService = phaseService;
    }

    public record PhaseDurationRequest(int? DurationSeconds = null);
    public record TransitionPhaseRequest(GamePhase TargetPhase, int? DurationSeconds = null);

    // Task 23: Pobranie aktualnego stanu maszyny faz (faza, dzień, dozwolone przejścia, uprawnienia, zegar)
    [HttpGet]
    public async Task<IActionResult> GetPhaseState(string roomCode)
    {
        var state = await _phaseService.GetPhaseStateAsync(roomCode);
        return Ok(state);
    }

    // Task 23: Automatyczne przejście do następnej fazy w cyklu Dzień / Noc / Finał / Koniec
    [HttpPost("next")]
    public async Task<IActionResult> AdvanceToNextPhase(
        string roomCode,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] PhaseDurationRequest? request = null)
    {
        var result = await _phaseService.AdvanceToNextPhaseAsync(roomCode, request?.DurationSeconds);
        return Ok(result);
    }

    // Task 23: Jawne przejście do wskazanej fazy (z pełną walidacją maszyny stanów)
    [HttpPost("transition")]
    public async Task<IActionResult> TransitionToPhase(
        string roomCode,
        [FromBody] TransitionPhaseRequest request)
    {
        var result = await _phaseService.TransitionToPhaseAsync(
            roomCode,
            request.TargetPhase,
            request.DurationSeconds);
        return Ok(result);
    }

    // Task 23: Przejście do fazy Dnia (Lobby -> Dzień 1 lub Noc -> kolejny Dzień)
    [HttpPost("day")]
    public async Task<IActionResult> StartDay(
        string roomCode,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] PhaseDurationRequest? request = null)
    {
        var result = await _phaseService.StartDayAsync(roomCode, request?.DurationSeconds);
        return Ok(result);
    }

    // Task 23: Przejście do fazy Nocy (Dzień -> Noc)
    [HttpPost("night")]
    public async Task<IActionResult> StartNight(
        string roomCode,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] PhaseDurationRequest? request = null)
    {
        var result = await _phaseService.StartNightAsync(roomCode, request?.DurationSeconds);
        return Ok(result);
    }

    // Task 23: Przejście do głosowania finałowego (po zakończeniu ostatniego dnia / nocy)
    [HttpPost("voting")]
    public async Task<IActionResult> StartFinalVoting(
        string roomCode,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] PhaseDurationRequest? request = null)
    {
        var result = await _phaseService.StartFinalVotingAsync(roomCode, request?.DurationSeconds);
        return Ok(result);
    }

    // Task 23: Zakończenie gry (Głosowanie Finałowe -> Koniec)
    [HttpPost("end")]
    public async Task<IActionResult> EndGame(string roomCode)
    {
        var result = await _phaseService.EndGameAsync(roomCode);
        return Ok(result);
    }
}
