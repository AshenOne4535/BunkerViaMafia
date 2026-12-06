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

    // Task 22: Lista dostępnych szybkich tagów śledztwa na smartfonie
    // GET: api/rooms/{roomCode}/investigation/tags
    [HttpGet("tags")]
    public IActionResult GetQuickTags()
    {
        return Ok(_investigationService.GetAvailableTags());
    }

    // Task 22: Pobranie prywatnych notatek i tagów konkretnego gracza
    // GET: api/rooms/{roomCode}/investigation/player/{authorPlayerId}
    [HttpGet("player/{authorPlayerId:guid}")]
    public async Task<IActionResult> GetPlayerNotes(string roomCode, Guid authorPlayerId)
    {
        try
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
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message, error = ex.Message });
        }
    }

    // Task 22: Zapis lub aktualizacja szybkiego tagu i notatki o innym graczu
    // POST: api/rooms/{roomCode}/investigation/notes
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
                message = "Notatka oraz tag śledztwa zostały zapisane.",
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
            return BadRequest(new { message = ex.Message, error = ex.Message });
        }
    }
}

public record SaveInvestigationNoteRequest(
    Guid AuthorPlayerId,
    Guid TargetPlayerId,
    InvestigationTag Tag = InvestigationTag.None,
    string? NoteText = null
);
