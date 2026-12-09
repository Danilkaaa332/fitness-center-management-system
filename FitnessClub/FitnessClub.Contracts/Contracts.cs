using System.Text.Json.Serialization;

namespace FitnessClub.Contracts;

public static class MembershipStatuses
{
    public const string Active = "Active";
    public const string Blocked = "Blocked";
    public const string Frozen = "Frozen";
}

public static class VisitStatuses
{
    public const string Registered = "Registered";
    public const string Cancelled = "Cancelled";
}

public static class FitnessErrorCodes
{
    public const string InvalidRequest = "INVALID_REQUEST";
    public const string MembershipNotFound = "MEMBERSHIP_NOT_FOUND";
    public const string MembershipBlocked = "MEMBERSHIP_BLOCKED";
    public const string MembershipExpired = "MEMBERSHIP_EXPIRED";
    public const string CustomerBlocked = "CUSTOMER_BLOCKED";
    public const string VisitBeforeBirth = "VISIT_BEFORE_BIRTH";
    public const string FutureVisit = "FUTURE_VISIT";
    public const string DuplicateVisit = "DUPLICATE_VISIT";
}

public record RegisterVisitResult(bool Success, string? ErrorCode = null, VisitDto? Visit = null);

public interface IMembershipValidationService
{
    Task<ValidationResult> CheckValidityAsync(
        MembershipCheckRequest request,
        CancellationToken cancellationToken = default);
}


public record CustomerDto(
    Guid Id,
    string FullName,
    string Phone,
    [property: JsonConverter(typeof(CalendarDateConverter))] DateTime BirthDate,
    string Status = CustomerStatuses.Active,
    long Version = 1
)
{
    [JsonIgnore] public string StatusText => Status == CustomerStatuses.Blocked ? "Заблокирован" : "Активен";
}

public record MembershipDto(
    Guid Id,
    Guid CustomerId,
    string Type,
    [property: JsonConverter(typeof(CalendarDateConverter))] DateTime StartDate,
    [property: JsonConverter(typeof(CalendarDateConverter))] DateTime EndDate,
    decimal Price,
    string Status
);

public record RegisterVisitRequest(
    Guid CustomerId,
    Guid MembershipId,
    [property: JsonConverter(typeof(VisitTimeConverter))] DateTime VisitDate,
    long? Version = null
);

public record MembershipCheckRequest(
    Guid MembershipId,
    DateTime VisitDate
);

public record ValidationResult(
    bool IsValid,
    string? ErrorCode = null
);

public record VisitDto(
    Guid Id,
    Guid CustomerId,
    Guid MembershipId,
    DateTime VisitDate,
    string Status,
    long Version = 1
);


public static class CustomerStatuses
{
    public const string Active = "Active";
    public const string Blocked = "Blocked";
}

public record CreateCustomerRequest(string FullName, string Phone,
    [property: JsonConverter(typeof(CalendarDateConverter))] DateTime BirthDate, Guid? RequestId = null, long? Version = null);

public record SummaryReportDto(
    int CustomersTotal,
    int ActiveMemberships,
    int VisitsTotal,
    int VisitsToday,
    decimal? RevenueTotal,
    int WorkoutsCompleted = 0
);

// --- Модуль тренировок (issue #1) ---

public static class WorkoutStatuses
{
    public const string Scheduled = "Scheduled";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";
}

public record WorkoutDto(
    Guid Id,
    Guid CustomerId,
    string WorkoutType,
    [property: JsonConverter(typeof(VisitTimeConverter))] DateTime ScheduledAt,
    string Status,
    string? Notes,
    long Version = 1
);
