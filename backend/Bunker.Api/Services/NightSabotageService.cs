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
    bool AllNightActionsSubmitted,
    int ReadyPhonesCount = 0,
    int TotalPlayersCount = 0,
    bool AllPhonesReady = false
);

public record ConfirmNightReadyResultDto(
    string RoomCode,
    int NightDay,
    Guid PlayerId,
    string Message,
    DateTime ReadyAtUtc,
    int ReadyPhonesCount,
    int TotalPlayersCount,
    bool AllPhonesReady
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
    DateTime? ResolvedAtUtc = null,
    MorningReportDto? MorningReport = null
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
    NightResolutionResultDto? LastNightResolution,
    int ReadyPhonesCount = 0,
    int TotalPlayersCount = 0,
    bool AllPhonesReady = false,
    bool IsMyPhoneReady = false,
    MorningReportDto? MorningReport = null,
    IReadOnlyList<PrivateNightRoleResultDto>? MyPrivateRoleResults = null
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
    Task<ConfirmNightReadyResultDto> ConfirmNightReadyAsync(
        string roomCode,
        Guid playerId);
    Task BroadcastNightStartedAsync(Room room);
    Task<NightResolutionResultDto> ResolveNightSabotageForRoomAsync(
        Room room,
        int nightDay,
        int effectiveOnDay,
        bool applySilence = true,
        GamePhase nextPhase = GamePhase.DayDiscussion);
    Task<MorningReportDto?> GetMorningReportAsync(string roomCode);
    MorningReportDto? AcknowledgeMorningReport(string roomCode);
    Task<IReadOnlyList<PrivateNightRoleResultDto>> GetPrivateRoleResultsAsync(
        string roomCode,
        Guid playerId);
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
                var previousTargetId = await GetDoctorPreviousNightTargetWithDbFallbackAsync(room, actor.Id);
                if (previousTargetId.HasValue && previousTargetId.Value == target.Id)
                    throw new InvalidOperationException("Lekarz nie może chronić tego samego gracza dwie noce z rzędu.");

                actionKind = NightActionKind.Protect;
                break;

            case SecretRole.Scientist:
                if (playerId == targetPlayerId)
                    throw new InvalidOperationException("Naukowiec nie może przeprowadzić śledztwa wobec samego siebie.");

                if (await HasScientistInvestigatedTargetWithDbFallbackAsync(room, actor.Id, target.Id))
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

        // Task 29 & 30: Trwały zapis akcji nocnej w tabeli NightActions (PostgreSQL)
        await UpsertDbNightActionAsync(room.Id, room.CurrentDay, actor.Id, target.Id, MapToDbActionType(actionKind), now);

        // Jeśli w pokoju jest kilku Zdrajców (8+ graczy), informujemy wyłącznie pozostałych Zdrajców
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

        var progress = await BroadcastNightProgressAsync(room);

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
            progress.SubmittedActionsCount,
            progress.ExpectedActionsCount,
            progress.AllNightActionsSubmitted,
            progress.ReadyPhonesCount,
            progress.TotalPlayersCount,
            progress.AllPhonesReady
        );
    }

    // Task 30: Potwierdzenie ekranu Nocy przez Ocalałego (bez akcji specjalnej, ale licznik gotowych telefonów na TV nie zdradza ról)
    public async Task<ConfirmNightReadyResultDto> ConfirmNightReadyAsync(string roomCode, Guid playerId)
    {
        if (playerId == Guid.Empty)
            throw new InvalidOperationException("Identyfikator gracza jest wymagany.");

        var room = await GetRequiredRoomWithPlayersAsync(roomCode);

        if (room.CurrentPhase != GamePhase.NightActions)
            throw new InvalidOperationException("Potwierdzenie gotowości jest dostępne wyłącznie podczas fazy Nocy.");

        var player = room.Players.FirstOrDefault(p => p.Id == playerId);
        if (player == null)
            throw new InvalidOperationException("Gracz nie należy do tego pokoju.");

        if (SabotageResolutionEngine.IsActiveNightRole(player.Role))
        {
            throw new InvalidOperationException("Twoja rola posiada akcję nocną — wybierz i zatwierdź cel na panelu roli.");
        }

        var now = DateTime.UtcNow;
        _tracker.MarkPhoneReady(room.Code, room.CurrentDay, player.Id, now);

        await UpsertDbNightActionAsync(room.Id, room.CurrentDay, player.Id, targetPlayerId: null, NightActionType.Skip, now);

        var progress = await BroadcastNightProgressAsync(room);

        return new ConfirmNightReadyResultDto(
            room.Code,
            room.CurrentDay,
            player.Id,
            "Gotowość potwierdzona. Czekaj na zakończenie nocy.",
            now,
            progress.ReadyPhonesCount,
            progress.TotalPlayersCount,
            progress.AllPhonesReady
        );
    }

    public async Task BroadcastNightStartedAsync(Room room)
    {
        _tracker.AcknowledgeMorningReport(room.Code);
        await BroadcastNightProgressAsync(room);
    }

    public async Task<NightResolutionResultDto> ResolveNightSabotageForRoomAsync(
        Room room,
        int nightDay,
        int effectiveOnDay,
        bool applySilence = true,
        GamePhase nextPhase = GamePhase.DayDiscussion)
    {
        var actions = _tracker.ConsumeNightActions(room.Code, nightDay);

        // Fallback do PostgreSQL (Task 29), jeśli serwer zrestartował się w trakcie fazy Nocy
        if (actions.Count == 0)
        {
            actions = await LoadUnresolvedActionsFromDbAsync(room, nightDay);
        }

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

        // Task 29: Oznaczamy akcje nocne tej rundy w PostgreSQL jako rozstrzygnięte
        var dbActions = await _db.NightActions
            .Where(na => na.RoomId == room.Id && na.RoundNumber == nightDay && !na.IsResolved)
            .ToListAsync();
        foreach (var dbAction in dbActions)
        {
            dbAction.IsResolved = true;
        }

        await _db.SaveChangesAsync();

        // 3. Rozstrzygamy śledztwo Naukowca (prywatny raport: czy cel jest Zdrajcą + ukryta cecha)
        var investigationReports = await ResolveScientistInvestigationsAsync(
            room,
            nightDay,
            effectiveOnDay,
            decision.InvestigationRequests,
            now);

        // 4. Prywatne powiadomienia SignalR dla Lekarza (czy ochrona zadziałała)
        await NotifyDoctorsAsync(room, nightDay, effectiveOnDay, decision.DoctorOutcomes, now);

        // 5. Prywatne powiadomienia SignalR dla Zdrajców (czy sabotaż się powiódł lub został zablokowany)
        await NotifyTraitorsAsync(room, nightDay, effectiveOnDay, decision, silencedVictim, now);

        // 6. Publiczne zdarzenie w Feedzie + „Raport Poranny” SignalR (bez ujawniania ról!)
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

        var sabotageCode = effectiveOutcome switch
        {
            NightResolutionOutcome.PlayerSilenced => "hit",
            NightResolutionOutcome.SavedByDoctor => "blocked",
            _ => "none"
        };

        var doctorPresent = room.Players.Any(p => p.Role == SecretRole.Doctor);
        var scientistPresent = room.Players.Any(p => p.Role == SecretRole.Scientist);
        var doctorActed = decision.DoctorOutcomes.Count > 0;
        var scientistActed = investigationReports.Count > 0;

        var morningReport = new MorningReportDto(
            RoomCode: room.Code,
            Night: nightDay,
            NextDay: effectiveOnDay,
            NextPhase: nextPhase.ToString(),
            Sabotage: sabotageCode,
            VictimId: silencedVictim?.Id,
            VictimNickname: silencedVictim?.Nickname,
            DoctorPresent: doctorPresent,
            DoctorActed: doctorActed,
            ScientistPresent: scientistPresent,
            ScientistUsed: scientistPresent ? scientistActed : null,
            SummaryMessage: summaryMessage,
            AwaitingHostAck: true,
            ResolvedAtUtc: now
        );

        _tracker.SetMorningReport(room.Code, morningReport);

        var resolutionDto = new NightResolutionResultDto(
            room.Code,
            effectiveOutcome,
            nightDay,
            effectiveOnDay,
            silencedVictim?.Id,
            silencedVictim?.Nickname,
            decision.WasBlockedByDoctor,
            summaryMessage,
            DoctorActed: doctorActed,
            ScientistActed: scientistActed,
            ResolvedAtUtc: now,
            MorningReport: morningReport
        );

        _tracker.SetLastResolution(room.Code, resolutionDto);

        await _hubContext.Clients.Group(room.Code).SendAsync("SilencedPlayersUpdated", new
        {
            roomCode = room.Code,
            day = effectiveOnDay,
            silencedPlayers = silencedList
        });

        // Publiczne powiadomienia SignalR dla TV oraz smartfonów (bez spoilerów ról!)
        await _hubContext.Clients.Group(room.Code).SendAsync("NightResolved", resolutionDto);
        await _hubContext.Clients.Group(room.Code).SendAsync("MorningReportReady", morningReport);

        return resolutionDto;
    }

    public async Task<MorningReportDto?> GetMorningReportAsync(string roomCode)
    {
        var room = await GetRequiredRoomWithPlayersAsync(roomCode, asNoTracking: true);
        return _tracker.GetMorningReport(room.Code);
    }

    public MorningReportDto? AcknowledgeMorningReport(string roomCode)
    {
        if (string.IsNullOrWhiteSpace(roomCode))
            return null;
        return _tracker.AcknowledgeMorningReport(roomCode.ToUpper().Trim());
    }

    public async Task<IReadOnlyList<PrivateNightRoleResultDto>> GetPrivateRoleResultsAsync(
        string roomCode,
        Guid playerId)
    {
        if (playerId == Guid.Empty)
            throw new InvalidOperationException("Identyfikator gracza jest wymagany.");

        var room = await GetRequiredRoomWithPlayersAsync(roomCode, asNoTracking: true);
        var player = room.Players.FirstOrDefault(p => p.Id == playerId);
        if (player == null)
            throw new InvalidOperationException("Gracz nie został znaleziony w tym pokoju.");

        return _tracker.GetPrivateRoleResults(room.Code, player.Id);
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
        var readyPhonesCount = _tracker.GetReadyPhonesCount(room.Code, room.CurrentDay);
        var totalPlayersCount = room.Players.Count;
        var allPhonesReady = totalPlayersCount > 0 && readyPhonesCount >= totalPlayersCount;
        var silenced = BuildSilencedDtos(room);

        MyNightActionDto? myAction = null;
        var isMyPhoneReady = false;
        var blockedTargets = new List<Guid>();
        IReadOnlyList<ScientistInvestigationResultDto> myInvestigations = [];
        IReadOnlyList<PrivateNightRoleResultDto> myPrivateResults = [];

        if (playerId.HasValue)
        {
            var actor = room.Players.FirstOrDefault(p => p.Id == playerId.Value);
            isMyPhoneReady = _tracker.IsPhoneReady(room.Code, room.CurrentDay, playerId.Value);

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
                isMyPhoneReady = true;
            }

            if (actor != null)
            {
                blockedTargets = await ComputeBlockedTargetsAsync(room, actor);
                myPrivateResults = _tracker.GetPrivateRoleResults(room.Code, actor.Id);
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
            _tracker.GetLastResolution(room.Code),
            readyPhonesCount,
            totalPlayersCount,
            allPhonesReady,
            isMyPhoneReady,
            _tracker.GetMorningReport(room.Code),
            myPrivateResults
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

    private async Task<NightProgressDto> BroadcastNightProgressAsync(Room room)
    {
        var submittedCount = _tracker.GetNightActions(room.Code, room.CurrentDay).Count;
        var expectedCount = CountExpectedNightActors(room);
        var allSubmitted = expectedCount > 0 && submittedCount >= expectedCount;

        var readyPhonesCount = _tracker.GetReadyPhonesCount(room.Code, room.CurrentDay);
        var totalPlayersCount = room.Players.Count;
        var allPhonesReady = totalPlayersCount > 0 && readyPhonesCount >= totalPlayersCount;

        var progress = new NightProgressDto(
            room.Code,
            room.CurrentDay,
            readyPhonesCount,
            totalPlayersCount,
            allPhonesReady,
            submittedCount,
            expectedCount,
            allSubmitted
        );

        await _hubContext.Clients.Group(room.Code).SendAsync("NightProgressUpdated", progress);
        return progress;
    }

    private async Task UpsertDbNightActionAsync(
        Guid roomId,
        int roundNumber,
        Guid actorPlayerId,
        Guid? targetPlayerId,
        NightActionType actionType,
        DateTime now)
    {
        var existing = await _db.NightActions.FirstOrDefaultAsync(na =>
            na.RoomId == roomId &&
            na.RoundNumber == roundNumber &&
            na.ActorPlayerId == actorPlayerId);

        if (existing == null)
        {
            _db.NightActions.Add(new NightAction
            {
                RoomId = roomId,
                RoundNumber = roundNumber,
                ActorPlayerId = actorPlayerId,
                TargetPlayerId = targetPlayerId,
                ActionType = actionType,
                IsResolved = false,
                CreatedAt = now
            });
        }
        else
        {
            existing.TargetPlayerId = targetPlayerId;
            existing.ActionType = actionType;
            existing.IsResolved = false;
            existing.CreatedAt = now;
        }

        await _db.SaveChangesAsync();
    }

    private async Task<IReadOnlyList<NightActionRecord>> LoadUnresolvedActionsFromDbAsync(Room room, int nightDay)
    {
        var dbActions = await _db.NightActions
            .AsNoTracking()
            .Where(na =>
                na.RoomId == room.Id &&
                na.RoundNumber == nightDay &&
                !na.IsResolved &&
                na.ActionType != NightActionType.Skip &&
                na.TargetPlayerId != null)
            .ToListAsync();

        var records = new List<NightActionRecord>();
        foreach (var dbAction in dbActions)
        {
            var actor = room.Players.FirstOrDefault(p => p.Id == dbAction.ActorPlayerId);
            if (actor == null || dbAction.TargetPlayerId == null)
                continue;

            var kind = dbAction.ActionType switch
            {
                NightActionType.Kill => NightActionKind.Sabotage,
                NightActionType.Heal => NightActionKind.Protect,
                NightActionType.Investigate => NightActionKind.Investigate,
                _ => (NightActionKind?)null
            };

            if (kind.HasValue)
            {
                records.Add(new NightActionRecord(
                    actor.Id,
                    actor.Role,
                    kind.Value,
                    dbAction.TargetPlayerId.Value,
                    dbAction.CreatedAt
                ));
            }
        }

        return records;
    }

    private static NightActionType MapToDbActionType(NightActionKind kind) => kind switch
    {
        NightActionKind.Sabotage => NightActionType.Kill,
        NightActionKind.Protect => NightActionType.Heal,
        NightActionKind.Investigate => NightActionType.Investigate,
        _ => NightActionType.Skip
    };

    private async Task<Guid?> GetDoctorPreviousNightTargetWithDbFallbackAsync(Room room, Guid doctorPlayerId)
    {
        var inMemory = _tracker.GetDoctorPreviousNightTarget(room.Code, doctorPlayerId, room.CurrentDay);
        if (inMemory.HasValue || room.CurrentDay <= 1)
            return inMemory;

        var prevDb = await _db.NightActions
            .AsNoTracking()
            .Where(na =>
                na.RoomId == room.Id &&
                na.RoundNumber == room.CurrentDay - 1 &&
                na.ActorPlayerId == doctorPlayerId &&
                na.ActionType == NightActionType.Heal)
            .Select(na => na.TargetPlayerId)
            .FirstOrDefaultAsync();

        return prevDb;
    }

    private async Task<bool> HasScientistInvestigatedTargetWithDbFallbackAsync(
        Room room,
        Guid scientistPlayerId,
        Guid targetPlayerId)
    {
        if (_tracker.HasScientistInvestigatedTarget(room.Code, scientistPlayerId, targetPlayerId))
            return true;

        return await _db.NightActions
            .AsNoTracking()
            .AnyAsync(na =>
                na.RoomId == room.Id &&
                na.ActorPlayerId == scientistPlayerId &&
                na.TargetPlayerId == targetPlayerId &&
                na.ActionType == NightActionType.Investigate);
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

            var privateResult = new PrivateNightRoleResultDto(
                room.Code,
                nightDay,
                effectiveOnDay,
                SecretRole.Scientist,
                "ScientistInvestigationResult",
                $"RAPORT ŚLEDZTWA (NOC {nightDay})",
                summary,
                isTraitor ? "danger" : "ok",
                target.Id,
                target.Nickname,
                IsTraitor: isTraitor,
                DiscoveredHiddenTrait: traitHint,
                CreatedAtUtc: now
            );

            _tracker.AddScientistInvestigation(room.Code, report);
            _tracker.AddPrivateRoleResult(room.Code, scientist.Id, privateResult);
            results.Add(report);

            // Prywatna dostawa wyniku śledztwa wyłącznie na telefon Naukowca
            if (!string.IsNullOrEmpty(scientist.ConnectionId))
            {
                await _hubContext.Clients.Client(scientist.ConnectionId)
                    .SendAsync("ScientistInvestigationResult", report);
                await _hubContext.Clients.Client(scientist.ConnectionId)
                    .SendAsync("PrivateNightRoleResult", privateResult);
            }
        }

        return results;
    }

    private async Task NotifyDoctorsAsync(
        Room room,
        int nightDay,
        int effectiveOnDay,
        IReadOnlyList<DoctorProtectionOutcome> doctorOutcomes,
        DateTime now)
    {
        foreach (var outcome in doctorOutcomes)
        {
            var doctor = room.Players.FirstOrDefault(p => p.Id == outcome.DoctorPlayerId);
            var target = room.Players.FirstOrDefault(p => p.Id == outcome.ProtectedPlayerId);
            if (doctor == null || target == null)
                continue;

            var message = outcome.PreventedSabotage
                ? $"Twoja ochrona zadziałała! Uchroniłeś gracza {target.Nickname} przed sabotażem Zdrajcy w Nocy {nightDay}."
                : $"Noc {nightDay} minęła spokojnie — gracz {target.Nickname} nie był tej nocy celem sabotażu.";

            var privateResult = new PrivateNightRoleResultDto(
                room.Code,
                nightDay,
                effectiveOnDay,
                SecretRole.Doctor,
                "DoctorProtectionResult",
                outcome.PreventedSabotage
                    ? $"OCHRONA SKUTECZNA (NOC {nightDay})"
                    : $"RAPORT MEDYCZNY (NOC {nightDay})",
                message,
                "ok",
                target.Id,
                target.Nickname,
                PreventedSabotage: outcome.PreventedSabotage,
                CreatedAtUtc: now
            );

            _tracker.AddPrivateRoleResult(room.Code, doctor.Id, privateResult);

            if (!string.IsNullOrEmpty(doctor.ConnectionId))
            {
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
                await _hubContext.Clients.Client(doctor.ConnectionId)
                    .SendAsync("PrivateNightRoleResult", privateResult);
            }
        }
    }

    // Task 30: Prywatny wynik akcji nocnej dla Zdrajcy (sukces sabotażu lub blokada przez Lekarza)
    private async Task NotifyTraitorsAsync(
        Room room,
        int nightDay,
        int effectiveOnDay,
        NightResolutionDecision decision,
        Player? silencedVictim,
        DateTime now)
    {
        if (!decision.TargetPlayerId.HasValue)
            return;

        var target = room.Players.FirstOrDefault(p => p.Id == decision.TargetPlayerId.Value);
        if (target == null)
            return;

        var traitors = room.Players.Where(p => p.Role == SecretRole.Traitor).ToList();
        if (traitors.Count == 0)
            return;

        var succeeded = silencedVictim != null && !decision.WasBlockedByDoctor;
        var title = succeeded
            ? $"SABOTAŻ UDANY (NOC {nightDay})"
            : decision.WasBlockedByDoctor
                ? $"SABOTAŻ UDAREMNIONY (NOC {nightDay})"
                : $"RAPORT SABOTAŻU (NOC {nightDay})";

        var message = succeeded
            ? $"Twój sabotaż powiódł się — gracz {target.Nickname} stracił głos na cały Dzień {effectiveOnDay}."
            : decision.WasBlockedByDoctor
                ? $"Sabotaż na gracza {target.Nickname} został zablokowany przez nocną ochronę Lekarza!"
                : $"Noc {nightDay} zakończona — sabotaż nie wywołał utraty głosu.";

        var tone = succeeded ? "danger" : "warn";

        foreach (var traitor in traitors)
        {
            var privateResult = new PrivateNightRoleResultDto(
                room.Code,
                nightDay,
                effectiveOnDay,
                SecretRole.Traitor,
                "TraitorSabotageResult",
                title,
                message,
                tone,
                target.Id,
                target.Nickname,
                PreventedSabotage: decision.WasBlockedByDoctor,
                CreatedAtUtc: now
            );

            _tracker.AddPrivateRoleResult(room.Code, traitor.Id, privateResult);

            if (!string.IsNullOrEmpty(traitor.ConnectionId))
            {
                await _hubContext.Clients.Client(traitor.ConnectionId).SendAsync("TraitorSabotageResult", new
                {
                    roomCode = room.Code,
                    nightDay,
                    effectiveOnDay,
                    targetPlayerId = target.Id,
                    targetNickname = target.Nickname,
                    succeeded,
                    wasBlockedByDoctor = decision.WasBlockedByDoctor,
                    message
                });
                await _hubContext.Clients.Client(traitor.ConnectionId)
                    .SendAsync("PrivateNightRoleResult", privateResult);
            }
        }
    }

    private async Task<List<Guid>> ComputeBlockedTargetsAsync(Room room, Player actor)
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
                var prevProtected = await GetDoctorPreviousNightTargetWithDbFallbackAsync(room, actor.Id);
                if (prevProtected.HasValue)
                    blocked.Add(prevProtected.Value);
                break;

            case SecretRole.Scientist:
                blocked.Add(actor.Id);
                foreach (var past in _tracker.GetScientistInvestigations(room.Code, actor.Id))
                    blocked.Add(past.TargetPlayerId);

                var dbInvestigated = await _db.NightActions
                    .AsNoTracking()
                    .Where(na =>
                        na.RoomId == room.Id &&
                        na.ActorPlayerId == actor.Id &&
                        na.ActionType == NightActionType.Investigate &&
                        na.TargetPlayerId != null)
                    .Select(na => na.TargetPlayerId!.Value)
                    .ToListAsync();
                foreach (var targetId in dbInvestigated)
                    blocked.Add(targetId);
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
