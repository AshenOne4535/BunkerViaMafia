using Bunker.Api.Data;
using Bunker.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Bunker.Api.Services;

public class InvestigationService
{
    private readonly BunkerDbContext _context;

    public InvestigationService(BunkerDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// Повертає список доступних швидких тегів для інтерфейсу смартфона.
    /// </summary>
    public IReadOnlyList<object> GetAvailableTags()
    {
        return new List<object>
        {
            new { value = InvestigationTag.None.ToString(), label = "Brak tagu" },
            new { value = InvestigationTag.Trusted.ToString(), label = "Zaufany" },
            new { value = InvestigationTag.Suspicious.ToString(), label = "Podejrzany" },
            new { value = InvestigationTag.Mafia.ToString(), label = "Mafia" },
            new { value = InvestigationTag.Useful.ToString(), label = "Przydatny w bunkrze" },
            new { value = InvestigationTag.VoteOut.ToString(), label = "Do wyrzucenia" }
        };
    }

    /// <summary>
    /// Зберігає або оновлює швидкий тег та/або нотатку гравця про іншого гравця в кімнаті.
    /// </summary>
    public async Task<PlayerNote> SaveOrUpdateNoteAsync(
        string roomCode,
        Guid authorPlayerId,
        Guid targetPlayerId,
        InvestigationTag tag,
        string? noteText)
    {
        var code = roomCode.ToUpper().Trim();

        var playersInRoom = await _context.Players
            .Where(p => p.Room != null && p.Room.Code == code &&
                        (p.Id == authorPlayerId || p.Id == targetPlayerId))
            .Select(p => p.Id)
            .ToListAsync();

        if (!playersInRoom.Contains(authorPlayerId))
            throw new InvalidOperationException("Автора нотатки не знайдено у вказаній кімнаті.");

        if (!playersInRoom.Contains(targetPlayerId))
            throw new InvalidOperationException("Цільового гравця не знайдено у вказаній кімнаті.");

        var normalizedText = (noteText ?? string.Empty).Trim();

        var existingNote = await _context.PlayerNotes
            .FirstOrDefaultAsync(n =>
                n.AuthorPlayerId == authorPlayerId &&
                n.TargetPlayerId == targetPlayerId);

        if (existingNote == null)
        {
            existingNote = new PlayerNote
            {
                AuthorPlayerId = authorPlayerId,
                TargetPlayerId = targetPlayerId,
                Tag = tag,
                NoteText = normalizedText,
                UpdatedAt = DateTime.UtcNow
            };

            await _context.PlayerNotes.AddAsync(existingNote);
        }
        else
        {
            existingNote.Tag = tag;
            existingNote.NoteText = normalizedText;
            existingNote.UpdatedAt = DateTime.UtcNow;
        }

        await _context.SaveChangesAsync();
        return existingNote;
    }

    /// <summary>
    /// Повертає всі приватні нотатки та теги конкретного гравця в кімнаті.
    /// </summary>
    public async Task<List<PlayerNote>> GetPlayerNotesAsync(string roomCode, Guid authorPlayerId)
    {
        var code = roomCode.ToUpper().Trim();

        return await _context.PlayerNotes
            .AsNoTracking()
            .Where(n => n.AuthorPlayerId == authorPlayerId &&
                        n.AuthorPlayer != null &&
                        n.AuthorPlayer.Room != null &&
                        n.AuthorPlayer.Room.Code == code)
            .OrderByDescending(n => n.UpdatedAt)
            .ToListAsync();
    }
}