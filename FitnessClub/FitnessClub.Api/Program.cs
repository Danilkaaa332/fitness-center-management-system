using FitnessClub.Api;
using FitnessClub.Contracts;
using FitnessClub.CustomerModule;
using FitnessClub.MembershipModule;
using FitnessClub.Persistence;
using FitnessClub.VisitModule;
using Npgsql;

var probeOnly = args.Length == 1 && args[0] == "--check-club-db";
if (args.Length == 2 && args[0] == "--write-snapshot-sql")
{
    ClubSnapshot.WriteExportSql(args[1]);
    return;
}
var exportOnly = args.Length == 2 && args[0] == "--export-snapshot";
var builder = WebApplication.CreateBuilder(probeOnly || exportOnly ? Array.Empty<string>() : args);
var settings = new ServerSettings(builder.Configuration, builder.Environment.ContentRootPath);
if (probeOnly)
{
    Environment.ExitCode = DatabaseProbe.Run(settings);
    return;
}
if (exportOnly)
{
    try
    {
        var selected = Environment.GetEnvironmentVariable("FITNESS_EXPORT_SELECTED") == "1";
        ClubSnapshot.Export(settings.ConnectionString(), args[1], selected ? DatabaseProbe.DatabaseIdentity : null,
            Environment.GetEnvironmentVariable("FITNESS_EXPORT_IDENTITY"));
    }
    catch (Exception ex) when (ex is NpgsqlException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
    {
        Console.Error.WriteLine("Не удалось сохранить снимок. Проверьте подключение к исходной базе, версию схемы и каталог назначения.");
        Environment.ExitCode = 2;
    }
    return;
}
using var sharedCertificate = SharedEndpoint.Configure(builder);
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(settings.ConnectionString()));
StaffAccess.Configure(builder.Services);
builder.Services.AddScoped(sp =>
{
    var context = sp.GetRequiredService<IHttpContextAccessor>();
    return new PostgresFitnessRepository(sp.GetRequiredService<NpgsqlDataSource>(), () => StaffAccess.Current(context.HttpContext?.User));
});
builder.Services.AddScoped<IFitnessRepository>(sp => sp.GetRequiredService<PostgresFitnessRepository>());
builder.Services.AddScoped<CustomerService>();
builder.Services.AddScoped<MembershipService>();
builder.Services.AddScoped<IMembershipValidationService>(sp => sp.GetRequiredService<MembershipService>());
builder.Services.AddScoped<VisitService>();

var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    string InitialAdminHash() => StaffAccess.PasswordHash(settings.Secret("FITNESS_ADMIN_PASSWORD") ??
        throw new InvalidOperationException("Для первого запуска укажите FITNESS_ADMIN_PASSWORD или используйте Start.cmd."));
    try { DatabaseSetup.Initialize(scope.ServiceProvider.GetRequiredService<NpgsqlDataSource>(), settings.Get("FITNESS_SNAPSHOT_FILE"), InitialAdminHash); }
    catch (NpgsqlException ex)
    {
        throw new InvalidOperationException("Не удалось подготовить PostgreSQL. Проверьте адрес, порт, имя базы и пароль из FitnessClub/.env.", ex);
    }
    scope.ServiceProvider.GetRequiredService<PostgresFitnessRepository>().BootstrapAdmin("admin", InitialAdminHash);
}

app.Use(async (context, next) =>
{
    try { await next(context); }
    catch (Exception ex) when (ex is ArgumentException or DataConflictException or MissingRecordException or NpgsqlException or BadHttpRequestException)
    {
        var (status, code, message) = ex switch
        {
            BadHttpRequestException => (400, "INVALID_REQUEST", "Проверьте параметры и формат данных."),
            ArgumentException => (400, "INVALID_REQUEST", ex.Message.Split(" (Parameter")[0]),
            MissingRecordException => (404, "NOT_FOUND", ex.Message),
            DataConflictException => (409, "DATA_CONFLICT", ex.Message),
            NpgsqlException db when db.IsTransient => (503, "DATABASE_UNAVAILABLE", "База данных временно недоступна."),
            _ => (500, "DATABASE_ERROR", "Не удалось выполнить операцию с базой данных.")
        };
        if (ex is NpgsqlException) app.Logger.LogError(ex, "Ошибка работы с PostgreSQL");
        context.Response.StatusCode = status;
        await context.Response.WriteAsJsonAsync(new ErrorDto(code, message));
    }
});
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapGet("/health", async (NpgsqlDataSource source, CancellationToken ct) =>
{
    await using var cmd = source.CreateCommand("SELECT count(*) FROM schema_migrations");
    await cmd.ExecuteScalarAsync(ct);
    return Results.Ok(new { status = "ok", database = "PostgreSQL", time = DateTime.UtcNow });
});
var api = app.MapGroup("/api").RequireAuthorization();
StaffAccess.Map(app, api, settings.Get("FITNESS_LOCAL_ADMIN_SETUP") == "1" ? settings.Secret("FITNESS_ADMIN_PASSWORD") : null);
ClubEndpoints.Map(api);
app.Run();

public partial class Program;
