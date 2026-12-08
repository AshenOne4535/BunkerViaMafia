using Bunker.Api.Data;
using Bunker.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Bunker.Api.Services;

public class NightActionService
{
    private readonly BunkerDbContext _context;

    public NightActionService(BunkerDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// Зберігає або оновлює нічну дію гравця у PostgreSQL для вказаного раунду.
    /// </summary>
    public async Task<NightAction> SubmitNightActionAsync(
        string roomCode,
        int roundNumber,
        Guid actorPlayerId,
        Guid? targetPlayerId,
        NightActionType actionType)
    {
        var code = roomCode.ToUpper().Trim();

        if (roundNumber < 1)
            throw new InvalidOperationException("Номер раунду має бути не менше 1.");

        var room = await _context.Rooms
            .Include(r => r.Players)
            .FirstOrDefaultAsync(r => r.Code == code);

        if (room == null)
            throw new InvalidOperationException($"Кімнату з кодом '{code}' не знайдено.");

        var actorExists = room.Players.Any(p => p.Id == actorPlayerId);
        if (!actorExists)
            throw new InvalidOperationException("Гравця, який виконує дію, не знайдено у цій кімнаті.");

        if (actionType != NightActionType.Skip)
        {
            if (targetPlayerId == null)
                throw new InvalidOperationException("Для цієї нічної дії потрібно обрати цільового гравця.");

            var targetExists = room.Players.Any(p => p.Id == targetPlayerId.Value);
            if (!targetExists)
                throw new InvalidOperationException("Цільового гравця не знайдено у цій кімнаті.");
        }

        var existingAction = await _context.NightActions
            .FirstOrDefaultAsync(na =>
                na.RoomId == room.Id &&
                na.RoundNumber == roundNumber &&
                na.ActorPlayerId == actorPlayerId);

        if (existingAction == null)
        {
            existingAction = new NightAction
            {
                RoomId = room.Id,
                RoundNumber = roundNumber,
                ActorPlayerId = actorPlayerId,
                TargetPlayerId = actionType == NightActionType.Skip ? null : targetPlayerId,
                ActionType = actionType,
                IsResolved = false,
                CreatedAt = DateTime.UtcNow
            };

            await _context.NightActions.AddAsync(existingAction);
        }
        else
        {
            if (existingAction.IsResolved)
                throw new InvalidOperationException("Нічні дії для цього раунду вже оброблено.");

            existingAction.TargetPlayerId = actionType == NightActionType.Skip ? null : targetPlayerId;
            existingAction.ActionType = actionType;
            existingAction.CreatedAt = DateTime.UtcNow;
        }

        await _context.SaveChangesAsync();
        return existingAction;
    }

    /// <summary>
    /// Повертає всі збережені нічні дії кімнати (опціонально за конкретний раунд).
    /// </summary>
    public async Task<List<NightAction>> GetRoomNightActionsAsync(string roomCode, int? roundNumber = null)
    {
        var code = roomCode.ToUpper().Trim();

        var query = _context.NightActions
            .AsNoTracking()
            .Where(na => na.Room != null && na.Room.Code == code);

        if (roundNumber.HasValue)
            query = query.Where(na => na.RoundNumber == roundNumber.Value);

        return await query
            .OrderBy(na => na.RoundNumber)
            .ThenBy(na => na.CreatedAt)
            .ToListAsync();
    }

    /// <summary>
    /// Позначає всі нічні дії раунду як оброблені (після завершення ночі).
    /// </summary>
    public async Task<int> ResolveRoundAsync(string roomCode, int roundNumber)
    {
        var code = roomCode.ToUpper().Trim();

        var actions = await _context.NightActions
            .Where(na => na.Room != null && na.Room.Code == code && na.RoundNumber == roundNumber && !na.IsResolved)
            .ToListAsync();

        foreach (var action in actions)
        {
            action.IsResolved = true;
        }

        await _context.SaveChangesAsync();
        return actions.Count;
    }
}