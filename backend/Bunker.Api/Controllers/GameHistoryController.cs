using Bunker.Api.Models;
using Bunker.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Bunker.Api.Controllers;

[ApiController]
[Route("api/history")]
public class GameHistoryController : ControllerBase
{
    private readonly GameHistoryService _historyService;

    public GameHistoryController(GameHistoryService historyService)
    {
        _historyService = historyService;
    }

    // Task 38: Zapis historii zakończonej rozgrywki w PostgreSQL
    // POST: api/history/rooms/{roomCode}/finish
    [HttpPost("rooms/{roomCode}/finish")]
    public async Task<IActionResult> FinishAndSaveGame(string roomCode, [FromBody] FinishGameRequest request)
    {
        try
        {
            var record = await _historyService.SaveFinishedGameAsync(
                roomCode,
                request.WinnerTeam,
                request.RoundsPlayed,
                request.SummaryNote);

            return Ok(new
            {
                message = "Historia zakończonej rozgrywki została zapisana.",
                history = new
                {
                    record.Id,
                    record.RoomCode,
                    WinnerTeam = record.WinnerTeam.ToString(),
                    record.RoundsPlayed,
                    record.TotalPlayers,
                    record.SummaryNote,
                    record.FinishedAt
                }
            });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message, error = ex.Message });
        }
    }

    // GET: api/history
    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        var items = await _historyService.GetAllHistoryAsync();

        var result = items.Select(h => new
        {
            h.Id,
            h.RoomCode,
            WinnerTeam = h.WinnerTeam.ToString(),
            h.RoundsPlayed,
            h.TotalPlayers,
            h.SummaryNote,
            h.FinishedAt
        });

        return Ok(result);
    }

    // GET: api/history/{id}
    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id)
    {
        var item = await _historyService.GetHistoryByIdAsync(id);
        if (item == null)
            return NotFound(new { message = "Nie znaleziono zapisu rozgrywki.", error = "Nie znaleziono zapisu rozgrywki." });

        return Ok(new
        {
            item.Id,
            item.RoomCode,
            WinnerTeam = item.WinnerTeam.ToString(),
            item.RoundsPlayed,
            item.TotalPlayers,
            item.PlayersSummaryJson,
            item.SummaryNote,
            item.FinishedAt
        });
    }
}

public record FinishGameRequest(
    GameWinnerTeam WinnerTeam = GameWinnerTeam.Draw,
    int RoundsPlayed = 1,
    string? SummaryNote = null
);
