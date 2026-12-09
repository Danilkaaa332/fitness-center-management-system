using FitnessClub.Contracts;
using FitnessClub.MembershipModule;
using FitnessClub.VisitModule;
using FitnessClub.WorkoutModule;
using Microsoft.Extensions.Logging.Abstractions;

namespace FitnessClub.Tests;

public class FitnessClubTests
{
    private readonly MemoryRepository repository = new();

    private void AddActiveMembership(Guid customerId, DateTime? startDate = null, DateTime? endDate = null)
    {
        var start = (startDate ?? ClubRules.Today.AddDays(-30)).Date;
        var end = (endDate ?? ClubRules.Today.AddDays(365)).Date;
        repository.AddMembership(new MembershipDto(Guid.NewGuid(), customerId, "Тестовый абонемент",
            start, end, 1000m, MembershipStatuses.Active));
    }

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

    // --- Issue #5: бизнес-правила абонементов ---

    [Fact]
    public async Task MembershipService_WhenMembershipIsActive_ReturnsValid()
    {
        var service = new MembershipService(NullLogger<MembershipService>.Instance, repository);
        var start = ClubRules.Today.AddDays(-5);
        var membership = service.CreateMembership(Guid.NewGuid(), "Месячный", start, 30, 3500m);

        var result = await service.CheckValidityAsync(new MembershipCheckRequest(membership.Id, ClubRules.Today));

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorCode);
    }

    [Fact]
    public async Task MembershipService_WhenMembershipNotFound_ReturnsMembershipNotFoundError()
    {
        var service = new MembershipService(NullLogger<MembershipService>.Instance, repository);

        var result = await service.CheckValidityAsync(new MembershipCheckRequest(Guid.NewGuid(), ClubRules.Today));

        Assert.False(result.IsValid);
        Assert.Equal(FitnessErrorCodes.MembershipNotFound, result.ErrorCode);
    }

    [Fact]
    public void MembershipService_WhenStartDateIsDefault_ThrowsArgumentException()
    {
        var service = new MembershipService(NullLogger<MembershipService>.Instance, repository);

        Assert.Throws<ArgumentException>(() =>
            service.CreateMembership(Guid.NewGuid(), "Месячный", default, 30, 3500m));
    }

    [Fact]
    public void MembershipService_WhenCustomerIdIsEmpty_ThrowsArgumentException()
    {
        var service = new MembershipService(NullLogger<MembershipService>.Instance, repository);

        Assert.Throws<ArgumentException>(() =>
            service.CreateMembership(Guid.Empty, "Месячный", ClubRules.Today, 30, 3500m));
    }

    [Fact]
    public void MembershipService_WhenTypeIsEmpty_ThrowsArgumentException()
    {
        var service = new MembershipService(NullLogger<MembershipService>.Instance, repository);

        Assert.Throws<ArgumentException>(() =>
            service.CreateMembership(Guid.NewGuid(), "  ", ClubRules.Today, 30, 3500m));
    }

    [Fact]
    public async Task VisitIntegration_WhenFutureDate_RejectsVisit()
    {
        var membershipService = new MembershipService(NullLogger<MembershipService>.Instance, repository);
        var visitService = new VisitService(membershipService, NullLogger<VisitService>.Instance, repository);
        var customerId = Guid.NewGuid();
        var membership = membershipService.CreateMembership(customerId, "Месячный", ClubRules.Today, 30, 3500m);

        var result = await visitService.RegisterVisitAsync(
            new RegisterVisitRequest(customerId, membership.Id, ClubRules.Today.AddDays(1)));

        Assert.False(result.Success);
        Assert.Equal(FitnessErrorCodes.FutureVisit, result.ErrorCode);
    }

    [Fact]
    public async Task VisitIntegration_WhenEmptyFields_RejectsVisit()
    {
        var membershipService = new MembershipService(NullLogger<MembershipService>.Instance, repository);
        var visitService = new VisitService(membershipService, NullLogger<VisitService>.Instance, repository);

        var result = await visitService.RegisterVisitAsync(
            new RegisterVisitRequest(Guid.Empty, Guid.NewGuid(), ClubRules.Today));

        Assert.False(result.Success);
        Assert.Equal(FitnessErrorCodes.InvalidRequest, result.ErrorCode);
    }

    [Fact]
    public void ClubRules_EndDate_OneDayMembership_EndsOnSameDay()
    {
        var start = new DateTime(2026, 12, 1);
        Assert.Equal(start, ClubRules.EndDate(start, 1));
    }

    [Fact]
    public void ClubRules_EndDate_ThirtyDayMembership_EndsOnDay29()
    {
        var start = new DateTime(2026, 12, 1);
        Assert.Equal(new DateTime(2026, 12, 30), ClubRules.EndDate(start, 30));
    }

    [Fact]
    public void ClubRules_Available_MembershipNotActive_ReturnsFalse()
    {
        var start = ClubRules.Today.AddDays(-5);
        var blocked = new MembershipDto(Guid.NewGuid(), Guid.NewGuid(), "Месячный",
            start, start.AddDays(29), 3500m, MembershipStatuses.Blocked);

        Assert.False(ClubRules.Available(blocked, ClubRules.Today));
    }

    // --- Issue #1: тесты модуля тренировок ---

    [Fact]
    public void WorkoutService_Create_WithValidData_ReturnsScheduledWorkout()
    {
        var service = new WorkoutService(NullLogger<WorkoutService>.Instance, repository);
        var customerId = Guid.NewGuid();
        AddActiveMembership(customerId);
        var scheduled = ClubRules.Today.AddDays(1).AddHours(10);

        var workout = service.Create(new WorkoutRequest(customerId, "Силовая", scheduled, "Первое занятие"));

        Assert.Equal(customerId, workout.CustomerId);
        Assert.Equal("Силовая", workout.WorkoutType);
        Assert.Equal(WorkoutStatuses.Scheduled, workout.Status);
        Assert.Equal("Первое занятие", workout.Notes);
    }

    [Fact]
    public void WorkoutService_Create_WithEmptyType_ThrowsArgumentException()
    {
        var service = new WorkoutService(NullLogger<WorkoutService>.Instance, repository);
        Assert.Throws<ArgumentException>(() =>
            service.Create(new WorkoutRequest(Guid.NewGuid(), "  ", ClubRules.Today.AddHours(10))));
    }

    [Fact]
    public void WorkoutService_Create_WithEmptyCustomerId_ThrowsArgumentException()
    {
        var service = new WorkoutService(NullLogger<WorkoutService>.Instance, repository);
        Assert.Throws<ArgumentException>(() =>
            service.Create(new WorkoutRequest(Guid.Empty, "Кардио", ClubRules.Today.AddHours(10))));
    }

    [Fact]
    public void WorkoutService_Create_WithDefaultDate_ThrowsArgumentException()
    {
        var service = new WorkoutService(NullLogger<WorkoutService>.Instance, repository);
        Assert.Throws<ArgumentException>(() =>
            service.Create(new WorkoutRequest(Guid.NewGuid(), "Кардио", default)));
    }

    [Fact]
    public void WorkoutService_GetById_ExistingWorkout_ReturnsIt()
    {
        var service = new WorkoutService(NullLogger<WorkoutService>.Instance, repository);
        var customerId = Guid.NewGuid();
        AddActiveMembership(customerId);
        var created = service.Create(new WorkoutRequest(customerId, "Йога", ClubRules.Today.AddHours(9)));

        var found = service.GetById(created.Id);

        Assert.NotNull(found);
        Assert.Equal(created.Id, found.Id);
    }

    [Fact]
    public void WorkoutService_GetById_NonExistent_ReturnsNull()
    {
        var service = new WorkoutService(NullLogger<WorkoutService>.Instance, repository);
        Assert.Null(service.GetById(Guid.NewGuid()));
    }

    [Fact]
    public void WorkoutService_Search_ByCustomer_ReturnsOnlyTheirWorkouts()
    {
        var service = new WorkoutService(NullLogger<WorkoutService>.Instance, repository);
        var customer1 = Guid.NewGuid();
        var customer2 = Guid.NewGuid();
        AddActiveMembership(customer1);
        AddActiveMembership(customer2);
        service.Create(new WorkoutRequest(customer1, "Силовая", ClubRules.Today.AddHours(10)));
        service.Create(new WorkoutRequest(customer1, "Кардио", ClubRules.Today.AddHours(12)));
        service.Create(new WorkoutRequest(customer2, "Йога", ClubRules.Today.AddHours(11)));

        var result = service.Search(customer1);

        Assert.Equal(2, result.Count);
        Assert.All(result, w => Assert.Equal(customer1, w.CustomerId));
    }

    [Fact]
    public void WorkoutService_Complete_ExistingWorkout_ChangesStatus()
    {
        var service = new WorkoutService(NullLogger<WorkoutService>.Instance, repository);
        var customerId = Guid.NewGuid();
        AddActiveMembership(customerId);
        var workout = service.Create(new WorkoutRequest(customerId, "Силовая", ClubRules.Today.AddHours(10)));

        var result = service.Complete(workout.Id, workout.Version);

        Assert.True(result);
        Assert.Equal(WorkoutStatuses.Completed, service.GetById(workout.Id)!.Status);
    }

    [Fact]
    public void WorkoutService_Cancel_ExistingWorkout_ChangesStatus()
    {
        var service = new WorkoutService(NullLogger<WorkoutService>.Instance, repository);
        var customerId = Guid.NewGuid();
        AddActiveMembership(customerId);
        var workout = service.Create(new WorkoutRequest(customerId, "Кардио", ClubRules.Today.AddHours(8)));

        var result = service.Cancel(workout.Id, workout.Version);

        Assert.True(result);
        Assert.Equal(WorkoutStatuses.Cancelled, service.GetById(workout.Id)!.Status);
    }

    [Fact]
    public void WorkoutService_Complete_NonExistent_ReturnsFalse()
    {
        var service = new WorkoutService(NullLogger<WorkoutService>.Instance, repository);
        Assert.False(service.Complete(Guid.NewGuid(), 1));
    }
    [Fact]
    public void WorkoutService_Update_UsesVersionAndOnlyScheduledWorkoutsCanBeEdited()
    {
        var service = new WorkoutService(NullLogger<WorkoutService>.Instance, repository);
        var customer = Guid.NewGuid();
        AddActiveMembership(customer);
        var workout = service.Create(new WorkoutRequest(customer, "Силовая", ClubRules.Today.AddDays(1).AddHours(10)));

        var edited = service.Update(workout.Id, new WorkoutRequest(customer, "Йога", workout.ScheduledAt,
            "Изменено", workout.Version));
        Assert.Equal("Йога", edited!.WorkoutType);
        Assert.True(edited.Version > workout.Version);
        Assert.Throws<DataConflictException>(() => service.Update(workout.Id,
            new WorkoutRequest(customer, "Пилатес", workout.ScheduledAt, Version: workout.Version)));
        Assert.True(service.Complete(workout.Id, edited.Version));
        Assert.Throws<DataConflictException>(() => service.Update(workout.Id,
            new WorkoutRequest(customer, "Кардио", workout.ScheduledAt, Version: edited.Version + 1)));
    }

    [Fact]
    public void WorkoutService_StatusChange_RequiresCurrentVersionAndRejectsRepeatedTransition()
    {
        var service = new WorkoutService(NullLogger<WorkoutService>.Instance, repository);
        var customerId = Guid.NewGuid();
        AddActiveMembership(customerId);
        var workout = service.Create(new WorkoutRequest(customerId, "Кардио", ClubRules.Today.AddHours(8)));

        Assert.Throws<ArgumentException>(() => service.Cancel(workout.Id, null));
        Assert.Throws<DataConflictException>(() => service.Cancel(workout.Id, workout.Version + 1));
        Assert.True(service.Cancel(workout.Id, workout.Version));
        var cancelled = service.GetById(workout.Id)!;
        Assert.Throws<DataConflictException>(() => service.Cancel(workout.Id, cancelled.Version));
    }

    [Fact]
    public void WorkoutService_Create_WithoutActiveMembership_IsRejected()
    {
        var service = new WorkoutService(NullLogger<WorkoutService>.Instance, repository);
        var customerId = Guid.NewGuid();

        var error = Assert.Throws<WorkoutMembershipRequiredException>(() => service.Create(
            new WorkoutRequest(customerId, "Йога", ClubRules.Today.AddDays(1).AddHours(10))));

        Assert.Contains("действующий абонемент", error.Message.ToLowerInvariant());
    }

    [Fact]
    public void WorkoutService_Create_RejectsOversizedFields()
    {
        var service = new WorkoutService(NullLogger<WorkoutService>.Instance, repository);
        Assert.Throws<ArgumentException>(() => service.Create(new WorkoutRequest(Guid.NewGuid(), new string('x', 101), ClubRules.Today)));
        Assert.Throws<ArgumentException>(() => service.Create(new WorkoutRequest(Guid.NewGuid(), "Кардио", ClubRules.Today, new string('x', 1001))));
    }

}
