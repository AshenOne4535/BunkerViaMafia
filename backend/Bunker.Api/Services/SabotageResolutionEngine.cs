using System.Collections.Concurrent;
using Bunker.Api.Models;

namespace Bunker.Api.Services;

public enum NightActionKind
{
    Sabotage = 1, // Zdrajca: pozbawienie głosu na następny dzień
    Protect = 2   // Lekarz: ochrona wybranego gracza przed sabotażem
}

public enum NightResolutionOutcome
{
    NoSabotage = 0,
    PlayerSilenced = 1,
    SavedByDoctor = 2
}

public sealed record NightActionRecord(
    Guid ActorPlayerId,
    SecretRole ActorRole,
    NightActionKind Kind,
    Guid TargetPlayerId,
    DateTime SubmittedAtUtc
);

public sealed record ActiveSilenceRecord(
    Guid PlayerId,
    string Nickname,
    int SabotagedOnNight,
    int SilencedOnDay,
    DateTime AppliedAtUtc
);

public sealed record NightResolutionDecision(
    NightResolutionOutcome Outcome,
    int NightDay,
    int EffectiveOnDay,
    Guid? TargetPlayerId,
    Guid? SilencedPlayerId,
    bool WasBlockedByDoctor,
    int SabotageVotesCount
);

/// <summary>
/// Task 25: Deterministyczny silnik rozstrzygania nocnego sabotażu i czasowej utraty głosu.
/// </summary>
public static class SabotageResolutionEngine
{
    public static NightResolutionDecision ResolveNight(
        int nightDay,
        int effectiveOnDay,
        IReadOnlyCollection<NightActionRecord> actions)
    {
        var sabotageActions = actions
            .Where(a => a.Kind == NightActionKind.Sabotage)
            .ToList();

        if (sabotageActions.Count == 0)
        {
            return new NightResolutionDecision(
                NightResolutionOutcome.NoSabotage,
                nightDay,
                effectiveOnDay,
                TargetPlayerId: null,
                SilencedPlayerId: null,
                WasBlockedByDoctor: false,
                SabotageVotesCount: 0
            );
        }

        // Gdy w pokoju jest kilku Zdrajców (7-8 graczy), wybieramy cel z największą liczbą wskazań;
        // przy remisie decyduje najpóźniejszy zatwierdzony wybór.
        var winningGroup = sabotageActions
            .GroupBy(a => a.TargetPlayerId)
            .OrderByDescending(g => g.Count())
            .ThenByDescending(g => g.Max(a => a.SubmittedAtUtc))
            .First();

        var chosenVictimId = winningGroup.Key;
        var votesCount = winningGroup.Count();

        var isProtectedByDoctor = actions.Any(a =>
            a.Kind == NightActionKind.Protect &&
            a.TargetPlayerId == chosenVictimId);

        if (isProtectedByDoctor)
        {
            return new NightResolutionDecision(
                NightResolutionOutcome.SavedByDoctor,
                nightDay,
                effectiveOnDay,
                TargetPlayerId: chosenVictimId,
                SilencedPlayerId: null,
                WasBlockedByDoctor: true,
                SabotageVotesCount: votesCount
            );
        }

        return new NightResolutionDecision(
            NightResolutionOutcome.PlayerSilenced,
            nightDay,
            effectiveOnDay,
            TargetPlayerId: chosenVictimId,
            SilencedPlayerId: chosenVictimId,
            WasBlockedByDoctor: false,
            SabotageVotesCount: votesCount
        );
    }
}

/// <summary>
/// Task 25: Bezpieczny wątkowo magazyn bieżących akcji nocnych oraz metadanych aktywnego wyciszenia.
/// Stan samego wyciszenia (Player.IsSilenced) jest dodatkowo zapisywany w bazie PostgreSQL.
/// </summary>
public sealed class NightSabotageTracker
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, NightActionRecord>> _pendingNightActions =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, ActiveSilenceRecord>> _activeSilences =
        new(StringComparer.OrdinalIgnoreCase);

    public bool TryRecordAction(string roomCode, int nightDay, NightActionRecord action)
    {
        var key = BuildNightKey(roomCode, nightDay);
        var nightMap = _pendingNightActions.GetOrAdd(key, _ => new ConcurrentDictionary<Guid, NightActionRecord>());
        return nightMap.TryAdd(action.ActorPlayerId, action);
    }

    public IReadOnlyList<NightActionRecord> GetNightActions(string roomCode, int nightDay)
    {
        var key = BuildNightKey(roomCode, nightDay);
        if (_pendingNightActions.TryGetValue(key, out var nightMap))
        {
            return nightMap.Values.ToArray();
        }
        return [];
    }

    public IReadOnlyList<NightActionRecord> ConsumeNightActions(string roomCode, int nightDay)
    {
        var key = BuildNightKey(roomCode, nightDay);
        if (_pendingNightActions.TryRemove(key, out var nightMap))
        {
            return nightMap.Values.ToArray();
        }
        return [];
    }

    public void ClearPendingActionsForRoom(string roomCode)
    {
        var prefix = $"{roomCode.ToUpperInvariant()}:";
        foreach (var key in _pendingNightActions.Keys)
        {
            if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                _pendingNightActions.TryRemove(key, out _);
            }
        }
    }

    public void SetSilenced(string roomCode, ActiveSilenceRecord record)
    {
        var key = roomCode.ToUpperInvariant();
        var map = _activeSilences.GetOrAdd(key, _ => new ConcurrentDictionary<Guid, ActiveSilenceRecord>());
        map[record.PlayerId] = record;
    }

    public IReadOnlyDictionary<Guid, ActiveSilenceRecord> GetSilencedMap(string roomCode)
    {
        var key = roomCode.ToUpperInvariant();
        if (_activeSilences.TryGetValue(key, out var map))
        {
            return new Dictionary<Guid, ActiveSilenceRecord>(map);
        }
        return new Dictionary<Guid, ActiveSilenceRecord>();
    }

    public void ClearSilenced(string roomCode)
    {
        _activeSilences.TryRemove(roomCode.ToUpperInvariant(), out _);
    }

    private static string BuildNightKey(string roomCode, int nightDay) =>
        $"{roomCode.ToUpperInvariant()}:{nightDay}";
}
