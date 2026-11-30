using Bunker.Api.Models;

namespace Bunker.Api.Services;

public sealed record PhaseTransitionDecision(
    bool IsValid,
    GamePhase FromPhase,
    GamePhase ToPhase,
    int FromDay,
    int ToDay,
    string? ErrorMessage = null
);

/// <summary>
/// Task 23: Deterministyczna maszyna stanów faz gry (Lobby -> Dzień <-> Noc -> Głosowanie Finałowe -> Koniec).
/// </summary>
public static class GamePhaseStateMachine
{
    public static IReadOnlyList<GamePhase> GetAllowedTransitions(
        GamePhase currentPhase,
        int currentDay,
        int maxDays)
    {
        var normalizedMaxDays = Math.Max(1, maxDays);
        var normalizedDay = Math.Clamp(currentDay, 1, normalizedMaxDays);

        return currentPhase switch
        {
            GamePhase.Lobby => [GamePhase.DayDiscussion],
            GamePhase.DayDiscussion when normalizedDay < normalizedMaxDays => [GamePhase.NightActions],
            GamePhase.DayDiscussion => [GamePhase.FinalVoting, GamePhase.NightActions],
            GamePhase.NightActions when normalizedDay < normalizedMaxDays => [GamePhase.DayDiscussion],
            GamePhase.NightActions => [GamePhase.FinalVoting],
            GamePhase.FinalVoting => [GamePhase.Ended],
            GamePhase.Ended => [],
            _ => []
        };
    }

    public static GamePhase? GetDefaultNextPhase(
        GamePhase currentPhase,
        int currentDay,
        int maxDays)
    {
        var allowed = GetAllowedTransitions(currentPhase, currentDay, maxDays);
        return allowed.Count > 0 ? allowed[0] : null;
    }

    public static PhaseTransitionDecision ResolveTransition(
        GamePhase currentPhase,
        int currentDay,
        int maxDays,
        GamePhase targetPhase)
    {
        var normalizedMaxDays = Math.Max(1, maxDays);
        var normalizedDay = currentPhase == GamePhase.Lobby
            ? 1
            : Math.Clamp(currentDay, 1, normalizedMaxDays);

        if (currentPhase == GamePhase.Ended)
        {
            return new PhaseTransitionDecision(
                false,
                currentPhase,
                targetPhase,
                normalizedDay,
                normalizedDay,
                "Gra w tym pokoju już się zakończyła — dalsze zmiany faz są niedozwolone."
            );
        }

        if (currentPhase == targetPhase)
        {
            return new PhaseTransitionDecision(
                false,
                currentPhase,
                targetPhase,
                normalizedDay,
                normalizedDay,
                $"Pokój znajduje się już w fazie „{GetPhaseNamePl(currentPhase)}”."
            );
        }

        var allowed = GetAllowedTransitions(currentPhase, normalizedDay, normalizedMaxDays);
        if (!allowed.Contains(targetPhase))
        {
            if (currentPhase == GamePhase.DayDiscussion &&
                targetPhase == GamePhase.FinalVoting &&
                normalizedDay < normalizedMaxDays)
            {
                return new PhaseTransitionDecision(
                    false,
                    currentPhase,
                    targetPhase,
                    normalizedDay,
                    normalizedDay,
                    $"Nie można przejść do głosowania finałowego przed zakończeniem wszystkich dni dyskusji (Dzień {normalizedDay}/{normalizedMaxDays})."
                );
            }

            var allowedText = allowed.Count > 0
                ? string.Join(", ", allowed)
                : "brak";

            return new PhaseTransitionDecision(
                false,
                currentPhase,
                targetPhase,
                normalizedDay,
                normalizedDay,
                $"Niedozwolone przejście fazy z '{currentPhase}' do '{targetPhase}'. Dozwolone następne fazy: {allowedText}."
            );
        }

        int nextDay = (currentPhase, targetPhase) switch
        {
            (GamePhase.Lobby, GamePhase.DayDiscussion) => 1,
            (GamePhase.DayDiscussion, GamePhase.NightActions) => normalizedDay,
            (GamePhase.NightActions, GamePhase.DayDiscussion) => Math.Min(normalizedDay + 1, normalizedMaxDays),
            (_, GamePhase.FinalVoting) => normalizedMaxDays,
            (GamePhase.FinalVoting, GamePhase.Ended) => normalizedMaxDays,
            _ => normalizedDay
        };

        return new PhaseTransitionDecision(
            true,
            currentPhase,
            targetPhase,
            normalizedDay,
            nextDay
        );
    }

    public static string GetPhaseNamePl(GamePhase phase) => phase switch
    {
        GamePhase.Lobby => "Poczekalnia",
        GamePhase.DayDiscussion => "Faza Dnia: Dyskusja",
        GamePhase.NightActions => "Faza Nocy: Tajne Akcje",
        GamePhase.FinalVoting => "Głosowanie Finałowe",
        GamePhase.Ended => "Koniec Gry",
        _ => phase.ToString()
    };

    public static bool CanRevealCards(GamePhase phase) =>
        phase == GamePhase.DayDiscussion || phase == GamePhase.FinalVoting;

    public static bool CanPerformNightActions(GamePhase phase) =>
        phase == GamePhase.NightActions;

    public static bool CanVote(GamePhase phase) =>
        phase == GamePhase.FinalVoting;
}
