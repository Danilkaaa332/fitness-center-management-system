using FitnessClub.Contracts;
using Microsoft.Extensions.Logging;

namespace FitnessClub.MembershipModule;

public class MembershipService : IMembershipValidationService
{
    private readonly ILogger<MembershipService> _logger;
    private readonly IFitnessRepository _repository;

    public MembershipService(ILogger<MembershipService> logger, IFitnessRepository repository)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
        _repository = repository;
    }

    public MembershipDto CreateMembership(
        Guid customerId,
        string type,
        DateTime startDate,
        int durationDays,
        decimal price,
        string status = MembershipStatuses.Active)
    {
        if (customerId == Guid.Empty)
            throw new ArgumentException("Идентификатор клиента не может быть пустым.", nameof(customerId));
        if (string.IsNullOrWhiteSpace(type))
            throw new ArgumentException("Тип абонемента не может быть пустым.", nameof(type));
        if (durationDays <= 0)
            throw new ArgumentOutOfRangeException(nameof(durationDays), "Длительность должна быть больше 0.");
        if (price < 0)
            throw new ArgumentOutOfRangeException(nameof(price), "Стоимость не может быть отрицательной.");
        if (status is not (MembershipStatuses.Active or MembershipStatuses.Blocked or MembershipStatuses.Frozen))
            throw new ArgumentException("Недопустимый статус абонемента.", nameof(status));

        var membership = new MembershipDto(
            Guid.NewGuid(), customerId, type.Trim(), startDate.Date, ClubRules.EndDate(startDate, durationDays), price, status.Trim());

        _repository.AddMembership(membership);
        _logger.LogInformation(
            "Создан абонемент {MembershipId} клиента {CustomerId}. Срок {StartDate:yyyy-MM-dd} — {EndDate:yyyy-MM-dd}, статус {Status}.",
            membership.Id, customerId, membership.StartDate, membership.EndDate, membership.Status);
        return membership;
    }

    public Task<ValidationResult> CheckValidityAsync(
        MembershipCheckRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var membership = _repository.GetMembership(request.MembershipId);
        var result = Validate(membership, request.VisitDate);
        if (result.IsValid)
        {
            _logger.LogInformation("Абонемент {MembershipId} действует на {VisitDate:yyyy-MM-dd}.",
                request.MembershipId, request.VisitDate);
        }
        else
        {
            _logger.LogWarning(
                "Абонемент {MembershipId} отклонён на {VisitDate:yyyy-MM-dd}. Код {ErrorCode}, статус {Status}, срок {StartDate:yyyy-MM-dd} — {EndDate:yyyy-MM-dd}.",
                request.MembershipId, request.VisitDate, result.ErrorCode, membership?.Status, membership?.StartDate, membership?.EndDate);
        }
        return Task.FromResult(result);
    }

    private static ValidationResult Validate(MembershipDto? membership, DateTime visitDate)
    {
        if (membership is null)
            return new(false, FitnessErrorCodes.MembershipNotFound);

        var normalizedStatus = membership.Status?.Trim() ?? string.Empty;
        if (!string.Equals(normalizedStatus, MembershipStatuses.Active, StringComparison.OrdinalIgnoreCase))
            return new(false, FitnessErrorCodes.MembershipBlocked);

        if (!ClubRules.IsWithinPeriod(membership, visitDate))
            return new(false, FitnessErrorCodes.MembershipExpired);

        return new(true);
    }

    public IReadOnlyList<MembershipDto> GetAll() => _repository.GetMemberships();
    public IReadOnlyList<MembershipDto> GetByCustomer(Guid customerId) => _repository.GetMemberships(customerId);
    public bool Cancel(Guid membershipId) => _repository.CancelMembership(membershipId);
}
