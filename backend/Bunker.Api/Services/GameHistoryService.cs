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
    /// Фіксує завершену гру в таблиці GameHistories зі знімком гравців та їхніх карток.
    /// </summary>
    public async Task<GameHistory> SaveFinishedGameAsync(
        string roomCode,
        GameWinnerTeam winnerTeam,
        int roundsPlayed,
        string? summaryNote = null)
    {
        var code = roomCode.ToUpper().Trim();

        var room = await _context.Rooms
            .Include(r => r.Players)
                .ThenInclude(p => p.PlayerTraitCards)
                    .ThenInclude(pt => pt.TraitCard)
            .FirstOrDefaultAsync(r => r.Code == code);

        if (room == null)
            throw new InvalidOperationException($"Кімнату з кодом '{code}' не знайдено.");

        var playersSnapshot = room.Players.Select(p => new
        {
            PlayerId = p.Id,
            Cards = p.PlayerTraitCards.Select(pt => new
            {
                Category = pt.TraitCard?.Category.ToString(),
                Value = pt.TraitCard?.Value,
                pt.IsRevealed
            })
        }).ToList();

        var historyRecord = new GameHistory
        {
            RoomCode = code,
            WinnerTeam = winnerTeam,
            RoundsPlayed = roundsPlayed < 1 ? 1 : roundsPlayed,
            TotalPlayers = room.Players.Count,
            PlayersSummaryJson = JsonSerializer.Serialize(playersSnapshot),
            SummaryNote = string.IsNullOrWhiteSpace(summaryNote) ? null : summaryNote.Trim(),
            FinishedAt = DateTime.UtcNow
        };

        await _context.GameHistories.AddAsync(historyRecord);
        await _context.SaveChangesAsync();

        return historyRecord;
    }

    /// <summary>
    /// Повертає список усіх завершених ігор (від найновіших).
    /// </summary>
    public async Task<List<GameHistory>> GetAllHistoryAsync()
    {
        return await _context.GameHistories
            .AsNoTracking()
            .OrderByDescending(gh => gh.FinishedAt)
            .ToListAsync();
    }

    /// <summary>
    /// Повертає детальну інформацію про конкретну завершену гру за її ID.
    /// </summary>
    public async Task<GameHistory?> GetHistoryByIdAsync(int id)
    {
        return await _context.GameHistories
            .AsNoTracking()
            .FirstOrDefaultAsync(gh => gh.Id == id);
    }
}