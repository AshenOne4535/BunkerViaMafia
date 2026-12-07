using Bunker.Api.Data;
using Bunker.Api.Hubs;
using Bunker.Api.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Bunker.Api.Services;

public record SilencedPlayerDto(
    Guid PlayerId,
    string Nickname,
    bool IsSilenced,
    int? SabotagedOnNight,
    int? SilencedOnDay,
    string ExpiresWhen
);

public record SubmitNightActionResultDto(
    string RoomCode,
    int NightDay,
    NightActionKind ActionKind,
    Guid ActorPlayerId,
    Guid TargetPlayerId,
    string TargetNickname,
    string Message,
    DateTime SubmittedAtUtc,
    int SubmittedActionsCount,
    int ExpectedActionsCount,
    bool AllNightActionsSubmitted
);

public record NightResolutionResultDto(
    string RoomCode,
    NightResolutionOutcome Outcome,
    int NightDay,
    int EffectiveOnDay,
    Guid? SilencedPlayerId,
    string? SilencedPlayerNickname,
    bool WasBlockedByDoctor,
    string SummaryMessage,
    bool DoctorActed = false,
    bool ScientistActed = false,
    DateTime? ResolvedAtUtc = null
);

public record MyNightActionDto(
    NightActionKind ActionKind,
    Guid TargetPlayerId,
    string TargetNickname,
    DateTime SubmittedAtUtc
);

public record NightStatusDto(
    string RoomCode,
    GamePhase CurrentPhase,
    int CurrentDay,
    bool IsNightActive,
    int SubmittedActionsCount,
    int ExpectedActionsCount,
    bool AllNightActionsSubmitted,
    MyNightActionDto? MySubmittedAction,
    IReadOnlyList<Guid> BlockedTargetIds,
    IReadOnlyList<ScientistInvestigationResultDto> MyInvestigationHistory,
    IReadOnlyList<SilencedPlayerDto> SilencedPlayers,
    NightResolutionResultDto? LastNightResolution
);

public record PlayerSilenceStatusDto(
    string RoomCode,
    Guid PlayerId,
    string Nickname,
    bool IsSilenced,
    bool CanSpeak,
    bool CanRevealCards,
    GamePhase CurrentPhase,
    int CurrentDay,
    int? SabotagedOnNight,
    int? SilencedOnDay,
    string Message
);

public interface INightSabotageService
{
    Task<SubmitNightActionResultDto> SubmitNightActionAsync(
        string roomCode,
        Guid playerId,
        Guid targetPlayerId,
        SecretRole? requiredRole = null);
    Task<NightResolutionResultDto> ResolveNightSabotageForRoomAsync(
        Room room,
        int nightDay,
        int effectiveOnDay,
        bool applySilence = true);
    Task<IReadOnlyList<SilencedPlayerDto>> RestoreSilencedPlayersForRoomAsync(
        Room room,
        int endedDay,
        bool broadcast = true);
    Task<NightStatusDto> GetNightStatusAsync(string roomCode, Guid? playerId = null);
    Task<IReadOnlyList<ScientistInvestigationResultDto>> GetScientistInvestigationsAsync(
        string roomCode,
        Guid scientistPlayerId);
    Task<IReadOnlyList<SilencedPlayerDto>> GetSilencedPlayersAsync(string roomCode);
    Task<PlayerSilenceStatusDto> GetPlayerSilenceStatusAsync(string roomCode, Guid playerId);
    Task<IReadOnlyList<SilencedPlayerDto>> ClearSilenceAsync(string roomCode);
    void ClearPendingNightActions(string roomCode);
    void ResetRoomNightState(string roomCode);
}

public class NightSabotageService : INightSabotageService
{
    private readonly BunkerDbContext _db;
    private readonly NightSabotageTracker _tracker;
    private readonly IGameEventService _eventService;
    private readonly IHubContext<GameHub> _hubContext;

    public NightSabotageService(
        BunkerDbContext db,
        NightSabotageTracker tracker,
        IGameEventService eventService,
        IHubContext<GameHub> hubContext)
    {
        _db = db;
        _tracker = tracker;
        _eventService = eventService;
        _hubContext = hubContext;
    }

    public async Task<SubmitNightActionResultDto> SubmitNightActionAsync(
        string roomCode,
        Guid playerId,
        Guid targetPlayerId,
        SecretRole? requiredRole = null)
    {
        if (playerId == Guid.Empty || targetPlayerId == Guid.Empty)
            throw new InvalidOperationException("Identyfikator gracza i celu są wymagane.");

        var room = await GetRequiredRoomWithPlayersAsync(roomCode);

        if (room.CurrentPhase != GamePhase.NightActions)
            throw new InvalidOperationException("Akcje nocne można wykonywać wyłącznie podczas fazy Nocy.");

        var actor = room.Players.FirstOrDefault(p => p.Id == playerId);
        if (actor == null)
            throw new InvalidOperationException("Gracz wykonujący akcję nie należy do tego pokoju.");

        if (requiredRole.HasValue && actor.Role != requiredRole.Value)
            throw new InvalidOperationException($"Ta akcja jest dostępna wyłącznie dla roli {GetPolishRoleName(requiredRole.Value)}.");

        var target = room.Players.FirstOrDefault(p => p.Id == targetPlayerId);
        if (target == null)
            throw new InvalidOperationException("Wybrany cel nie znajduje się w tym pokoju.");

        NightActionKind actionKind;
        switch (actor.Role)
        {
            case SecretRole.Traitor:
                if (playerId == targetPlayerId)
                    throw new InvalidOperationException("Zdrajca nie może sabotować samego siebie.");

                var hasNonTraitors = room.Players.Any(p => p.Role != SecretRole.Traitor);
                if (target.Role == SecretRole.Traitor && hasNonTraitors)
                    throw new InvalidOperationException("Zdrajca nie może sabotować innego Zdrajcy.");

                actionKind = NightActionKind.Sabotage;
                break;

            case SecretRole.Doctor:
                // Lekarz może chronić dowolnego gracza (w tym siebie), ale nie tego samego dwie noce z rzędu
                var previousTargetId = _tracker.GetDoctorPreviousNightTarget(room.Code, actor.Id, room.CurrentDay);
                if (previousTargetId.HasValue && previousTargetId.Value == target.Id)
                    throw new InvalidOperationException("Lekarz nie może chronić tego samego gracza dwie noce z rzędu.");

                actionKind = NightActionKind.Protect;
                break;

            case SecretRole.Scientist:
                if (playerId == targetPlayerId)
                    throw new InvalidOperationException("Naukowiec nie może przeprowadzić śledztwa wobec samego siebie.");

                if (_tracker.HasScientistInvestigatedTarget(room.Code, actor.Id, target.Id))
                    throw new InvalidOperationException($"Gracz {target.Nickname} został już wcześniej zbadany w trakcie Twojego śledztwa.");

                actionKind = NightActionKind.Investigate;
                break;

            default:
                throw new InvalidOperationException("Twoja rola nie posiada aktywnej akcji nocnej.");
        }

        var now = DateTime.UtcNow;
        var record = new NightActionRecord(
            actor.Id,
            actor.Role,
            actionKind,
            target.Id,
            now
        );

        if (!_tracker.TryRecordAction(room.Code, room.CurrentDay, record))
        {
            throw new InvalidOperationException("W tej nocy już zatwierdziłeś swój wybór — nie można go zmienić.");
        }

        // Jeśli w pokoju jest kilku Zdrajców, informujemy wyłącznie pozostałych Zdrajców na ich telefony
        if (actionKind == NightActionKind.Sabotage)
        {
            var fellowTraitors = room.Players
                .Where(p => p.Role == SecretRole.Traitor && p.Id != actor.Id && !string.IsNullOrEmpty(p.ConnectionId))
                .ToList();

            foreach (var fellow in fellowTraitors)
            {
                await _hubContext.Clients.Client(fellow.ConnectionId!).SendAsync("TraitorTargetSelected", new
                {
                    roomCode = room.Code,
                    nightDay = room.CurrentDay,
                    byPlayerId = actor.Id,
                    byNickname = actor.Nickname,
                    targetPlayerId = target.Id,
                    targetNickname = target.Nickname
                });
            }
        }

        var submittedCount = _tracker.GetNightActions(room.Code, room.CurrentDay).Count;
        var expectedCount = CountExpectedNightActors(room);
        var allSubmitted = expectedCount > 0 && submittedCount >= expectedCount;

        // Publiczne powiadomienie o postępie nocy (bez zdradzania ról ani celów)
        await _hubContext.Clients.Group(room.Code).SendAsync("NightProgressUpdated", new
        {
            roomCode = room.Code,
            nightDay = room.CurrentDay,
            submittedActionsCount = submittedCount,
            expectedActionsCount = expectedCount,
            allNightActionsSubmitted = allSubmitted
        });

        var confirmationMessage = actionKind switch
        {
            NightActionKind.Sabotage =>
                $"Cel sabotażu ({target.Nickname}) został zapisany. Utrata głosu zadziała o świcie.",
            NightActionKind.Protect =>
                target.Id == actor.Id
                    ? "Ochrona medyczna na siebie została zapisana na tę noc."
                    : $"Ochrona medyczna dla gracza {target.Nickname} została zapisana na tę noc.",
            NightActionKind.Investigate =>
                $"Zlecono nocne śledztwo wobec gracza {target.Nickname}. Wynik otrzymasz o świcie.",
            _ => "Akcja nocna została zapisana."
        };

        return new SubmitNightActionResultDto(
            room.Code,
            room.CurrentDay,
            actionKind,
            actor.Id,
            target.Id,
            target.Nickname,
            confirmationMessage,
            now,
            submittedCount,
            expectedCount,
            allSubmitted
        );
    }

    public async Task<NightResolutionResultDto> ResolveNightSabotageForRoomAsync(
        Room room,
        int nightDay,
        int effectiveOnDay,
        bool applySilence = true)
    {
        var actions = _tracker.ConsumeNightActions(room.Code, nightDay);
        var decision = SabotageResolutionEngine.ResolveNight(nightDay, effectiveOnDay, actions);

        // Zawsze zaczynamy nowy etap od czystego stanu wyciszeń przed nałożeniem wyniku bieżącej nocy
        _tracker.ClearSilenced(room.Code);
        foreach (var player in room.Players)
        {
            player.IsSilenced = false;
        }

        var now = DateTime.UtcNow;

        // 1. Zapisujemy historię ochrony Lekarza (blokada ochrony tej samej osoby dwie noce z rzędu)
        foreach (var docOutcome in decision.DoctorOutcomes)
        {
            _tracker.SetDoctorLastProtection(room.Code, docOutcome.DoctorPlayerId, nightDay, docOutcome.ProtectedPlayerId);
        }

        // 2. Nakładamy czasową utratę głosu, jeśli sabotaż nie został zablokowany przez Lekarza i wchodzimy w Dzień
        Player? silencedVictim = null;
        if (applySilence &&
            decision.Outcome == NightResolutionOutcome.PlayerSilenced &&
            decision.SilencedPlayerId.HasValue)
        {
            silencedVictim = room.Players.FirstOrDefault(p => p.Id == decision.SilencedPlayerId.Value);
            if (silencedVictim != null)
            {
                silencedVictim.IsSilenced = true;
                _tracker.SetSilenced(room.Code, new ActiveSilenceRecord(
                    silencedVictim.Id,
                    silencedVictim.Nickname,
                    nightDay,
                    effectiveOnDay,
                    now
                ));
            }
        }

        await _db.SaveChangesAsync();

        // 3. Rozstrzygamy śledztwo Naukowca (prywatny raport: czy cel jest Zdrajcą + opcjonalna wskazówka ukrytej cechy)
        var investigationReports = await ResolveScientistInvestigationsAsync(
            room,
            nightDay,
            effectiveOnDay,
            decision.InvestigationRequests,
            now);

        // 4. Prywatne powiadomienia dla Lekarza (czy ochrona zadziałała)
        await NotifyDoctorsAsync(room, nightDay, effectiveOnDay, decision.DoctorOutcomes);

        // 5. Publiczne zdarzenie w Feedzie + powiadomienia SignalR o wyniku nocy (bez ujawniania ról!)
        string summaryMessage;
        var silencedList = new List<SilencedPlayerDto>();
        var effectiveOutcome = !applySilence && decision.Outcome == NightResolutionOutcome.PlayerSilenced
            ? NightResolutionOutcome.NoSabotage
            : silencedVictim != null
                ? NightResolutionOutcome.PlayerSilenced
                : decision.Outcome;

        if (silencedVictim != null)
        {
            summaryMessage =
                $"Nocny sabotaż! Gracz {silencedVictim.Nickname} został pozbawiony głosu na cały Dzień {effectiveOnDay} (nadal może odkrywać karty cech).";

            var silencedDto = new SilencedPlayerDto(
                silencedVictim.Id,
                silencedVictim.Nickname,
                IsSilenced: true,
                SabotagedOnNight: nightDay,
                SilencedOnDay: effectiveOnDay,
                ExpiresWhen: $"Koniec Dnia {effectiveOnDay}"
            );
            silencedList.Add(silencedDto);

            await _eventService.AddEventForRoomAsync(
                room,
                GameEventType.PlayerSilenced,
                summaryMessage,
                silencedVictim.Id,
                silencedVictim.Nickname
            );

            await _hubContext.Clients.Group(room.Code).SendAsync("PlayerSilenced", new
            {
                roomCode = room.Code,
                playerId = silencedVictim.Id,
                nickname = silencedVictim.Nickname,
                sabotagedOnNight = nightDay,
                day = effectiveOnDay,
                isSilenced = true,
                canRevealCards = true,
                expiresWhen = silencedDto.ExpiresWhen,
                message = summaryMessage
            });

            if (!string.IsNullOrEmpty(silencedVictim.ConnectionId))
            {
                await _hubContext.Clients.Client(silencedVictim.ConnectionId).SendAsync("YouWereSilenced", new
                {
                    roomCode = room.Code,
                    playerId = silencedVictim.Id,
                    day = effectiveOnDay,
                    isSilenced = true,
                    canRevealCards = true,
                    message = $"Padłeś ofiarą sabotażu! W Dniu {effectiveOnDay} nie możesz zabierać głosu w dyskusji, ale nadal możesz odsłonić swoją kartę cechy."
                });
            }
        }
        else if (decision.Outcome == NightResolutionOutcome.SavedByDoctor)
        {
            summaryMessage =
                $"Nocny sabotaż został udaremniony dzięki interwencji Lekarza — nikt nie stracił głosu w Dniu {effectiveOnDay}!";

            await _eventService.AddEventForRoomAsync(
                room,
                GameEventType.NightAction,
                summaryMessage
            );
        }
        else
        {
            summaryMessage = applySilence
                ? $"Noc {nightDay} minęła spokojnie — żaden z ocalałych nie stracił głosu w Dniu {effectiveOnDay}."
                : $"Noc {nightDay} została rozstrzygnięta przed głosowaniem finałowym.";

            await _eventService.AddEventForRoomAsync(
                room,
                GameEventType.NightAction,
                summaryMessage
            );
        }

        var resolutionDto = new NightResolutionResultDto(
            room.Code,
            effectiveOutcome,
            nightDay,
            effectiveOnDay,
            silencedVictim?.Id,
            silencedVictim?.Nickname,
            decision.WasBlockedByDoctor,
            summaryMessage,
            DoctorActed: decision.DoctorOutcomes.Count > 0,
            ScientistActed: investigationReports.Count > 0,
            ResolvedAtUtc: now
        );

        _tracker.SetLastResolution(room.Code, resolutionDto);

        await _hubContext.Clients.Group(room.Code).SendAsync("SilencedPlayersUpdated", new
        {
            roomCode = room.Code,
            day = effectiveOnDay,
            silencedPlayers = silencedList
        });

        // Publiczne powiadomienie o rozstrzygnięciu nocy (bez spoilerów ról Lekarza i Naukowca)
        await _hubContext.Clients.Group(room.Code).SendAsync("NightResolved", resolutionDto);

        return resolutionDto;
    }

    public async Task<IReadOnlyList<SilencedPlayerDto>> RestoreSilencedPlayersForRoomAsync(
        Room room,
        int endedDay,
        bool broadcast = true)
    {
        var metadata = _tracker.GetSilencedMap(room.Code);
        var silencedPlayers = room.Players.Where(p => p.IsSilenced).ToList();

        _tracker.ClearSilenced(room.Code);

        if (silencedPlayers.Count == 0)
        {
            return [];
        }

        var restoredList = new List<SilencedPlayerDto>(silencedPlayers.Count);

        foreach (var player in silencedPlayers)
        {
            player.IsSilenced = false;
            metadata.TryGetValue(player.Id, out var meta);

            restoredList.Add(new SilencedPlayerDto(
                player.Id,
                player.Nickname,
                IsSilenced: false,
                SabotagedOnNight: meta?.SabotagedOnNight,
                SilencedOnDay: meta?.SilencedOnDay ?? endedDay,
                ExpiresWhen: "Przywrócono głos"
            ));
        }

        await _db.SaveChangesAsync();

        foreach (var player in silencedPlayers)
        {
            var message = $"Gracz {player.Nickname} odzyskał głos po zakończeniu Dnia {endedDay}.";

            await _eventService.AddEventForRoomAsync(
                room,
                GameEventType.System,
                message,
                player.Id,
                player.Nickname,
                broadcast
            );

            if (broadcast)
            {
                await _hubContext.Clients.Group(room.Code).SendAsync("PlayerUnsilenced", new
                {
                    roomCode = room.Code,
                    playerId = player.Id,
                    nickname = player.Nickname,
                    restoredAfterDay = endedDay,
                    isSilenced = false,
                    message
                });

                if (!string.IsNullOrEmpty(player.ConnectionId))
                {
                    await _hubContext.Clients.Client(player.ConnectionId).SendAsync("YourVoiceRestored", new
                    {
                        roomCode = room.Code,
                        playerId = player.Id,
                        restoredAfterDay = endedDay,
                        isSilenced = false,
                        message = "Odzyskałeś głos! Możesz ponownie uczestniczyć w dyskusji."
                    });
                }
            }
        }

        if (broadcast)
        {
            await _hubContext.Clients.Group(room.Code).SendAsync("SilencedPlayersUpdated", new
            {
                roomCode = room.Code,
                day = room.CurrentDay,
                silencedPlayers = Array.Empty<SilencedPlayerDto>()
            });
        }

        return restoredList;
    }

    public async Task<NightStatusDto> GetNightStatusAsync(string roomCode, Guid? playerId = null)
    {
        var room = await GetRequiredRoomWithPlayersAsync(roomCode, asNoTracking: true);
        var actions = _tracker.GetNightActions(room.Code, room.CurrentDay);
        var expectedCount = CountExpectedNightActors(room);
        var allSubmitted = expectedCount > 0 && actions.Count >= expectedCount;
        var silenced = BuildSilencedDtos(room);

        MyNightActionDto? myAction = null;
        var blockedTargets = new List<Guid>();
        IReadOnlyList<ScientistInvestigationResultDto> myInvestigations = [];

        if (playerId.HasValue)
        {
            var actor = room.Players.FirstOrDefault(p => p.Id == playerId.Value);

            var own = actions.FirstOrDefault(a => a.ActorPlayerId == playerId.Value);
            if (own != null)
            {
                var target = room.Players.FirstOrDefault(p => p.Id == own.TargetPlayerId);
                myAction = new MyNightActionDto(
                    own.Kind,
                    own.TargetPlayerId,
                    target?.Nickname ?? "Nieznany gracz",
                    own.SubmittedAtUtc
                );
            }

            if (actor != null)
            {
                blockedTargets = ComputeBlockedTargets(room, actor);
                if (actor.Role == SecretRole.Scientist)
                {
                    myInvestigations = _tracker.GetScientistInvestigations(room.Code, actor.Id);
                }
            }
        }

        return new NightStatusDto(
            room.Code,
            room.CurrentPhase,
            room.CurrentDay,
            room.CurrentPhase == GamePhase.NightActions,
            actions.Count,
            expectedCount,
            allSubmitted,
            myAction,
            blockedTargets,
            myInvestigations,
            silenced,
            _tracker.GetLastResolution(room.Code)
        );
    }

    public async Task<IReadOnlyList<ScientistInvestigationResultDto>> GetScientistInvestigationsAsync(
        string roomCode,
        Guid scientistPlayerId)
    {
        if (scientistPlayerId == Guid.Empty)
            throw new InvalidOperationException("Identyfikator gracza jest wymagany.");

        var room = await GetRequiredRoomWithPlayersAsync(roomCode, asNoTracking: true);
        var player = room.Players.FirstOrDefault(p => p.Id == scientistPlayerId);

        if (player == null)
            throw new InvalidOperationException("Gracz nie został znaleziony w tym pokoju.");

        if (player.Role != SecretRole.Scientist)
            throw new InvalidOperationException("Dostęp do wyników śledztwa przysługuje wyłącznie Naukowcowi.");

        return _tracker.GetScientistInvestigations(room.Code, player.Id);
    }

    public async Task<IReadOnlyList<SilencedPlayerDto>> GetSilencedPlayersAsync(string roomCode)
    {
        var room = await GetRequiredRoomWithPlayersAsync(roomCode, asNoTracking: true);
        return BuildSilencedDtos(room);
    }

    public async Task<PlayerSilenceStatusDto> GetPlayerSilenceStatusAsync(string roomCode, Guid playerId)
    {
        var room = await GetRequiredRoomWithPlayersAsync(roomCode, asNoTracking: true);
        var player = room.Players.FirstOrDefault(p => p.Id == playerId);

        if (player == null)
            throw new InvalidOperationException("Gracz nie został znaleziony w tym pokoju.");

        var metadata = _tracker.GetSilencedMap(room.Code);
        metadata.TryGetValue(player.Id, out var meta);

        var canReveal = GamePhaseStateMachine.CanRevealCards(room.CurrentPhase);
        var message = player.IsSilenced
            ? $"Jesteś czasowo pozbawiony głosu w Dniu {meta?.SilencedOnDay ?? room.CurrentDay} po nocnym sabotażu. Nadal możesz odsłaniać karty cech."
            : "Masz pełne prawo głosu w dyskusji.";

        return new PlayerSilenceStatusDto(
            room.Code,
            player.Id,
            player.Nickname,
            player.IsSilenced,
            CanSpeak: !player.IsSilenced,
            CanRevealCards: canReveal,
            room.CurrentPhase,
            room.CurrentDay,
            player.IsSilenced ? meta?.SabotagedOnNight : null,
            player.IsSilenced ? (meta?.SilencedOnDay ?? room.CurrentDay) : null,
            message
        );
    }

    public async Task<IReadOnlyList<SilencedPlayerDto>> ClearSilenceAsync(string roomCode)
    {
        var room = await GetRequiredRoomWithPlayersAsync(roomCode);
        return await RestoreSilencedPlayersForRoomAsync(room, room.CurrentDay, broadcast: true);
    }

    public void ClearPendingNightActions(string roomCode)
    {
        _tracker.ClearPendingActionsForRoom(roomCode);
    }

    public void ResetRoomNightState(string roomCode)
    {
        _tracker.ResetRoomState(roomCode);
    }

    private async Task<List<ScientistInvestigationResultDto>> ResolveScientistInvestigationsAsync(
        Room room,
        int nightDay,
        int effectiveOnDay,
        IReadOnlyList<ScientistInvestigationRequest> requests,
        DateTime now)
    {
        var results = new List<ScientistInvestigationResultDto>();
        if (requests.Count == 0)
            return results;

        var targetIds = requests.Select(r => r.TargetPlayerId).Distinct().ToList();
        var hiddenCardsByPlayer = (await _db.PlayerTraitCards
                .AsNoTracking()
                .Include(pt => pt.TraitCard)
                .Where(pt => targetIds.Contains(pt.PlayerId) && !pt.IsRevealed && pt.TraitCard != null)
                .ToListAsync())
            .GroupBy(pt => pt.PlayerId)
            .ToDictionary(g => g.Key, g => g.ToList());

        foreach (var req in requests)
        {
            var scientist = room.Players.FirstOrDefault(p => p.Id == req.ScientistPlayerId);
            var target = room.Players.FirstOrDefault(p => p.Id == req.TargetPlayerId);
            if (scientist == null || target == null)
                continue;

            var isTraitor = target.Role == SecretRole.Traitor;
            var verdict = isTraitor ? "Traitor" : "Innocent";
            var verdictPl = isTraitor ? "ZAGROŻENIE: ZDRAJCA" : "CZYSTY: NIEWINNY";

            HiddenTraitHintDto? traitHint = null;
            if (hiddenCardsByPlayer.TryGetValue(target.Id, out var hiddenCards) && hiddenCards.Count > 0)
            {
                var picked = hiddenCards[Random.Shared.Next(hiddenCards.Count)];
                traitHint = new HiddenTraitHintDto(
                    picked.TraitCard!.Category.ToString(),
                    GameEventService.GetCategoryNamePl(picked.TraitCard.Category),
                    picked.TraitCard.Value
                );
            }

            var traitSuffix = traitHint != null
                ? $" Odkryto też ukrytą cechę [{traitHint.CategoryNamePl}]: {traitHint.Value}."
                : string.Empty;

            var summary = isTraitor
                ? $"Wynik śledztwa (Noc {nightDay}): Gracz {target.Nickname} jest ZDRAJCĄ!{traitSuffix}"
                : $"Wynik śledztwa (Noc {nightDay}): Gracz {target.Nickname} jest NIEWINNY (nie jest Zdrajcą).{traitSuffix}";

            var report = new ScientistInvestigationResultDto(
                room.Code,
                nightDay,
                effectiveOnDay,
                scientist.Id,
                target.Id,
                target.Nickname,
                isTraitor,
                verdict,
                verdictPl,
                traitHint,
                summary,
                now
            );

            _tracker.AddScientistInvestigation(room.Code, report);
            results.Add(report);

            // Prywatna dostawa wyniku śledztwa wyłącznie na telefon Naukowca
            if (!string.IsNullOrEmpty(scientist.ConnectionId))
            {
                await _hubContext.Clients.Client(scientist.ConnectionId)
                    .SendAsync("ScientistInvestigationResult", report);
            }
        }

        return results;
    }

    private async Task NotifyDoctorsAsync(
        Room room,
        int nightDay,
        int effectiveOnDay,
        IReadOnlyList<DoctorProtectionOutcome> doctorOutcomes)
    {
        foreach (var outcome in doctorOutcomes)
        {
            var doctor = room.Players.FirstOrDefault(p => p.Id == outcome.DoctorPlayerId);
            var target = room.Players.FirstOrDefault(p => p.Id == outcome.ProtectedPlayerId);
            if (doctor == null || target == null || string.IsNullOrEmpty(doctor.ConnectionId))
                continue;

            var message = outcome.PreventedSabotage
                ? $"Twoja ochrona zadziałała! Uchroniłeś gracza {target.Nickname} przed sabotażem Zdrajcy w Nocy {nightDay}."
                : $"Noc {nightDay} minęła spokojnie — gracz {target.Nickname} nie był tej nocy celem sabotażu.";

            await _hubContext.Clients.Client(doctor.ConnectionId).SendAsync("DoctorProtectionResult", new
            {
                roomCode = room.Code,
                nightDay,
                effectiveOnDay,
                protectedPlayerId = target.Id,
                protectedNickname = target.Nickname,
                preventedSabotage = outcome.PreventedSabotage,
                message
            });
        }
    }

    private List<Guid> ComputeBlockedTargets(Room room, Player actor)
    {
        var blocked = new HashSet<Guid>();

        switch (actor.Role)
        {
            case SecretRole.Traitor:
                blocked.Add(actor.Id);
                if (room.Players.Any(p => p.Role != SecretRole.Traitor))
                {
                    foreach (var fellow in room.Players.Where(p => p.Role == SecretRole.Traitor))
                        blocked.Add(fellow.Id);
                }
                break;

            case SecretRole.Doctor:
                var prevProtected = _tracker.GetDoctorPreviousNightTarget(room.Code, actor.Id, room.CurrentDay);
                if (prevProtected.HasValue)
                    blocked.Add(prevProtected.Value);
                break;

            case SecretRole.Scientist:
                blocked.Add(actor.Id);
                foreach (var past in _tracker.GetScientistInvestigations(room.Code, actor.Id))
                    blocked.Add(past.TargetPlayerId);
                break;
        }

        return blocked.ToList();
    }

    private static int CountExpectedNightActors(Room room) =>
        room.Players.Count(p => SabotageResolutionEngine.IsActiveNightRole(p.Role));

    private static string GetPolishRoleName(SecretRole role) => role switch
    {
        SecretRole.Survivor => "Ocalały",
        SecretRole.Traitor => "Zdrajca",
        SecretRole.Doctor => "Lekarz",
        SecretRole.Scientist => "Naukowiec",
        _ => role.ToString()
    };

    private IReadOnlyList<SilencedPlayerDto> BuildSilencedDtos(Room room)
    {
        var metadata = _tracker.GetSilencedMap(room.Code);

        return room.Players
            .Where(p => p.IsSilenced)
            .Select(p =>
            {
                metadata.TryGetValue(p.Id, out var meta);
                var day = meta?.SilencedOnDay ?? room.CurrentDay;
                return new SilencedPlayerDto(
                    p.Id,
                    p.Nickname,
                    IsSilenced: true,
                    SabotagedOnNight: meta?.SabotagedOnNight,
                    SilencedOnDay: day,
                    ExpiresWhen: $"Koniec Dnia {day}"
                );
            })
            .ToList();
    }

    private async Task<Room> GetRequiredRoomWithPlayersAsync(string roomCode, bool asNoTracking = false)
    {
        if (string.IsNullOrWhiteSpace(roomCode))
            throw new Exception("Kod pokoju jest wymagany.");

        var code = roomCode.ToUpper().Trim();
        IQueryable<Room> query = _db.Rooms.Include(r => r.Players);
        if (asNoTracking)
            query = query.AsNoTracking();

        var room = await query.FirstOrDefaultAsync(r => r.Code == code);
        if (room == null)
            throw new Exception("Pokój o podanym kodzie nie istnieje.");

        return room;
    }
}
