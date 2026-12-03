using FitnessClub.Contracts;
using FitnessClub.MembershipModule;
using FitnessClub.VisitModule;
using Microsoft.Extensions.Logging.Abstractions;

namespace FitnessClub.Tests;

public class FitnessClubTests
{
    private readonly MemoryRepository repository = new();

    [Fact]
    public async Task MembershipService_WhenMembershipExpired_ReturnsMembershipExpiredError()
    {
        var service = new MembershipService(NullLogger<MembershipService>.Instance, repository);
        var startDate = new DateTime(2026, 9, 1);
        var membership = service.CreateMembership(Guid.NewGuid(), "Месячный безлимит", startDate, 30, 3500m);

        var visitDate = new DateTime(2026, 10, 15);
        var result = await service.CheckValidityAsync(new MembershipCheckRequest(membership.Id, visitDate));

        Assert.False(result.IsValid);
        Assert.Equal("MEMBERSHIP_EXPIRED", result.ErrorCode);
    }

    [Fact]
    public async Task VisitIntegration_WhenMembershipIsActive_RegistersVisitSuccessfully()
    {
        var membershipService = new MembershipService(NullLogger<MembershipService>.Instance, repository);
        var visitService = new VisitService(membershipService, NullLogger<VisitService>.Instance, repository);

        var customerId = Guid.NewGuid();
        var startDate = ClubRules.Today.AddDays(-20);
        var membership = membershipService.CreateMembership(customerId, "Месячный безлимит", startDate, 30, 3500m);

        var request = new RegisterVisitRequest(customerId, membership.Id, startDate.AddDays(14));
        var (success, errorCode, visit) = await visitService.RegisterVisitAsync(request);

        Assert.True(success);
        Assert.Null(errorCode);
        Assert.NotNull(visit);
        Assert.Single(visitService.GetVisits());
    }

    [Fact]
    public async Task VisitIntegration_WhenMembershipIsBlocked_RejectsVisit()
    {
        var membershipService = new MembershipService(NullLogger<MembershipService>.Instance, repository);
        var visitService = new VisitService(membershipService, NullLogger<VisitService>.Instance, repository);

        var customerId = Guid.NewGuid();
        var startDate = ClubRules.Today.AddDays(-20);
        var membership = membershipService.CreateMembership(customerId, "Годовой с бассейном", startDate, 365, 25000m, status: "Blocked");

        var request = new RegisterVisitRequest(customerId, membership.Id, startDate.AddDays(14));
        var (success, errorCode, visit) = await visitService.RegisterVisitAsync(request);

        Assert.False(success);
        Assert.Equal("MEMBERSHIP_BLOCKED", errorCode);
        Assert.Null(visit);
        Assert.Empty(visitService.GetVisits());
    }

    [Fact]
    public async Task Regression_CheckValidity_OnLastDayEvening_ShouldBeValid()
    {
        var service = new MembershipService(NullLogger<MembershipService>.Instance, repository);
        var startDate = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc);
        var membership = new MembershipDto(Guid.NewGuid(), Guid.NewGuid(), "Месячный безлимит", startDate,
            new DateTime(2026, 10, 31), 3500m, MembershipStatuses.Active);
        repository.AddMembership(membership);

        var eveningVisitOnLastDay = new DateTime(2026, 10, 31, 18, 30, 0, DateTimeKind.Utc);
        var result = await service.CheckValidityAsync(new MembershipCheckRequest(membership.Id, eveningVisitOnLastDay));

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorCode);
    }

    [Fact]
    public void CreateMembership_WhenDurationOrPriceIsInvalid_ThrowsArgumentOutOfRangeException()
    {
        var service = new MembershipService(NullLogger<MembershipService>.Instance, repository);
        var startDate = new DateTime(2026, 10, 1);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            service.CreateMembership(Guid.NewGuid(), "Месячный", startDate, durationDays: 0, price: 3500m));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            service.CreateMembership(Guid.NewGuid(), "Месячный", startDate, durationDays: 30, price: -100m));
    }

    [Fact]
    public async Task RegisterVisitAsync_WhenCancellationRequested_ThrowsOperationCanceledException()
    {
        var membershipService = new MembershipService(NullLogger<MembershipService>.Instance, repository);
        var visitService = new VisitService(membershipService, NullLogger<VisitService>.Instance, repository);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var request = new RegisterVisitRequest(Guid.NewGuid(), Guid.NewGuid(), new DateTime(2026, 10, 15));

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            visitService.RegisterVisitAsync(request, cts.Token));
    }

    [Fact]
    public async Task MembershipService_WhenStatusIsFrozenOrHasSpaces_ReturnsMembershipBlockedError()
    {
        var service = new MembershipService(NullLogger<MembershipService>.Instance, repository);
        var startDate = ClubRules.Today.AddDays(-10);
        var frozen = service.CreateMembership(Guid.NewGuid(), "Годовой", startDate, 365, 25000m, MembershipStatuses.Frozen);
        var blocked = new MembershipDto(Guid.NewGuid(), Guid.NewGuid(), "Месячный", startDate,
            startDate.AddDays(30), 3500m, " Blocked ");
        repository.AddMembership(blocked);

        foreach (var membership in new[] { frozen, blocked })
        {
            var result = await service.CheckValidityAsync(new MembershipCheckRequest(membership.Id, ClubRules.Today));
            Assert.False(result.IsValid);
            Assert.Equal(FitnessErrorCodes.MembershipBlocked, result.ErrorCode);
        }
    }

    [Fact]
    public async Task VisitIntegration_WhenDuplicateVisitOnSameDay_RejectsSecondVisit()
    {
        var membershipService = new MembershipService(NullLogger<MembershipService>.Instance, repository);
        var visitService = new VisitService(membershipService, NullLogger<VisitService>.Instance, repository);
        var customerId = Guid.NewGuid();
        var membership = membershipService.CreateMembership(customerId, "Месячный", ClubRules.Today.AddDays(-10), 30, 3500m);
        var first = await visitService.RegisterVisitAsync(new RegisterVisitRequest(customerId, membership.Id, ClubRules.Today.AddHours(10)));
        var second = await visitService.RegisterVisitAsync(new RegisterVisitRequest(customerId, membership.Id, ClubRules.Today.AddHours(18)));

        Assert.True(first.Success);
        Assert.False(second.Success);
        Assert.Equal(FitnessErrorCodes.DuplicateVisit, second.ErrorCode);
        Assert.Single(visitService.GetVisits());
    }
    [Fact]
    public void OneDayMembership_EndsOnStartDate_AndVisitOffsetUsesClubDate()
    {
        var start = new DateTime(2026, 11, 30);
        Assert.Equal(start, ClubRules.EndDate(start, 1));
        var m = new MembershipDto(Guid.NewGuid(), Guid.NewGuid(), "Разовое", start, ClubRules.EndDate(start, 1), 500m, MembershipStatuses.Active);
        Assert.True(ClubRules.Available(m, start.AddHours(23)));
        Assert.False(ClubRules.Available(m, start.AddDays(1)));
        var a = System.Text.Json.JsonSerializer.Deserialize<RegisterVisitRequest>("{\"VisitDate\":\"2026-11-29T22:30:00Z\"}");
        var b = System.Text.Json.JsonSerializer.Deserialize<RegisterVisitRequest>("{\"VisitDate\":\"2026-11-30T01:30:00+03:00\"}");
        var local = System.Text.Json.JsonSerializer.Deserialize<RegisterVisitRequest>("{\"VisitDate\":\"2026-11-30T01:30:00\"}");
        Assert.Equal(start, a!.VisitDate.Date);
        Assert.Equal(a.VisitDate, b!.VisitDate);
        Assert.Equal(a.VisitDate, local!.VisitDate);
    }
}
