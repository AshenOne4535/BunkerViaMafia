using System.Text.Json.Serialization;

namespace Bunker.Api.Models;

public enum GamePhase
{
    Lobby = 0,
    DayDiscussion = 1,
    NightActions = 2,
    FinalVoting = 3,
    Ended = 4
}

public enum SecretRole
{
    None = 0,
    Survivor = 1,   // Ocalały
    Traitor = 2,    // Zarażony / Zdrajca (Sabotażysta)
    Doctor = 3,     // Lekarz
    Scientist = 4   // Naukowiec
}

public enum TraitCategory
{
    Profession = 1,   // Zawód
    Health = 2,       // Zdrowie
    Phobia = 3,       // Fobia
    Hobby = 4,        // Hobby
    Equipment = 5,    // Ekwipunek
    AgeAndGender = 6  // Wiek i Płeć
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum InvestigationTag
{
    None = 0,        // Без тегу
    Trusted = 1,     // Zaufany (Довіряю)
    Suspicious = 2,  // Podejrzany (Підозрілий)
    Mafia = 3,       // Mafia / Sabotażysta (Мафія)
    Useful = 4,      // Przydatny w bunkrze (Корисний)
    VoteOut = 5      // Do wyrzucenia (На виліт)
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum NightActionType
{
    Skip = 0,        // Пропуск ходу
    Kill = 1,        // Усунення / саботаж (Мафія)
    Heal = 2,        // Лікування / захист (Лікар)
    Investigate = 3, // Перевірка гравця (Детектив / Комісар)
    Block = 4        // Блокування дії гравця
}