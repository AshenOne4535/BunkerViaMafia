using System.ComponentModel.DataAnnotations;

namespace Bunker.Api.Models;

public class NightAction
{
    [Key]
    public int Id { get; set; }

    public Guid RoomId { get; set; }
    public Room? Room { get; set; }

    // Номер ночі / раунду
    public int RoundNumber { get; set; } = 1;

    // Гравець, який виконує нічну дію
    public Guid ActorPlayerId { get; set; }
    public Player? ActorPlayer { get; set; }

    // Ціль нічної дії (може бути null, якщо дія — Skip)
    public Guid? TargetPlayerId { get; set; }
    public Player? TargetPlayer { get; set; }

    public NightActionType ActionType { get; set; }

    // Чи вже оброблена дія після завершення ночі
    public bool IsResolved { get; set; } = false;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}