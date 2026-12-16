using System.Text.Json;
using Bunker.Api.Data;
using Bunker.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Bunker.Api.Services;

public class GameHistoryService
{
    private readonly BunkerDbContext _context;

    public GameHistoryService(BunkerDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// Task 38: Zapisuje zakończoną rozgrywkę w tabeli GameHistories wraz z migawką graczy i ich kart cech.
    /// </summary>
    public async Task<GameHistory> SaveFinishedGameAsync(
        string roomCode,
        GameWinnerTeam winnerTeam,
        int roundsPlayed,
        string? summaryNote = null)
    {
        if (string.IsNullOrWhiteSpace(roomCode))
            throw new InvalidOperationException("Kod pokoju jest wymagany.");

        var code = roomCode.ToUpper().Trim();

        var room = await _context.Rooms
            .Include(r => r.Players)
                .ThenInclude(p => p.PlayerTraitCards)
                    .ThenInclude(pt => pt.TraitCard)
            .FirstOrDefaultAsync(r => r.Code == code);

        if (room == null)
            throw new InvalidOperationException($"Pokój o kodzie '{code}' nie został znaleziony.");

        var playersSnapshot = room.Players.Select(p => new
        {
            PlayerId = p.Id,
            p.Nickname,
            Role = p.Role.ToString(),
            p.SurvivedInBunker,
            Cards = p.PlayerTraitCards.Select(pt => new
            {
                Category = pt.TraitCard?.Category.ToString(),
                Value = pt.TraitCard?.Value,
                pt.IsRevealed,
                pt.RevealedOnDay
            })
        }).ToList();

        var historyRecord = new GameHistory
        {
            RoomCode = code,
            WinnerTeam = winnerTeam,
            RoundsPlayed = roundsPlayed < 1 ? Math.Max(1, room.CurrentDay) : roundsPlayed,
            TotalPlayers = room.Players.Count,
            PlayersSummaryJson = JsonSerializer.Serialize(playersSnapshot),
            SummaryNote = string.IsNullOrWhiteSpace(summaryNote) ? null : summaryNote.Trim(),
            FinishedAt = DateTime.UtcNow
        };

        await _context.GameHistories.AddAsync(historyRecord);
        await _context.SaveChangesAsync();

        return historyRecord;
    }

    public async Task<List<GameHistory>> GetAllHistoryAsync()
    {
        return await _context.GameHistories
            .AsNoTracking()
            .OrderByDescending(gh => gh.FinishedAt)
            .ToListAsync();
    }

    public async Task<GameHistory?> GetHistoryByIdAsync(int id)
    {
        return await _context.GameHistories
            .AsNoTracking()
            .FirstOrDefaultAsync(gh => gh.Id == id);
    }
}
