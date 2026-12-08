using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Bunker.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddNightActionsAndExpandTraitCards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "NightActions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RoomId = table.Column<Guid>(type: "uuid", nullable: false),
                    RoundNumber = table.Column<int>(type: "integer", nullable: false),
                    ActorPlayerId = table.Column<Guid>(type: "uuid", nullable: false),
                    TargetPlayerId = table.Column<Guid>(type: "uuid", nullable: true),
                    ActionType = table.Column<int>(type: "integer", nullable: false),
                    IsResolved = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NightActions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_NightActions_Players_ActorPlayerId",
                        column: x => x.ActorPlayerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_NightActions_Players_TargetPlayerId",
                        column: x => x.TargetPlayerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_NightActions_Rooms_RoomId",
                        column: x => x.RoomId,
                        principalTable: "Rooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "TraitCards",
                columns: new[] { "Id", "Category", "Description", "Value" },
                values: new object[,]
                {
                    { 31, 1, "Potrafi łagodzić konflikty i przeciwdziałać panice w grupie", "Psycholog kryzysowy" },
                    { 32, 1, "Utrzymuje zasilanie awaryjne i naprawia instalacje elektryczne", "Elektryk wysokich napięć" },
                    { 33, 1, "Potrafi oczyszczać wodę i analizować skażenia", "Chemik laboratoryjny" },
                    { 34, 1, "Racjonalnie zarządza zapasami żywności dla dużej grupy", "Kucharz wojskowy" },
                    { 35, 1, "Świetnie negocjuje, lecz nie ma umiejętności technicznych", "Prawnik korporacyjny" },
                    { 36, 2, "Źle znosi silny stres i długotrwały wysiłek fizyczny", "Nadciśnienie tętnicze" },
                    { 37, 2, "Rzadko śpi, ale może pełnić warty nocne", "Bezsenność przewlekła" },
                    { 38, 2, "Ma trudności z usłyszeniem cichych rozmów i alarmów", "Ubytek słuchu (50%)" },
                    { 39, 2, "Przez kilka tygodni ograniczona sprawność fizyczna", "Złamana ręka w gipsie" },
                    { 40, 2, "Organizm lepiej znosi podwyższony poziom radiacji", "Wysoka odporność na promieniowanie" },
                    { 41, 3, "Mdleje na widok krwi i poważnych ran", "Hemofobia" },
                    { 42, 3, "Lęk przed otwartą przestrzenią — w bunkrze czuje się bezpiecznie", "Agorafobia" },
                    { 43, 3, "Paniczny lęk przed ogniem i dymem", "Pirofobia" },
                    { 44, 3, "Paraliżujący strach przed popełnieniem błędu w kluczowym momencie", "Atychifobia" },
                    { 45, 3, "Silny niepokój przy głośnych dźwiękach i alarmach", "Fonofobia" },
                    { 46, 4, "Ukończone kursy KPP i wolontariat medyczny", "Pierwsza pomoc i ratownictwo" },
                    { 47, 4, "Potrafi naprawiać zamki, zawiasy i metalowe konstrukcje", "Majsterkowanie i spawanie" },
                    { 48, 4, "Świetna orientacja w terenie bez GPS", "Amatorska astronomia" },
                    { 49, 4, "Celnie strzela i potrafi konserwować broń", "Strzelectwo sportowe" },
                    { 50, 4, "Rozwija cierpliwość, ale nie pomaga w przetrwaniu", "Kolekcjonowanie znaczków" },
                    { 51, 5, "Zapewniają czystą wodę pitną na wiele miesięcy", "Filtry do uzdatniania wody" },
                    { 52, 5, "Pozwala na komunikację podczas wypraw poza bunkier", "Zestaw krótkofalówek (4 szt.)" },
                    { 53, 5, "Chroni drogi oddechowe przy wyjściu na powierzchnię", "Maska przeciwgazowa z filtrami" },
                    { 54, 5, "Awaryjne źródło światła i energii", "Powerbank solarny i latarki LED" },
                    { 55, 5, "Bezużyteczna w świecie po katastrofie", "Walizka z gotówką" },
                    { 56, 6, "Młoda, bardzo dobra sprawność fizyczna, płodna", "Kobieta, 22 lata" },
                    { 57, 6, "Wysoka wytrzymałość fizyczna, płodny", "Mężczyzna, 31 lat" },
                    { 58, 6, "Opanowana, duże doświadczenie organizacyjne", "Kobieta, 41 lat" },
                    { 59, 6, "Stabilny emocjonalnie, umiarkowana kondycja", "Mężczyzna, 52 lata" },
                    { 60, 6, "Ogromna wiedza życiowa, ograniczona wydolność fizyczna", "Kobieta, 63 lata" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_NightActions_ActorPlayerId",
                table: "NightActions",
                column: "ActorPlayerId");

            migrationBuilder.CreateIndex(
                name: "IX_NightActions_RoomId_RoundNumber_ActorPlayerId",
                table: "NightActions",
                columns: new[] { "RoomId", "RoundNumber", "ActorPlayerId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_NightActions_TargetPlayerId",
                table: "NightActions",
                column: "TargetPlayerId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "NightActions");

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 31);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 32);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 33);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 34);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 35);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 36);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 37);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 38);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 39);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 40);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 41);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 42);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 43);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 44);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 45);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 46);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 47);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 48);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 49);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 50);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 51);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 52);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 53);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 54);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 55);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 56);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 57);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 58);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 59);

            migrationBuilder.DeleteData(
                table: "TraitCards",
                keyColumn: "Id",
                keyValue: 60);
        }
    }
}
