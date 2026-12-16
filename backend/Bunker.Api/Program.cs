using System.Text.Json.Serialization;
using Bunker.Api.Data;
using Bunker.Api.Hubs;
using Bunker.Api.Middleware;
using Bunker.Api.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// 1. Kontekst bazy danych PostgreSQL
builder.Services.AddDbContext<BunkerDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

// 2. Serwisy aplikacji
builder.Services.AddSingleton<RoomTimerTracker>();
builder.Services.AddSingleton<NightSabotageTracker>();
builder.Services.AddScoped<IGameEventService, GameEventService>();
builder.Services.AddScoped<INightSabotageService, NightSabotageService>();
builder.Services.AddScoped<IDiscussionTimerService, DiscussionTimerService>();
builder.Services.AddScoped<IGamePhaseService, GamePhaseService>();
builder.Services.AddScoped<IRoomService, RoomService>();
builder.Services.AddScoped<CardAssignmentService>();
builder.Services.AddScoped<InvestigationService>();
builder.Services.AddScoped<NightActionService>();
builder.Services.AddScoped<GameHistoryService>();
builder.Services.AddScoped<IPlayerSessionService, PlayerSessionService>();
builder.Services.AddHostedService<DiscussionTimerHostedService>();

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowReact", policy =>
    {
        policy.SetIsOriginAllowed(_ => true)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.AddSignalR()
    .AddJsonProtocol(options =>
    {
        options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.AddOpenApi();

var app = builder.Build();

// Task 38: Automatyczne zastosowanie migracji EF Core przy starcie (wspiera Docker i środowisko lokalne)
using (var scope = app.Services.CreateScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<BunkerDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    var inContainer = string.Equals(
        Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"),
        "true",
        StringComparison.OrdinalIgnoreCase);
    var maxAttempts = inContainer ? 5 : 1;

    for (var attempt = 1; attempt <= maxAttempts; attempt++)
    {
        try
        {
            dbContext.Database.Migrate();
            logger.LogInformation("Migracje bazy danych PostgreSQL zostały pomyślnie zastosowane.");
            break;
        }
        catch (Exception ex)
        {
            if (attempt < maxAttempts)
            {
                logger.LogWarning(
                    ex,
                    "Baza danych PostgreSQL jeszcze się uruchamia (próba {Attempt}/{MaxAttempts}). Ponowienie za 3 s...",
                    attempt,
                    maxAttempts);
                Thread.Sleep(3000);
            }
            else
            {
                logger.LogError(ex, "Nie udało się zastosować migracji bazy danych przy starcie.");
                if (inContainer)
                    throw;
            }
        }
    }
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseCors("AllowReact");
app.UseAuthorization();
app.MapControllers();
app.MapHub<GameHub>("/hubs/game");

app.Run();
