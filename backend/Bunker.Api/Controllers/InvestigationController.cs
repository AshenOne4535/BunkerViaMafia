using Bunker.Api.Models;
using Bunker.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Bunker.Api.Controllers;

[ApiController]
[Route("api/rooms/{roomCode}/investigation")]
public class InvestigationController : ControllerBase
{
    private readonly InvestigationService _investigationService;

    public InvestigationController(InvestigationService investigationService)
    {
        _investigationService = investigationService;
    }

    // GET: api/rooms/{roomCode}/investigation/tags
    // Повертає список доступних швидких тегів для кнопок на смартфоні
    [HttpGet("tags")]
    public IActionResult GetQuickTags()
    {
        return Ok(_investigationService.GetAvailableTags());
    }

    // GET: api/rooms/{roomCode}/investigation/player/{authorPlayerId}
    // Повертає всі приватні нотатки та теги конкретного гравця
    [HttpGet("player/{authorPlayerId}")]
    public async Task<IActionResult> GetPlayerNotes(string roomCode, Guid authorPlayerId)
    {
        var notes = await _investigationService.GetPlayerNotesAsync(roomCode, authorPlayerId);

        var result = notes.Select(n => new
        {
            n.Id,
            n.AuthorPlayerId,
            n.TargetPlayerId,
            Tag = n.Tag.ToString(),
            n.NoteText,
            n.UpdatedAt
        });

        return Ok(result);
    }

    // POST: api/rooms/{roomCode}/investigation/notes
    // Зберігає або оновлює швидкий тег та нотатку про іншого гравця
    [HttpPost("notes")]
    public async Task<IActionResult> SaveNote(string roomCode, [FromBody] SaveInvestigationNoteRequest request)
    {
        try
        {
            var savedNote = await _investigationService.SaveOrUpdateNoteAsync(
                roomCode,
                request.AuthorPlayerId,
                request.TargetPlayerId,
                request.Tag,
                request.NoteText);

            return Ok(new
            {
                message = "Нотатку та тег успішно збережено.",
                note = new
                {
                    savedNote.Id,
                    savedNote.AuthorPlayerId,
                    savedNote.TargetPlayerId,
                    Tag = savedNote.Tag.ToString(),
                    savedNote.NoteText,
                    savedNote.UpdatedAt
                }
            });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }
}

public record SaveInvestigationNoteRequest(
    Guid AuthorPlayerId,
    Guid TargetPlayerId,
    InvestigationTag Tag,
    string? NoteText
);