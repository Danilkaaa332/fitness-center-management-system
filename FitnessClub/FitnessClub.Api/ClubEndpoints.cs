using System.Security.Claims;
using FitnessClub.Contracts;
using FitnessClub.CustomerModule;
using FitnessClub.Persistence;
using FitnessClub.VisitModule;

namespace FitnessClub.Api;

internal static class ClubEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var customers = api.MapGroup("/customers");
        customers.MapGet("/", (CustomerService s, string? q) => s.Search(q));
        customers.MapGet("/archived", (PostgresFitnessRepository db, string? q) => db.FindCustomers(q, true));
        customers.MapPost("/{id:guid}/restore", (PostgresFitnessRepository db, Guid id) => db.RestoreCustomer(id));
        customers.MapGet("/{id:guid}", (CustomerService s, Guid id) => s.GetById(id) is { } c ? Results.Ok(c) : Results.NotFound());
        customers.MapPost("/", (CustomerService s, CreateCustomerRequest r) =>
        {
            if (r.RequestId is null || r.RequestId == Guid.Empty) throw new ArgumentException("Укажите идентификатор операции создания клиента.");
            var customer = s.Create(r);
            return Results.Created($"/api/customers/{customer.Id}", customer);
        });
        customers.MapPut("/{id:guid}", (CustomerService s, Guid id, CreateCustomerRequest r) =>
            s.Update(id, r) is { } c ? Results.Ok(c) : Results.NotFound());
        customers.MapDelete("/{id:guid}", (CustomerService s, Guid id) => s.Delete(id) ? Results.NoContent() : Results.NotFound());
        customers.MapPut("/{id:guid}/status", (PostgresFitnessRepository db, Guid id, CustomerStatusRequest r) =>
            db.SetCustomerStatus(id, r.Blocked)).RequireAuthorization("Management");

        var tariffs = api.MapGroup("/tariffs");
        tariffs.MapGet("/", (PostgresFitnessRepository db) => db.GetTariffs());
        tariffs.MapGet("/{id:guid}", (PostgresFitnessRepository db, Guid id) => db.GetTariff(id) is { } t ? Results.Ok(t) : Results.NotFound());
        tariffs.MapPost("/", (PostgresFitnessRepository db, TariffRequest r) =>
        {
            var tariff = db.SaveTariff(null, r);
            return Results.Created($"/api/tariffs/{tariff.Id}", tariff);
        }).RequireAuthorization("Management");
        tariffs.MapPut("/{id:guid}", (PostgresFitnessRepository db, Guid id, TariffRequest r) => db.SaveTariff(id, r))
            .RequireAuthorization("Management");

        var members = api.MapGroup("/memberships");
        members.MapGet("/", (PostgresFitnessRepository db, Guid? customerId) => db.GetMemberships(customerId));
        members.MapGet("/{id:guid}", (PostgresFitnessRepository db, Guid id) => db.GetMembership(id) is { } m ? Results.Ok(m) : Results.NotFound());
        members.MapPost("/", (PostgresFitnessRepository db, SellMembershipRequest r) =>
        {
            var (membership, created) = db.SellMembership(r);
            return created ? Results.Created($"/api/memberships/{membership.Id}", membership) : Results.Ok(membership);
        });
        members.MapPost("/{id:guid}/cancel", (PostgresFitnessRepository db, Guid id) => db.CancelMembership(id) ? Results.NoContent() : Results.NotFound());
        members.MapPost("/{id:guid}/restore", (PostgresFitnessRepository db, Guid id) => db.RestoreMembership(id));
        members.MapPost("/{id:guid}/refunds", (PostgresFitnessRepository db, Guid id, RefundRequest r) =>
        {
            db.RecordRefund(id, r);
            return Results.NoContent();
        }).RequireAuthorization("Management");

        var visits = api.MapGroup("/visits");
        visits.MapGet("/", (PostgresFitnessRepository db) => db.GetVisits());
        visits.MapGet("/{id:guid}", (PostgresFitnessRepository db, Guid id) => db.GetVisit(id) is { } v ? Results.Ok(v) : Results.NotFound());
        visits.MapPost("/", async (VisitService s, RegisterVisitRequest r, CancellationToken ct) =>
            VisitResponse(await s.RegisterVisitAsync(r, ct), true));
        visits.MapPut("/{id:guid}", async (Guid id, PostgresFitnessRepository db, RegisterVisitRequest r, CancellationToken ct) =>
            VisitResponse(await db.SaveVisitAsync(id, r, ct), false));
        visits.MapPost("/{id:guid}/cancel", (Guid id, long? version, PostgresFitnessRepository db) =>
            db.CancelVisit(id, version) ? Results.NoContent() : Results.NotFound());

        api.MapGet("/reports/summary", (PostgresFitnessRepository db, ClaimsPrincipal user) => db.GetSummary(user.IsInRole(StaffRoles.Admin)));
        api.MapGet("/reports/period", (PostgresFitnessRepository db, ClaimsPrincipal user, DateOnly from, DateOnly to) =>
            db.GetPeriod(from, to, user.IsInRole(StaffRoles.Admin)));
    }

    private static IResult VisitResponse(RegisterVisitResult result, bool created)
    {
        if (result.Visit is { } visit && result.Success)
            return created ? Results.Created($"/api/visits/{visit.Id}", visit) : Results.Ok(visit);
        var code = result.ErrorCode ?? FitnessErrorCodes.InvalidRequest;
        var status = code switch
        {
            FitnessErrorCodes.InvalidRequest or FitnessErrorCodes.FutureVisit or FitnessErrorCodes.VisitBeforeBirth => 400,
            FitnessErrorCodes.MembershipNotFound => 404,
            _ => 409
        };
        return Results.Json(new ErrorDto(code, ErrorMessages.For(code)), statusCode: status);
    }
}
