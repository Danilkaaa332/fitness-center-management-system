using FitnessClub.Contracts;
using Microsoft.Extensions.Logging;

namespace FitnessClub.VisitModule;

public class VisitService
{
    private readonly IMembershipValidationService _membershipValidator;
    private readonly ILogger<VisitService> _logger;
    private readonly IFitnessRepository _repository;

    public VisitService(IMembershipValidationService membershipValidator, ILogger<VisitService> logger, IFitnessRepository repository)
    {
        ArgumentNullException.ThrowIfNull(membershipValidator);
        ArgumentNullException.ThrowIfNull(logger);
        _membershipValidator = membershipValidator;
        _logger = logger;
        _repository = repository;
    }

    public async Task<RegisterVisitResult> RegisterVisitAsync(
        RegisterVisitRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        RegisterVisitResult result;
        try
        {
            result = await ValidateAndSaveAsync(request, cancellationToken);
        }
        catch (MissingRecordException)
        {
            LogRejection(request, "NOT_FOUND");
            throw;
        }

        if (result.Success && result.Visit is { } visit)
        {
            _logger.LogInformation(
                "Зарегистрирован визит {VisitId} клиента {CustomerId} по абонементу {MembershipId} на {VisitDate:yyyy-MM-dd}.",
                visit.Id, request.CustomerId, request.MembershipId, request.VisitDate);
        }
        else
        {
            LogRejection(request, result.ErrorCode);
        }
        return result;
    }

    private void LogRejection(RegisterVisitRequest request, string? errorCode) =>
        _logger.LogWarning(
            "Регистрация визита отклонена. Клиент {CustomerId}, абонемент {MembershipId}, дата {VisitDate:yyyy-MM-dd}, код {ErrorCode}.",
            request.CustomerId, request.MembershipId, request.VisitDate, errorCode);

    private async Task<RegisterVisitResult> ValidateAndSaveAsync(RegisterVisitRequest request, CancellationToken cancellationToken)
    {
        if (request.CustomerId == Guid.Empty || request.MembershipId == Guid.Empty || request.VisitDate == default)
            return new RegisterVisitResult(false, FitnessErrorCodes.InvalidRequest, null);

        if (request.VisitDate.Date > ClubRules.Today)
            return new RegisterVisitResult(false, FitnessErrorCodes.FutureVisit);

        var validation = await _membershipValidator.CheckValidityAsync(
            new MembershipCheckRequest(request.MembershipId, request.VisitDate),
            cancellationToken);

        if (!validation.IsValid)
            return new RegisterVisitResult(false, validation.ErrorCode, null);
        return await _repository.AddVisitAsync(request, cancellationToken);
    }

    public IReadOnlyList<VisitDto> GetVisits() => _repository.GetVisits();
}
