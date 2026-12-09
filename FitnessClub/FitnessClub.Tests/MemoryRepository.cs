using FitnessClub.Contracts;

namespace FitnessClub.Tests;

internal sealed class MemoryRepository : IFitnessRepository
{
    private readonly Dictionary<Guid, CustomerDto> customers = new();
    private readonly Dictionary<Guid, MembershipDto> memberships = new();
    private readonly List<VisitDto> visits = new();
    private readonly Dictionary<Guid, WorkoutDto> workouts = new();

    public CustomerDto SaveCustomer(CustomerDto c, bool create) { customers[c.Id] = c; return c; }
    public CustomerDto? GetCustomer(Guid id) => customers.GetValueOrDefault(id);
    public IReadOnlyList<CustomerDto> SearchCustomers(string? q) => customers.Values
        .Where(c => string.IsNullOrWhiteSpace(q) || c.FullName.Contains(q.Trim(), StringComparison.OrdinalIgnoreCase) || c.Phone.Contains(q.Trim(), StringComparison.OrdinalIgnoreCase))
        .OrderBy(c => c.FullName).ToList();
    public bool DeleteCustomer(Guid id) => customers.Remove(id);
    public void AddMembership(MembershipDto m) => memberships.Add(m.Id, m);
    public MembershipDto? GetMembership(Guid id) => memberships.GetValueOrDefault(id);
    public IReadOnlyList<MembershipDto> GetMemberships(Guid? id = null) => memberships.Values
        .Where(m => id == null || m.CustomerId == id).OrderByDescending(m => m.StartDate).ToList();
    public bool CancelMembership(Guid id)
    {
        if (!memberships.TryGetValue(id, out var m)) return false;
        memberships[id] = m with { Status = MembershipStatuses.Blocked };
        return true;
    }
    public IReadOnlyList<VisitDto> GetVisits() => visits.ToList();
    public Task<RegisterVisitResult> AddVisitAsync(RegisterVisitRequest r, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (memberships[r.MembershipId].CustomerId != r.CustomerId)
            return Task.FromResult(new RegisterVisitResult(false, FitnessErrorCodes.InvalidRequest));
        if (visits.Any(v => v.CustomerId == r.CustomerId && v.VisitDate.Date == r.VisitDate.Date))
            return Task.FromResult(new RegisterVisitResult(false, FitnessErrorCodes.DuplicateVisit));
        var v = new VisitDto(Guid.NewGuid(), r.CustomerId, r.MembershipId, r.VisitDate, VisitStatuses.Registered);
        visits.Add(v);
        return Task.FromResult(new RegisterVisitResult(true, null, v));
    }

    // --- Тренировки ---
    public WorkoutDto SaveWorkout(WorkoutDto workout, bool create)
    {
        var hasMembership = memberships.Values.Any(m =>
            m.CustomerId == workout.CustomerId &&
            m.Status == MembershipStatuses.Active &&
            m.StartDate.Date <= workout.ScheduledAt.Date &&
            m.EndDate.Date >= workout.ScheduledAt.Date);
        if (!hasMembership)
            throw new WorkoutMembershipRequiredException(
                "Для записи на тренировку необходим действующий абонемент клиента, срок которого включает дату тренировки.");

        if (create)
        {
            workouts[workout.Id] = workout with { Status = WorkoutStatuses.Scheduled, Version = 1 };
            return workouts[workout.Id];
        }
        if (!workouts.TryGetValue(workout.Id, out var current))
            throw new MissingRecordException("Тренировка не найдена.");
        if (current.Status != WorkoutStatuses.Scheduled)
            throw new DataConflictException("Редактировать можно только запланированную тренировку.");
        if (workout.Version <= 0 || workout.Version != current.Version)
            throw new DataConflictException("Тренировка изменена другим сотрудником.");
        workouts[workout.Id] = workout with { Version = current.Version + 1 };
        return workouts[workout.Id];
    }
    public WorkoutDto? GetWorkout(Guid id) => workouts.GetValueOrDefault(id);
    public IReadOnlyList<WorkoutDto> GetWorkouts(Guid? customerId = null) => workouts.Values
        .Where(w => customerId == null || w.CustomerId == customerId)
        .OrderByDescending(w => w.ScheduledAt).ToList();
    public bool SetWorkoutStatus(Guid id, string status, long? version)
    {
        if (!workouts.TryGetValue(id, out var w)) return false;
        if (version is null or <= 0 || version != w.Version)
            throw new DataConflictException("Тренировка изменена другим сотрудником.");
        if (w.Status != WorkoutStatuses.Scheduled)
            throw new DataConflictException("Тренировка уже завершена или отменена.");
        workouts[id] = w with { Status = status, Version = w.Version + 1 };
        return true;
    }
}
