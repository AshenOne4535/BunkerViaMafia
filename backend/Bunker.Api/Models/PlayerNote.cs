namespace Bunker.Api.Models;

public class PlayerNote
{
    public int Id { get; set; }

    // Гравець, який веде нотатки (власник)
    public Guid AuthorPlayerId { get; set; }
    public Player? AuthorPlayer { get; set; }

    // Гравець, про якого зроблено нотатку / поставлено тег
    public Guid TargetPlayerId { get; set; }
    public Player? TargetPlayer { get; set; }

    // Швидкий тег розслідування
    public InvestigationTag Tag { get; set; } = InvestigationTag.None;

    // Текст приватної нотатки
    public string NoteText { get; set; } = string.Empty;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}