using System.Text.Json.Serialization;

namespace FitnessClub.Contracts;

public static class StaffRoles
{
    public const string Admin = "Admin";
    public const string Reception = "Reception";
}
public record StaffDto(Guid Id, string Login, string Role, bool Enabled, bool PasswordRequired = false, Guid DatabaseId = default, long Version = 1)
{
    [JsonIgnore] public string RoleText => Role == StaffRoles.Admin ? "Администратор" : "Рецепция";
    [JsonIgnore] public string AccessText => !Enabled ? "Закрыт" : PasswordRequired ? "Требуется задать пароль" : "Разрешён";
}
public record LoginRequest(string Login, string Password);
public record AdminSetupStatusRequest(string Token);
public record AdminSetupStatus(string? Login);
public record AdminSetupRequest(string Token, string Password);
public record StaffRequest(string Login, string Role, bool Enabled, string? Password, long? Version = null);
public record CustomerStatusRequest(bool Blocked);
public record TariffDto(Guid Id, string Name, int DurationDays, decimal Price, bool Active, long Version = 1)
{
    public override string ToString() => $"{Name} — {DurationDays} дн., {Price:N2} ₽";
}
public record TariffRequest(string Name, int DurationDays, decimal Price, bool Active, long? Version = null);
public record SellMembershipRequest(Guid RequestId, Guid CustomerId, Guid TariffId,
    [property: JsonConverter(typeof(CalendarDateConverter))] DateTime StartDate, decimal? ExpectedPrice = null, int? ExpectedDays = null, string? ExpectedName = null);
public record RefundRequest(Guid RequestId, decimal Amount, string Reason);
public record PeriodReportDto(int MembershipsSold, int Visits, decimal? Sales, decimal? Refunds,
    decimal? NetRevenue, int SalesWithoutDate, int WorkoutsCompleted = 0);
public record AuditEventDto(long Id, DateTimeOffset ChangedAt, string Employee, string Entity, Guid EntityId,
    string Action, string? Before, string? After)
{
    [JsonIgnore] public DateTimeOffset MoscowTime => ChangedAt.ToOffset(TimeSpan.FromHours(3));
}
public class MissingRecordException(string message) : Exception(message);

public record WorkoutRequest(
    Guid CustomerId,
    string WorkoutType,
    [property: JsonConverter(typeof(VisitTimeConverter))] DateTime ScheduledAt,
    string? Notes = null,
    long? Version = null
);
