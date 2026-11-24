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
}

public class DataConflictException(string message) : Exception(message);
