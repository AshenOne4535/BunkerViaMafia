using System.ComponentModel.DataAnnotations;

namespace Bunker.Api.Models;

public class PlayerNote
{
    [Key]
    public int Id { get; set; }

    // Gracz prowadzący prywatne notatki (właściciel)
    public Guid AuthorPlayerId { get; set; }
    public Player? AuthorPlayer { get; set; }

    // Gracz, którego dotyczy notatka i szybki tag śledztwa
    public Guid TargetPlayerId { get; set; }
    public Player? TargetPlayer { get; set; }

    // Szybki tag śledztwa (Task 22)
    public InvestigationTag Tag { get; set; } = InvestigationTag.None;

    // Treść prywatnej notatki
    [MaxLength(500)]
    public string NoteText { get; set; } = string.Empty;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
