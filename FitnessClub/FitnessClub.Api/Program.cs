using FitnessClub.Persistence;
using Npgsql;
using FitnessClub.Api;
using FitnessClub.Contracts;
using FitnessClub.CustomerModule;
using FitnessClub.MembershipModule;
using FitnessClub.VisitModule;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("FitnessClub")
    ?? throw new InvalidOperationException("Задайте ConnectionStrings__FitnessClub (см. RUNNING_RU.md).");
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
builder.Services.AddSingleton<IFitnessRepository, PostgresFitnessRepository>();
builder.Services.AddSingleton<CustomerService>();
builder.Services.AddSingleton<MembershipService>();
builder.Services.AddSingleton<IMembershipValidationService>(sp => sp.GetRequiredService<MembershipService>());
builder.Services.AddSingleton<VisitService>();
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();
app.UseCors();

DatabaseSetup.Initialize(
    app.Services.GetRequiredService<NpgsqlDataSource>());

app.Use(async (context, next) =>
{
    try { await next(context); }
    catch (DataConflictException ex)
    {
        context.Response.StatusCode = 409;
        await context.Response.WriteAsJsonAsync(new ErrorDto("DATA_CONFLICT", ex.Message));
    }
    catch (NpgsqlException ex)
    {
        app.Logger.LogError(ex, "Ошибка PostgreSQL");
        context.Response.StatusCode = 503;
        await context.Response.WriteAsJsonAsync(new ErrorDto("DATABASE_UNAVAILABLE", "База данных временно недоступна."));
    }
});

app.MapGet("/health", async (NpgsqlDataSource source, CancellationToken ct) =>
{
    await using var cmd = source.CreateCommand("SELECT count(*) FROM schema_migrations");
    await cmd.ExecuteScalarAsync(ct);
    return Results.Ok(new { status = "ok", database = "PostgreSQL", time = DateTime.UtcNow });
});

var customers = app.MapGroup("/api/customers");
customers.MapGet("/", (CustomerService s, string? q) => s.Search(q));
customers.MapGet("/{id:guid}", (CustomerService s, Guid id) =>
    s.GetById(id) is { } c ? Results.Ok(c) : Results.NotFound());
customers.MapPost("/", (CustomerService s, CreateCustomerRequest r) =>
    Guarded(() => Results.Created($"/api/customers/", s.Create(r))));
customers.MapPut("/{id:guid}", (CustomerService s, Guid id, CreateCustomerRequest r) =>
    Guarded(() => s.Update(id, r) is { } c ? Results.Ok(c) : Results.NotFound()));
customers.MapDelete("/{id:guid}", (CustomerService s, Guid id) =>
    s.Delete(id) ? Results.NoContent() : Results.NotFound());

var memberships = app.MapGroup("/api/memberships");
memberships.MapGet("/", (MembershipService s, Guid? customerId) =>
    customerId is { } id ? s.GetByCustomer(id) : s.GetAll());
memberships.MapPost("/", (MembershipService m, CustomerService c, CreateMembershipRequest r) =>
    Guarded(() =>
    {
        if (c.GetById(r.CustomerId) is null)
            return Results.NotFound(new ErrorDto(FitnessErrorCodes.InvalidRequest, "Клиент не найден."));
        var created = m.CreateMembership(r.CustomerId, r.Type, r.StartDate, r.DurationDays, r.Price);
        return Results.Created("/api/memberships/", created);
    }));
memberships.MapPost("/{id:guid}/cancel", (MembershipService s, Guid id) =>
    s.Cancel(id) ? Results.NoContent() : Results.NotFound());

var visits = app.MapGroup("/api/visits");
visits.MapGet("/", (VisitService s) => s.GetVisits().OrderByDescending(v => v.VisitDate));
visits.MapPost("/", async (VisitService s, RegisterVisitRequest r, CancellationToken ct) =>
{
    var result = await s.RegisterVisitAsync(r, ct);
    return result.Success
        ? Results.Ok(result.Visit)
        : Results.Conflict(new ErrorDto(result.ErrorCode ?? FitnessErrorCodes.InvalidRequest, ErrorMessages.For(result.ErrorCode)));
});

app.MapGet("/api/reports/summary", (CustomerService c, MembershipService m, VisitService v) =>
{
    var today = DateTime.Today;
    var all = m.GetAll();
    var vs = v.GetVisits();
    return new SummaryReportDto(
        c.Search().Count,
        all.Count(x => x.Status == MembershipStatuses.Active && x.StartDate.Date <= today && x.EndDate.Date >= today),
        vs.Count,
        vs.Count(x => x.VisitDate.Date == today),
        all.Where(x => x.Status != MembershipStatuses.Blocked).Sum(x => x.Price));
});

app.Run();

static IResult Guarded(Func<IResult> action)
{
    try { return action(); }
    catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
    {
        return Results.BadRequest(new ErrorDto(FitnessErrorCodes.InvalidRequest, ex.Message.Split(" (Parameter")[0]));
    }
}

public partial class Program;
