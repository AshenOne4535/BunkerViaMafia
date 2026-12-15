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

    // POST: api/history/rooms/{roomCode}/finish
    // Зберігає підсумки завершеної гри в PostgreSQL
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
                message = "Історію завершеної гри успішно збережено.",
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
            return BadRequest(new { error = ex.Message });
        }
    }

    // GET: api/history
    // Отримати історію всіх завершених ігор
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
    // Деталі конкретної гри разом зі знімком карток гравців
    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id)
    {
        var item = await _historyService.GetHistoryByIdAsync(id);
        if (item == null)
            return NotFound(new { error = "Запис про гру не знайдено." });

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
    GameWinnerTeam WinnerTeam,
    int RoundsPlayed,
    string? SummaryNote
);