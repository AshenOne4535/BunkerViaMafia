using Bunker.Api.Data;
using Bunker.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Bunker.Api.Services;

public record InvestigationTagOptionDto(
    string Value,
    string Label,
    string Tone // "neutral" | "ok" | "warn" | "danger"
);

public class InvestigationService
{
    private const int MaxNoteLength = 500;
    private readonly BunkerDbContext _context;

    public InvestigationService(BunkerDbContext context)
    {
        _context = context;
    }

    public IReadOnlyList<InvestigationTagOptionDto> GetAvailableTags() =>
    [
        new(InvestigationTag.None.ToString(), "Brak tagu", "neutral"),
        new(InvestigationTag.Trusted.ToString(), "Zaufany", "ok"),
        new(InvestigationTag.Useful.ToString(), "Przydatny", "ok"),
        new(InvestigationTag.Suspicious.ToString(), "Podejrzany", "warn"),
        new(InvestigationTag.Mafia.ToString(), "Zdrajca", "danger"),
        new(InvestigationTag.VoteOut.ToString(), "Do wyrzucenia", "danger")
    ];

    public async Task<PlayerNote> SaveOrUpdateNoteAsync(
        string roomCode,
        Guid authorPlayerId,
        Guid targetPlayerId,
        InvestigationTag tag,
        string? noteText)
    {
        if (string.IsNullOrWhiteSpace(roomCode))
            throw new InvalidOperationException("Kod pokoju jest wymagany.");

        if (authorPlayerId == Guid.Empty || targetPlayerId == Guid.Empty)
            throw new InvalidOperationException("Identyfikatory graczy są wymagane.");

        if (authorPlayerId == targetPlayerId)
            throw new InvalidOperationException("Nie można zapisywać notatek śledztwa o samym sobie.");

        var code = roomCode.ToUpper().Trim();

        var playersInRoom = await _context.Players
            .AsNoTracking()
            .Where(p => p.Room != null && p.Room.Code == code &&
                        (p.Id == authorPlayerId || p.Id == targetPlayerId))
            .Select(p => p.Id)
            .ToListAsync();

        if (!playersInRoom.Contains(authorPlayerId))
            throw new InvalidOperationException("Autor notatki nie został znaleziony w podanym pokoju.");

        if (!playersInRoom.Contains(targetPlayerId))
            throw new InvalidOperationException("Wybrany gracz nie został znaleziony w podanym pokoju.");

        var normalizedText = (noteText ?? string.Empty).Trim();
        if (normalizedText.Length > MaxNoteLength)
        {
            normalizedText = normalizedText[..MaxNoteLength];
        }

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
            if (noteText != null)
            {
                existingNote.NoteText = normalizedText;
            }
            existingNote.UpdatedAt = DateTime.UtcNow;
        }

        await _context.SaveChangesAsync();
        return existingNote;
    }

    public async Task<List<PlayerNote>> GetPlayerNotesAsync(string roomCode, Guid authorPlayerId)
    {
        if (string.IsNullOrWhiteSpace(roomCode))
            throw new InvalidOperationException("Kod pokoju jest wymagany.");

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
