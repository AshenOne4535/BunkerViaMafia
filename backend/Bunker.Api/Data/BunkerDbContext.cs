using Bunker.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Bunker.Api.Data;

public class BunkerDbContext : DbContext
{
    public BunkerDbContext(DbContextOptions<BunkerDbContext> options) : base(options)
    {
    }

    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<Player> Players => Set<Player>();
    public DbSet<TraitCard> TraitCards => Set<TraitCard>();
    public DbSet<PlayerTraitCard> PlayerTraitCards => Set<PlayerTraitCard>();
    public DbSet<GameEvent> GameEvents => Set<GameEvent>();
    public DbSet<PlayerNote> PlayerNotes => Set<PlayerNote>();
    public DbSet<NightAction> NightActions => Set<NightAction>();
    public DbSet<GameHistory> GameHistories => Set<GameHistory>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Room>()
            .HasIndex(r => r.Code)
            .IsUnique();

        modelBuilder.Entity<Player>()
            .HasOne(p => p.Room)
            .WithMany(r => r.Players)
            .HasForeignKey(p => p.RoomId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<GameEvent>()
            .HasOne(e => e.Room)
            .WithMany(r => r.Events)
            .HasForeignKey(e => e.RoomId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<GameEvent>()
            .HasIndex(e => new { e.RoomId, e.CreatedAt });

        modelBuilder.Entity<PlayerTraitCard>()
            .HasOne(pt => pt.Player)
            .WithMany(p => p.PlayerTraitCards)
            .HasForeignKey(pt => pt.PlayerId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PlayerTraitCard>()
            .HasOne(pt => pt.TraitCard)
            .WithMany(t => t.PlayerTraitCards)
            .HasForeignKey(pt => pt.TraitCardId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<PlayerTraitCard>()
            .HasIndex(pt => new { pt.PlayerId, pt.TraitCardId })
            .IsUnique();

        // Task 22
        modelBuilder.Entity<PlayerNote>()
            .HasOne(n => n.AuthorPlayer)
            .WithMany()
            .HasForeignKey(n => n.AuthorPlayerId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PlayerNote>()
            .HasOne(n => n.TargetPlayer)
            .WithMany()
            .HasForeignKey(n => n.TargetPlayerId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PlayerNote>()
            .HasIndex(n => new { n.AuthorPlayerId, n.TargetPlayerId })
            .IsUnique();

        // Task 29
        modelBuilder.Entity<NightAction>()
            .HasOne(na => na.Room)
            .WithMany()
            .HasForeignKey(na => na.RoomId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<NightAction>()
            .HasOne(na => na.ActorPlayer)
            .WithMany()
            .HasForeignKey(na => na.ActorPlayerId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<NightAction>()
            .HasOne(na => na.TargetPlayer)
            .WithMany()
            .HasForeignKey(na => na.TargetPlayerId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<NightAction>()
            .HasIndex(na => new { na.RoomId, na.RoundNumber, na.ActorPlayerId })
            .IsUnique();

        // Task 38
        modelBuilder.Entity<GameHistory>()
            .HasIndex(gh => gh.RoomCode);

        modelBuilder.Entity<GameHistory>()
            .HasIndex(gh => gh.FinishedAt);

        // Task 5: Data Seeding — 6 kategorii (30 kart startowych)
        modelBuilder.Entity<TraitCard>().HasData(
            // 1. Zawód (Profession)
            new TraitCard { Id = 1, Category = TraitCategory.Profession, Value = "Lekarz chirurg", Description = "Potrafi przeprowadzać operacje w warunkach polowych" },
            new TraitCard { Id = 2, Category = TraitCategory.Profession, Value = "Inżynier mechanik", Description = "Zna się na naprawie systemów wentylacji i generatorów" },
            new TraitCard { Id = 3, Category = TraitCategory.Profession, Value = "Botanik", Description = "Specjalista od uprawy roślin i hydroponiki" },
            new TraitCard { Id = 4, Category = TraitCategory.Profession, Value = "Żołnierz sił specjalnych", Description = "Wyszkolenie bojowe i obsługa broni" },
            new TraitCard { Id = 5, Category = TraitCategory.Profession, Value = "Influencer", Description = "Potrafi prowadzić transmisje na żywo, brak praktycznych umiejętności przetrwania" },

            // 2. Zdrowie (Health)
            new TraitCard { Id = 6, Category = TraitCategory.Health, Value = "Doskonałe zdrowie", Description = "Silna odporność i brak chorób przewlekłych" },
            new TraitCard { Id = 7, Category = TraitCategory.Health, Value = "Astma oskrzelowa", Description = "Wymaga inhalatora przy wysiłku i zapyleniu" },
            new TraitCard { Id = 8, Category = TraitCategory.Health, Value = "Cukrzyca typu 1", Description = "Wymaga regularnego podawania insuliny" },
            new TraitCard { Id = 9, Category = TraitCategory.Health, Value = "Krótkowzroczność (-5 D)", Description = "Bez okularów słabo widzi na odległość" },
            new TraitCard { Id = 10, Category = TraitCategory.Health, Value = "Alergia na kurz i pleśń", Description = "Częste kichanie i łzawienie oczu w zamkniętych pomieszczeniach" },

            // 3. Fobia (Phobia)
            new TraitCard { Id = 11, Category = TraitCategory.Phobia, Value = "Brak fobii", Description = "Stabilna psychika w sytuacjach kryzysowych" },
            new TraitCard { Id = 12, Category = TraitCategory.Phobia, Value = "Klaustrofobia", Description = "Paniczny lęk przed zamkniętymi i ciasnymi pomieszczeniami" },
            new TraitCard { Id = 13, Category = TraitCategory.Phobia, Value = "Arachnofobia", Description = "Paniczny lęk przed pająkami i owadami" },
            new TraitCard { Id = 14, Category = TraitCategory.Phobia, Value = "Nyktfobia", Description = "Silny lęk przed ciemnością i brakiem oświetlenia" },
            new TraitCard { Id = 15, Category = TraitCategory.Phobia, Value = "Mizofobia", Description = "Obsesyjny lęk przed brudem i zarazkami" },

            // 4. Hobby (Hobby)
            new TraitCard { Id = 16, Category = TraitCategory.Hobby, Value = "Survival i bushcraft", Description = "Umiejętność przetrwania w trudnych warunkach" },
            new TraitCard { Id = 17, Category = TraitCategory.Hobby, Value = "Gotowanie z konserw", Description = "Potrafi przygotować smaczny posiłek z minimalnych zapasów" },
            new TraitCard { Id = 18, Category = TraitCategory.Hobby, Value = "Krótkofalarstwo", Description = "Umiejętność obsługi i naprawy sprzętu radiowego" },
            new TraitCard { Id = 19, Category = TraitCategory.Hobby, Value = "Gra na gitarze", Description = "Podnosi morale grupy podczas długiej izolacji" },
            new TraitCard { Id = 20, Category = TraitCategory.Hobby, Value = "Gry planszowe i szachy", Description = "Rozwija myślenie strategiczne i organizuje czas wolny" },

            // 5. Ekwipunek (Equipment)
            new TraitCard { Id = 21, Category = TraitCategory.Equipment, Value = "Apteczka taktyczna", Description = "Zestaw opatrunków, antybiotyków i leków przeciwbólowych" },
            new TraitCard { Id = 22, Category = TraitCategory.Equipment, Value = "Skrzynka z narzędziami", Description = "Klucze, wkrętaki, lutownica i miernik napięcia" },
            new TraitCard { Id = 23, Category = TraitCategory.Equipment, Value = "Zapas nasion warzyw", Description = "Hermetycznie zapakowane nasiona do uprawy w bunkrze" },
            new TraitCard { Id = 24, Category = TraitCategory.Equipment, Value = "Licznik Geigera", Description = "Urządzenie do pomiaru poziomu promieniowania" },
            new TraitCard { Id = 25, Category = TraitCategory.Equipment, Value = "Dmuchany jednorożec", Description = "Zajmuje dużo miejsca i nie daje korzyści w bunkrze" },

            // 6. Wiek i Płeć (AgeAndGender)
            new TraitCard { Id = 26, Category = TraitCategory.AgeAndGender, Value = "Mężczyzna, 28 lat", Description = "W pełni sił fizycznych, płodny" },
            new TraitCard { Id = 27, Category = TraitCategory.AgeAndGender, Value = "Kobieta, 26 lat", Description = "W pełni sił fizycznych, płodna" },
            new TraitCard { Id = 28, Category = TraitCategory.AgeAndGender, Value = "Mężczyzna, 45 lat", Description = "Duże doświadczenie życiowe i dobra kondycja" },
            new TraitCard { Id = 29, Category = TraitCategory.AgeAndGender, Value = "Kobieta, 34 lata", Description = "Dobra kondycja fizyczna, wysoka odporność na stres" },
            new TraitCard { Id = 30, Category = TraitCategory.AgeAndGender, Value = "Mężczyzna, 68 lat", Description = "Emeryt, duże doświadczenie, ale ograniczona wydolność fizyczna" }
        );

        // Task 29: Rozszerzenie puli kart cech dla 8 graczy (додаткові 30 карток, Id 31–60)
        modelBuilder.Entity<TraitCard>().HasData(
            // 1. Zawód (Profession) — ще 5 карток (разом 10)
            new TraitCard { Id = 31, Category = TraitCategory.Profession, Value = "Psycholog kryzysowy", Description = "Potrafi łagodzić konflikty i przeciwdziałać panice w grupie" },
            new TraitCard { Id = 32, Category = TraitCategory.Profession, Value = "Elektryk wysokich napięć", Description = "Utrzymuje zasilanie awaryjne i naprawia instalacje elektryczne" },
            new TraitCard { Id = 33, Category = TraitCategory.Profession, Value = "Chemik laboratoryjny", Description = "Potrafi oczyszczać wodę i analizować skażenia" },
            new TraitCard { Id = 34, Category = TraitCategory.Profession, Value = "Kucharz wojskowy", Description = "Racjonalnie zarządza zapasami żywności dla dużej grupy" },
            new TraitCard { Id = 35, Category = TraitCategory.Profession, Value = "Prawnik korporacyjny", Description = "Świetnie negocjuje, lecz nie ma umiejętności technicznych" },

            // 2. Zdrowie (Health) — ще 5 карток (разом 10)
            new TraitCard { Id = 36, Category = TraitCategory.Health, Value = "Nadciśnienie tętnicze", Description = "Źle znosi silny stres i długotrwały wysiłek fizyczny" },
            new TraitCard { Id = 37, Category = TraitCategory.Health, Value = "Bezsenność przewlekła", Description = "Rzadko śpi, ale może pełnić warty nocne" },
            new TraitCard { Id = 38, Category = TraitCategory.Health, Value = "Ubytek słuchu (50%)", Description = "Ma trudności z usłyszeniem cichych rozmów i alarmów" },
            new TraitCard { Id = 39, Category = TraitCategory.Health, Value = "Złamana ręka w gipsie", Description = "Przez kilka tygodni ograniczona sprawność fizyczna" },
            new TraitCard { Id = 40, Category = TraitCategory.Health, Value = "Wysoka odporność na promieniowanie", Description = "Organizm lepiej znosi podwyższony poziom radiacji" },

            // 3. Fobia (Phobia) — ще 5 карток (разом 10)
            new TraitCard { Id = 41, Category = TraitCategory.Phobia, Value = "Hemofobia", Description = "Mdleje na widok krwi i poważnych ran" },
            new TraitCard { Id = 42, Category = TraitCategory.Phobia, Value = "Agorafobia", Description = "Lęk przed otwartą przestrzenią — w bunkrze czuje się bezpiecznie" },
            new TraitCard { Id = 43, Category = TraitCategory.Phobia, Value = "Pirofobia", Description = "Paniczny lęk przed ogniem i dymem" },
            new TraitCard { Id = 44, Category = TraitCategory.Phobia, Value = "Atychifobia", Description = "Paraliżujący strach przed popełnieniem błędu w kluczowym momencie" },
            new TraitCard { Id = 45, Category = TraitCategory.Phobia, Value = "Fonofobia", Description = "Silny niepokój przy głośnych dźwiękach i alarmach" },

            // 4. Hobby (Hobby) — ще 5 карток (разом 10)
            new TraitCard { Id = 46, Category = TraitCategory.Hobby, Value = "Pierwsza pomoc i ratownictwo", Description = "Ukończone kursy KPP i wolontariat medyczny" },
            new TraitCard { Id = 47, Category = TraitCategory.Hobby, Value = "Majsterkowanie i spawanie", Description = "Potrafi naprawiać zamki, zawiasy i metalowe konstrukcje" },
            new TraitCard { Id = 48, Category = TraitCategory.Hobby, Value = "Amatorska astronomia", Description = "Świetna orientacja w terenie bez GPS" },
            new TraitCard { Id = 49, Category = TraitCategory.Hobby, Value = "Strzelectwo sportowe", Description = "Celnie strzela i potrafi konserwować broń" },
            new TraitCard { Id = 50, Category = TraitCategory.Hobby, Value = "Kolekcjonowanie znaczków", Description = "Rozwija cierpliwość, ale nie pomaga w przetrwaniu" },

            // 5. Ekwipunek (Equipment) — ще 5 карток (разом 10)
            new TraitCard { Id = 51, Category = TraitCategory.Equipment, Value = "Filtry do uzdatniania wody", Description = "Zapewniają czystą wodę pitną na wiele miesięcy" },
            new TraitCard { Id = 52, Category = TraitCategory.Equipment, Value = "Zestaw krótkofalówek (4 szt.)", Description = "Pozwala na komunikację podczas wypraw poza bunkier" },
            new TraitCard { Id = 53, Category = TraitCategory.Equipment, Value = "Maska przeciwgazowa z filtrami", Description = "Chroni drogi oddechowe przy wyjściu na powierzchnię" },
            new TraitCard { Id = 54, Category = TraitCategory.Equipment, Value = "Powerbank solarny i latarki LED", Description = "Awaryjne źródło światła i energii" },
            new TraitCard { Id = 55, Category = TraitCategory.Equipment, Value = "Walizka z gotówką", Description = "Bezużyteczna w świecie po katastrofie" },

            // 6. Wiek i Płeć (AgeAndGender) — ще 5 карток (разом 10)
            new TraitCard { Id = 56, Category = TraitCategory.AgeAndGender, Value = "Kobieta, 22 lata", Description = "Młoda, bardzo dobra sprawność fizyczna, płodna" },
            new TraitCard { Id = 57, Category = TraitCategory.AgeAndGender, Value = "Mężczyzna, 31 lat", Description = "Wysoka wytrzymałość fizyczna, płodny" },
            new TraitCard { Id = 58, Category = TraitCategory.AgeAndGender, Value = "Kobieta, 41 lat", Description = "Opanowana, duże doświadczenie organizacyjne" },
            new TraitCard { Id = 59, Category = TraitCategory.AgeAndGender, Value = "Mężczyzna, 52 lata", Description = "Stabilny emocjonalnie, umiarkowana kondycja" },
            new TraitCard { Id = 60, Category = TraitCategory.AgeAndGender, Value = "Kobieta, 63 lata", Description = "Ogromna wiedza życiowa, ograniczona wydolność fizyczna" }
        );
    }
}