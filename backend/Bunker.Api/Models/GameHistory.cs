namespace Bunker.Api.Models;

public class GameHistory
{
    public int Id { get; set; }

    public string RoomCode { get; set; } = string.Empty;

    public GameWinnerTeam WinnerTeam { get; set; }

    public int RoundsPlayed { get; set; }

    public int TotalPlayers { get; set; }

    // Знімок гравців та їхніх карток на момент завершення гри (JSON)
    public string PlayersSummaryJson { get; set; } = "[]";

    public string? SummaryNote { get; set; }

    public DateTime FinishedAt { get; set; } = DateTime.UtcNow;
}