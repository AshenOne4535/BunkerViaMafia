using System.Collections.Concurrent;
using Bunker.Api.Models;

namespace Bunker.Api.Services;

public record RoomSettingsDto(
    string RoomCode,
    int DayDurationMinutes,
    int NightDurationSeconds,
    int VotingDurationSeconds,
    int MaxDays,
    int MaxPlayers,
    int BunkerCapacity,
    bool IsRandomRevealOrder,
    string RevealOrderMode, // "Random" | "Manual"
    bool IsSoundEnabled
);

public record TurnOrderPlayerDto(
    Guid PlayerId,
    string Nickname,
    bool IsOnline,
    bool IsSilenced,
    bool HasSpoken,
    bool HasRevealedToday
);

public record TurnOrderStateDto(
    string RoomCode,
    int MatchNumber,
    int Day,
    bool IsRandomRevealOrder,
    string RevealOrderMode, // "Random" | "Manual"
    Guid? CurrentSpeakerPlayerId,
    IReadOnlyList<Guid> OrderedPlayerIds,
    IReadOnlyList<Guid> SpokenPlayerIds,
    IReadOnlyList<Guid> RevealedTodayPlayerIds,
    IReadOnlyList<TurnOrderPlayerDto> Queue
);

/// <summary>
/// Task 37: Reguły walidacji i stosowania wszystkich ustawień Hosta w silniku gry
/// (długość dnia/nocy/głosowania, liczba dni, max. graczy, pojemność bunkra,
/// kolejność odkryć Losowa/Ręczna oraz przełącznik Dźwięk).
/// </summary>
public static class RoomSettingsEngine
{
    public const int MinDayDurationMinutes = 1;
    public const int MaxDayDurationMinutes = 10;
    public const int DefaultDayDurationMinutes = 5;

    public const int MinNightDurationSeconds = 30;
    public const int MaxNightDurationSeconds = 120;
    public const int DefaultNightDurationSeconds = 60;

    public const int MinVotingDurationSeconds = 30;
    public const int MaxVotingDurationSeconds = 120;
    public const int DefaultVotingDurationSeconds = 45;

    public const int MinMaxDays = 1;
    public const int MaxMaxDays = 10;
    public const int DefaultMaxDays = 5;

    public const int MinPlayers = 3;
    public const int MaxPlayersLimit = 8;
    public const int DefaultMaxPlayers = 8;

    public const int DefaultBunkerCapacity = 5;
    public const bool DefaultIsRandomRevealOrder = true;
    public const bool DefaultIsSoundEnabled = true;

    public static void ApplySettings(Room room, UpdateRoomSettingsDto settings, int currentPlayerCount)
    {
        var minAllowedMaxPlayers = Math.Clamp(Math.Max(MinPlayers, currentPlayerCount), MinPlayers, MaxPlayersLimit);

        room.DayDurationMinutes = Math.Clamp(settings.DayDurationMinutes, MinDayDurationMinutes, MaxDayDurationMinutes);
        room.NightDurationSeconds = Math.Clamp(settings.NightDurationSeconds, MinNightDurationSeconds, MaxNightDurationSeconds);
        room.VotingDurationSeconds = Math.Clamp(settings.VotingDurationSeconds, MinVotingDurationSeconds, MaxVotingDurationSeconds);
        room.MaxDays = Math.Clamp(settings.MaxDays, MinMaxDays, MaxMaxDays);
        room.MaxPlayers = Math.Clamp(settings.MaxPlayers, minAllowedMaxPlayers, MaxPlayersLimit);

        var maxCapacity = Math.Max(1, room.MaxPlayers - 1);
        room.BunkerCapacity = settings.BunkerCapacity.HasValue
            ? Math.Clamp(settings.BunkerCapacity.Value, 1, room.MaxPlayers)
            : Math.Clamp(room.BunkerCapacity, 1, maxCapacity);

        room.IsRandomRevealOrder = settings.IsRandomRevealOrder;
        room.IsSoundEnabled = settings.IsSoundEnabled;
    }

    public static void ApplyDefaultSettings(Room room, int currentPlayerCount)
    {
        var minAllowedMaxPlayers = Math.Clamp(Math.Max(MinPlayers, currentPlayerCount), MinPlayers, MaxPlayersLimit);

        room.DayDurationMinutes = DefaultDayDurationMinutes;
        room.NightDurationSeconds = DefaultNightDurationSeconds;
        room.VotingDurationSeconds = DefaultVotingDurationSeconds;
        room.MaxDays = DefaultMaxDays;
        room.MaxPlayers = Math.Max(DefaultMaxPlayers, minAllowedMaxPlayers);
        room.BunkerCapacity = DefaultBunkerCapacity;
        room.IsRandomRevealOrder = DefaultIsRandomRevealOrder;
        room.IsSoundEnabled = DefaultIsSoundEnabled;
    }

    /// <summary>
    /// Przy starcie gry gwarantuje, że w bunkrze jest mniej miejsc niż graczy (1 .. playersCount - 1).
    /// </summary>
    public static int GetEffectiveBunkerCapacity(int configuredCapacity, int playersCount)
    {
        if (playersCount <= 1)
            return 1;

        var maxSeats = playersCount - 1;
        if (configuredCapacity >= 1 && configuredCapacity <= maxSeats)
            return configuredCapacity;

        return Math.Clamp((int)Math.Ceiling(playersCount / 2.0), 1, maxSeats);
    }

    /// <summary>
    /// Tworzy kolejność wypowiedzi / odkrywania kart na bieżący dzień zgodnie z ustawieniem Hosta:
    /// Losowa (tasowanie Fishera-Yatesa) lub Ręczna (kolejność w lobby).
    /// </summary>
    public static IReadOnlyList<Guid> BuildRevealOrder(
        IReadOnlyList<Player> players,
        bool isRandomRevealOrder,
        Random? rng = null)
    {
        var ids = players.Select(p => p.Id).ToList();
        if (!isRandomRevealOrder || ids.Count <= 1)
            return ids;

        var random = rng ?? Random.Shared;
        for (int i = ids.Count - 1; i > 0; i--)
        {
            int j = random.Next(i + 1);
            (ids[i], ids[j]) = (ids[j], ids[i]);
        }

        return ids;
    }

    public static RoomSettingsDto ToDto(Room room) => new(
        room.Code,
        room.DayDurationMinutes,
        room.NightDurationSeconds,
        room.VotingDurationSeconds,
        room.MaxDays,
        room.MaxPlayers,
        room.BunkerCapacity,
        room.IsRandomRevealOrder,
        room.IsRandomRevealOrder ? "Random" : "Manual",
        room.IsSoundEnabled
    );
}

public sealed class RoomTurnOrderEntry
{
    public required int Day { get; init; }
    public required bool IsRandomRevealOrder { get; init; }
    public required List<Guid> OrderedPlayerIds { get; init; }
    public Guid? CurrentSpeakerPlayerId { get; set; }
    public HashSet<Guid> SpokenPlayerIds { get; } = [];
    public HashSet<Guid> RevealedTodayPlayerIds { get; } = [];
}

/// <summary>
/// Task 37: Bezpieczny wątkowo magazyn kolejności odkryć / debaty (Losowa / Ręczna)
/// oraz licznika meczów (rewanży) per pokój.
/// </summary>
public sealed class RoomTurnOrderTracker
{
    private readonly ConcurrentDictionary<string, RoomTurnOrderEntry> _orders =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, int> _matchNumbers =
        new(StringComparer.OrdinalIgnoreCase);

    public int GetMatchNumber(string roomCode) =>
        _matchNumbers.GetOrAdd(roomCode.ToUpperInvariant(), 1);

    public int IncrementMatchNumber(string roomCode) =>
        _matchNumbers.AddOrUpdate(roomCode.ToUpperInvariant(), 2, (_, current) => current + 1);

    public RoomTurnOrderEntry InitializeDayOrder(
        string roomCode,
        int day,
        IReadOnlyList<Guid> orderedPlayerIds,
        bool isRandomRevealOrder)
    {
        var list = orderedPlayerIds.ToList();
        var entry = new RoomTurnOrderEntry
        {
            Day = day,
            IsRandomRevealOrder = isRandomRevealOrder,
            OrderedPlayerIds = list,
            CurrentSpeakerPlayerId = list.FirstOrDefault() == Guid.Empty ? null : list.FirstOrDefault()
        };

        _orders[roomCode.ToUpperInvariant()] = entry;
        return entry;
    }

    public RoomTurnOrderEntry? GetOrder(string roomCode)
    {
        _orders.TryGetValue(roomCode.ToUpperInvariant(), out var entry);
        return entry;
    }

    public RoomTurnOrderEntry? AdvanceSpeaker(string roomCode)
    {
        if (!_orders.TryGetValue(roomCode.ToUpperInvariant(), out var entry))
            return null;

        lock (entry)
        {
            if (entry.OrderedPlayerIds.Count == 0)
                return entry;

            if (entry.CurrentSpeakerPlayerId.HasValue)
                entry.SpokenPlayerIds.Add(entry.CurrentSpeakerPlayerId.Value);

            var next = entry.OrderedPlayerIds.FirstOrDefault(id => !entry.SpokenPlayerIds.Contains(id));
            if (next != Guid.Empty)
            {
                entry.CurrentSpeakerPlayerId = next;
            }
            else
            {
                entry.SpokenPlayerIds.Clear();
                entry.CurrentSpeakerPlayerId = entry.OrderedPlayerIds[0];
            }

            return entry;
        }
    }

    public RoomTurnOrderEntry? SelectSpeaker(string roomCode, Guid playerId)
    {
        if (!_orders.TryGetValue(roomCode.ToUpperInvariant(), out var entry))
            return null;

        lock (entry)
        {
            if (!entry.OrderedPlayerIds.Contains(playerId))
                return null;

            entry.CurrentSpeakerPlayerId = playerId;
            return entry;
        }
    }

    public RoomTurnOrderEntry? MarkCardRevealed(string roomCode, Guid playerId)
    {
        if (!_orders.TryGetValue(roomCode.ToUpperInvariant(), out var entry))
            return null;

        lock (entry)
        {
            entry.RevealedTodayPlayerIds.Add(playerId);
            return entry;
        }
    }

    public void ClearDayOrder(string roomCode)
    {
        _orders.TryRemove(roomCode.ToUpperInvariant(), out _);
    }

    public static TurnOrderStateDto BuildDto(string roomCode, int matchNumber, Room room, RoomTurnOrderEntry? entry)
    {
        var playersById = room.Players.ToDictionary(p => p.Id);
        var orderedIds = entry?.OrderedPlayerIds.Where(playersById.ContainsKey).ToList()
            ?? room.Players.Select(p => p.Id).ToList();

        Guid? currentSpeaker;
        List<Guid> spoken;
        List<Guid> revealedToday;
        int day;
        bool isRandom;

        if (entry != null)
        {
            lock (entry)
            {
                day = entry.Day;
                isRandom = entry.IsRandomRevealOrder;
                currentSpeaker = entry.CurrentSpeakerPlayerId.HasValue && playersById.ContainsKey(entry.CurrentSpeakerPlayerId.Value)
                    ? entry.CurrentSpeakerPlayerId
                    : orderedIds.FirstOrDefault() == Guid.Empty ? null : orderedIds.FirstOrDefault();
                spoken = entry.SpokenPlayerIds.Where(playersById.ContainsKey).ToList();
                revealedToday = entry.RevealedTodayPlayerIds.Where(playersById.ContainsKey).ToList();
            }
        }
        else
        {
            day = room.CurrentDay;
            isRandom = room.IsRandomRevealOrder;
            currentSpeaker = orderedIds.FirstOrDefault() == Guid.Empty ? null : orderedIds.FirstOrDefault();
            spoken = [];
            revealedToday = [];
        }

        var spokenSet = spoken.ToHashSet();
        var revealedSet = revealedToday.ToHashSet();

        var queue = orderedIds
            .Select(id => playersById[id])
            .Select(p => new TurnOrderPlayerDto(
                p.Id,
                p.Nickname,
                p.IsOnline,
                p.IsSilenced,
                spokenSet.Contains(p.Id),
                revealedSet.Contains(p.Id)
            ))
            .ToList();

        return new TurnOrderStateDto(
            roomCode.ToUpperInvariant(),
            matchNumber,
            day,
            isRandom,
            isRandom ? "Random" : "Manual",
            currentSpeaker,
            orderedIds,
            spoken,
            revealedToday,
            queue
        );
    }
}
