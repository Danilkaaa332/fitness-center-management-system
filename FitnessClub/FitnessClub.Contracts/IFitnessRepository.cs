namespace FitnessClub.Contracts;
public interface IFitnessRepository
{
    CustomerDto SaveCustomer(CustomerDto customer, bool create);
    CustomerDto? GetCustomer(Guid id);
    IReadOnlyList<CustomerDto> SearchCustomers(string? query);
    bool DeleteCustomer(Guid id);
    void AddMembership(MembershipDto membership);
    MembershipDto? GetMembership(Guid id);
    IReadOnlyList<MembershipDto> GetMemberships(Guid? customerId = null);
    bool CancelMembership(Guid id);
    Task<RegisterVisitResult> AddVisitAsync(RegisterVisitRequest request, CancellationToken ct);
    IReadOnlyList<VisitDto> GetVisits();

    // Тренировки
    WorkoutDto SaveWorkout(WorkoutDto workout, bool create);
    WorkoutDto? GetWorkout(Guid id);
    IReadOnlyList<WorkoutDto> GetWorkouts(Guid? customerId = null);
    bool SetWorkoutStatus(Guid id, string status, long? version);
}

public class DataConflictException(string message) : Exception(message);
public sealed class WorkoutMembershipRequiredException(string message) : DataConflictException(message);
