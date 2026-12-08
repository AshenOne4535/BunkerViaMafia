using System.Collections.Concurrent;
using Bunker.Api.Models;

namespace Bunker.Api.Services;

public enum NightActionKind
{
    Sabotage = 1,    // Zdrajca: pozbawienie głosu na następny dzień
    Protect = 2,     // Lekarz: ochrona wybranego gracza przed sabotażem
    Investigate = 3  // Naukowiec: śledztwo (sprawdzenie, czy gracz jest Zdrajcą)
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

public sealed record HiddenTraitHintDto(
    string Category,
    string CategoryNamePl,
    string Value
);

public sealed record ScientistInvestigationResultDto(
    string RoomCode,
    int NightDay,
    int EffectiveOnDay,
    Guid ScientistPlayerId,
    Guid TargetPlayerId,
    string TargetNickname,
    bool IsTraitor,
    string Verdict,       // "Traitor" | "Innocent"
    string VerdictPl,     // "ZAGROŻENIE: ZDRAJCA" | "CZYSTY: NIEWINNY"
    HiddenTraitHintDto? DiscoveredHiddenTrait,
    string SummaryMessage,
    DateTime ResolvedAtUtc
);

// Task 30: Zunifikowany prywatny wynik roli dostarczany przez SignalR po rozstrzygnięciu Nocy
public sealed record PrivateNightRoleResultDto(
    string RoomCode,
    int NightDay,
    int EffectiveOnDay,
    SecretRole Role,
    string EventType,     // "ScientistInvestigationResult" | "DoctorProtectionResult" | "TraitorSabotageResult"
    string TitlePl,
    string MessagePl,
    string Tone,          // "ok" | "warn" | "danger"
    Guid? TargetPlayerId,
    string? TargetNickname,
    bool? IsTraitor = null,
    HiddenTraitHintDto? DiscoveredHiddenTrait = null,
    bool? PreventedSabotage = null,
    DateTime? CreatedAtUtc = null
);

// Task 30: Publiczny kontrakt „Raportu Porannego” dla ekranu Hosta (TV) — zero spoilerów ról i celów
public sealed record MorningReportDto(
    string RoomCode,
    int Night,
    int NextDay,
    string NextPhase,     // "DayDiscussion" | "FinalVoting"
    string Sabotage,      // "hit" | "blocked" | "none"
    Guid? VictimId,
    string? VictimNickname,
    bool DoctorPresent,
    bool DoctorActed,
    bool ScientistPresent,
    bool? ScientistUsed,
    string SummaryMessage,
    bool AwaitingHostAck,
    DateTime ResolvedAtUtc
);

// Task 30: Postęp gotowości telefonów w fazie Nocy dla ekranu Hosta (TV)
public sealed record NightProgressDto(
    string RoomCode,
    int NightDay,
    int ReadyPhonesCount,
    int TotalPlayersCount,
    bool AllPhonesReady,
    int SubmittedActionsCount,
    int ExpectedActionsCount,
    bool AllNightActionsSubmitted
);

public sealed record DoctorProtectionOutcome(
    Guid DoctorPlayerId,
    Guid ProtectedPlayerId,
    bool PreventedSabotage
);

public sealed record ScientistInvestigationRequest(
    Guid ScientistPlayerId,
    Guid TargetPlayerId
);

public sealed record NightResolutionDecision(
    NightResolutionOutcome Outcome,
    int NightDay,
    int EffectiveOnDay,
    Guid? TargetPlayerId,
    Guid? SilencedPlayerId,
    bool WasBlockedByDoctor,
    int SabotageVotesCount,
    IReadOnlyList<DoctorProtectionOutcome> DoctorOutcomes,
    IReadOnlyList<ScientistInvestigationRequest> InvestigationRequests
);

/// <summary>
/// Task 25 &amp; Task 26: Deterministyczny silnik rozstrzygania całej Nocy
/// (Sabotaż Zdrajcy vs Ochrona Lekarza + Śledztwo Naukowca).
/// </summary>
public static class SabotageResolutionEngine
{
    public static NightResolutionDecision ResolveNight(
        int nightDay,
        int effectiveOnDay,
        IReadOnlyList<NightActionRecord> actions)
    {
        var sabotageActions = actions
            .Where(a => a.Kind == NightActionKind.Sabotage)
            .ToList();

        var protectActions = actions
            .Where(a => a.Kind == NightActionKind.Protect)
            .ToList();

        var investigationRequests = actions
            .Where(a => a.Kind == NightActionKind.Investigate)
            .OrderBy(a => a.SubmittedAtUtc)
            .Select(a => new ScientistInvestigationRequest(a.ActorPlayerId, a.TargetPlayerId))
            .ToList();

        if (sabotageActions.Count == 0)
        {
            var quietDoctorOutcomes = protectActions
                .Select(p => new DoctorProtectionOutcome(p.ActorPlayerId, p.TargetPlayerId, PreventedSabotage: false))
                .ToList();

            return new NightResolutionDecision(
                NightResolutionOutcome.NoSabotage,
                nightDay,
                effectiveOnDay,
                TargetPlayerId: null,
                SilencedPlayerId: null,
                WasBlockedByDoctor: false,
                SabotageVotesCount: 0,
                DoctorOutcomes: quietDoctorOutcomes,
                InvestigationRequests: investigationRequests
            );
        }

        // Przy wielu Zdrajcach (8+ graczy) decyduje większość głosów,
        // a przy remisie wygrywa wcześniej zatwierdzony cel (deterministyczny tie-breaker).
        var winningGroup = sabotageActions
            .GroupBy(a => a.TargetPlayerId)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Min(a => a.SubmittedAtUtc))
            .First();

        var chosenVictimId = winningGroup.Key;
        var votesCount = winningGroup.Count();

        var doctorOutcomes = protectActions
            .Select(p => new DoctorProtectionOutcome(
                p.ActorPlayerId,
                p.TargetPlayerId,
                PreventedSabotage: p.TargetPlayerId == chosenVictimId))
            .ToList();

        var isProtectedByDoctor = doctorOutcomes.Any(d => d.PreventedSabotage);

        if (isProtectedByDoctor)
        {
            return new NightResolutionDecision(
                NightResolutionOutcome.SavedByDoctor,
                nightDay,
                effectiveOnDay,
                TargetPlayerId: chosenVictimId,
                SilencedPlayerId: null,
                WasBlockedByDoctor: true,
                SabotageVotesCount: votesCount,
                DoctorOutcomes: doctorOutcomes,
                InvestigationRequests: investigationRequests
            );
        }

        return new NightResolutionDecision(
            NightResolutionOutcome.PlayerSilenced,
            nightDay,
            effectiveOnDay,
            TargetPlayerId: chosenVictimId,
            SilencedPlayerId: chosenVictimId,
            WasBlockedByDoctor: false,
            SabotageVotesCount: votesCount,
            DoctorOutcomes: doctorOutcomes,
            InvestigationRequests: investigationRequests
        );
    }

    public static bool IsActiveNightRole(SecretRole role) =>
        role is SecretRole.Traitor or SecretRole.Doctor or SecretRole.Scientist;
}

/// <summary>
/// Task 25, 26 &amp; 30: Bezpieczny wątkowo magazyn bieżących akcji nocnych, gotowości telefonów,
/// historii ochrony Lekarza, prywatnych wyników ról, Raportu Porannego oraz metadanych wyciszenia.
/// </summary>
public sealed class NightSabotageTracker
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, NightActionRecord>> _pendingNightActions =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, DateTime>> _readyPhones =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, ActiveSilenceRecord>> _activeSilences =
        new(StringComparer.OrdinalIgnoreCase);

    // Ostatni cel ochrony Lekarza per pokój (key: "ROOM:DOCTOR_GUID" -> (LastNightDay, TargetPlayerId))
    private readonly ConcurrentDictionary<string, (int NightDay, Guid TargetPlayerId)> _doctorLastProtection =
        new(StringComparer.OrdinalIgnoreCase);

    // Prywatne wyniki śledztwa Naukowca per pokój (key: "ROOM:SCIENTIST_GUID" -> lista wyników)
    private readonly ConcurrentDictionary<string, List<ScientistInvestigationResultDto>> _scientistInvestigations =
        new(StringComparer.OrdinalIgnoreCase);

    // Prywatne wyniki ról (Lekarz, Zdrajca, Naukowiec) per pokój (key: "ROOM:PLAYER_GUID" -> lista wyników)
    private readonly ConcurrentDictionary<string, List<PrivateNightRoleResultDto>> _privateRoleResults =
        new(StringComparer.OrdinalIgnoreCase);

    // Publiczne podsumowanie ostatniej rozstrzygniętej nocy per pokój (bez spoilerów ról)
    private readonly ConcurrentDictionary<string, NightResolutionResultDto> _lastResolution =
        new(StringComparer.OrdinalIgnoreCase);

    // Task 30: Bieżący „Raport Poranny” per pokój (z flagą AwaitingHostAck dla ekranu TV)
    private readonly ConcurrentDictionary<string, MorningReportDto> _morningReports =
        new(StringComparer.OrdinalIgnoreCase);

    public bool TryRecordAction(string roomCode, int nightDay, NightActionRecord action)
    {
        var key = BuildNightKey(roomCode, nightDay);
        var nightMap = _pendingNightActions.GetOrAdd(key, _ => new ConcurrentDictionary<Guid, NightActionRecord>());
        var added = nightMap.TryAdd(action.ActorPlayerId, action);
        if (added)
        {
            MarkPhoneReady(roomCode, nightDay, action.ActorPlayerId, action.SubmittedAtUtc);
        }
        return added;
    }

    public bool MarkPhoneReady(string roomCode, int nightDay, Guid playerId, DateTime readyAtUtc)
    {
        var key = BuildNightKey(roomCode, nightDay);
        var readyMap = _readyPhones.GetOrAdd(key, _ => new ConcurrentDictionary<Guid, DateTime>());
        return readyMap.TryAdd(playerId, readyAtUtc);
    }

    public bool IsPhoneReady(string roomCode, int nightDay, Guid playerId)
    {
        var key = BuildNightKey(roomCode, nightDay);
        return _readyPhones.TryGetValue(key, out var readyMap) && readyMap.ContainsKey(playerId);
    }

    public int GetReadyPhonesCount(string roomCode, int nightDay)
    {
        var key = BuildNightKey(roomCode, nightDay);
        return _readyPhones.TryGetValue(key, out var readyMap) ? readyMap.Count : 0;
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
        _readyPhones.TryRemove(key, out _);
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
        foreach (var key in _readyPhones.Keys)
        {
            if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                _readyPhones.TryRemove(key, out _);
            }
        }
    }

    public void SetDoctorLastProtection(string roomCode, Guid doctorPlayerId, int nightDay, Guid targetPlayerId)
    {
        var key = BuildPlayerKey(roomCode, doctorPlayerId);
        _doctorLastProtection[key] = (nightDay, targetPlayerId);
    }

    public Guid? GetDoctorPreviousNightTarget(string roomCode, Guid doctorPlayerId, int currentNightDay)
    {
        var key = BuildPlayerKey(roomCode, doctorPlayerId);
        if (_doctorLastProtection.TryGetValue(key, out var entry) && entry.NightDay == currentNightDay - 1)
        {
            return entry.TargetPlayerId;
        }
        return null;
    }

    public void AddScientistInvestigation(string roomCode, ScientistInvestigationResultDto result)
    {
        var key = BuildPlayerKey(roomCode, result.ScientistPlayerId);
        var list = _scientistInvestigations.GetOrAdd(key, _ => new List<ScientistInvestigationResultDto>());
        lock (list)
        {
            list.Add(result);
        }
    }

    public IReadOnlyList<ScientistInvestigationResultDto> GetScientistInvestigations(string roomCode, Guid scientistPlayerId)
    {
        var key = BuildPlayerKey(roomCode, scientistPlayerId);
        if (_scientistInvestigations.TryGetValue(key, out var list))
        {
            lock (list)
            {
                return list.ToArray();
            }
        }
        return [];
    }

    public bool HasScientistInvestigatedTarget(string roomCode, Guid scientistPlayerId, Guid targetPlayerId)
    {
        var history = GetScientistInvestigations(roomCode, scientistPlayerId);
        return history.Any(r => r.TargetPlayerId == targetPlayerId);
    }

    public void AddPrivateRoleResult(string roomCode, Guid playerId, PrivateNightRoleResultDto result)
    {
        var key = BuildPlayerKey(roomCode, playerId);
        var list = _privateRoleResults.GetOrAdd(key, _ => new List<PrivateNightRoleResultDto>());
        lock (list)
        {
            list.Add(result);
        }
    }

    public IReadOnlyList<PrivateNightRoleResultDto> GetPrivateRoleResults(string roomCode, Guid playerId)
    {
        var key = BuildPlayerKey(roomCode, playerId);
        if (_privateRoleResults.TryGetValue(key, out var list))
        {
            lock (list)
            {
                return list.ToArray();
            }
        }
        return [];
    }

    public void SetLastResolution(string roomCode, NightResolutionResultDto resolution)
    {
        _lastResolution[roomCode.ToUpperInvariant()] = resolution;
    }

    public NightResolutionResultDto? GetLastResolution(string roomCode)
    {
        _lastResolution.TryGetValue(roomCode.ToUpperInvariant(), out var res);
        return res;
    }

    public void SetMorningReport(string roomCode, MorningReportDto report)
    {
        _morningReports[roomCode.ToUpperInvariant()] = report;
    }

    public MorningReportDto? GetMorningReport(string roomCode)
    {
        _morningReports.TryGetValue(roomCode.ToUpperInvariant(), out var report);
        return report;
    }

    public MorningReportDto? AcknowledgeMorningReport(string roomCode)
    {
        var key = roomCode.ToUpperInvariant();
        if (_morningReports.TryGetValue(key, out var existing))
        {
            var updated = existing with { AwaitingHostAck = false };
            _morningReports[key] = updated;
            return updated;
        }
        return null;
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

    public void ResetRoomState(string roomCode)
    {
        ClearPendingActionsForRoom(roomCode);
        ClearSilenced(roomCode);
        _lastResolution.TryRemove(roomCode.ToUpperInvariant(), out _);
        _morningReports.TryRemove(roomCode.ToUpperInvariant(), out _);

        var prefix = $"{roomCode.ToUpperInvariant()}:";
        foreach (var key in _doctorLastProtection.Keys)
        {
            if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                _doctorLastProtection.TryRemove(key, out _);
        }

        foreach (var key in _scientistInvestigations.Keys)
        {
            if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                _scientistInvestigations.TryRemove(key, out _);
        }

        foreach (var key in _privateRoleResults.Keys)
        {
            if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                _privateRoleResults.TryRemove(key, out _);
        }
    }

    private static string BuildNightKey(string roomCode, int nightDay) =>
        $"{roomCode.ToUpperInvariant()}:{nightDay}";

    private static string BuildPlayerKey(string roomCode, Guid playerId) =>
        $"{roomCode.ToUpperInvariant()}:{playerId:D}";
}
