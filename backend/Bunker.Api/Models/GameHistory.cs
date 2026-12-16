using System.ComponentModel.DataAnnotations;

namespace Bunker.Api.Models;

public class GameHistory
{
    [Key]
    public int Id { get; set; }

    [Required]
    [MaxLength(10)]
    public string RoomCode { get; set; } = string.Empty;

    public GameWinnerTeam WinnerTeam { get; set; }

    public int RoundsPlayed { get; set; }

    public int TotalPlayers { get; set; }

    // Migawka graczy, ich ról oraz kart cech w momencie zakończenia rozgrywki (JSON)
    public string PlayersSummaryJson { get; set; } = "[]";

    [MaxLength(500)]
    public string? SummaryNote { get; set; }

    public DateTime FinishedAt { get; set; } = DateTime.UtcNow;
}
