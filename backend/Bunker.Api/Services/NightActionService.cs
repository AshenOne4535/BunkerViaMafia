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
    /// Task 29: Zapisuje lub aktualizuje akcję nocną gracza w bazie PostgreSQL dla wskazanej nocy.
    /// </summary>
    public async Task<NightAction> SubmitNightActionAsync(
        string roomCode,
        int roundNumber,
        Guid actorPlayerId,
        Guid? targetPlayerId,
        NightActionType actionType)
    {
        if (string.IsNullOrWhiteSpace(roomCode))
            throw new InvalidOperationException("Kod pokoju jest wymagany.");

        var code = roomCode.ToUpper().Trim();

        if (roundNumber < 1)
            throw new InvalidOperationException("Numer rundy nocnej musi być większy lub równy 1.");

        var room = await _context.Rooms
            .Include(r => r.Players)
            .FirstOrDefaultAsync(r => r.Code == code);

        if (room == null)
            throw new InvalidOperationException($"Pokój o kodzie '{code}' nie został znaleziony.");

        var actorExists = room.Players.Any(p => p.Id == actorPlayerId);
        if (!actorExists)
            throw new InvalidOperationException("Gracz wykonujący akcję nie należy do tego pokoju.");

        if (actionType != NightActionType.Skip)
        {
            if (targetPlayerId == null)
                throw new InvalidOperationException("Dla tej akcji nocnej należy wskazać cel.");

            var targetExists = room.Players.Any(p => p.Id == targetPlayerId.Value);
            if (!targetExists)
                throw new InvalidOperationException("Wybrany cel nie znajduje się w tym pokoju.");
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
                throw new InvalidOperationException("Akcje nocne dla tej rundy zostały już rozstrzygnięte.");

            existingAction.TargetPlayerId = actionType == NightActionType.Skip ? null : targetPlayerId;
            existingAction.ActionType = actionType;
            existingAction.CreatedAt = DateTime.UtcNow;
        }

        await _context.SaveChangesAsync();
        return existingAction;
    }

    /// <summary>
    /// Pobiera wszystkie zapisane akcje nocne dla pokoju (opcjonalnie dla konkretnej nocy).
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
    /// Oznacza wszystkie akcje nocne danej rundy jako rozstrzygnięte (po zakończeniu nocy).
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
